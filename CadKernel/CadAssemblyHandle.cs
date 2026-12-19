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
    // Owns a cadn_assembly of the library and releases it with cadn_assembly_release
    public sealed class CadAssemblyHandle : SafeHandle
    {
        // Properties                                                                                                               
        public override bool IsInvalid { get { return handle == IntPtr.Zero; } }


        // Constructors                                                                                                             
        public CadAssemblyHandle()
            : base(IntPtr.Zero, true)
        {
        }


        // Methods                                                                                                                  
        protected override bool ReleaseHandle()
        {
            if (CadNativeLibrary.IsFaulted) return true;
            return CadNativeMethods.cadn_assembly_release(handle) == CadNativeMethods.CADN_OK;
        }
    }
}
