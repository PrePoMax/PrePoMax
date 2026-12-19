// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace CadKernel
{
    // The files of the geometry kernel worker's command CAD_OPERATION: the request "PMXCADRQ" C# writes and the result
    // "PMXCADOP" the worker writes, both written and read by cadNative so that each format has one implementation. The
    // functions are not in this build of cadNative: IsAvailable is false and the operations run through the processes
    public static class CadOperationPackage
    {
        // Variables                                                                                                                
        private const string WriteRequestFunctionName = "cadn_operation_request_write";
        private const string ReadResultFunctionName = "cadn_operation_result_read";


        // Properties                                                                                                               
        public static bool IsAvailable
        {
            get
            {
                return CadNativeLibrary.HasExport(WriteRequestFunctionName) &&
                       CadNativeLibrary.HasExport(ReadResultFunctionName);
            }
        }


        // Methods                                                                                                                  
        public static void WriteRequest(CadOperationRequest request, string fileName)
        {
            if (request == null) throw new ArgumentNullException(nameof(request));
            throw new CadKernelException(CadStatusEnum.NotImplemented, "The geometry kernel library cannot write an " +
                                         "operation request: " + WriteRequestFunctionName + " is missing.");
        }
        public static CadOperationResult ReadResult(string fileName)
        {
            throw new CadKernelException(CadStatusEnum.NotImplemented, "The geometry kernel library cannot read an " +
                                         "operation result: " + ReadResultFunctionName + " is missing.");
        }
    }
}
