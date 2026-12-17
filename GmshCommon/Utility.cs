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
    public class Utility
    {
        // Methods                                                                                                                  
        public static double[] GetCentroid(IntPtr elementTag)
        {
            IntPtr[] nodeTags;
            int elementType;
            int dim;
            int tag;
            Gmsh.Model.Mesh.GetElement(elementTag, out elementType, out nodeTags, out dim, out tag);
            //
            double x = 0;
            double y = 0;
            double z = 0;
            for (int i = 0; i < nodeTags.Length; ++i)
            {
                double[] coord = GetNodeCoordinates(nodeTags[i]);
                x += coord[0];
                y += coord[1];
                z += coord[2];
            }
            x /= nodeTags.Length;
            y /= nodeTags.Length;
            z /= nodeTags.Length;
            //
            return new double[] { x, y, z };
        }
        private static double[] GetNodeCoordinates(IntPtr nodeTag)
        {
            int ierr;
            int dim;
            int tag;
            IntPtr coord;
            IntPtr coordCount;
            IntPtr parametricCoord;
            IntPtr parametricCoordCount;
            GmshNativeMethods.gmshModelMeshGetNode(nodeTag, out coord, out coordCount, out parametricCoord,
                                                   out parametricCoordCount, out dim, out tag, out ierr);
            try
            {
                GmshMarshal.Check(ierr);
                return GmshMarshal.ToDoubleArray(coord, coordCount);
            }
            finally
            {
                GmshMarshal.Free(coord);
                GmshMarshal.Free(parametricCoord);
            }
        }
    }
}
