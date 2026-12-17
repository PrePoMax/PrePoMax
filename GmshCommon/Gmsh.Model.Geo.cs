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
        public partial class Model
        {
            public class Geo
            {
                // Methods                                                                                                          
                public static void Synchronize()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelGeoSynchronize(out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static int AddVolume(int[] shellTags)
                {
                    return AddVolume(shellTags, -1);
                }
                public static int AddVolume(int[] shellTags, int tag)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelGeoAddVolume(shellTags, (IntPtr)shellTags.Length, tag,
                                                                         out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddSurfaceLoop(int[] surfaceTags)
                {
                    return AddSurfaceLoop(surfaceTags, -1);
                }
                public static int AddSurfaceLoop(int[] surfaceTags, int tag)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelGeoAddSurfaceLoop(surfaceTags, (IntPtr)surfaceTags.Length,
                                                                              tag, out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                //
                public class Mesh
                {
                }
            }
        }
    }
}
