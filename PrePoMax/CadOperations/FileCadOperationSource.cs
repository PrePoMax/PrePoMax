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
using System.IO;
using System.Linq;
using CadKernel;
using CaeGlobals;
using CaeJob;
using FileInOut.Input;

namespace PrePoMax
{
    // A geometry operation made by today's processes, in today's order, with today's file names and arguments: the
    // command on geometry.brep in the work directory, then for every output what the routines of the Controller made of
    // the file - the visualization of a part, tried as often as the request says, the division, the split to parts and
    // the visualizations of a compound, the counts of bodies and the side files - packed into a CadOperationResult. So
    // the content of the result is today's by construction, which proves the data path of the Controller before the
    // worker exists. The commands of a group are run by the file of that group (FileCadOperationSource.Group1.cs,
    // .SplitFamily.cs, .SolidsAndFaces.cs); the import forms and the side data are shared here
    internal partial class FileCadOperationSource : ICadOperationSource
    {
        // Variables                                                                                                                
        private readonly Controller _controller;


        // Constructor                                                                                                              
        public FileCadOperationSource(Controller controller)
        {
            _controller = controller;
        }


        // Methods                                                                                                                  
        public CadOperationResult Run(CadOperationRequest request)
        {
            string workDirectory = _controller.Settings.GetWorkDirectory();
            if (workDirectory == null || !Directory.Exists(workDirectory))
            {
                MessageBoxes.ShowWorkDirectoryError();
                return CadOperationResult.Failed(null, false);
            }
            // The commands of work package C give side files and outputs of several kinds, so they pack their result
            CadOperationResult solidsAndFacesResult = RunSolidsAndFaces(request, workDirectory);
            if (solidsAndFacesResult != null) return solidsAndFacesResult;
            //
            string[] outputFileNames = null;
            string error = null;
            bool cancelled = false;
            if (!TryRunGroup1(request, workDirectory, ref outputFileNames, ref error, ref cancelled) &&
                !TryRunSplitFamily(request, workDirectory, ref outputFileNames, ref error, ref cancelled) &&
                !TryRunSolidsAndFaces(request, workDirectory, ref outputFileNames, ref error, ref cancelled))
                throw new NotSupportedException("The operation " + request.Kind + " does not run through the data " +
                                                "path yet.");
            if (outputFileNames == null) return CadOperationResult.Failed(error, cancelled);
            if (request.Preview) return CreatePreviewResult(outputFileNames[0]);
            //
            Dictionary<CadOperationArrayEnum, int[]> arrays = new Dictionary<CadOperationArrayEnum, int[]>();
            if (request.CountInputBodies) arrays[CadOperationArrayEnum.InputBodyCounts] = CountInputBodies(request);
            CadOperationOutputRoleEnum role = outputFileNames.Length > 1 || request.Transform?.NumOfCopies > 0 ?
                                              CadOperationOutputRoleEnum.PatternCopy : CadOperationOutputRoleEnum.Result;
            List<CadOperationOutput> outputs = new List<CadOperationOutput>();
            for (int i = 0; i < outputFileNames.Length; i++)
            {
                // As SplitClosedFacesOfBrep after the command: the divided file, or the command's own when the
                // division was not asked for or failed. The divided file is read and deleted, as the caller deleted it
                string fileName = outputFileNames[i];
                int divided = -1;
                if (request.DivideAfter > 1)
                {
                    fileName = _controller.SplitClosedFacesOfBrep(outputFileNames[i], request.DivideAfter);
                    divided = fileName != outputFileNames[i] ? 1 : 0;
                }
                try
                {
                    ReadOrigins(request, fileName, arrays);
                    foreach (CadOperationOutput output in CreateOutputs(request, fileName, role, i + 1))
                    {
                        outputs.Add(divided == -1 ? output :
                                    new CadOperationOutput(output.Role, output.Index, output.SourceSolid, divided,
                                                           output.BrepText, output.NumOfSolids, output.NumOfShells,
                                                           output.Parts));
                    }
                }
                finally
                {
                    if (fileName != outputFileNames[i] && File.Exists(fileName)) File.Delete(fileName);
                }
            }
            return new CadOperationResult(CadStatusEnum.Ok, false, null, null, outputs.ToArray(), arrays, null, null, null);
        }
        // The file of a preview: its "Edge:" blocks as polylines and its "Point:" lines as points, null when it cannot
        // be read, as the readers of the Controller answer
        private static CadOperationResult CreatePreviewResult(string fileName)
        {
            return new CadOperationResult(CadStatusEnum.Ok, false, null, null, null, null,
                                          Controller.ReadSplitGeometryPreviewEdges(fileName),
                                          Controller.ReadRepairGeometryPreviewPoints(fileName), null);
        }
        // The command reads and writes geometry.brep, as the commands of the Controller do it; a job that did not end
        // well is an error, which the caller turns into today's answer
        private string[] RunInPlace(CadOperationRequest request, string workDirectory, string command, string arguments,
                                    out string error, out bool cancelled)
        {
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            //
            string argument = command + " " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              arguments;
            JobStatus jobStatus = RunJob(request.JobName, argument, workDirectory);
            cancelled = jobStatus == JobStatus.Killed;
            error = jobStatus == JobStatus.OK ? null : "The command " + command + " ended with the status " + jobStatus +
                                                       " for part '" + request.JobName + "'.";
            return jobStatus == JobStatus.OK ? new string[] { brepFileName } : null;
        }
        private JobStatus RunJob(string jobName, string argument, string workDirectory)
        {
            string executable = Tools.GetStartupPath() + Globals.NetGenMesher;
            return _controller.JobRunner.Run(jobName, executable, argument, workDirectory,
                                             _controller.Form.WriteDataToOutput);
        }
        // What the routines made of a file in the import form of the request
        private CadOperationOutput[] CreateOutputs(CadOperationRequest request, string fileName,
                                                   CadOperationOutputRoleEnum role, int index)
        {
            CadImportFormEnum form = request.ImportForm;
            if (form == CadImportFormEnum.None)
                return new CadOperationOutput[] { new CadOperationOutput(role, index, 0, -1, File.ReadAllText(fileName), -1,
                                                                         -1, null) };
            if (form == CadImportFormEnum.Part)
                return new CadOperationOutput[] { CreatePartOutput(request, fileName, role, index, null) };
            if (form == CadImportFormEnum.Compound)
                return new CadOperationOutput[] { CreateCompoundOutput(request, fileName, role, index, -1, -1) };
            if (form == CadImportFormEnum.BySolidCount)
            {
                // As ReplaceSplitGeometryPart: the solids its visualization counts, one or a failed visualization a part
                CadVisData visData = Visualize(fileName, 1);
                int numOfSolids;
                int numOfShells;
                CountBodies(visData, out numOfSolids, out numOfShells);
                if (numOfSolids <= 1) return new CadOperationOutput[] { CreatePartOutput(request, fileName, role, index,
                                                                                         visData) };
                return new CadOperationOutput[] { CreateCompoundOutput(request, fileName, role, index, numOfSolids,
                                                                       numOfShells) };
            }
            if (form == CadImportFormEnum.SurfaceReplace)
            {
                // As ReplaceSplitSurfacePart: the counts of the result, then a compound for a compound and a part else.
                // A visualization that failed refuses the replace, so it is not tried again
                CadVisData visData = Visualize(fileName, 1);
                int numOfSolids;
                int numOfShells;
                CountBodies(visData, out numOfSolids, out numOfShells);
                if (request.InputIsCompound)
                    return new CadOperationOutput[] { CreateCompoundOutput(request, fileName, role, index, numOfSolids,
                                                                           numOfShells) };
                CadOperationOutput output = CreatePartOutputOfVis(fileName, role, index, visData);
                return new CadOperationOutput[] { new CadOperationOutput(role, index, 0, -1, output.BrepText, numOfSolids,
                                                                         numOfShells, output.Parts) };
            }
            if (form == CadImportFormEnum.PartsOfAssembly)
            {
                // As ImportOffsetFaceParts: the file split to its parts, each of them a part
                string[] partFileNames = _controller.SplitAssembly(fileName, "BREP_ASSEMBLY_SPLIT_TO_PARTS", 1);
                if (partFileNames == null) return new CadOperationOutput[0];
                List<CadOperationOutput> outputs = new List<CadOperationOutput>();
                foreach (string partFileName in partFileNames)
                {
                    outputs.Add(CreatePartOutput(request, partFileName, CadOperationOutputRoleEnum.Piece,
                                                 outputs.Count + 1, null));
                }
                return outputs.ToArray();
            }
            throw new NotSupportedException("The import form " + form + " is not known.");
        }
        // One part: the visualization tried as often as the request says, unless it was made already
        private CadOperationOutput CreatePartOutput(CadOperationRequest request, string fileName,
                                                    CadOperationOutputRoleEnum role, int index, CadVisData visData)
        {
            if (visData == null) visData = Visualize(fileName, request.NumOfVisualizationAttempts);
            return CreatePartOutputOfVis(fileName, role, index, visData);
        }
        private static CadOperationOutput CreatePartOutputOfVis(string fileName, CadOperationOutputRoleEnum role,
                                                                int index, CadVisData visData)
        {
            int numOfSolids;
            int numOfShells;
            CountBodies(visData, out numOfSolids, out numOfShells);
            string brepText = File.ReadAllText(fileName);
            CadPartKindEnum kind = numOfSolids > 0 ? CadPartKindEnum.Solid : CadPartKindEnum.Shell;
            string error = visData == null ? "The visualization of the result failed." : null;
            CadPartData part = new CadPartData(kind, 0, "part", -1, CadStatusEnum.Ok, brepText, null, visData, error);
            return new CadOperationOutput(role, index, 0, -1, brepText, numOfSolids, numOfShells,
                                          new CadPartData[] { part });
        }
        // A compound: the division and the split to parts that ImportBrepCompoundPart makes, by the split count of the
        // request
        private CadOperationOutput CreateCompoundOutput(CadOperationRequest request, string fileName,
                                                        CadOperationOutputRoleEnum role, int index, int numOfSolids,
                                                        int numOfShells)
        {
            CadPartData[] parts;
            using (ICadPartList partList = new FileCadPartSource(_controller).ImportCompound(fileName,
                                                                     request.NumOfAutomaticSplitFaces))
            {
                parts = Enumerable.Range(0, partList.Count).Select(partList.GetData).ToArray();
            }
            string brepText = parts.Length > 0 ? parts[0].BrepText : File.ReadAllText(fileName);
            return new CadOperationOutput(role, index, 0, -1, brepText, numOfSolids, numOfShells, parts);
        }
        private CadVisData Visualize(string fileName, int numOfAttempts)
        {
            for (int i = 0; i < numOfAttempts; i++)
            {
                string visFileName = _controller.CreateVisFile(fileName, false);
                if (visFileName != null && File.Exists(visFileName)) return VisFileReader.ReadVisData(visFileName);
            }
            return null;
        }
        // As TryGetSplitGeometryPartBodyCounts: the input written to splitBodies.brep and visualized
        private int[] CountInputBodies(CadOperationRequest request)
        {
            int numOfSolids;
            int numOfShells;
            if (!_controller.TryGetSplitGeometryTextBodyCounts(request.Inputs[0].BrepText, out numOfSolids,
                                                               out numOfShells))
                return new int[] { -1, -1 };
            return new int[] { numOfSolids, numOfShells };
        }
        // The .origins file beside the output: one solid per line after a split, the solids of the inputs per line
        // after a compound. A value that is no number is given as -1, which fails the check as the file does
        private static void ReadOrigins(CadOperationRequest request, string fileName,
                                        Dictionary<CadOperationArrayEnum, int[]> arrays)
        {
            string originsFileName = Controller.GetSplitGeometryOriginsFileName(fileName);
            if (!File.Exists(originsFileName)) return;
            List<int> offsets = new List<int>();
            List<int> values = new List<int>();
            foreach (string line in File.ReadAllLines(originsFileName))
            {
                if (line.Trim().Length == 0) continue;
                offsets.Add(values.Count);
                int origin;
                if (request.Kind != CadOperationKindEnum.Compound)
                    values.Add(int.TryParse(line.Trim(), out origin) ? origin : -1);
                else
                {
                    foreach (string value in line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                        values.Add(int.TryParse(value, out origin) ? origin : -1);
                }
            }
            offsets.Add(values.Count);
            if (request.Kind == CadOperationKindEnum.Compound)
            {
                arrays[CadOperationArrayEnum.CompoundOriginOffsets] = offsets.ToArray();
                arrays[CadOperationArrayEnum.CompoundOrigins] = values.ToArray();
            }
            else arrays[CadOperationArrayEnum.SplitOrigins] = values.ToArray();
        }
        // The "Number of solids:" and "Number of shells:" lines of the visualization, -1 when it failed
        private static void CountBodies(CadVisData visData, out int numOfSolids, out int numOfShells)
        {
            numOfSolids = -1;
            numOfShells = -1;
            if (visData == null) return;
            const string solidsPrefix = "Number of solids:";
            const string shellsPrefix = "Number of shells:";
            int value;
            foreach (string line in visData.GeometryText.Split('\n'))
            {
                string trimmed = line.TrimEnd('\r');
                if (numOfSolids < 0 && trimmed.StartsWith(solidsPrefix, StringComparison.Ordinal) &&
                    int.TryParse(trimmed.Substring(solidsPrefix.Length).Trim(), out value)) numOfSolids = value;
                else if (numOfShells < 0 && trimmed.StartsWith(shellsPrefix, StringComparison.Ordinal) &&
                         int.TryParse(trimmed.Substring(shellsPrefix.Length).Trim(), out value)) numOfShells = value;
                if (numOfSolids >= 0 && numOfShells >= 0) return;
            }
        }
    }
}
