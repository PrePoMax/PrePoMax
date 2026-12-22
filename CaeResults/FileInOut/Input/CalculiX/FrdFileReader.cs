// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.IO;
using CaeMesh;
using CaeGlobals;
using System.ComponentModel;
using System.Globalization;

namespace CaeResults
{
    public static class FrdFileReader
    {
        static Dictionary<string, string> componentNameMap = new Dictionary<string, string>()
        {
            { "D1", FOComponentNames.U1},
            { "D2", FOComponentNames.U2},
            { "D3", FOComponentNames.U3},
            //
            { "SXX", FOComponentNames.S11},
            { "SYY", FOComponentNames.S22},
            { "SZZ", FOComponentNames.S33},
            { "SXY", FOComponentNames.S12},
            { "SYZ", FOComponentNames.S23},
            { "SZX", FOComponentNames.S13},
            //
            { "MEXX", FOComponentNames.ME11},
            { "MEYY", FOComponentNames.ME22},
            { "MEZZ", FOComponentNames.ME33},
            { "MEXY", FOComponentNames.ME12},
            { "MEYZ", FOComponentNames.ME23},
            { "MEZX", FOComponentNames.ME13},
            //
            { "EXX", FOComponentNames.E11},
            { "EYY", FOComponentNames.E22},
            { "EZZ", FOComponentNames.E33},
            { "EXY", FOComponentNames.E12},
            { "EYZ", FOComponentNames.E23},
            { "EZX", FOComponentNames.E13},
            //
            { "TEM(%)", "TEM"},
            { "STR(%)", "STR"}
        };
        // Keep the temporary node and element arrays bounded even for very large ASCII blocks.
        private const int RowsPerRange = 512;
        private const int ParallelThreshold = 2048;
        private const int MaxBatchSize = 16384;
        //
        private static readonly string _materialName = "MATERIAL_";
        private static readonly string _gapMaterialName = "MATERIAL_GAP";
        private static readonly string _springMaterialName = "MATERIAL_SPRING";
        private static readonly string _massMaterialName = "MATERIAL_MASS";
        //
        private static readonly int _gapMaterialId = -1;
        private static readonly int _springMaterialId = -2;
        private static readonly int _massMaterialId = -3;
        //
        private static readonly string _gapElementsPartName = "Gap_elements";
        private static readonly int _lastGapElementsPartId = 9899;
        private static readonly int _maxNumberOfGapElementPatches = 1000;
        //
        // CalculiX writes the reaction heat flux of an axisymmetric model for its 2 degree segment, while the loads, the
        // concentrated heat fluxes and the forces of the results file are given for the full revolution
        private const float _axisymmetricSegmentsPerRevolution = 180;
        private static readonly string[] _axisymmetricSegmentFieldNames = new string[] { FOFieldNames.Rfl };
        // The modes of a frequency step are normalized to the mass of the segment, 1/180 of the mass of the revolution,
        // and the buckling modes to its stiffness, 1/180 of the stiffness of the revolution. The responses of the dynamic
        // steps are not modes, and neither is the base state a buckling step writes at time 0
        private static readonly StepTypeEnum[] _massNormalizedModeStepTypes = new StepTypeEnum[]
        {
            StepTypeEnum.Frequency,
            StepTypeEnum.ComplexFrequency
        };
        private static readonly string[] _axisymmetricModeFieldNames = new string[]
        {
            FOFieldNames.Disp,
            FOFieldNames.Stress,
            FOFieldNames.ZZStr,
            FOFieldNames.ToStrain,
            FOFieldNames.MeStrain,
            FOFieldNames.Forc,
            FOFieldNames.Contact
        };
        private static readonly string[] _axisymmetricModeEnergyFieldNames = new string[]
        {
            FOFieldNames.Ener,
            FOFieldNames.Cels
        };


