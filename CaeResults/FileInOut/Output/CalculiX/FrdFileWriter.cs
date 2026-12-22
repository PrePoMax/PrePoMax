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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using CaeGlobals;
using CaeMesh;

namespace CaeResults
{
    public static class FrdFileWriter
    {
        // Variables                                                                                                              
        private const string MaterialPrefix = "MATERIAL_";
        private const string Axisymmetric = "Axisymmetric";
        private const int MaxGlobalIncrementId = 99899;
        private static readonly CultureInfo _culture = CultureInfo.InvariantCulture;


        // Methods                                                                                                                
        public static void Write(string fileName, FeResults results)
        {
            Write(fileName, results, results?.ModelSpace == Axisymmetric);
        }
        public static void Write(string fileName, FeResults results, bool axisymmetric)
        {
            if (string.IsNullOrWhiteSpace(fileName)) throw new ArgumentException("Specify an FRD file name.", nameof(fileName));
            var export = PrepareExport(results);
            var materials = GetMaterials(results.Mesh);
            bool isThreeDimensional = axisymmetric && results.IsMeshThreeDimensional();
            //
            string destination = Path.GetFullPath(fileName);
            string temporary = Path.Combine(Path.GetDirectoryName(destination), Path.GetRandomFileName());
            bool created = false;
            try
            {
                using (FileStream stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    created = true;
                    using (StreamWriter writer = new StreamWriter(stream, new UTF8Encoding(false), 65536))
                    {
                        writer.NewLine = "\n";
                        WriteHeading(writer, results, axisymmetric, materials.Names);
                        WriteMesh(writer, results.UndeformedNodes, results.Mesh.Elements, materials.ElementMaterials);
                        int fieldNumber = 0;
                        foreach (var item in export.Fields)
                        {
                            double factor = axisymmetric
                                ? FrdFileReader.GetAxisymmetricExportFactor(item.Data, isThreeDimensional)
                                : 1;
                            WriteField(writer, ++fieldNumber, item.Data, item.Type, item.Components, export.Nodes, factor);
                        }
                        writer.WriteLine(" 9999");
                    }
                }
                File.Move(temporary, destination, true);
                created = false;
            }
            finally
            {
                if (created) File.Delete(temporary);
            }
        }
        private static (List<(int Id, int Index)> Nodes,
                        List<(FieldData Data, DataTypeEnum Type, (string Name, float[] Values)[] Components)> Fields)
            PrepareExport(FeResults results)
        {
            if (results?.UndeformedNodes == null || results.UndeformedNodes.Count == 0 ||
                results.Mesh?.Elements == null || results.Mesh.Elements.Count == 0)
                throw new CaeException("The selected results have no mesh to export to FRD.");
            //
            List<(int Id, int Index)> nodes = new List<(int, int)>(results.UndeformedNodes.Count);
            int maxIndex = -1;
            foreach (var entry in results.UndeformedNodes)
            {
                FeNode node = entry.Value;
                if (entry.Key <= 0 || !double.IsFinite(node.X) || !double.IsFinite(node.Y) || !double.IsFinite(node.Z))
                    throw new CaeException($"Node {entry.Key} cannot be represented in FRD.");
                if (results.TryGetResultNodeId(entry.Key, out int index) && index >= 0)
                {
                    nodes.Add((entry.Key, index));
                    maxIndex = Math.Max(maxIndex, index);
                }
            }
            if (nodes.Count == 0) throw new CaeException("The selected results have no nodal values to export to FRD.");
            //
            foreach (var entry in results.Mesh.Elements)
            {
                var descriptor = GetElementDescriptor(entry.Value);
                if (entry.Key <= 0 || entry.Value.NodeIds.Length != descriptor.Count)
                    throw new CaeException($"Element {entry.Key} cannot be represented in FRD.");
                foreach (int nodeId in entry.Value.NodeIds)
                {
                    if (!results.UndeformedNodes.ContainsKey(nodeId))
                        throw new CaeException($"Element {entry.Key} refers to missing node {nodeId}.");
                }
            }
            //
            HashSet<string> generated = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                FOFieldNames.None, FOFieldNames.Default, FOFieldNames.SlidingDistance, FOFieldNames.SurfaceNormal,
                FOFieldNames.WearDepth, FOFieldNames.MeshDeformation, FOFieldNames.DispDeformation,
                FOFieldNames.DispDeformationDepth, FOFieldNames.Distance, FOFieldNames.Imported, FOFieldNames.ForcePerArea,
                FOFieldNames.ForcePerVolume, FOFieldNames.ForcePerLength, FOFieldNames.Pressure, FOFieldNames.PrescribedDisp,
                FOFieldNames.PrescribedRot
            };
            foreach (ResultFieldOutput output in results.GetResultFieldOutputs()) generated.Add(output.Name);
            Dictionary<string, string> realNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string[] names in FeResults.ComplexFieldNames)
            {
                realNames.Add(names[0], names[1]);
                for (int i = 1; i < names.Length; i++)
                {
                    if (i != 2) generated.Add(names[i]);
                }
            }
            //
            var fields = new List<(FieldData, DataTypeEnum, (string, float[])[])>();
            foreach (FieldData data in results.GetAllFieldData().OrderBy(data => data.StepId).ThenBy(data => data.StepIncrementId))
            {
                if (generated.Contains(data.Name)) continue;
                Field field = results.GetField(data, false);
                if (field == null || field.DataState == DataStateEnum.UpdateResultFieldOutput) continue;
                //
                if (field.Complex && results.ComplexResultType != ComplexResultTypeEnum.Real &&
                    realNames.TryGetValue(data.Name, out string realName))
                {
                    FieldData realData = new FieldData(realName, null, data.StepId, data.StepIncrementId);
                    field = results.GetField(realData, false);
                    if (field == null) throw new CaeException($"The real component of field {data.Name} is missing.");
                }
                //
                List<(string, float[])> components = new List<(string, float[])>();
                foreach (string name in field.GetComponentNames())
                {
                    if (field.IsComponentInvariant(name)) continue;
                    string frdName = FrdFileReader.GetFrdComponentName(name);
                    ValidateName(frdName, "Component");
                    float[] values = field.GetComponentValues(name);
                    if (values == null || values.Length <= maxIndex)
                        throw new CaeException($"Component {name} of {data.Name} has incomplete nodal data.");
                    components.Add((frdName, values));
                }
                if (components.Count == 0) continue;
                ValidateName(data.Name, "Field");
                if (data.StepId <= 0 || data.StepIncrementId < 0 || GetGlobalIncrementId(data) > MaxGlobalIncrementId ||
                    (data.StepType == StepTypeEnum.LastIterations && data.StepIncrementId > 99999) || !float.IsFinite(data.Time))
                    throw new CaeException($"The increment metadata of field {data.Name} cannot be represented in FRD.");
                fields.Add((data, field.DataType, components.ToArray()));
            }
            if (fields.Count == 0) throw new CaeException("The selected results have no solver fields to export to FRD.");
            return (nodes, fields);
        }
        private static void ValidateName(string name, string kind)
        {
            if (string.IsNullOrEmpty(name) || name.Length > 8 || name.Any(ch => ch <= ' ' || ch > '~'))
                throw new CaeException($"{kind} name {name} cannot be represented in FRD.");
        }
        private static (List<string> Names, Dictionary<int, int> ElementMaterials) GetMaterials(FeMesh mesh)
        {
            List<string> names = new List<string>();
            Dictionary<int, int> elementMaterials = new Dictionary<int, int>();
            foreach (var entry in mesh.ElementSets)
            {
                if (!entry.Key.StartsWith(MaterialPrefix, StringComparison.OrdinalIgnoreCase)) continue;
                //
                string name = entry.Key.Substring(MaterialPrefix.Length);
                if (string.IsNullOrWhiteSpace(name) || names.Count == 99999) continue;
                int material = names.Count + 1;
                bool used = false;
                foreach (int id in entry.Value.Labels)
                {
                    if (mesh.Elements.ContainsKey(id)) used |= elementMaterials.TryAdd(id, material);
                }
                if (used) names.Add(name);
            }
            return (names, elementMaterials);
        }
        private static void WriteHeading(StreamWriter writer, FeResults results, bool axisymmetric, List<string> materials)
        {
            writer.WriteLine("    1CPMX");
            writer.WriteLine("    1UPGM               PrePoMax");
            if (results.DateTime != default)
            {
                writer.WriteLine("    1UDATE              " + results.DateTime.ToString("yyyy-MM-dd", _culture));
                writer.WriteLine("    1UTIME              " + results.DateTime.ToString("HH:mm:ss", _culture));
            }
            if (!string.IsNullOrEmpty(results.HashName)) writer.WriteLine("    1UHASH: " + SingleLine(results.HashName));
            string modelSpace = axisymmetric ? Axisymmetric : results.ModelSpace;
            if (!string.IsNullOrEmpty(modelSpace)) writer.WriteLine("    1UModel space: " + SingleLine(modelSpace));
            if (results.UnitSystem != null) writer.WriteLine("    1UUnit system: " + results.UnitSystem.UnitSystemType);
            for (int i = 0; i < materials.Count; i++)
                writer.WriteLine(FormattableString.Invariant($"    1UMAT{i + 1,5}{SingleLine(materials[i])}"));
        }
        private static string SingleLine(string value)
        {
            return value.Replace('\r', ' ').Replace('\n', ' ');
        }
        private static void WriteMesh(StreamWriter writer, Dictionary<int, FeNode> nodes, Dictionary<int, FeElement> elements,
                                      Dictionary<int, int> elementMaterials)
        {
            writer.WriteLine(FormattableString.Invariant($"    2C{nodes.Count,30}{1,38}"));
            foreach (var entry in nodes)
            {
                writer.Write(" -1");
                WriteId(writer, entry.Key);
                WriteValue(writer, entry.Value.X);
                WriteValue(writer, entry.Value.Y);
                WriteValue(writer, entry.Value.Z);
                writer.WriteLine();
            }
            writer.WriteLine(" -3");
            //
            writer.WriteLine(FormattableString.Invariant($"    3C{elements.Count,30}{1,38}"));
            foreach (var entry in elements)
            {
                FeElement element = entry.Value;
                FrdFeDescriptorId type = GetElementDescriptor(element).Type;
                elementMaterials.TryGetValue(entry.Key, out int material);
                writer.WriteLine(FormattableString.Invariant($" -1{entry.Key,10}{(int)type,5}{0,5}{material,5}"));
                for (int i = 0; i < element.NodeIds.Length; i++)
                {
                    if (i % 10 == 0) writer.Write(" -2");
                    int index = i;
                    // CalculiX lists the vertical midside nodes before the top face midside nodes.
                    if (type == FrdFeDescriptorId.SolidParabolicWedge && i >= 9) index = i < 12 ? i + 3 : i - 3;
                    if (type == FrdFeDescriptorId.SolidParabolicHexahedron && i >= 12) index = i < 16 ? i + 4 : i - 4;
                    WriteId(writer, element.NodeIds[index]);
                    if (i % 10 == 9 || i == element.NodeIds.Length - 1) writer.WriteLine();
                }
            }
            writer.WriteLine(" -3");
        }
        private static void WriteField(StreamWriter writer, int fieldNumber, FieldData data, DataTypeEnum type,
                                       (string Name, float[] Values)[] components, List<(int Id, int Index)> nodes,
                                       double factor)
        {
            int globalId = GetGlobalIncrementId(data);
            if (data.StepType == StepTypeEnum.LastIterations)
                writer.WriteLine(FormattableString.Invariant(
                    $"    1PSTEP{fieldNumber,26} INC{data.StepIncrementId,8}{data.StepId,12}"));
            else
            {
                int incrementId = data.StepType == StepTypeEnum.SteadyStateDynamics ? 0 : data.StepIncrementId;
                writer.WriteLine(FormattableString.Invariant($"    1PSTEP{fieldNumber,26}{incrementId,12}{data.StepId,12}"));
            }
            if (data.NodalDiameter >= 0)
                writer.WriteLine(FormattableString.Invariant($"    1PHID{data.NodalDiameter,27}"));
            bool frequency = data.StepType == StepTypeEnum.Frequency;
            if (frequency || data.StepType == StepTypeEnum.ComplexFrequency)
            {
                int mode = data.ModeNumber >= 0 ? data.ModeNumber : data.StepIncrementId;
                writer.WriteLine(FormattableString.Invariant($"    1PMODE{mode,26}"));
            }
            //
            int method = GetMethodId(data);
            int printedIncrement = data.StepType == StepTypeEnum.LastIterations ? data.StepIncrementId : globalId;
            string time = data.Time.ToString("G9", _culture);
            if (time.Length > 12) time = data.Time.ToString("0.00000E+00", _culture);
            writer.Write(FormattableString.Invariant(
                $"  100CL{globalId + 100,5}{time,12}{nodes.Count,12}{string.Empty,20}{method,2}{printedIncrement,5}"));
            writer.WriteLine(FormattableString.Invariant($"{(frequency ? "MODAL" : string.Empty),-10}{1,2}"));
            //
            bool vector = type == DataTypeEnum.Vector && components.Length == 3;
            bool tensor = type == DataTypeEnum.Tensor && components.Length == 6;
            bool magnitude = vector && FOFieldNames.IsVisible(data.Name) &&
                             !components.Any(component => component.Name == FOComponentNames.All);
            int entityCount = components.Length + (magnitude ? 1 : 0);
            writer.WriteLine(FormattableString.Invariant($" -4  {data.Name,-8}{entityCount,5}{1,5}"));
            for (int i = 0; i < components.Length; i++)
            {
                int entityType = vector ? 2 : tensor ? 4 : 1;
                int row = !tensor || i < 3 ? i + 1 : i - 2;
                int column = !tensor ? 0 : i < 3 ? i + 1 : i == 5 ? 1 : i - 1;
                writer.WriteLine(FormattableString.Invariant($" -5  {components[i].Name,-8}{1,5}{entityType,5}{row,5}{column,5}"));
            }
            if (magnitude)
                writer.WriteLine(FormattableString.Invariant($" -5  {FOComponentNames.All,-8}{1,5}{2,5}{0,5}{0,5}{1,5}ALL"));
            //
            foreach (var node in nodes)
            {
                writer.Write(" -1");
                WriteId(writer, node.Id);
                for (int i = 0; i < components.Length; i++)
                {
                    if (i > 0 && i % 6 == 0)
                    {
                        writer.WriteLine();
                        writer.Write(" -2          ");
                    }
                    WriteValue(writer, components[i].Values[node.Index] * factor);
                }
                writer.WriteLine();
            }
            writer.WriteLine(" -3");
        }
        private static int GetGlobalIncrementId(FieldData data)
        {
            return data.GlobalIncrementId >= 0 ? data.GlobalIncrementId : Math.Max(1, data.StepIncrementId);
        }
        private static int GetMethodId(FieldData data)
        {
            switch (data.StepType)
            {
                case StepTypeEnum.Frequency: return 2;
                case StepTypeEnum.Buckling: return 4;
                case StepTypeEnum.SteadyStateDynamics: return 1;
                case StepTypeEnum.FrequencySensitivity:
                case StepTypeEnum.ComplexFrequency:
                case StepTypeEnum.LastIterations: return 3;
                default: return data.MethodId >= 0 && data.MethodId <= 9 ? data.MethodId : 0;
            }
        }
        private static (FrdFeDescriptorId Type, int Count) GetElementDescriptor(FeElement element)
        {
            switch (element)
            {
                case LinearHexaElement _: return (FrdFeDescriptorId.SolidLinearHexahedron, 8);
                case LinearWedgeElement _: return (FrdFeDescriptorId.SolidLinearWedge, 6);
                case LinearTetraElement _: return (FrdFeDescriptorId.SolidLinearTetrahedron, 4);
                case ParabolicHexaElement _: return (FrdFeDescriptorId.SolidParabolicHexahedron, 20);
                case ParabolicWedgeElement _: return (FrdFeDescriptorId.SolidParabolicWedge, 15);
                case ParabolicTetraElement _: return (FrdFeDescriptorId.SolidParabolicTetrahedron, 10);
                case LinearTriangleElement _: return (FrdFeDescriptorId.ShellLinearTriangle, 3);
                case ParabolicTriangleElement _: return (FrdFeDescriptorId.ShellParabolicTriangle, 6);
                case LinearQuadrilateralElement _: return (FrdFeDescriptorId.ShellLinearQuadrilateral, 4);
                case ParabolicQuadrilateralElement _: return (FrdFeDescriptorId.ShellParabolicQuadrilateral, 8);
                case LinearBeamElement _: return (FrdFeDescriptorId.BeamLinear, 2);
                default: throw new CaeException($"Element type {element.GetType().Name} is unsupported in FRD.");
            }
        }
        private static void WriteId(StreamWriter writer, int id)
        {
            Span<char> buffer = stackalloc char[10];
            id.TryFormat(buffer, out int count, provider: _culture);
            writer.Write("          ".AsSpan(count));
            writer.Write(buffer.Slice(0, count));
        }
        private static void WriteValue(StreamWriter writer, double value)
        {
            Span<char> buffer = stackalloc char[12];
            if (!value.TryFormat(buffer, out int count, "0.00000E+00", _culture))
                value.TryFormat(buffer, out count, "0.0000E+00", _culture);
            writer.Write("            ".AsSpan(count));
            writer.Write(buffer.Slice(0, count));
        }
    }
}
