// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;
using System.Linq;

namespace CaeMesh
{
    public static partial class GmshBoundaryRows
    {
        // Variables                                                                                                                 
        private const double TriangleCost = 0.3;
        private const double MinMeanCorner = 0.8;
        private const double GoodCorner = 0.6;
        private const double MaxOtherCostShare = 0.6;


        // Methods                                                                                                                   
        /// <summary>
        /// How poor the mesh of the face is, the squares of what its elements fall short of a good one summed, a triangle at
        /// TriangleCost at least, and the lines of the mesh that cross the face from one node of its edges to another.
        /// False for a face without a mesh that can be read.
        /// </summary>
        internal static bool TryReadWalls(int surfaceId, out double cost, out List<(IntPtr First, IntPtr Second)> crossings)
        {
            cost = 0;
            crossings = null;
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return false;
            HashSet<(int, int)> visited = new HashSet<(int, int)>();
            crossings = new List<(IntPtr First, IntPtr Second)>();
            foreach (int[] element in face.Elements)
            {
                double shortfall = QuadCornerRaiser.GetShortfall(face.Xyz, face.Normals, element, face.Orientation);
                cost += element.Length == 3 ? Math.Max(TriangleCost, shortfall * shortfall) : shortfall * shortfall;
                for (int k = 0; k < element.Length; k++)
                {
                    int a = Math.Min(element[k], element[(k + 1) % element.Length]);
                    int b = Math.Max(element[k], element[(k + 1) % element.Length]);
                    if (b >= face.NumOfFixedNodes || visited.Add((a, b))) continue;
                    crossings.Add((face.NodeTags[a], face.NodeTags[b]));
                }
            }
            return true;
        }
        /// <summary>
        /// Whether the mesh of the face is sheared throughout, with the mean of the worst corners of its elements, which is
        /// then below MinMeanCorner.
        /// </summary>
        internal static bool IsSheared(int surfaceId, out double mean)
        {
            mean = 1;
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return false;
            mean = GetMeanCorner(face, out _);
            return mean < MinMeanCorner;
        }
        /// <summary>
        /// Lays a sheared face once more by the given mesher and puts its mesh back unless the new one is much the better
        /// one of the two by what the elements of either fall short of good ones, with a higher mean of the worst corners
        /// and a worst corner that is no lower, or good. Returns whether the face has its mesh back.
        /// </summary>
        internal static bool KeepUnlessBetter(int surfaceId, Action mesh)
        {
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _) ||
                !TryReadWalls(surfaceId, out double cost, out _)) return true;
            bool better = false;
            try
            {
                mesh();
                better = TryReadWalls(surfaceId, out double otherCost, out _) && otherCost < MaxOtherCostShare * cost &&
                         TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace other, out _) &&
                         GetMeanCorner(other, out double otherCorner) > GetMeanCorner(face, out double corner) &&
                         otherCorner >= Math.Min(corner, GoodCorner);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { }
            finally
            {
                if (!better) Write(face, face.Elements, face.Xyz, face.Uv, true);
            }
            return !better;
        }
        private static double GetMeanCorner(RowFace face, out double worst)
        {
            double[] corners = face.Elements.Select(element => QuadCornerRaiser.GetCorner(face.Xyz, face.Normals, element,
                                                                                          face.Orientation)).ToArray();
            worst = corners.Min();
            return corners.Average();
        }
    }
}
