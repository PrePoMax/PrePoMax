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
        public class Option
        {
            // Methods                                                                                                              
            public static void SetNumber(string parameter, double value)
            {
                int ierr;
                GmshNativeMethods.gmshOptionSetNumber(GmshMarshal.ToNative(parameter), value, out ierr);
                GmshMarshal.Check(ierr);
            }
            public static double GetNumber(string parameter)
            {
                int ierr;
                double value;
                GmshNativeMethods.gmshOptionGetNumber(GmshMarshal.ToNative(parameter), out value, out ierr);
                GmshMarshal.Check(ierr);
                return value;
            }
            public static void SetString(string parameter, string value)
            {
                int ierr;
                GmshNativeMethods.gmshOptionSetString(GmshMarshal.ToNative(parameter), GmshMarshal.ToNative(value),
                                                      out ierr);
                GmshMarshal.Check(ierr);
            }
            public static string GetString(string parameter)
            {
                int ierr;
                IntPtr value;
                GmshNativeMethods.gmshOptionGetString(GmshMarshal.ToNative(parameter), out value, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    return GmshMarshal.ToManaged(value);
                }
                finally
                {
                    GmshMarshal.Free(value);
                }
            }
        }
    }
}
