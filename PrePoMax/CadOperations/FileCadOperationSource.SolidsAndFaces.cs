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

namespace PrePoMax
{
    // Work package C: defeature, delete faces of a part and of a compound, remove and merge solids, offset faces and the
    // import of a text, with the files, arguments and follow-ups of the Controller methods they stand in for. Their
    // outputs are of several kinds and their side files are read into arrays, so each command packs its own result
    internal partial class FileCadOperationSource
    {
        // Methods                                                                                                                  
        private bool TryRunSolidsAndFaces(CadOperationRequest request, string workDirectory, ref string[] outputFileNames,
                                          ref string error, ref bool cancelled)
        {
            return false;
        }
        // Null when the operation is not one of work package C
        private CadOperationResult RunSolidsAndFaces(CadOperationRequest request, string workDirectory)
        {
            if (request.Kind == CadOperationKindEnum.Defeature)
            {
                string ids = string.Join(" ", request.GetParameter(CadOperationRequest.FaceIdsKey).Ints);
                return RunDefeature(request, workDirectory, "BREP_DEFEATURE", ids);
            }
            if (request.Kind == CadOperationKindEnum.DefeatureCompound)
            {
                string faceGroups = string.Join(" ", request.GetParameter(CadOperationRequest.FaceGroupsKey).Ints);
                return RunDefeature(request, workDirectory, "BREP_DEFEATURE_COMPOUND", faceGroups);
            }
            if (request.Kind == CadOperationKindEnum.RemoveFaces) return RunRemoveFaces(request, workDirectory);
            if (request.Kind == CadOperationKindEnum.RemoveCompoundFaces)
                return RunRemoveCompoundFaces(request, workDirectory);
            if (request.Kind == CadOperationKindEnum.RemoveSolids || request.Kind == CadOperationKindEnum.MergeSolids)
                return RunSolids(request, workDirectory);
            if (request.Kind == CadOperationKindEnum.OffsetFaces) return RunOffsetFaces(request, workDirectory);
            if (request.Kind == CadOperationKindEnum.Import) return RunImport(request, workDirectory);
            return null;
        }
        // As NetgenMesherRunner.Defeature and DefeatureCompoundPart: the command in place, then the division of the closed
        // faces. A division that was asked for and not made gives the output without parts, as the Controller stops there
        private CadOperationResult RunDefeature(CadOperationRequest request, string workDirectory, string command,
                                                string arguments)
        {
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            if (request.Kind == CadOperationKindEnum.DefeatureCompound && File.Exists(brepFileName))
                File.Delete(brepFileName);
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            //
            JobStatus jobStatus = RunCommand(request, brepFileName, command, arguments);
            if (jobStatus != JobStatus.OK) return Failed(request, command, jobStatus);
            //
            string dividedBrepFileName = request.DivideAfter > 0 ?
                                         _controller.SplitClosedFacesOfBrep(brepFileName, request.NumOfAutomaticSplitFaces) :
                                         brepFileName;
            int divided = request.DivideAfter <= 0 || request.NumOfAutomaticSplitFaces <= 1 ? -1 :
                          dividedBrepFileName != brepFileName ? 1 : 0;
            try
            {
                CadOperationOutput[] outputs;
                if (divided == 0)
                {
                    outputs = new CadOperationOutput[] { new CadOperationOutput(CadOperationOutputRoleEnum.Result, 0, 0, 0,
                                                             File.ReadAllText(dividedBrepFileName), -1, -1, null) };
                }
                else outputs = CreateOutputs(request, dividedBrepFileName, CadOperationOutputRoleEnum.Result, 0);
                return CreateResult(outputs.Select(output => WithDivided(output, divided)), null);
            }
            finally
            {
                if (dividedBrepFileName != brepFileName && File.Exists(dividedBrepFileName))
                    File.Delete(dividedBrepFileName);
            }
        }
        // As DeleteCadPartFaces: the result, then the pieces that no longer touch it, written as geometry_000k.brep and
        // counted in geometry.brep.pieces
        private CadOperationResult RunRemoveFaces(CadOperationRequest request, string workDirectory)
        {
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            if (File.Exists(brepFileName + ".pieces")) File.Delete(brepFileName + ".pieces");
            Controller.DeleteDeleteFacesPieceFiles(brepFileName);
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            //
            string faceGroups = string.Join(" ", request.GetParameter(CadOperationRequest.FaceGroupsKey).Ints);
            JobStatus jobStatus = RunCommand(request, brepFileName, "BREP_REMOVE_FACES", faceGroups);
            if (jobStatus != JobStatus.OK) return Failed(request, "BREP_REMOVE_FACES", jobStatus);
            //
            int numOfPieces = Controller.ReadDeleteFacesNumber(brepFileName + ".pieces");
            string[] pieceFileNames = Controller.GetDeleteFacesPieceFileNames(brepFileName, 1, numOfPieces);
            List<CadOperationOutput> outputs = new List<CadOperationOutput>();
            outputs.AddRange(CreateOutputs(request, brepFileName, CadOperationOutputRoleEnum.Result, 0));
            for (int i = 0; i < pieceFileNames.Length; i++)
                outputs.Add(CreateSecondaryOutput(request, pieceFileNames[i], CadOperationOutputRoleEnum.Piece, i + 1, 0));
            //
            Dictionary<CadOperationArrayEnum, int[]> arrays = new Dictionary<CadOperationArrayEnum, int[]>();
            arrays[CadOperationArrayEnum.PiecesCount] = new int[] { numOfPieces };
            return CreateResult(outputs, arrays);
        }
        // As DeleteCompoundPartFaces: the command succeeded when it wrote geometry.brep.opened. The solids it kept are a
        // compound for more than one (a replace of a split part when their bodies are counted), a part for one and
        // nothing for none; then the first file of every opened solid and after them the other files of each, its
        // pieces, are visualized, in the order the Controller imports them
        private CadOperationResult RunRemoveCompoundFaces(CadOperationRequest request, string workDirectory)
        {
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            string openedFileName = brepFileName + ".opened";
            string removedFileName = brepFileName + ".removed";
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            if (File.Exists(openedFileName)) File.Delete(openedFileName);
            if (File.Exists(removedFileName)) File.Delete(removedFileName);
            Controller.DeleteDeleteFacesPieceFiles(brepFileName);
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            //
            string faceGroups = string.Join(" ", request.GetParameter(CadOperationRequest.FaceGroupsKey).Ints);
            JobStatus jobStatus = RunCommand(request, brepFileName, "BREP_REMOVE_COMPOUND_FACES", faceGroups);
            if (jobStatus != JobStatus.OK) return Failed(request, "BREP_REMOVE_COMPOUND_FACES", jobStatus);
            if (!File.Exists(openedFileName))
            {
                return CadOperationResult.Failed("The command BREP_REMOVE_COMPOUND_FACES did not say which solids of " +
                                                 "part '" + request.JobName + "' were opened.", false);
            }
            //
            int[][] openedLines = Controller.ReadDeleteCompoundFacesLines(openedFileName);
            int[] removedSolidNumbers = Controller.ReadDeleteCompoundFacesLines(removedFileName)
                                                  .Select(line => line[0]).ToArray();
            List<int> openedPairs = new List<int>();
            foreach (int[] line in openedLines)
            {
                openedPairs.Add(line[0]);
                openedPairs.Add(line.Length > 1 ? line[1] : 1);
            }
            Dictionary<CadOperationArrayEnum, int[]> arrays = new Dictionary<CadOperationArrayEnum, int[]>();
            arrays[CadOperationArrayEnum.OpenedSolids] = openedPairs.ToArray();
            arrays[CadOperationArrayEnum.RemovedSolids] = removedSolidNumbers;
            //
            List<CadOperationOutput> outputs = new List<CadOperationOutput>();
            int numOfKeptSolids = request.NumOfInputSolids - openedLines.Length - removedSolidNumbers.Length;
            CadImportFormEnum keptForm = CadImportFormEnum.None;
            if (numOfKeptSolids > 1) keptForm = request.CountBodies ? CadImportFormEnum.BySolidCount :
                                                                      CadImportFormEnum.Compound;
            else if (numOfKeptSolids == 1) keptForm = CadImportFormEnum.Part;
            outputs.AddRange(CreateOutputsInForm(request, brepFileName, keptForm));
            //
            int[] firstFileNumbers = new int[openedLines.Length];
            int[] numOfFiles = new int[openedLines.Length];
            int fileNumber = 1;
            for (int i = 0; i < openedLines.Length; i++)
            {
                firstFileNumbers[i] = fileNumber;
                numOfFiles[i] = openedLines[i].Length > 1 ? Math.Max(openedLines[i][1], 1) : 1;
                fileNumber += numOfFiles[i];
            }
            SortedDictionary<int, CadOperationOutput> openedOutputs = new SortedDictionary<int, CadOperationOutput>();
            for (int i = 0; i < openedLines.Length; i++)
            {
                openedOutputs[firstFileNumbers[i]] = CreateSecondaryOutput(
                    request, Controller.GetDeleteCompoundFacesFileName(brepFileName, firstFileNumbers[i]),
                    CadOperationOutputRoleEnum.OpenedSolid, firstFileNumbers[i], openedLines[i][0]);
            }
            for (int i = 0; i < openedLines.Length; i++)
            {
                for (int k = firstFileNumbers[i] + 1; k < firstFileNumbers[i] + numOfFiles[i]; k++)
                {
                    openedOutputs[k] = CreateSecondaryOutput(request,
                                                             Controller.GetDeleteCompoundFacesFileName(brepFileName, k),
                                                             CadOperationOutputRoleEnum.OpenedSolid, k,
                                                             openedLines[i][0]);
                }
            }
            outputs.AddRange(openedOutputs.Values);
            return CreateResult(outputs, arrays);
        }
        // As RemoveCompoundGeometrySolids and MergeCompoundGeometrySolids: the numbers of the solids after the files
        private CadOperationResult RunSolids(CadOperationRequest request, string workDirectory)
        {
            string command = request.Kind == CadOperationKindEnum.RemoveSolids ? "BREP_REMOVE_SOLIDS" :
                                                                                  "BREP_MERGE_SOLIDS";
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            string originsFileName = Controller.GetSplitGeometryOriginsFileName(brepFileName);
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            if (request.Kind == CadOperationKindEnum.MergeSolids && File.Exists(originsFileName))
                File.Delete(originsFileName);
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            //
            string ids = "";
            foreach (int solidId in request.GetParameter(CadOperationRequest.SolidIdsKey).Ints) ids += " " + solidId;
            string argument = command + " " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              "\"" + brepFileName.ToUTF8() + "\"" + ids;
            JobStatus jobStatus = RunJob(request.JobName, argument, workDirectory);
            if (jobStatus != JobStatus.OK) return Failed(request, command, jobStatus);
            //
            return CreateResult(CreateOutputs(request, brepFileName, CadOperationOutputRoleEnum.Result, 0), null);
        }
        // As OffsetPartFaces: the offset written as the current culture writes it. The result is split to its patches
        // as ImportOffsetFaceParts splits it, which deletes each patch file once it was imported
        private CadOperationResult RunOffsetFaces(CadOperationRequest request, string workDirectory)
        {
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            //
            double offset = request.GetParameter(CadOperationRequest.OffsetKey).Reals[0];
            string faceGroups = string.Join(" ", request.GetParameter(CadOperationRequest.FaceGroupsKey).Ints);
            JobStatus jobStatus = RunCommand(request, brepFileName, "BREP_OFFSET_FACES", offset + " " + faceGroups);
            if (jobStatus != JobStatus.OK) return Failed(request, "BREP_OFFSET_FACES", jobStatus);
            //
            if (request.ImportForm != CadImportFormEnum.PartsOfAssembly)
                return CreateResult(CreateOutputs(request, brepFileName, CadOperationOutputRoleEnum.Result, 0), null);
            //
            List<CadOperationOutput> outputs = new List<CadOperationOutput>();
            string[] patchFileNames = _controller.SplitAssembly(brepFileName, "BREP_ASSEMBLY_SPLIT_TO_PARTS", 1);
            if (patchFileNames != null)
            {
                foreach (string patchFileName in patchFileNames)
                {
                    try
                    {
                        outputs.Add(CreateOutputOnce(patchFileName, CadOperationOutputRoleEnum.Piece, outputs.Count + 1,
                                                     0));
                    }
                    finally
                    {
                        if (File.Exists(patchFileName)) File.Delete(patchFileName);
                    }
                }
            }
            return CreateResult(outputs, null);
        }
        // As ExtractCompoundSubParts: the text written to a file of a random name, visualized and deleted
        private CadOperationResult RunImport(CadOperationRequest request, string workDirectory)
        {
            string brepFileName = Tools.GetNonExistentRandomFileName(workDirectory, ".brep");
            try
            {
                File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
                return CreateResult(CreateOutputs(request, brepFileName, CadOperationOutputRoleEnum.Result, 0), null);
            }
            finally
            {
                if (File.Exists(brepFileName)) File.Delete(brepFileName);
            }
        }
        // The command reads and writes the one file, in its folder, under the name of the part
        private JobStatus RunCommand(CadOperationRequest request, string brepFileName, string command, string arguments)
        {
            string argument = command + " " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              arguments;
            return RunJob(request.JobName, argument, Path.GetDirectoryName(brepFileName));
        }
        private static CadOperationResult Failed(CadOperationRequest request, string command, JobStatus jobStatus)
        {
            return CadOperationResult.Failed("The command " + command + " ended with the status " + jobStatus +
                                             " for part '" + request.JobName + "'.", jobStatus == JobStatus.Killed);
        }
        private static CadOperationResult CreateResult(IEnumerable<CadOperationOutput> outputs,
                                                       Dictionary<CadOperationArrayEnum, int[]> arrays)
        {
            return new CadOperationResult(CadStatusEnum.Ok, false, null, null, outputs.ToArray(), arrays, null, null, null);
        }
        private static CadOperationOutput WithDivided(CadOperationOutput output, int divided)
        {
            return new CadOperationOutput(output.Role, output.Index, output.SourceSolid, divided, output.BrepText,
                                          output.NumOfSolids, output.NumOfShells, output.Parts);
        }
        // The result in a form the request does not name, as the kept solids resolve their form
        private CadOperationOutput[] CreateOutputsInForm(CadOperationRequest request, string fileName,
                                                         CadImportFormEnum form)
        {
            CadImportFormEnum importForm = request.ImportForm;
            request.ImportForm = form;
            try
            {
                return CreateOutputs(request, fileName, CadOperationOutputRoleEnum.Result, 0);
            }
            finally
            {
                request.ImportForm = importForm;
            }
        }
        // A piece or a file of an opened solid is imported as ImportBrepPartFile imports it: visualized once
        private CadOperationOutput CreateSecondaryOutput(CadOperationRequest request, string fileName,
                                                         CadOperationOutputRoleEnum role, int index, int sourceSolid)
        {
            if (request.SecondaryImportForm != CadImportFormEnum.Part)
                throw new NotSupportedException("The import form " + request.SecondaryImportForm + " is not known for " +
                                                "a piece.");
            return CreateOutputOnce(fileName, role, index, sourceSolid);
        }
        private CadOperationOutput CreateOutputOnce(string fileName, CadOperationOutputRoleEnum role, int index,
                                                    int sourceSolid)
        {
            CadVisData visData = Visualize(fileName, 1);
            int numOfSolids;
            int numOfShells;
            CountBodies(visData, out numOfSolids, out numOfShells);
            string brepText = File.ReadAllText(fileName);
            CadPartKindEnum kind = numOfSolids > 0 ? CadPartKindEnum.Solid : CadPartKindEnum.Shell;
            string error = visData == null ? "The visualization of the result failed." : null;
            CadPartData part = new CadPartData(kind, 0, "part", -1, CadStatusEnum.Ok, brepText, null, visData, error);
            return new CadOperationOutput(role, index, sourceSolid, -1, brepText, numOfSolids, numOfShells,
                                          new CadPartData[] { part });
        }
    }
}
