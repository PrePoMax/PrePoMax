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
    // A call into cadNative that failed, with its status and the text of the last error of the library
    public class CadKernelException : Exception
    {
        // Variables                                                                                                                
        private readonly CadStatusEnum _status;


        // Properties                                                                                                               
        public CadStatusEnum Status { get { return _status; } }


        // Constructors                                                                                                             
        public CadKernelException(CadStatusEnum status, string message)
            : base(message)
        {
            _status = status;
        }
        public CadKernelException(CadStatusEnum status, string message, Exception innerException)
            : base(message, innerException)
        {
            _status = status;
        }
    }
}
