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
        public class Logger
        {
            // Methods                                                                                                              
            public static void Write(string message, string level)
            {
                int ierr;
                GmshNativeMethods.gmshLoggerWrite(GmshMarshal.ToNative(message), GmshMarshal.ToNative(level), out ierr);
                GmshMarshal.Check(ierr);
            }
            public static void Start()
            {
                int ierr;
                GmshNativeMethods.gmshLoggerStart(out ierr);
                GmshMarshal.Check(ierr);
            }
            public static string[] Get()
            {
                int ierr;
                IntPtr log;
                IntPtr logCount;
                GmshNativeMethods.gmshLoggerGet(out log, out logCount, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    return GmshMarshal.ToStringArray(log, logCount);
                }
                finally
                {
                    GmshMarshal.Free(log, logCount);
                }
            }
            public static void Stop()
            {
                int ierr;
                GmshNativeMethods.gmshLoggerStop(out ierr);
                GmshMarshal.Check(ierr);
            }
            public static string GetLastError()
            {
                int ierr;
                IntPtr error;
                GmshNativeMethods.gmshLoggerGetLastError(out error, out ierr);
                try
                {
                    if (ierr != 0) throw new GmshException("Could not get last error");
                    return GmshMarshal.ToManaged(error);
                }
                finally
                {
                    GmshMarshal.Free(error);
                }
            }
        }
    }
}