        // Methods                                                                                                                  
        static public void ScaleAxisymmetricSegmentFields(FeResults results)
        {
            foreach (var fieldName in _axisymmetricSegmentFieldNames)
                results.ScaleFieldValues(fieldName, _axisymmetricSegmentsPerRevolution);
        }
        static public void ScaleAxisymmetricModesToRevolution(FeResults results)
        {
            float factor = (float)(1 / Math.Sqrt(_axisymmetricSegmentsPerRevolution));
            foreach (var fieldName in _axisymmetricModeFieldNames)
                results.ScaleFieldValues(fieldName, factor, IsAxisymmetricMode);
            foreach (var fieldName in _axisymmetricModeEnergyFieldNames)
                results.ScaleFieldValues(fieldName, factor * factor, IsAxisymmetricMode);
        }
        static private bool IsAxisymmetricMode(FieldData fieldData)
        {
            if (fieldData.StepType == StepTypeEnum.Buckling) return fieldData.Time != 0;
            return _massNormalizedModeStepTypes.Contains(fieldData.StepType);
        }
        internal static double GetAxisymmetricExportFactor(FieldData fieldData, bool isThreeDimensional)
        {
            string fieldName = fieldData.Name;
            if (!isThreeDimensional && _axisymmetricSegmentFieldNames.Contains(fieldName))
                return 1.0 / _axisymmetricSegmentsPerRevolution;
            if (!IsAxisymmetricMode(fieldData)) return 1;
            if (_axisymmetricModeFieldNames.Contains(fieldName)) return Math.Sqrt(_axisymmetricSegmentsPerRevolution);
            if (_axisymmetricModeEnergyFieldNames.Contains(fieldName)) return _axisymmetricSegmentsPerRevolution;
            return 1;
        }
        internal static string GetFrdComponentName(string name)
        {
            foreach (var entry in componentNameMap)
            {
                if (entry.Value == name) return entry.Key;
            }
            return name;
        }
        static public void ReadHeading(string fileName, out string hashName, out string modelSpace)
        {
            hashName = null;
            modelSpace = null;
            if (fileName == null || !File.Exists(fileName)) return;
            //
            string line;
            List<string> lines = new List<string>();
            using (StreamReader reader = new StreamReader(fileName))
            {
                while ((line = reader.ReadLine()) != null && !line.StartsWith("    2C", StringComparison.Ordinal))
                    lines.Add(line);
            }
            hashName = GetHashName(lines.ToArray());
            modelSpace = GetModelSpace(lines.ToArray());
        }
        static public FeResults Read(string fileName)
        {
            if (fileName != null && File.Exists(fileName))
            {
                HashSet<(int, int)> beamNodeIds = null;
                if (fileName.Contains("ResultsForLastIterations.frd", StringComparison.OrdinalIgnoreCase))
                    beamNodeIds = new HashSet<(int, int)>();
                //
                if (!Tools.WaitForFileToUnlock(fileName, 5000)) return null;
                //
                string setID;
                Dictionary<int, FeNode> nodes = null;
                Dictionary<int, int> nodeIdsLookUp = null;
                Dictionary<int, FeElement> elements = null;
                HashSet<int> gapMaterialIds = null;
                HashSet<int> springMaterialIds = null;
                HashSet<int> massMaterialIds = null;
                Dictionary<int, string> materialIdMaterialName = null;
                Dictionary<int, List<int>> materialIdElementIds = null;
                //
                FeResults result = new FeResults(fileName, null);
                Field field;
                FieldData fieldData = null;
                FieldData prevFieldData = null;
                //
                bool constantWidth = true;
                int? firstNodeId = null;
                List<string> components = new List<string>();
                List<int> storedComponentIds = new List<int>();
                //
                foreach (FrdDataSet dataSet in GetDataSets(fileName))
                {
                    setID = dataSet.Lines[0];
                    if (setID.StartsWith("    1C", StringComparison.Ordinal))  // Data
                    {
                        result.HashName = GetHashName(dataSet.Lines);
                        result.ModelSpace = GetModelSpace(dataSet.Lines);
                        result.DateTime = GetDateTime(dataSet.Lines);
                        result.UnitSystem = GetUnitSystem(dataSet.Lines); // calls SetConverterUnits on the UnitSystem
                        GetMaterialIdsAndNames(dataSet.Lines, out materialIdMaterialName, out gapMaterialIds,
                                               out springMaterialIds, out massMaterialIds);
                    }
                    else if (setID.StartsWith("    2C", StringComparison.Ordinal)) // Nodes
                    {
                        if (dataSet.IsBinary)
                        {
                            Dictionary<int, FeNode> binaryNodes = GetNodesBinary(dataSet, out Dictionary<int, int> lookup);
                            if (binaryNodes == null) break;
                            nodes = binaryNodes;
                            nodeIdsLookUp = lookup;
                        }
                        else
                        {
                            constantWidth = IsConstantWidth(dataSet.Records);
                            nodes = GetNodes(dataSet.Records, constantWidth, out nodeIdsLookUp);
                        }
                        firstNodeId = GetContiguousFirstNodeId(nodeIdsLookUp);
                    }
                    else if (setID.StartsWith("    3C", StringComparison.Ordinal)) // Elements
                    {
                        if (dataSet.IsBinary)
                        {
                            int count = int.Parse(setID.AsSpan(6, 30));
                            Dictionary<int, List<int>> materialIds = CreateMaterialGroups(materialIdMaterialName, count);
                            Dictionary<int, FeElement> binaryElements = GetElementsBinary(dataSet, count, gapMaterialIds,
                                                                                       springMaterialIds, massMaterialIds,
                                                                                       beamNodeIds, materialIds);
                            if (binaryElements == null) break;
                            elements = binaryElements;
                            materialIdElementIds = materialIds;
                        }
                        else
                        {
                            materialIdElementIds = CreateMaterialGroups(materialIdMaterialName, dataSet.Records.Count / 2);
                            elements = GetElements(dataSet.Records, gapMaterialIds, springMaterialIds, massMaterialIds,
                                                   beamNodeIds, materialIdElementIds);
                        }
                    }
                    else if (setID.StartsWith("    1PSTEP", StringComparison.Ordinal)) // Fields
                    {
                        GetField(dataSet, constantWidth, prevFieldData, nodeIdsLookUp, firstNodeId,
                                 components, storedComponentIds, out fieldData, out field);
                        if (field == null) break;
                        result.AddField(fieldData, field);
                        prevFieldData = fieldData;
                    }
                }
                //
                result.Preprocess();
                //
                if (nodes != null && elements != null)
                {
                    RemoveErrorElements(nodeIdsLookUp, firstNodeId, elements);
                    //
                    int[] gapElementIds = GetGapElementIds(elements, gapMaterialIds, materialIdElementIds);
                    List<int[]> gapElementPatches = GetGapElementPatches(nodes, elements, gapElementIds);
                    for (int i = 0; i < gapElementPatches.Count; i++)
                    {
                        foreach (var elementId in gapElementPatches[i])
                            elements[elementId].PartId = GetGapElementsPartId(i, gapElementPatches.Count);
                    }
                    //
                    FeMesh mesh = new FeMesh(nodes, elements, MeshRepresentation.Results);
                    if (gapElementPatches.Count > 0) RenameGapElementsParts(mesh, gapElementPatches.Count);                    mesh.ResetPartsColor();
                    result.SetImportedMesh(mesh, nodeIdsLookUp);
                    // Material element sets
                    FeElementSet elementSet;
                    if (materialIdMaterialName != null && materialIdElementIds != null)
                    {
                        foreach (var entry in materialIdMaterialName)
                        {
                            if (materialIdElementIds.TryGetValue(entry.Key, out List<int> ids) && ids.Count > 0)
                            {
                                elementSet = new FeElementSet(entry.Value, ids.ToArray());
                                result.Mesh.AddElementSet(elementSet);
                            }
                        }
                    }
                    // Gap element sets
                    if (gapElementIds.Length > 0)
                    {
                        elementSet = new FeElementSet(_gapMaterialName, gapElementIds);
                        result.Mesh.AddElementSet(elementSet);
                    }
                    // Spring element sets - *SPRING elements are not written into the frd file - this is always empty
                    if (springMaterialIds.Count > 0 &&
                        materialIdElementIds.TryGetValue(_springMaterialId, out List<int> springIds))
                    {
                        elementSet = new FeElementSet(_springMaterialName, springIds.ToArray());
                        result.Mesh.AddElementSet(elementSet);
                    }
                    // Mass element sets - *MASS elements are not written into the frd file - this is always empty
                    if (massMaterialIds.Count > 0 &&
                        materialIdElementIds.TryGetValue(_massMaterialId, out List<int> massIds))
                    {
                        elementSet = new FeElementSet(_massMaterialName, massIds.ToArray());
                        result.Mesh.AddElementSet(elementSet);
                    }
                    // Recognize the face and the edge types from the mesh
                    result.Mesh.DetectFaceTypes();
                    result.Mesh.DetectEdgeTypes();
                    //
                    return result;
                }
            }
            //
            return null;
        }
        static bool IsConstantWidth(IReadOnlyList<ReadOnlyMemory<byte>> records)
        {
            // sample frd lines
            // ccx 2.12 mkl
            // -1         1-1.35800E+03-3.18000E+02-9.99201E-13
            // -1      1300 7.15000E+02-3.19150E+02 8.66850E+02
            //
            // ccx 2.10 kwip
            // -1         1-1.35800E+03-3.18000E+02-9.99201E-13
            //
            // ccx 2.12 kwip
            // -1         1-1.35800E+03-3.18000E+02-9.99201E-13
            // -1      1300 7.15000E+02-3.19150E+02 8.66850E+02
            //
            // ccx 2.13 kwip
            // -1         1-1.35800E+03-3.18000E+02-9.99201E-13
            // -1      1300 7.15000E+02-3.19150E+02 8.66850E+02
            //
            // ccx 2.10 CalculiX-GE-OSS-2.10-win-x64
            // -1         1-1.35800E+003-3.18000E+002-9.99201E-013
            // -1      13007.15000E+002-3.19150E+0028.66850E+002
            // -1     160327.95006E+0024.15000E+0021.50000E+002
            //
            if (records.Count < 2) return true;
            int length = records[0].Length;
            for (int i = 1; i < records.Count; i++)
            {
                if (records[i].Length != length) return false;
            }
            return true;
        }
        static private DateTime GetDateTime(string[] lines)
        {
            DateTime dateTime = new DateTime();
            DateTime time = new DateTime();
            foreach (string line in lines)
            {
                ReadOnlySpan<char> record = line;
                ReadOnlySpan<char> key = ReadToken(ref record);
                if (key.SequenceEqual("1UDATE"))
                {
                    ReadOnlySpan<char> date = ReadToken(ref record);
                    if (!DateTime.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out dateTime))
                        dateTime = DateTime.Parse(date);
                }
                else if (key.SequenceEqual("1UTIME"))
                {
                    ReadOnlySpan<char> clock = ReadToken(ref record);
                    if (!DateTime.TryParseExact(clock, "HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out time))
                        time = DateTime.Parse(clock);
                }
            }
            //
            dateTime = dateTime.AddHours(time.Hour);
            dateTime = dateTime.AddMinutes(time.Minute);
            dateTime = dateTime.AddSeconds(time.Second);
            //
            return dateTime;
        }
        static private string GetHashName(string[] lines)
        {
            foreach (string line in lines)
            {
                int index = line.IndexOf("HASH", StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;
                ReadOnlySpan<char> part = line.AsSpan(index);
                int separator = part.IndexOf(':');
                if (separator < 0) continue;
                part = part.Slice(separator + 1);
                int end = part.IndexOfAny(',', ':');
                if (end >= 0) part = part.Slice(0, end);
                return part.Trim().ToString();
            }
            return Tools.GetRandomString(8);
        }
        static private string GetModelSpace(string[] lines)
        {
            //    1UModel space: Axisymmetric
            string key = "Model space:";
            int index;
            for (int i = 0; i < lines.Length; i++)
            {
                index = lines[i].IndexOf(key, StringComparison.OrdinalIgnoreCase);
                if (index < 0) continue;
                //
                ReadOnlySpan<char> modelSpace = lines[i].AsSpan(index + key.Length);
                int end = modelSpace.IndexOf(',');
                if (end >= 0) modelSpace = modelSpace.Slice(0, end);
                modelSpace = modelSpace.Trim();
                return modelSpace.IsEmpty ? null : modelSpace.ToString();
            }
            return null;
        }
        static private UnitSystem GetUnitSystem(string[] lines)
        {
            const string key = "Unit system:";
            UnitSystemType unitSystemType = UnitSystemType.Undefined;
            foreach (string line in lines)
            {
                int index = line.IndexOf(key, StringComparison.Ordinal);
                if (index >= 0) Enum.TryParse(line.AsSpan(index + key.Length), out unitSystemType);
            }
            return new UnitSystem(unitSystemType);
        }
        static private void GetMaterialIdsAndNames(string[] lines, out Dictionary<int, string> materialIdMaterialName,
                                                   out HashSet<int> gapMaterialIds, out HashSet<int> springMaterialIds,
                                                   out HashSet<int> massMaterialIds)
        {
            //    1UMAT    1S235
            //    1UMAT    2SPRING
            //    1UMAT    3GAP
            int matCount = 1;
            int idTextLen = 5;
            int materialId;
            string materialName;
            materialIdMaterialName = new Dictionary<int, string>();
            gapMaterialIds = new HashSet<int>();
            springMaterialIds = new HashSet<int>();
            massMaterialIds = new HashSet<int>();
            //
            for (int i = 0; i < lines.Length; i++)
            {
                int index = lines[i].IndexOf("1UMAT", StringComparison.Ordinal);
                if (index >= 0)
                {
                    ReadOnlySpan<char> material = lines[i].AsSpan(index + 5);
                    if (!material.IsEmpty)
                    {
                        if (matCount == 100000) idTextLen = 6;
                        else if (matCount == 1000000) idTextLen = 7;
                        else if (matCount == 10000000) idTextLen = 8;
                        //
                        materialId = int.Parse(material.Slice(0, idTextLen));
                        materialName = string.Concat(_materialName, material.Slice(idTextLen).Trim());
                        //
                        if (materialName == _gapMaterialName) gapMaterialIds.Add(materialId);
                        else if (materialName == _springMaterialName) springMaterialIds.Add(materialId);
                        else if (materialName == _massMaterialName) massMaterialIds.Add(materialId);
                        else materialIdMaterialName.Add(materialId, materialName);
                    }
                    matCount++;
                }
            }
        }
        static private IEnumerable<FrdDataSet> GetDataSets(string fileName)
        {
            // The blocks written by *NODE OUTPUT, *ELEMENT OUTPUT and *CONTACT OUTPUT keep their header lines but store
            // the records in binary without line breaks or the closing " -3" line; a file may mix both kinds of blocks
            string line;
            int binaryFormat;
            List<string> dataSet = new List<string>();
            // The caller finishes parsing each yielded block before we reuse its buffers.
            List<ReadOnlyMemory<byte>> records = new List<ReadOnlyMemory<byte>>();
            //
            using (FileStream fileStream = new FileStream(fileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                FrdStreamReader reader = new FrdStreamReader(fileStream);
                while ((line = reader.ReadHeaderLine(records)) != null)
                {
                    if (line == " -3")
                    {
                        if (dataSet.Count > 0) yield return new FrdDataSet(dataSet.ToArray(), records);
                        reader.ReleaseRecords(records);
                        dataSet.Clear();
                    }
                    // Fast check for lines starting with: "    2C" or "    3C"
                    else if (line.Length > 5 &&
                             line[5] == 'C' &&
                             (line[4] == '2' || line[4] == '3') &&
                             line[3] == ' ' && line[2] == ' ' && line[1] == ' ' && line[0] == ' ')
                    {
                        if (dataSet.Count > 0) yield return new FrdDataSet(dataSet.ToArray(), records);
                        reader.ReleaseRecords(records);
                        dataSet.Clear();
                        dataSet.Add(line);
                        //
                        binaryFormat = GetNodesOrElementsBinaryFormat(line);
                        if (binaryFormat > 0)
                        {
                            // The consumer reads the payload before the iterator advances to the next header.
                            yield return new FrdDataSet(dataSet.ToArray(), binaryFormat, reader);
                            dataSet.Clear();
                        }
                    }
                    // Fast check for lines starting with: "  100C"
                    else if (line.Length > 74 && line[5] == 'C' && line[4] == '0' && line[3] == '0' && line[2] == '1' &&
                             (binaryFormat = GetResultsBinaryFormat(line)) > 0)
                    {
                        dataSet.Add(line);
                        if (!ReadBinaryFieldHeader(reader, dataSet)) break;
                        yield return new FrdDataSet(dataSet.ToArray(), binaryFormat, reader);
                        dataSet.Clear();
                    }
                    else
                        dataSet.Add(line);
                }
            }
        }
        static private int GetNodesOrElementsBinaryFormat(string line)
        {
            //    2C                            36                                     1
            //    2C                            36                                     3
            int format;
            if (line.Length > 36 && int.TryParse(line.AsSpan(36), out format) && (format == 2 || format == 3))
                return format;
            return 0;
        }
        static private int GetResultsBinaryFormat(string line)
        {
            //  100CL  101 149855.6204         111                     2    1MODAL      1
            //  100CL  101 149855.6204         111                     2    1MODAL      2
            int format;
            if (int.TryParse(line.AsSpan(73, 2), out format) && (format == 2 || format == 3)) return format;
            return 0;
        }
        static private int GetBinaryValueSize(int binaryFormat)
        {
            return binaryFormat == 3 ? sizeof(double) : sizeof(float);
        }
        static private bool ReadBinaryFieldHeader(FrdStreamReader reader, List<string> dataSet)
        {
            // -4  DISP        4    1
            // -5  D1          1    2    1    0
            // -5  ALL         1    2    0    0    1ALL
            int numOfComponents;
            string line = reader.ReadLine();
            if (line == null || line.Length < 18 || !int.TryParse(line.AsSpan(13, 5), out numOfComponents)) return false;
            dataSet.Add(line);
            //
            for (int i = 0; i < numOfComponents; i++)
            {
                line = reader.ReadLine();
                if (line == null) return false;
                dataSet.Add(line);
            }
            //
            return true;
        }
        static private bool IsResultsComponentStored(string componentLine)
        {
            // A component with a nonzero existence flag, as ALL, is computed by the reader and not stored
            int exists;
            if (componentLine.Length <= 34) return true;
            return !(int.TryParse(componentLine.AsSpan(33, Math.Min(5, componentLine.Length - 33)), out exists) &&
                     exists != 0);
        }
        static private int GetNumberOfElementNodes(FrdFeDescriptorId feDescriptorId)
        {
            switch (feDescriptorId)
            {
                case FrdFeDescriptorId.SolidLinearHexahedron: return 8;
                case FrdFeDescriptorId.SolidLinearWedge: return 6;
                case FrdFeDescriptorId.SolidLinearTetrahedron: return 4;
                case FrdFeDescriptorId.SolidParabolicHexahedron: return 20;
                case FrdFeDescriptorId.SolidParabolicWedge: return 15;
                case FrdFeDescriptorId.SolidParabolicTetrahedron: return 10;
                case FrdFeDescriptorId.ShellLinearTriangle: return 3;
                case FrdFeDescriptorId.ShellParabolicTriangle: return 6;
                case FrdFeDescriptorId.ShellLinearQuadrilateral: return 4;
                case FrdFeDescriptorId.ShellParabolicQuadrilateral: return 8;
                case FrdFeDescriptorId.BeamLinear: return 2;
                default: throw new Exception("The element type " + feDescriptorId.ToString() + " is not supported.");
            }
        }
        static private bool UseParallelParsing(int count)
        {
            return count >= ParallelThreshold && Environment.ProcessorCount > 1;
        }
        static private void ParseRanges(int count, Action<int, int> parseRange)
        {
            if (!UseParallelParsing(count))
            {
                parseRange(0, count);
                return;
            }
            int ranges = (count - 1) / RowsPerRange + 1;
            Parallel.For(0, ranges, range =>
            {
                int first = range * RowsPerRange;
                parseRange(first, first + Math.Min(RowsPerRange, count - first));
            });
        }
        static private Dictionary<int, FeNode> GetNodes(IReadOnlyList<ReadOnlyMemory<byte>> records,
                                                        bool constantWidth, out Dictionary<int, int> nodeIdsLookUp)
        {
            int count = records.Count;
            Dictionary<int, FeNode> nodes = new Dictionary<int, FeNode>(count);
            nodeIdsLookUp = new Dictionary<int, int>(count);
            if (!UseParallelParsing(count))
            {
                for (int i = 0; i < count; i++)
                {
                    FeNode node = ParseNode(records[i].Span, constantWidth);
                    nodes.Add(node.Id, node);
                    nodeIdsLookUp.Add(node.Id, i);
                }
                return nodes;
            }
            // Only parsing is parallel. Publish the nodes in file order and reuse the batch for large meshes.
            FeNode[] batch = new FeNode[Math.Min(count, MaxBatchSize)];
            for (int start = 0; start < count; )
            {
                int length = Math.Min(batch.Length, count - start);
                ParseRanges(length, (first, end) =>
                {
                    for (int i = first; i < end; i++) batch[i] = ParseNode(records[start + i].Span, constantWidth);
                });
                for (int i = 0; i < length; i++)
                {
                    FeNode node = batch[i];
                    nodes.Add(node.Id, node);
                    nodeIdsLookUp.Add(node.Id, start + i);
                }
                start += length;
            }
            return nodes;
        }
        static private FeNode ParseNode(ReadOnlySpan<byte> line, bool constantWidth)
        {
            int id = int.Parse(line.Slice(3, 10), CultureInfo.InvariantCulture);
            FeNode node = new FeNode();
            node.Id = id;
            if (constantWidth)
            {
                node.X = double.Parse(line.Slice(13, 12), CultureInfo.InvariantCulture);
                node.Y = double.Parse(line.Slice(25, 12), CultureInfo.InvariantCulture);
                node.Z = double.Parse(line.Slice(37, 12), CultureInfo.InvariantCulture);
            }
            else
            {
                // With three exponent digits a negative coordinate needs an extra column.
                int start = 13;
                int width = line[start] == '-' ? 13 : 12;
                node.X = double.Parse(line.Slice(start, width), CultureInfo.InvariantCulture);
                start += width;
                width = line[start] == '-' ? 13 : 12;
                node.Y = double.Parse(line.Slice(start, width), CultureInfo.InvariantCulture);
                start += width;
                width = line[start] == '-' ? 13 : 12;
                node.Z = double.Parse(line.Slice(start, width), CultureInfo.InvariantCulture);
            }
            return node;
        }
        static private Dictionary<int, FeNode> GetNodesBinary(FrdDataSet dataSet, out Dictionary<int, int> nodeIdsLookUp)
        {
            // Node id followed by the coordinates
            int valueSize = GetBinaryValueSize(dataSet.BinaryFormat);
            int recordSize = sizeof(int) + 3 * valueSize;
            int numOfNodes = int.Parse(dataSet.Lines[0].AsSpan(6, 30));
            Dictionary<int, FeNode> nodes = new Dictionary<int, FeNode>(numOfNodes);
            nodeIdsLookUp = new Dictionary<int, int>(numOfNodes);
            int id;
            int position;
            FeNode node;
            //
            for (int i = 0; i < numOfNodes; i++)
            {
                ReadOnlySpan<byte> data = dataSet.BinaryReader.ReadRecord(recordSize);
                if (data.IsEmpty) return null;
                id = BitConverter.ToInt32(data);
                position = sizeof(int);
                node = new FeNode();
                node.Id = id;
                node.X = GetBinaryValue(data, position, valueSize);
                node.Y = GetBinaryValue(data, position + valueSize, valueSize);
                node.Z = GetBinaryValue(data, position + 2 * valueSize, valueSize);
                //
                nodes.Add(id, node);
                nodeIdsLookUp.Add(id, i);
            }
            //
            return nodes;
        }
        static private double GetBinaryValue(ReadOnlySpan<byte> data, int position, int valueSize)
        {
            if (valueSize == sizeof(double)) return BitConverter.ToDouble(data.Slice(position));
            else return BitConverter.ToSingle(data.Slice(position));
        }
        static private Dictionary<int, FeElement> GetElements(IReadOnlyList<ReadOnlyMemory<byte>> records,
                                                              HashSet<int> gapMaterialIds,
                                                              HashSet<int> springMaterialIds,
                                                              HashSet<int> massMaterialIds,
                                                              HashSet<(int, int)> beamNodeIds,
                                                              Dictionary<int, List<int>> materialIdElementIds)
        {
            //        el.id   type       ?   mat.id
            // -1      1413      3       0        1
            //           n1        n1        n3        n4
            // -2       483       489       481       482
            // Each element has a header and one or two connectivity lines.
            Dictionary<int, FeElement> elements = new Dictionary<int, FeElement>(records.Count / 2);
            void StoreElement((int Id, FrdFeDescriptorId Type, int MaterialId, int[] NodeIds) item)
            {
                if (item.NodeIds == null || IsReferencePointResultElement(item.Type, item.NodeIds)) return;
                AddMaterialElementId(item.Id, item.MaterialId, gapMaterialIds, springMaterialIds, massMaterialIds,
                                     materialIdElementIds);
                AddElement(elements, item.Id, item.Type, item.NodeIds, beamNodeIds);
            }
            //
            if (!UseParallelParsing(records.Count / 2))
            {
                for (int i = 0; i < records.Count; i++) StoreElement(ParseElement(records, ref i));
                return elements;
            }
            // Index the headers first so a continuation record always belongs to the same worker as its element.
            int capacity = Math.Min(records.Count / 2, MaxBatchSize);
            int[] headers = new int[capacity];
            var batch = new (int Id, FrdFeDescriptorId Type, int MaterialId, int[] NodeIds)[capacity];
            int next = 0;
            while (next < records.Count)
            {
                int length = 0;
                while (length < capacity && next < records.Count)
                {
                    headers[length++] = next;
                    next += 2;
                    if (next < records.Count && records[next].Span.TrimStart((byte)' ').StartsWith("-2"u8)) next++;
                }
                ParseRanges(length, (first, end) =>
                {
                    for (int i = first; i < end; i++)
                    {
                        int header = headers[i];
                        batch[i] = ParseElement(records, ref header);
                    }
                });
                for (int i = 0; i < length; i++) StoreElement(batch[i]);
            }
            return elements;
        }
        static private (int Id, FrdFeDescriptorId Type, int MaterialId, int[] NodeIds) ParseElement(
            IReadOnlyList<ReadOnlyMemory<byte>> records, ref int i)
        {
            ReadOnlySpan<byte> record = records[i].Span;
            // In long ASCII records a full-width material number can touch the preceding group number.
            if (record.Length == 28 &&
                int.TryParse(record.Slice(3, 10), out int fixedId) &&
                int.TryParse(record.Slice(13, 5), out int fixedDescriptor) &&
                int.TryParse(record.Slice(23, 5), out int fixedMaterial))
            {
                FrdFeDescriptorId descriptor = (FrdFeDescriptorId)fixedDescriptor;
                int[] fixedNodeIds = new int[GetNumberOfElementNodes(descriptor)];
                int recordIndex = i;
                if (TryReadLongConnectivity(records, ref recordIndex, fixedNodeIds))
                {
                    i = recordIndex;
                    return (fixedId, descriptor, fixedMaterial, fixedNodeIds);
                }
            }
            //
            ReadToken(ref record); // -1
            int id = int.Parse(ReadToken(ref record), CultureInfo.InvariantCulture);
            FrdFeDescriptorId feDescriptorId = (FrdFeDescriptorId)int.Parse(ReadToken(ref record), CultureInfo.InvariantCulture);
            ReadToken(ref record); // Group
            // ResultsForLastIterations can omit the material.
            ReadOnlySpan<byte> material = ReadToken(ref record);
            int materialID = -1;
            if (!material.IsEmpty && record.TrimStart((byte)' ').IsEmpty)
                materialID = int.Parse(material, CultureInfo.InvariantCulture);
            //
            int numOfNodes = GetNumberOfElementNodes(feDescriptorId);
            record = records[++i].Span;
            ReadToken(ref record); // -2
            int[] frdNodeIds = new int[numOfNodes];
            if (feDescriptorId == FrdFeDescriptorId.BeamLinear)
            {
                if (!int.TryParse(ReadToken(ref record), out frdNodeIds[0]) ||
                    !int.TryParse(ReadToken(ref record), out frdNodeIds[1])) return default;
            }
            else
            {
                for (int j = 0; j < numOfNodes; j++)
                {
                    if (j == 10)
                    {
                        record = records[++i].Span;
                        ReadToken(ref record); // -2
                    }
                    frdNodeIds[j] = int.Parse(ReadToken(ref record), CultureInfo.InvariantCulture);
                }
            }
            return (id, feDescriptorId, materialID, frdNodeIds);
        }
        static private bool TryReadLongConnectivity(IReadOnlyList<ReadOnlyMemory<byte>> records, ref int index, int[] nodeIds)
        {
            for (int first = 0; first < nodeIds.Length; first += 10)
            {
                if (++index >= records.Count) return false;
                ReadOnlySpan<byte> record = records[index].Span;
                int count = Math.Min(10, nodeIds.Length - first);
                if (!record.StartsWith(" -2"u8) || record.Length != 3 + count * 10) return false;
                for (int i = 0; i < count; i++)
                {
                    if (!int.TryParse(record.Slice(3 + 10 * i, 10), out nodeIds[first + i])) return false;
                }
            }
            return true;
        }
        static private Dictionary<int, FeElement> GetElementsBinary(FrdDataSet dataSet, int count,
                                                                    HashSet<int> gapMaterialIds,
                                                                    HashSet<int> springMaterialIds,
                                                                    HashSet<int> massMaterialIds,
                                                                    HashSet<(int, int)> beamNodeIds,
                                                                    Dictionary<int, List<int>> materialIdElementIds)
        {
            // Element id, type, group and material id followed by the element node ids
            Dictionary<int, FeElement> elements = new Dictionary<int, FeElement>(count);
            for (int i = 0; i < count; i++)
            {
                ReadOnlySpan<byte> header = dataSet.BinaryReader.ReadRecord(4 * sizeof(int));
                if (header.IsEmpty) return null;
                int id = BitConverter.ToInt32(header);
                FrdFeDescriptorId feDescriptorId = (FrdFeDescriptorId)BitConverter.ToInt32(header.Slice(sizeof(int)));
                int materialID = BitConverter.ToInt32(header.Slice(3 * sizeof(int)));
                int numOfNodes = GetNumberOfElementNodes(feDescriptorId);
                ReadOnlySpan<byte> connectivity = dataSet.BinaryReader.ReadRecord(numOfNodes * sizeof(int));
                if (connectivity.IsEmpty) return null;
                int[] frdNodeIds = MemoryMarshal.Cast<byte, int>(connectivity).ToArray();
                if (IsReferencePointResultElement(feDescriptorId, frdNodeIds)) continue;
                //
                AddMaterialElementId(id, materialID, gapMaterialIds, springMaterialIds, massMaterialIds, materialIdElementIds);
                AddElement(elements, id, feDescriptorId, frdNodeIds, beamNodeIds);
            }
            //
            return elements;
        }
        static private bool IsReferencePointResultElement(FrdFeDescriptorId feDescriptorId, int[] frdNodeIds)
        {
            // The input file gives the node of a point mass on a moved reference point a spring to itself, which is no
            // element of the mesh
            return feDescriptorId == FrdFeDescriptorId.BeamLinear && frdNodeIds.Length == 2 && frdNodeIds[0] == frdNodeIds[1];
        }
        static private Dictionary<int, List<int>> CreateMaterialGroups(Dictionary<int, string> materialNames, int count)
        {
            Dictionary<int, List<int>> groups = new Dictionary<int, List<int>>();
            if (materialNames != null && materialNames.Count == 1) groups.Add(materialNames.Keys.First(), new List<int>(count));
            return groups;
        }
        static private void AddMaterialElementId(int elementId, int materialID, HashSet<int> gapMaterialIds,
                                                 HashSet<int> springMaterialIds, HashSet<int> massMaterialIds,
                                                 Dictionary<int, List<int>> materialIdElementIds)
        {
            List<int> elementIds;
            if (gapMaterialIds.Count > 0 && gapMaterialIds.Contains(materialID)) materialID = _gapMaterialId;
            else if (springMaterialIds.Count > 0 && springMaterialIds.Contains(materialID)) materialID = _springMaterialId;
            else if (massMaterialIds.Count > 0 && massMaterialIds.Contains(materialID)) materialID = _massMaterialId;
            //
            if (materialIdElementIds.TryGetValue(materialID, out elementIds)) elementIds.Add(elementId);
            else materialIdElementIds.Add(materialID, new List<int> { elementId });
        }
        static private void AddElement(Dictionary<int, FeElement> elements, int id, FrdFeDescriptorId descriptor,
                                       int[] nodeIds, HashSet<(int, int)> beamNodeIds)
        {
            if (descriptor == FrdFeDescriptorId.BeamLinear && beamNodeIds != null)
            {
                if (nodeIds[0] > nodeIds[1]) (nodeIds[0], nodeIds[1]) = (nodeIds[1], nodeIds[0]);
                if (!beamNodeIds.Add((nodeIds[0], nodeIds[1]))) return;
            }
            elements.Add(id, GetElement(id, descriptor, nodeIds));
        }
        static private int[] GetGapElementIds(Dictionary<int, FeElement> elements, HashSet<int> gapMaterialIds,
                                              Dictionary<int, List<int>> materialIdElementIds)
        {
            if (gapMaterialIds == null || gapMaterialIds.Count == 0 || materialIdElementIds == null ||
                !materialIdElementIds.TryGetValue(_gapMaterialId, out List<int> gapElementIds)) return new int[0];
            //
            return gapElementIds.Where(elements.ContainsKey).ToArray();
        }
        static private List<int[]> GetGapElementPatches(Dictionary<int, FeNode> nodes, Dictionary<int, FeElement> elements,
                                                        int[] gapElementIds)
        {
            List<int[]> patches = new List<int[]>();
            if (gapElementIds.Length == 0) return patches;
            // The second node of a gap element lies at its surface node and the first one too when there is no offset
            HashSet<int> gapElementIdsHash = new HashSet<int>(gapElementIds);
            HashSet<int> gapNodeIds = new HashSet<int>();
            Dictionary<(double, double, double), int> coorSurfaceNodeId = new Dictionary<(double, double, double), int>();
            foreach (var elementId in gapElementIds)
            {
                foreach (var nodeId in elements[elementId].NodeIds)
                {
                    gapNodeIds.Add(nodeId);
                    coorSurfaceNodeId[GetCoorKey(nodes[nodeId])] = -1;
                }
            }
            (double, double, double) coorKey;
            foreach (var entry in nodes)
            {
                if (gapNodeIds.Contains(entry.Key)) continue;
                coorKey = GetCoorKey(entry.Value);
                if (coorSurfaceNodeId.TryGetValue(coorKey, out int surfaceNodeId) && surfaceNodeId == -1)
                    coorSurfaceNodeId[coorKey] = entry.Key;
            }
            //
            int[] gapSurfaceNodeIds = new int[gapElementIds.Length];
            Dictionary<int, int> surfaceNodeIdParent = new Dictionary<int, int>();
            for (int i = 0; i < gapElementIds.Length; i++)
            {
                int[] nodeIds = elements[gapElementIds[i]].NodeIds;
                gapSurfaceNodeIds[i] = coorSurfaceNodeId[GetCoorKey(nodes[nodeIds[nodeIds.Length - 1]])];
                if (gapSurfaceNodeIds[i] == -1) gapSurfaceNodeIds[i] = coorSurfaceNodeId[GetCoorKey(nodes[nodeIds[0]])];
                if (gapSurfaceNodeIds[i] != -1) surfaceNodeIdParent[gapSurfaceNodeIds[i]] = gapSurfaceNodeIds[i];
            }
            // Supported faces that no other element shares connect their surface nodes into a patch
            CompareIntArray comparer = new CompareIntArray();
            Dictionary<int[], int> supportedFaceCount = new Dictionary<int[], int>(comparer);
            List<int[]> elementFaces = new List<int[]>();
            int numOfSupportedNodes;
            foreach (var entry in elements)
            {
                if (gapElementIdsHash.Contains(entry.Key)) continue;
                //
                numOfSupportedNodes = 0;
                foreach (var nodeId in entry.Value.NodeIds)
                {
                    if (surfaceNodeIdParent.ContainsKey(nodeId)) numOfSupportedNodes++;
                }
                if (numOfSupportedNodes < 2) continue;
                //
                elementFaces.Clear();
                foreach (var cell in entry.Value.GetAllVtkCells())
                {
                    if (!cell.All(surfaceNodeIdParent.ContainsKey)) continue;
                    int[] face = (int[])cell.Clone();
                    Array.Sort(face);
                    if (!elementFaces.Any(elementFace => comparer.Equals(elementFace, face))) elementFaces.Add(face);
                }
                foreach (var face in elementFaces)
                {
                    supportedFaceCount.TryGetValue(face, out int count);
                    supportedFaceCount[face] = count + 1;
                }
            }
            foreach (var entry in supportedFaceCount)
            {
                if (entry.Value != 1) continue;
                for (int i = 1; i < entry.Key.Length; i++) JoinRoots(surfaceNodeIdParent, entry.Key[0], entry.Key[i]);
            }
            // Patches in the order of their first gap element - gap elements without a surface node form the last one
            Dictionary<int, List<int>> rootPatch = new Dictionary<int, List<int>>();
            List<List<int>> patchElementIds = new List<List<int>>();
            List<int> unmatchedElementIds = new List<int>();
            List<int> elementIds;
            int root;
            for (int i = 0; i < gapElementIds.Length; i++)
            {
                if (gapSurfaceNodeIds[i] == -1)
                {
                    unmatchedElementIds.Add(gapElementIds[i]);
                    continue;
                }
                root = GetRoot(surfaceNodeIdParent, gapSurfaceNodeIds[i]);
                if (!rootPatch.TryGetValue(root, out elementIds))
                {
                    elementIds = new List<int>();
                    rootPatch.Add(root, elementIds);
                    patchElementIds.Add(elementIds);
                }
                elementIds.Add(gapElementIds[i]);
            }
            if (unmatchedElementIds.Count > 0) patchElementIds.Add(unmatchedElementIds);
            //
            if (patchElementIds.Count > _maxNumberOfGapElementPatches) patches.Add(gapElementIds);
            else foreach (var patch in patchElementIds) patches.Add(patch.ToArray());
            return patches;
        }
        static private (double, double, double) GetCoorKey(FeNode node)
        {
            return (node.X, node.Y, node.Z);
        }
        static private int GetRoot(Dictionary<int, int> parent, int nodeId)
        {
            int root = nodeId;
            while (parent[root] != root) root = parent[root];
            //
            int next;
            while (parent[nodeId] != root)
            {
                next = parent[nodeId];
                parent[nodeId] = root;
                nodeId = next;
            }
            return root;
        }
        static private void JoinRoots(Dictionary<int, int> parent, int nodeId1, int nodeId2)
        {
            int root1 = GetRoot(parent, nodeId1);
            int root2 = GetRoot(parent, nodeId2);
            if (root1 != root2) parent[Math.Max(root1, root2)] = Math.Min(root1, root2);
        }
        static private int GetGapElementsPartId(int patchIndex, int numOfPatches)
        {
            return _lastGapElementsPartId - numOfPatches + 1 + patchIndex;
        }
        static private void RenameGapElementsParts(FeMesh mesh, int numOfPatches)
        {
            int firstGapElementsPartId = GetGapElementsPartId(0, numOfPatches);
            List<BasePart> gapElementsParts = new List<BasePart>();
            int maxOtherPartId = 0;
            foreach (var entry in mesh.Parts)
            {
                if (entry.Value.PartId >= firstGapElementsPartId && entry.Value.PartId <= _lastGapElementsPartId)
                    gapElementsParts.Add(entry.Value);
                else if (entry.Value.PartId > maxOtherPartId) maxOtherPartId = entry.Value.PartId;
            }
            gapElementsParts.Sort((part1, part2) => part1.PartId.CompareTo(part2.PartId));
            //
            string oldPartName;
            for (int i = 0; i < gapElementsParts.Count; i++)
            {
                oldPartName = gapElementsParts[i].Name;
                mesh.ChangePartId(oldPartName, maxOtherPartId + 1 + i);
                gapElementsParts[i].Name = gapElementsParts.Count == 1 ? _gapElementsPartName :
                                                                          _gapElementsPartName + "-" + (i + 1);
                mesh.Parts.Replace(oldPartName, gapElementsParts[i].Name, gapElementsParts[i]);
            }
        }
        static private void RemoveErrorElements(Dictionary<int, int> nodeIdsLookUp, int? firstNodeId,
                                                Dictionary<int, FeElement> elements)
        {
            List<int> invalidIds = null;
            foreach (var entry in elements)
            {
                foreach (int nodeId in entry.Value.NodeIds)
                {
                    if (GetNodeValueId(nodeId, nodeIdsLookUp, firstNodeId) >= 0) continue;
                    if (invalidIds == null) invalidIds = new List<int>();
                    invalidIds.Add(entry.Key);
                    break;
                }
            }
            if (invalidIds != null)
            {
                foreach (int elementId in invalidIds) elements.Remove(elementId);
            }
        }
        static private int? GetContiguousFirstNodeId(Dictionary<int, int> nodeIdsLookUp)
        {
            int? first = null;
            foreach (var entry in nodeIdsLookUp)
            {
                if (!first.HasValue) first = entry.Key - entry.Value;
                if (entry.Key - entry.Value != first.Value) return null;
            }
            return first;
        }
        static private int GetNodeValueId(int nodeId, Dictionary<int, int> nodeIdsLookUp, int? firstNodeId)
        {
            // A complete field can still contain the nodes in a different order.
            if (firstNodeId.HasValue)
            {
                int index = nodeId - firstNodeId.Value;
                return (uint)index < (uint)nodeIdsLookUp.Count ? index : -1;
            }
            return nodeIdsLookUp.TryGetValue(nodeId, out int valueId) ? valueId : -1;
        }
        static private void GetField(FrdDataSet dataSet, bool constantWidth, FieldData prevFieldData,
                                     Dictionary<int, int> nodeIdsLookUp, int? firstNodeId, List<string> components,
                                     List<int> storedComponentIds, out FieldData fieldData, out Field field)
        {
            int lineNum = 0;
            GetFieldHeaderData(dataSet.Lines, ref lineNum, prevFieldData, out fieldData, out int numOfVal);
            field = new Field(fieldData.Name);
            components.Clear();
            storedComponentIds.Clear();
            var names = componentNameMap.GetAlternateLookup<ReadOnlySpan<char>>();
            for (; lineNum < dataSet.Lines.Length; lineNum++)
            {
                string line = dataSet.Lines[lineNum];
                ReadOnlySpan<char> record = line;
                if (!ReadToken(ref record).SequenceEqual("-5")) break;
                ReadOnlySpan<char> name = dataSet.IsBinary ? line.AsSpan(5, Math.Min(8, line.Length - 5)).Trim()
                                                          : ReadToken(ref record);
                if (!names.TryGetValue(name, out string componentName)) componentName = name.ToString();
                if (dataSet.IsBinary && IsResultsComponentStored(line)) storedComponentIds.Add(components.Count);
                components.Add(componentName);
            }
            // Preprocess derives ALL from the three vector components. Keep incomplete and hidden fields intact.
            if (components.Count == 4 && components[3] == FOComponentNames.All && field.DataType == DataTypeEnum.Vector &&
                FOFieldNames.IsVisible(fieldData.Name) && !IsResultsComponentStored(dataSet.Lines[lineNum - 1]))
                components.RemoveAt(3);
            //
            float[][] values;
            if (dataSet.IsBinary)
                values = GetFieldValuesDataBinary(dataSet, numOfVal, nodeIdsLookUp, firstNodeId,
                                                  components.Count, storedComponentIds);
            else
                values = GetFieldValuesData(dataSet, constantWidth, numOfVal, nodeIdsLookUp, firstNodeId, components.Count);
            //
            // The solver can still be writing the final binary field.
            if (values == null)
            {
                field = null;
                return;
            }
            for (int i = 0; i < components.Count; i++)
            {
                field.AddComponent(components[i], values[i]);
            }
        }

        static private void GetFieldHeaderData(string[] lines, ref int lineNum, FieldData prevFieldData,
                                               out FieldData fieldData, out int numOfVal)
        {
            {

                // STATIC STEP

                // 1. Record:
                // Format:(1X,' 100','C',6A1,E12.5,I12,20A1,I2,I5,10A1,I2)
                // Values: KEY,CODE,SETNAME,VALUE,NUMNOD,TEXT,ICTYPE,NUMSTP,ANALYS,
                //         FORMAT
                // Where: KEY    = 100
                //        CODE   = C
                //        SETNAME= Name (not used)
                //        VALUE  = Could be frequency, time or any numerical value
                //        NUMNOD = Number of nodes in this nodal results block
                //        TEXT   = Any text
                //        ICTYPE = Analysis type
                //                 0  static
                //                 1  time step
                //                 2  frequency
                //                 3  load step
                //                 4  user named
                //        NUMSTP = Step number
                //        ANALYS = Type of analysis (description)
                //        FORMAT = Format indicator
                //                 0  short format
                //                 1  long format 
                //                 2  binary format 


                //                              field#  stepIncrement#       step#            - COMMENTS
                //    1PSTEP                        25               1           2           
                //                    time numOfvalues              methodId increment#       - COMMENTS
                //  100CL  107 2.000000000         613                     0          7     1

                //    1PSTEP                        25           1           2               
                //  100CL  107 2.000000000         613                     0    7           1
                // -4  DISP        4    1                                                    
                // -5  D1          1    2    1    0                                          
                // -5  D2          1    2    2    0                                          
                // -5  D3          1    2    3    0                                          
                // -5  ALL         1    2    0    0    1ALL                                  
                // -1         1-9.27159E-04 1.48271E-04-1.46752E-04                          

                // FREQUENCY STEP

                //    1PSTEP                         5           1           2               
                //    1PGM                1.000000E+00                                       
                //    1PGK                7.155923E+05                                       
                //    1PHID                         -1                                       
                //    1PSUBC                         0                                       
                //    1PMODE                         1                            - frequency
                //  100CL  102 1.34633E+02        1329                     2    2MODAL      1
                // -4  DISP        4    1                                                    
                // -5  D1          1    2    1    0                                          
                // -5  D2          1    2    2    0                                          
                // -5  D3          1    2    3    0                                          
                // -5  ALL         1    2    0    0    1ALL                                  

                // BUCKLING STEP

                //                              field#  stepIncrement#       step#            - COMMENTS
                //    1PSTEP                         4           1           1               
                //  100CL  104  93.9434614        1329                     4    4           1
                //  -4  DISP        4    1                                                   
                //  -5  D1          1    2    1    0                                         
                //  -5  D2          1    2    2    0                                         
                //  -5  D3          1    2    3    0                                         
                //  -5  ALL         1    2    0    0    1ALL                                 

                // STEADY STATE DYNAMICS STEP

                //    1PSTEP                         3           0           2               
                //  100CL  103 0.00000E+00          21                     1    3           1
                // -4  DISP        4    1                                                    
                // -5  D1          1    2    1    0                                          
                // -5  D2          1    2    2    0                                          
                // -5  D3          1    2    3    0                                          
                // -5  ALL         1    2    0    0    1ALL                                  

                // LAST ITERATIONS

                //    1PSTEP              STP 2INC  12                                       
                //                                                     iteration#             - COMMENTS
                //  100CL  1051.0000000000        2251                     3    5           1
                // -4  DISP        4    1                                                    
                // -5  D1          1    2    1    0                                          
                // -5  D2          1    2    2    0                                          
                // -5  D3          1    2    3    0                                          
                // -5  ALL         1    2    0    0    1ALL                                  

                // FREQUENCY SENSITIVITY

                //    1PSTEP                         3           1           2               
                //  100CL  115 0.00000E+00        1393                     3   15           1
                // -4  SENFREQ     2    1                                                    
                // -5  DFDN        1    1    1    0                                          
                // -5  DFDNFIL     1    1    2    0                                          

                // COMPLEX FREQUENCY

                //    1PSTEP                         7           0           2
                //    1PGM                1.000000E+00
                //    1PGK                3.000308E+08
                //    1PHID                         -1
                //    1PSUBC                         0
                //    1PMODE                         1
                //  100CL  107 2756.785988         162                     3    7           1
                // -4  DISP        4    1

            }
            //
            string name;
            int globalIncrementId = -1;
            int modeNumber = -1;
            int nodalDiameter = -1;
            StepTypeEnum type = StepTypeEnum.Static;
            float time;
            int stepId;
            int stepIncrementId = -1;
            int methodId;
            //
            ReadOnlySpan<char> record = lines[lineNum++];
            ReadToken(ref record); // 1PSTEP
            ReadToken(ref record); // Field number
            ReadOnlySpan<char> increment = ReadToken(ref record);
            if (increment.Contains("INC", StringComparison.Ordinal))
            {
                type = StepTypeEnum.LastIterations;
                record = record.TrimEnd();
                stepId = int.Parse(record.Slice(record.LastIndexOf(' ') + 1));
            }
            else
            {
                stepIncrementId = int.Parse(increment);
                stepId = int.Parse(ReadToken(ref record));
            }
            // Find 100C line - user field data
            while (!lines[lineNum].AsSpan().TrimStart().StartsWith("100C"))
            {
                record = lines[lineNum++];
                ReadOnlySpan<char> key = ReadToken(ref record);
                if (key.SequenceEqual("1PHID") && int.TryParse(ReadToken(ref record), out int parsedNodalDiameter))
                    nodalDiameter = parsedNodalDiameter;
                else if (key.SequenceEqual("1PMODE") && int.TryParse(ReadToken(ref record), out int parsedModeNumber))
                    modeNumber = parsedModeNumber;
            }
            // The five-column block id can touch both the CL marker and the time.
            record = lines[lineNum++];
            int position = record.IndexOf("CL", StringComparison.Ordinal) + 2;
            globalIncrementId = int.Parse(record.Slice(position, 5)) - 100;
            string step;
            // Both the increment number and the method can fill their fixed fields without a separating space.
            if (record.Length >= 75 && position == 7 &&
                float.TryParse(record.Slice(12, 12), NumberStyles.Float, CultureInfo.InvariantCulture, out time) &&
                int.TryParse(record.Slice(24, 12), out numOfVal) && int.TryParse(record.Slice(56, 2), out methodId))
                step = record.Slice(58, 15).Trim().ToString();
            else
            {
                record = record.Slice(position + 5);
                time = float.Parse(ReadToken(ref record), CultureInfo.InvariantCulture);
                numOfVal = int.Parse(ReadToken(ref record));
                methodId = int.Parse(ReadToken(ref record));
                step = ReadToken(ref record).ToString();
            }
            // Steady state dynamics
            if (methodId == 1 && stepIncrementId == 0)
                type = StepTypeEnum.SteadyStateDynamics;
            // Complex frequency and sensitivity
            if (type == StepTypeEnum.Static && methodId == 3)   // method 3 is also used for last iterations type
            {
                // A complex frequency block is a mode shape and carries its mode number, a sensitivity block does not
                if (modeNumber >= 0) type = StepTypeEnum.ComplexFrequency;
                // A frequency step without field outputs leaves no field before the sensitivity ones
                else if (prevFieldData == null || prevFieldData.StepType == StepTypeEnum.Frequency ||
                         prevFieldData.StepType == StepTypeEnum.FrequencySensitivity)
                    type = StepTypeEnum.FrequencySensitivity;
            }
            //
            if (methodId == 4) type = StepTypeEnum.Buckling;                                            // buckling switch
            //
            if (type == StepTypeEnum.Buckling)
                GetStepAndStepIncrementIds(type, 1, globalIncrementId, prevFieldData, out stepId, out stepIncrementId);
            else if (type == StepTypeEnum.SteadyStateDynamics)
                GetStepAndStepIncrementIds(type, 1, globalIncrementId, prevFieldData, out stepId, out stepIncrementId);
            else if (type == StepTypeEnum.FrequencySensitivity)
                GetStepAndStepIncrementIds(type, 0, globalIncrementId, prevFieldData, out stepId, out stepIncrementId);
            else if (type == StepTypeEnum.ComplexFrequency)
                stepIncrementId = GetModeIncrementId(type, modeNumber, stepId, globalIncrementId, prevFieldData);
            // Check for modal analysis
            else if (step.Contains("MODAL", StringComparison.Ordinal))
            {
                type = StepTypeEnum.Frequency;
                if (modeNumber < 0)
                {
                    record = lines[lineNum - 2];
                    ReadToken(ref record); // 1PMODE
                    modeNumber = int.Parse(ReadToken(ref record));
                }
                stepIncrementId = GetModeIncrementId(type, modeNumber, stepId, globalIncrementId, prevFieldData);
            }
            else if (type == StepTypeEnum.LastIterations)
            {
                stepIncrementId = int.Parse(step);
            }
            //
            record = lines[lineNum++];
            ReadToken(ref record); // -4
            name = ReadToken(ref record).ToString();
            //
            fieldData = new FieldData(name);
            fieldData.GlobalIncrementId = globalIncrementId;
            fieldData.ModeNumber = modeNumber;
            fieldData.NodalDiameter = nodalDiameter;
            fieldData.StepType = type;
            fieldData.Time = time;
            fieldData.MethodId = methodId;
            fieldData.StepId = stepId;
            fieldData.StepIncrementId = stepIncrementId;
        }
        static private void GetStepAndStepIncrementIds(StepTypeEnum type, int startIncrementId, int globalIncrementId,
                                                       FieldData prevFieldData, out int stepId, out int stepIncrementId)
        {
            if (prevFieldData == null) // this is the first step
            {
                stepId = 1;
                stepIncrementId = startIncrementId;
            }
            else if (prevFieldData.StepType != type)   // this is the first increment in the new type step
            {
                stepId = prevFieldData.StepId + 1;
                stepIncrementId = startIncrementId;
            }
            else if (globalIncrementId != prevFieldData.GlobalIncrementId)    // this is the new increment in the new type step
            {
                stepId = prevFieldData.StepId;
                stepIncrementId = prevFieldData.StepIncrementId + 1;
            }
            else // this is the same increment
            {
                stepId = prevFieldData.StepId;
                stepIncrementId = prevFieldData.StepIncrementId;
            }
        }
        static private int GetModeIncrementId(StepTypeEnum type, int modeNumber, int stepId, int globalIncrementId,
                                              FieldData prevFieldData)
        {
            // For cyclic frequency analyses PMODE restarts for every PHID. Use the
            // globally increasing FRD increment to continue the numbering across
            // PHIDs, while retaining PMODE for the first mode of each frequency step.
            if (prevFieldData != null && prevFieldData.StepType == type && prevFieldData.StepId == stepId)
                return prevFieldData.StepIncrementId + globalIncrementId - prevFieldData.GlobalIncrementId;
            else return modeNumber;
        }
        static private float[][] GetFieldValuesData(FrdDataSet dataSet, bool constantWidth, int numOfVal,
                                                    Dictionary<int, int> nodeIdsLookUp, int? firstNodeId, int componentsCount)
        {
            IReadOnlyList<ReadOnlyMemory<byte>> records = dataSet.Records;
            if (records.Count < numOfVal) numOfVal = records.Count;
            //
            float[][] values = new float[componentsCount][];
            for (int i = 0; i < values.Length; i++) values[i] = new float[nodeIdsLookUp.Count];
            //
            if (constantWidth)
            {
                // -1         1-2.70834E-01-1.05325E-01-1.05325E-01 6.25207E-02 1.80015E-08-1.33740E-02
                // -1         2-2.80622E-01-9.91633E-02-7.35318E-02-5.78751E-02-1.60376E-03-2.20396E-03
                // -1         3 2.28310E-01 8.87877E-02 8.87877E-02 4.85675E-02-3.63429E-08-2.93555E-03
                // -1         4 2.24848E-01 8.74410E-02 8.74410E-02-4.91735E-02 3.93390E-08-6.85921E-03
                //
                // -1         1 1.00000E+00 1.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -2           0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -2           0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -2           0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -2           0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -1         2 1.00000E+00 1.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -2           0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -2           0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -2           0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00
                // -2           0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00 0.00000E+00

                int numDataLines = 1;
                while (numDataLines < records.Count && records[numDataLines].Span.TrimStart((byte)' ').StartsWith("-2"u8))
                    numDataLines++;
                //
                void ParseFieldRange(int startRow, int endRow)
                {
                    for (int i = startRow; i < endRow; i++)
                    {
                        int lineId = i * numDataLines;
                        ReadOnlySpan<byte> line = records[lineId].Span;
                        int nodeId = int.Parse(line.Slice(3, 10), CultureInfo.InvariantCulture);
                        int nodeValueId = GetNodeValueId(nodeId, nodeIdsLookUp, firstNodeId);
                        if (nodeValueId < 0) continue;
                        //
                        int start = 13;
                        for (int j = 0; j < componentsCount; j++)
                        {
                            if (start + 12 > line.Length)
                            {
                                if (lineId + 1 >= records.Count || !records[lineId + 1].Span.TrimStart((byte)' ').StartsWith("-2"u8))
                                    break;
                                line = records[++lineId].Span;
                                start = 13;
                            }
                            if (!float.TryParse(line.Slice(start, 12), NumberStyles.Float,
                                                CultureInfo.InvariantCulture, out float value)) value = float.NaN;
                            values[j][nodeValueId] = value;
                            start += 12;
                        }
                    }
                }
                //
                ParseRanges(numOfVal, ParseFieldRange);
            }
            else
            {
                // -1         12.55297E-0036.74788E-003-2.86735E-001
                // -1         29.68149E-0045.40225E-003-2.82345E-001
                // -1         32.35261E-0031.24270E-002-2.97771E-001
                // -1         4-9.84216E-0035.62909E-003-2.73047E-001
                // -1         53.91981E-0031.22846E-002-2.98849E-001
                // -1         6-1.16413E-0027.22403E-003-2.74940E-001
                int width;
                int nodeId;
                int nodeValueId;
                int start;
                ReadOnlySpan<byte> line;
                //
                for (int i = 0; i < numOfVal; i++)
                {
                    line = records[i].Span;
                    nodeId = int.Parse(line.Slice(3, 10), CultureInfo.InvariantCulture);
                    nodeValueId = GetNodeValueId(nodeId, nodeIdsLookUp, firstNodeId);
                    // Values
                    start = 13;
                    for (int j = 0; j < componentsCount; j++)
                    {
                        if (start >= line.Length) continue;
                        //
                        if (line[start] == '-') width = 13;
                        else width = 12;
                        //
                        if (start + width > line.Length) continue;
                        //
                        if (nodeValueId != -1)
                            values[j][nodeValueId] = float.Parse(line.Slice(start, width), CultureInfo.InvariantCulture);
                        start += width;
                    }
                }
            }
            return values;
        }
        static private float[][] GetFieldValuesDataBinary(FrdDataSet dataSet, int numOfVal, Dictionary<int, int> nodeIdsLookUp,
                                                          int? firstNodeId, int componentsCount, List<int> storedComponentIds)
        {
            float[][] values = new float[componentsCount][];
            for (int i = 0; i < values.Length; i++) values[i] = new float[nodeIdsLookUp.Count];
            //
            int valueSize = GetBinaryValueSize(dataSet.BinaryFormat);
            int recordSize = sizeof(int) + storedComponentIds.Count * valueSize;
            //
            int nodeValueId;
            int position;
            for (int i = 0; i < numOfVal; i++)
            {
                ReadOnlySpan<byte> data = dataSet.BinaryReader.ReadRecord(recordSize);
                if (data.IsEmpty) return null;
                nodeValueId = GetNodeValueId(BitConverter.ToInt32(data), nodeIdsLookUp, firstNodeId);
                if (nodeValueId < 0) continue;
                position = sizeof(int);
                //
                for (int j = 0; j < storedComponentIds.Count; j++)
                {
                    values[storedComponentIds[j]][nodeValueId] = (float)GetBinaryValue(data, position, valueSize);
                    position += valueSize;
                }
            }
            return values;
        }


        static private ReadOnlySpan<byte> ReadToken(ref ReadOnlySpan<byte> record)
        {
            record = record.TrimStart((byte)' ');
            int end = record.IndexOf((byte)' ');
            if (end < 0) end = record.Length;
            ReadOnlySpan<byte> token = record.Slice(0, end);
            record = record.Slice(end);
            return token;
        }
        static private ReadOnlySpan<char> ReadToken(ref ReadOnlySpan<char> record)
        {
            record = record.TrimStart(' ');
            int end = record.IndexOf(' ');
            if (end < 0) end = record.Length;
            ReadOnlySpan<char> token = record.Slice(0, end);
            record = record.Slice(end);
            return token;
        }
        static private FeElement GetElement(int id, FrdFeDescriptorId feDescriptorId, int[] frdNodeIds)
        {
            switch (feDescriptorId)
            {
                // LINEAR ELEMENTS
                case FrdFeDescriptorId.BeamLinear: return new LinearBeamElement(id, frdNodeIds);
                case FrdFeDescriptorId.ShellLinearTriangle: return new LinearTriangleElement(id, frdNodeIds);
                case FrdFeDescriptorId.ShellLinearQuadrilateral: return new LinearQuadrilateralElement(id, frdNodeIds);
                case FrdFeDescriptorId.SolidLinearTetrahedron: return new LinearTetraElement(id, frdNodeIds);
                case FrdFeDescriptorId.SolidLinearWedge: return new LinearWedgeElement(id, frdNodeIds);
                case FrdFeDescriptorId.SolidLinearHexahedron: return new LinearHexaElement(id, frdNodeIds);
                // PARABOLIC ELEMENTS
                case FrdFeDescriptorId.ShellParabolicTriangle: return new ParabolicTriangleElement(id, frdNodeIds);
                case FrdFeDescriptorId.ShellParabolicQuadrilateral: return new ParabolicQuadrilateralElement(id, frdNodeIds);
                case FrdFeDescriptorId.SolidParabolicTetrahedron: return new ParabolicTetraElement(id, frdNodeIds);
                case FrdFeDescriptorId.SolidParabolicWedge:
                    // FRD lists vertical midside nodes before the top face. The input array belongs to this element.
                    for (int i = 9; i < 12; i++)
                        (frdNodeIds[i], frdNodeIds[i + 3]) = (frdNodeIds[i + 3], frdNodeIds[i]);
                    return new ParabolicWedgeElement(id, frdNodeIds);
                case FrdFeDescriptorId.SolidParabolicHexahedron:
                    for (int i = 12; i < 16; i++)
                        (frdNodeIds[i], frdNodeIds[i + 4]) = (frdNodeIds[i + 4], frdNodeIds[i]);
                    return new ParabolicHexaElement(id, frdNodeIds);
                default:
                    throw new Exception("The element type " + feDescriptorId.ToString() + " is not supported.");
            }
        }

        //                                                                                                          


    }
}
