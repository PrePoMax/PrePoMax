// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using CadKernel;
using CaeGlobals;
using CaeJob;

namespace PrePoMax
{
    // Work package B: split (all tools) and its preview, split a face by two points, split periodic faces, fuse faces,
    // repair and its preview, with the files and arguments of SplitGeometryPart, WriteSplitGeometrySourceBreps,
    // SplitAFaceUsingTwoPoints and NetgenMesherRunner.SplitPeriodicFaces, FuseFaces and Repair
    internal partial class FileCadOperationSource
    {
        // Methods
        private bool TryRunSplitFamily(CadOperationRequest request, string workDirectory, ref string[] outputFileNames,
                                       ref string error, ref bool cancelled)
        {
            if (request.Kind == CadOperationKindEnum.Split || request.Kind == CadOperationKindEnum.SplitPreview)
                outputFileNames = RunSplit(request, workDirectory, out error, out cancelled);
            else if (request.Kind == CadOperationKindEnum.SplitFaceTwoPoints)
            {
                // The coordinates as the command line has always had them, in the format of the current culture
                double[] points = request.GetParameter(CadOperationRequest.TwoPointsKey).Reals;
                string arguments = request.GetParameter(CadOperationRequest.TwoPointsFaceKey).Ints[0] + " " +
                                   points[0] + " " + points[1] + " " + points[2] + " " +
                                   points[3] + " " + points[4] + " " + points[5];
                outputFileNames = RunInPlace(request, workDirectory, "BREP_SPLIT_A_FACE_USING_TWO_POINTS", arguments,
                                             out error, out cancelled);
            }
            else if (request.Kind == CadOperationKindEnum.SplitClosedFaces)
                outputFileNames = RunInPlace(request, workDirectory, "BREP_SPLIT_CLOSED_FACES",
                                             request.GetParameter(CadOperationRequest.NumOfSplitFacesKey).Ints[0].ToString(),
                                             out error, out cancelled);
            else if (request.Kind == CadOperationKindEnum.FuseFaces)
            {
                int[] groups = request.GetParameter(CadOperationRequest.FaceGroupsKey).Ints;
                StringBuilder arguments = new StringBuilder(groups[0].ToString());
                for (int i = 1; i < groups.Length; i++) arguments.Append(" " + groups[i]);
                outputFileNames = RunInPlace(request, workDirectory, "BREP_FUSE_FACES", arguments.ToString(), out error,
                                             out cancelled);
            }
            else if (request.Kind == CadOperationKindEnum.Repair)
                outputFileNames = RunInPlace(request, workDirectory, "BREP_REPAIR", GetRepairArguments(request), out error,
                                             out cancelled);
            else if (request.Kind == CadOperationKindEnum.RepairPreview)
                outputFileNames = RunRepairPreview(request, workDirectory, out error, out cancelled);
            else return false;
            return true;
        }
        // As SplitGeometryPart: geometry.brep and the tool file splitTool, the tool sources in splitSource<k>.brep as
        // WriteSplitGeometrySourceBreps names them, and the result in place or the edges of a preview beside it
        private string[] RunSplit(CadOperationRequest request, string workDirectory, out string error, out bool cancelled)
        {
            bool preview = request.Kind == CadOperationKindEnum.SplitPreview;
            string inputBrepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            string outputFileName = preview ? inputBrepFileName + ".edges" : inputBrepFileName;
            string toolFileName = Path.Combine(workDirectory, Globals.SplitToolFileName);
            //
            List<string> sourceBrepFileNames = WriteSplitSourceBreps(request, workDirectory);
            try
            {
                if (File.Exists(inputBrepFileName)) File.Delete(inputBrepFileName);
                if (File.Exists(toolFileName)) File.Delete(toolFileName);
                if (File.Exists(outputFileName)) File.Delete(outputFileName);
                //
                string originsFileName = Controller.GetSplitGeometryOriginsFileName(inputBrepFileName);
                if (File.Exists(originsFileName)) File.Delete(originsFileName);
                //
                File.WriteAllText(inputBrepFileName, request.Inputs[0].BrepText);
                File.WriteAllText(toolFileName, request.GetParameter(CadOperationRequest.SplitToolDefinitionKey).Text);
                //
                string command = preview ? "BREP_SPLIT_PREVIEW" : "BREP_SPLIT";
                string argument = command + " " +
                                  "\"" + inputBrepFileName.ToUTF8() + "\" " +
                                  "\"" + outputFileName.ToUTF8() + "\" " +
                                  "\"" + toolFileName.ToUTF8() + "\"";
                JobStatus jobStatus = RunJob(request.JobName, argument, workDirectory);
                cancelled = jobStatus == JobStatus.Killed;
                error = jobStatus == JobStatus.OK ? null : "The command " + command + " ended with the status " +
                                                           jobStatus + " for part '" + request.JobName + "'.";
                return jobStatus == JobStatus.OK ? new string[] { outputFileName } : null;
            }
            finally
            {
                foreach (string sourceBrepFileName in sourceBrepFileNames)
                {
                    if (File.Exists(sourceBrepFileName)) File.Delete(sourceBrepFileName);
                }
            }
        }
        // A tool source is written to its name, the path its "Source file" line in the tool text gives it; one without
        // a name is splitSource<k>.brep, as WriteSplitGeometrySourceBreps names the k-th
        private static List<string> WriteSplitSourceBreps(CadOperationRequest request, string workDirectory)
        {
            string baseName = Path.GetFileNameWithoutExtension(Globals.SplitSourceBrepFileName);
            string extension = Path.GetExtension(Globals.SplitSourceBrepFileName);
            List<string> sourceBrepFileNames = new List<string>();
            foreach (CadOperationInput input in request.Inputs)
            {
                if (input.Role != CadOperationInputRoleEnum.ToolSource) continue;
                //
                string sourceBrepFileName = input.Name ?? Path.Combine(workDirectory, baseName +
                                                                       (sourceBrepFileNames.Count + 1) + extension);
                if (File.Exists(sourceBrepFileName)) File.Delete(sourceBrepFileName);
                File.WriteAllText(sourceBrepFileName, input.BrepText);
                sourceBrepFileNames.Add(sourceBrepFileName);
            }
            return sourceBrepFileNames;
        }
        // As NetgenMesherRunner.Repair with a preview: what the repair would take away is written beside geometry.brep,
        // and the split count is passed last
        private string[] RunRepairPreview(CadOperationRequest request, string workDirectory, out string error,
                                          out bool cancelled)
        {
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            string outputFileName = brepFileName + ".preview";
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            if (File.Exists(outputFileName)) File.Delete(outputFileName);
            //
            string argument = "BREP_REPAIR_PREVIEW " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              "\"" + outputFileName.ToUTF8() + "\" " +
                              GetRepairArguments(request) + " " +
                              request.GetParameter(CadOperationRequest.NumOfSplitFacesKey).Ints[0];
            JobStatus jobStatus = RunJob(request.JobName, argument, workDirectory);
            cancelled = jobStatus == JobStatus.Killed;
            error = jobStatus == JobStatus.OK ? null : "The command BREP_REPAIR_PREVIEW ended with the status " +
                                                       jobStatus + " for part '" + request.JobName + "'.";
            return jobStatus == JobStatus.OK ? new string[] { outputFileName } : null;
        }
        private static string GetRepairArguments(CadOperationRequest request)
        {
            return request.GetParameter(CadOperationRequest.RepairOptionsKey).Ints[0] + " " +
                   request.GetParameter(CadOperationRequest.ToleranceKey).Reals[0].ToString("R",
                                                                                     CultureInfo.InvariantCulture);
        }
    }
}
