// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Runtime.ExceptionServices;

namespace CadKernel
{
    // Passes the progress of a long call to a managed handler that returns true to cancel. The native delegate is kept
    // here for the whole call, and an exception of the handler cancels the call and is thrown again after it, since
    // it must not cross the native frames
    internal class CadProgress
    {
        // Variables                                                                                                                
        private readonly Func<CadStageEnum, long, long, bool> _handler;
        private readonly CadNativeMethods.ProgressCallback _callback;
        private ExceptionDispatchInfo _exception;


        // Properties                                                                                                               
        public CadNativeMethods.ProgressCallback Callback { get { return _callback; } }


        // Constructor                                                                                                              
        public CadProgress(Func<CadStageEnum, long, long, bool> handler)
        {
            _handler = handler;
            _callback = handler == null ? null : new CadNativeMethods.ProgressCallback(OnProgress);
        }


        // Methods                                                                                                                  
        private int OnProgress(IntPtr userData, int stage, long done, long total)
        {
            if (_exception != null) return 1;
            try
            {
                return _handler((CadStageEnum)stage, done, total) ? 1 : 0;
            }
            catch (Exception ex)
            {
                _exception = ExceptionDispatchInfo.Capture(ex);
                return 1;
            }
        }
        // After the call: the exception of the handler comes first, then the status of the call
        public void Check(int status)
        {
            GC.KeepAlive(_callback);
            if (_exception != null) _exception.Throw();
            CadMarshal.Check(status);
        }
    }
}
