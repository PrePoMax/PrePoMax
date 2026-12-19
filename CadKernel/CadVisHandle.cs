// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Runtime.InteropServices;

namespace CadKernel
{
    // Owns a cadn_vis of the library and releases it with cadn_vis_release
    public sealed class CadVisHandle : SafeHandle
    {
        // Properties                                                                                                               
        public override bool IsInvalid { get { return handle == IntPtr.Zero; } }


        // Constructors                                                                                                             
        public CadVisHandle()
            : base(IntPtr.Zero, true)
        {
        }


        // Methods                                                                                                                  
        protected override bool ReleaseHandle()
        {
            if (CadNativeLibrary.IsFaulted) return true;
            return CadNativeMethods.cadn_vis_release(handle) == CadNativeMethods.CADN_OK;
        }
    }
}
