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
    // Group 1 (work package A and WP0): transform, reverse faces, convert between shells and solids, compound, the exports
    // to STEP and to assemblies and the text alone, with the arguments and files of NetgenMesherRunner.Transform,
    // FlipPartFaceOrientations, ConvertGeometryParts, CreateBrepCompoundPart, ExportCADGeometryPartAsStep,
    // ExportCADGeometryPartsAsAssembly and UpdateGeometryPartMassProperties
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
            else if (request.Kind == CadOperationKindEnum.Compound)
                outputFileNames = RunCompound(request, workDirectory, out error, out cancelled);
            else if (request.Kind == CadOperationKindEnum.SaveAsStep)
                outputFileNames = RunSaveAsStep(request, workDirectory, out error, out cancelled);
            else if (request.Kind == CadOperationKindEnum.StepAssembly ||
                     request.Kind == CadOperationKindEnum.BrepAssembly)
                outputFileNames = RunAssembly(request, workDirectory, out error, out cancelled);
            else if (request.Kind == CadOperationKindEnum.Import)
                outputFileNames = WriteImportInput(request, workDirectory, out error, out cancelled);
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
        // As CreateBrepCompoundPart: the texts written to <random>_000k.brep, BREP_COMPOUND of them into geometry.brep,
        // which writes geometry.brep.origins beside it, and the written texts deleted again
        private string[] RunCompound(CadOperationRequest request, string workDirectory, out string error,
                                     out bool cancelled)
        {
            string inFileName = Tools.GetNonExistentRandomFileName(workDirectory);
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            string originsFileName = Controller.GetSplitGeometryOriginsFileName(brepFileName);
            //
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            if (File.Exists(originsFileName)) File.Delete(originsFileName);
            //
            JobStatus jobStatus = RunOnWrittenInputs(request, workDirectory, inFileName, "BREP_COMPOUND", brepFileName);
            cancelled = jobStatus == JobStatus.Killed;
            error = jobStatus == JobStatus.OK ? null : "The command BREP_COMPOUND ended with the status " + jobStatus + ".";
            return jobStatus == JobStatus.OK ? new string[] { brepFileName } : null;
        }
        // As ExportCADGeometryPartAsStep: geometry.brep saved as the STEP file, which is the product and no output
        private string[] RunSaveAsStep(CadOperationRequest request, string workDirectory, out string error,
                                       out bool cancelled)
        {
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            string fileName = request.GetParameter(CadOperationRequest.TargetFileKey).Text;
            //
            if (File.Exists(brepFileName)) File.Delete(brepFileName);
            if (File.Exists(fileName)) File.Delete(fileName);
            //
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            //
            string argument = "SAVE_BREP_AS_STEP " +
                              "\"" + brepFileName.ToUTF8() + "\" " +
                              "\"" + fileName.ToUTF8() + "\"";
            JobStatus jobStatus = RunJob(request.JobName, argument, workDirectory);
            cancelled = jobStatus == JobStatus.Killed;
            error = jobStatus == JobStatus.OK ? null : "The command SAVE_BREP_AS_STEP ended with the status " + jobStatus +
                                                       " for part '" + request.JobName + "'.";
            return jobStatus == JobStatus.OK ? new string[0] : null;
        }
        // As ExportCADGeometryPartsAsAssembly: the texts written to <random>_000k.brep and the assembly written to the
        // target file. A STEP file is the product and no output; the text of a brep file is the output, which the
        // caller writes to the file again
        private string[] RunAssembly(CadOperationRequest request, string workDirectory, out string error,
                                     out bool cancelled)
        {
            bool step = request.Kind == CadOperationKindEnum.StepAssembly;
            string command = step ? "STEP_ASSEMBLY" : "BREP_ASSEMBLY";
            string inFileName = Tools.GetNonExistentRandomFileName(workDirectory);
            string fileName = request.GetParameter(CadOperationRequest.TargetFileKey).Text;
            //
            if (File.Exists(fileName)) File.Delete(fileName);
            //
            JobStatus jobStatus = RunOnWrittenInputs(request, workDirectory, inFileName, command, fileName);
            cancelled = jobStatus == JobStatus.Killed;
            if (jobStatus != JobStatus.OK)
            {
                error = "The command " + command + " ended with the status " + jobStatus + ".";
                return null;
            }
            error = null;
            return step || !File.Exists(fileName) ? new string[0] : new string[] { fileName };
        }
        private JobStatus RunOnWrittenInputs(CadOperationRequest request, string workDirectory, string inFileName,
                                             string command, string outputFileName)
        {
            string[] inFileNames = new string[request.Inputs.Count];
            for (int i = 0; i < inFileNames.Length; i++)
                inFileNames[i] = inFileName + "_" + (i + 1).ToString().PadLeft(4, '0') + ".brep";
            //
            for (int i = 0; i < inFileNames.Length; i++) File.WriteAllText(inFileNames[i], request.Inputs[i].BrepText);
            //
            string argument = command;
            for (int i = 0; i < inFileNames.Length; i++) argument += " \"" + inFileNames[i].ToUTF8() + "\"";
            argument += " \"" + outputFileName.ToUTF8() + "\"";
            //
            JobStatus jobStatus = RunJob(request.JobName, argument, workDirectory);
            //
            for (int i = 0; i < inFileNames.Length; i++)
            {
                if (File.Exists(inFileNames[i])) File.Delete(inFileNames[i]);
            }
            return jobStatus;
        }
        // As UpdateGeometryPartMassProperties: the text written to geometry.brep, no command
        private string[] WriteImportInput(CadOperationRequest request, string workDirectory, out string error,
                                          out bool cancelled)
        {
            string brepFileName = Path.Combine(workDirectory, Globals.BrepFileName);
            File.WriteAllText(brepFileName, request.Inputs[0].BrepText);
            error = null;
            cancelled = false;
            return new string[] { brepFileName };
        }
    }
}
