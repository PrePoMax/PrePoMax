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
using System.Text;
using CadKernel;
using CaeGlobals;
using CaeJob;
using CaeMesh;

namespace PrePoMax
{
    // A geometry operation made by the geometry kernel worker: the request is written through cadNative, the worker runs
    // NetGenMesher.exe CAD_OPERATION <request> <result> <threads> through the job runner, and the result is read through
    // cadNative, the text the commands printed written to the output window in its order. Both files are deleted on
    // every path. As the import does it, an operation is made by the processes instead, with a message, when the request
    // cannot be written, the worker fails - a fatal fault in it included (exit code 4) - or its result cannot be read;
    // quietly when this build of cadNative has no operations. A cancel by the user and a time-out are not followed by
    // the processes, which would take as long again: they end the operation as a failed job of the processes ends it.
    // A command that fails inside a good result fails the operation as today
    internal class KernelCadOperationSource : ICadOperationSource
    {
        // Variables                                                                                                                
        private const string Command = "CAD_OPERATION";
        private const string FaultText = "a fatal fault (access violation)";
        private const int FaultExitCode = 4;
        private readonly Controller _controller;
        private readonly ICadOperationSource _fallbackSource;
        private readonly Action<string> _writeOutput;


        // Constructor                                                                                                              
        public KernelCadOperationSource(Controller controller, Action<string> writeOutput,
                                        ICadOperationSource fallbackSource)
        {
            _controller = controller;
            _writeOutput = writeOutput;
            _fallbackSource = fallbackSource;
        }


