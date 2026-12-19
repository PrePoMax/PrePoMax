// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.IO;
using CadKernel;
using CaeGlobals;
using CaeJob;

namespace PrePoMax
{
    // Group 1 (work package A and WP0): transform, reverse faces, convert between shells and solids, with the arguments
    // and files of NetgenMesherRunner.Transform, FlipPartFaceOrientations and ConvertGeometryParts
    internal partial class FileCadOperationSource
    {
        // Methods                                                                                                                  
        private bool TryRunGroup1(CadOperationRequest request, string workDirectory, ref string[] outputFileNames,
                                  ref string error, ref bool cancelled)
        {
            if (request.Kind == CadOperationKindEnum.Transform)
                outputFileNames = RunTransform(request, workDirectory, out error, out cancelled);
            else if (request.Kind == CadOperationKindEnum.ReverseFaces)
            {
                string faceIds = "";
                foreach (var id in request.GetParameter(CadOperationRequest.FaceIdsKey).Ints) faceIds += id + " ";
                outputFileNames = RunInPlace(request, workDirectory, "BREP_REVERSE_FACES", faceIds, out error,
                                             out cancelled);
            }
            else if (request.Kind == CadOperationKindEnum.ConvertShellToSolid)
                outputFileNames = RunInPlace(request, workDirectory, "BREP_CONVERT_SHELL_TO_SOLID", "", out error,
                                             out cancelled);
            else if (request.Kind == CadOperationKindEnum.ConvertSolidToShell)
                outputFileNames = RunInPlace(request, workDirectory, "BREP_CONVERT_SOLID_TO_SHELL", "", out error,
                                             out cancelled);
            else return false;
            return true;
        }
        // As NetgenMesherRunner.Transform: a move gives the one transformed file, a pattern one file per copy; any job
        // that does not end well is an error, as the runner throws today
        private string[] RunTransform(CadOperationRequest request, string workDirectory, out string error,
                                      out bool cancelled)
        {
            CadTransform transform = request.Transform;
            string transformName = transform.Type.ToString().ToLower();
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            string transformFileName = Path.Combine(workDirectory, Globals.TransformFileName);
            string[] outputFileNames = new string[Math.Max(transform.NumOfCopies, 1)];
            if (transform.NumOfCopies == 0) outputFileNames[0] = brepFileName;
            else
            {
                string baseName = Path.Combine(workDirectory, Path.GetFileNameWithoutExtension(brepFileName));
                string extension = Path.GetExtension(brepFileName);
                for (int i = 0; i < outputFileNames.Length; i++)
                    outputFileNames[i] = baseName + "_" + (i + 1).ToString("0000") + extension;
            }
            //
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            if (File.Exists(transformFileName)) File.Delete(transformFileName);
            foreach (var outputFileName in outputFileNames)
            {
                if (File.Exists(outputFileName)) File.Delete(outputFileName);
            }
            //
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            File.WriteAllText(transformFileName, request.GetParameter(CadOperationRequest.TransformDefinitionKey).Text);
            //
            string argument = "BREP_TRANSFORM " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              "\"" + transformFileName.ToUTF8() + "\"";
            JobStatus jobStatus = RunJob(request.JobName, argument, workDirectory);
            cancelled = jobStatus == JobStatus.Killed;
            if (jobStatus != JobStatus.OK)
            {
                error = "The " + transformName + " transform failed for part '" + request.JobName + "'.";
                return null;
            }
            foreach (var outputFileName in outputFileNames)
            {
                if (!File.Exists(outputFileName))
                {
                    error = "Netgen reported success but did not write the transformed geometry of part '" +
                            request.JobName + "'.";
                    return null;
                }
            }
            error = null;
            return outputFileNames;
        }
    }
}
