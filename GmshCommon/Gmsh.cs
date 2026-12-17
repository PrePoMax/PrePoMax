// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace GmshCommon
{
    public partial class Gmsh
    {
        // Methods                                                                                                                  
        public static void Initialize()
        {
            int ierr;
            GmshNativeMethods.gmshInitialize(0, IntPtr.Zero, 1, 0, out ierr);
            GmshMarshal.Check(ierr);
        }
        public static int IsInitialized()
        {
            int ierr;
            int result = GmshNativeMethods.gmshIsInitialized(out ierr);
            GmshMarshal.Check(ierr);
            return result;
        }
        public static void FinalizeAll()
        {
            int ierr;
            GmshNativeMethods.gmshFinalize(out ierr);
            GmshMarshal.Check(ierr);
        }
        public static void Open(string filepath)
        {
            int ierr;
            GmshNativeMethods.gmshOpen(GmshMarshal.ToNative(filepath), out ierr);
            GmshMarshal.Check(ierr);
        }
        public static void Merge(string filepath)
        {
            int ierr;
            GmshNativeMethods.gmshMerge(GmshMarshal.ToNative(filepath), out ierr);
            GmshMarshal.Check(ierr);
        }
        public static void Write(string filepath)
        {
            int ierr;
            GmshNativeMethods.gmshWrite(GmshMarshal.ToNative(filepath), out ierr);
            GmshMarshal.Check(ierr);
        }
        public static void Clear()
        {
            int ierr;
            GmshNativeMethods.gmshClear(out ierr);
            GmshMarshal.Check(ierr);
        }
    }
}