        // Methods                                                                                                                  
        public CadOperationResult Run(CadOperationRequest request)
        {
            if (!CadOperationPackage.IsAvailable) return _fallbackSource.Run(request);
            //
            string requestFileName = _controller.GetCadWorkerFileName(".pmxcadrq");
            if (requestFileName == null) return _fallbackSource.Run(request);
            string resultFileName = Path.ChangeExtension(requestFileName, ".pmxcadop");
            string fallbackReason;
            CadOperationResult result;
            try
            {
                result = RunWorker(request, requestFileName, resultFileName, out fallbackReason);
            }
            catch (Exception ex)
            {
                result = null;
                fallbackReason = ex.Message;
            }
            finally
            {
                DeleteFile(requestFileName);
                DeleteFile(requestFileName + ".tmp");
                DeleteFile(resultFileName);
                DeleteFile(resultFileName + ".tmp");
            }
            if (result != null) return result;
            //
            WriteFallback(request, fallbackReason);
            return _fallbackSource.Run(request);
        }
        // The result, or null with the reason why the processes must make the operation
        private CadOperationResult RunWorker(CadOperationRequest request, string requestFileName, string resultFileName,
                                             out string fallbackReason)
        {
            fallbackReason = null;
            DeleteFile(resultFileName);
            try
            {
                CadOperationPackage.WriteRequest(request, requestFileName, Path.GetDirectoryName(requestFileName));
            }
            catch (CadKernelException ex)
            {
                fallbackReason = "the request could not be written: " + ex.Message;
                return null;
            }
            // The processes delete the target of an export first, so a failed export leaves no old file: the worker
            // writes a STEP target itself, the caller writes a brep assembly from the output
            DeleteTargetFile(request);
            //
            string argument = Command + " \"" + requestFileName.ToUTF8() + "\" \"" + resultFileName.ToUTF8() + "\" " +
                              Math.Max(1, Environment.ProcessorCount);
            JobStatus jobStatus = _controller.RunCadWorker(request.JobName, argument);
            if (jobStatus == JobStatus.Killed || jobStatus == JobStatus.TimedOut)
                return CadOperationResult.Failed(GetFailureError(request, jobStatus), jobStatus == JobStatus.Killed);
            if (jobStatus != JobStatus.OK)
            {
                if (IsWorkerFault())
                    fallbackReason = FaultText + " in the geometry kernel ended the worker (exit code " + FaultExitCode + ")";
                else fallbackReason = "the geometry kernel worker ended with the status " + jobStatus;
                return null;
            }
            if (!File.Exists(resultFileName))
            {
                fallbackReason = "the geometry kernel worker wrote no result";
                return null;
            }
            //
            CadOperationResult result;
            try
            {
                result = CadOperationPackage.ReadResult(resultFileName);
            }
            catch (CadKernelException ex)
            {
                fallbackReason = "the result of the geometry kernel worker could not be read: " + ex.Message;
                return null;
            }
            WriteLog(result);
            if (result.Succeeded)
            {
                MarkQualified(result);
                return result;
            }
            return CadOperationResult.Failed(GetFailureError(request, JobStatus.Failed), false);
        }
        // The job runner says only that the worker failed; a fatal fault in it is told by the line it wrote to its error
        // output, which the runner keeps
        private bool IsWorkerFault()
        {
            string errorData = _controller.JobRunner.ErrorData;
            return errorData != null && errorData.Contains(FaultText);
        }
        // The error a failed job of today's processes gives: the request's own, else that of the in-place commands - the
        // transform names its kind, as NetgenMesherRunner.Transform does
        private static string GetFailureError(CadOperationRequest request, JobStatus jobStatus)
        {
            if (request.FailureError != null) return request.FailureError;
            if (request.Kind == CadOperationKindEnum.Transform && request.Transform != null)
                return "The " + request.Transform.Type.ToString().ToLower() + " transform failed for part '" +
                       request.JobName + "'.";
            string text = "The command " + CadOperationPackage.GetCommandName(request.Kind) + " ended with the status " +
                          jobStatus;
            // The commands on several parts name none
            if (request.Kind == CadOperationKindEnum.Compound || request.Kind == CadOperationKindEnum.StepAssembly ||
                request.Kind == CadOperationKindEnum.BrepAssembly) return text + ".";
            return text + " for part '" + request.JobName + "'.";
        }
        private static void DeleteTargetFile(CadOperationRequest request)
        {
            if (request.Kind != CadOperationKindEnum.SaveAsStep && request.Kind != CadOperationKindEnum.StepAssembly &&
                request.Kind != CadOperationKindEnum.BrepAssembly) return;
            CadOperationParameter target = request.GetParameter(CadOperationRequest.TargetFileKey);
            if (target != null && !string.IsNullOrEmpty(target.Text) && File.Exists(target.Text)) File.Delete(target.Text);
        }
        // The worker read every text of its result back, as it reads the texts of an import package
        private static void MarkQualified(CadOperationResult result)
        {
            foreach (CadOperationOutput output in result.Outputs)
            {
                foreach (CadPartData part in output.Parts)
                {
                    if (part.Status == CadStatusEnum.Ok && !string.IsNullOrEmpty(part.BrepText))
                        CadShapeCache.MarkQualified(part.BrepText);
                }
            }
        }
        // The text of the commands as they printed it, each piece with its own line ends, in one write
        private void WriteLog(CadOperationResult result)
        {
            if (_writeOutput == null || result.Log.Length == 0) return;
            StringBuilder sb = new StringBuilder();
            foreach (string text in result.Log) sb.Append(text);
            string log = sb.ToString();
            if (log.EndsWith("\n")) log = log.Substring(0, log.Length - 1);
            if (log.Length > 0) _writeOutput(log);
        }
        private void WriteFallback(CadOperationRequest request, string reason)
        {
            if (_writeOutput == null) return;
            _writeOutput("The geometry kernel did not make the operation " + request.Kind + " of " + request.JobName +
                         ": " + reason + "." + Environment.NewLine + "It is made by the processes instead." +
                         Environment.NewLine);
        }
        private static void DeleteFile(string fileName)
        {
            try
            {
                if (fileName != null && File.Exists(fileName)) File.Delete(fileName);
            }
            catch
            {
            }
        }
    }
}
