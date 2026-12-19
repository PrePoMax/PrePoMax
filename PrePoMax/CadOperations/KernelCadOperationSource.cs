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
    // A geometry operation made by the geometry kernel worker: the request is written through cadNative, the worker runs
    // NetGenMesher.exe CAD_OPERATION <request> <result> <threads> through the job runner, and the result is read through
    // cadNative, its log written to the output window. As the import does it, an operation falls back to the processes
    // when the worker fails, its result cannot be read or this build of cadNative cannot write a request (then without
    // a message, as nothing failed); a cancel by the user does not fall back
    internal class KernelCadOperationSource : ICadOperationSource
    {
        // Variables                                                                                                                
        private const string Command = "CAD_OPERATION";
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
            try
            {
                CadOperationPackage.WriteRequest(request, requestFileName);
                string argument = Command + " \"" + requestFileName.ToUTF8() + "\" \"" + resultFileName.ToUTF8() + "\" " +
                                  Math.Max(1, Environment.ProcessorCount);
                JobStatus jobStatus = _controller.RunCadWorker(request.JobName, argument);
                if (jobStatus == JobStatus.Killed) return CadOperationResult.Failed(null, true);
                if (jobStatus != JobStatus.OK || !File.Exists(resultFileName))
                {
                    WriteFallback(request, "the geometry kernel worker ended with the status " + jobStatus);
                    return _fallbackSource.Run(request);
                }
                CadOperationResult result = CadOperationPackage.ReadResult(resultFileName);
                if (_writeOutput != null && result.Log.Length > 0)
                    _writeOutput(string.Join(Environment.NewLine, result.Log) + Environment.NewLine);
                return result;
            }
            catch (Exception ex)
            {
                WriteFallback(request, ex.Message);
                return _fallbackSource.Run(request);
            }
            finally
            {
                DeleteFile(requestFileName);
                DeleteFile(resultFileName);
            }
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
