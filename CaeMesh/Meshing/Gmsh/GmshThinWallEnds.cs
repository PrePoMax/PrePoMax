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
using GmshCommon;

namespace CaeMesh
{
    /// <summary>
    /// The ends of the walls of a plane face meshed freely that is a profile of thin walls, whose mean thickness is at most
    /// MaxThicknessFactor of the elements along its edges: edges between two corners of about a right angle into the face,
    /// no longer than an element of either edge beside them. gmsh divides every edge of a recombined face into an even
    /// number of elements, and two across such an end meet the one row the wall has room for.
    /// </summary>
    internal static class GmshThinWallEnds
    {
        // Variables                                                                                                                
        private const double MaxCornerCosine = 0.5;
        private const double MaxLengthFactor = 1;
        private const double MaxThicknessFactor = 0.5;
        private const double InsideShare = 0.1;


        // Methods                                                                                                                  
        public static int[] Find(int surfaceId, Func<int, int> getCount, Func<int, double> getLength)
        {
            List<int> ends = new List<int>();
            if (!GmshQuadSurface.IsPlane(surfaceId)) return ends.ToArray();
            Gmsh.Model.GetAdjacencies(2, surfaceId, out _, out int[] ids);
            HashSet<int> edgeIds = new HashSet<int>(ids.Select(Math.Abs));
            Gmsh.Model.OCC.GetMass(2, surfaceId, out double area);
            double perimeter = edgeIds.Sum(getLength);
            if (2 * area / perimeter > MaxThicknessFactor * perimeter / edgeIds.Sum(getCount)) return ends.ToArray();
            foreach (int edgeId in edgeIds.Where(id => getCount(id) == 2))
            {
                Gmsh.Model.GetAdjacencies(1, edgeId, out _, out int[] vertexIds);
                if (vertexIds.Length != 2 || vertexIds[0] == vertexIds[1]) continue;
                int[] walls = vertexIds.Select(vertexId => GetOtherEdgeId(vertexId, edgeId, edgeIds)).ToArray();
                double length = getLength(edgeId);
                if (walls.Contains(0) || walls[0] == walls[1] ||
                    walls.Any(wall => length > MaxLengthFactor * getLength(wall) / getCount(wall))) continue;
                double[][] ways = new double[2][];
                bool square = true;
                for (int k = 0; k < 2 && square; k++)
                {
                    ways[k] = GetWay(walls[k], vertexIds[k]);
                    double[] along = GetWay(edgeId, vertexIds[k]);
                    square = ways[k] != null && along != null && Math.Abs(GetDot(ways[k], along)) <= MaxCornerCosine;
                }
                if (!square || GetDot(ways[0], ways[1]) <= MaxCornerCosine) continue;
                Gmsh.Model.GetValue(0, vertexIds[0], new double[0], out double[] a);
                Gmsh.Model.GetValue(0, vertexIds[1], new double[0], out double[] b);
                double[] inside = Enumerable.Range(0, 3).Select(d => (a[d] + b[d]) / 2 +
                                                                     InsideShare * length * (ways[0][d] + ways[1][d]) / 2).ToArray();
                if (Gmsh.Model.IsInside(2, surfaceId, inside, false) > 0) ends.Add(edgeId);
            }
            return ends.ToArray();
        }
        private static int GetOtherEdgeId(int vertexId, int edgeId, HashSet<int> edgeIds)
        {
            Gmsh.Model.GetAdjacencies(0, vertexId, out int[] ids, out _);
            int[] others = ids.Where(id => id != edgeId && edgeIds.Contains(id)).Distinct().ToArray();
            return others.Length == 1 ? others[0] : 0;
        }
        /// <summary>
        /// The unit tangent of the edge at its vertex, away from it.
        /// </summary>
        private static double[] GetWay(int edgeId, int vertexId)
        {
            Gmsh.Model.GetValue(0, vertexId, new double[0], out double[] vertex);
            Gmsh.Model.GetParametrizationBounds(1, edgeId, out double[] min, out double[] max);
            Gmsh.Model.GetValue(1, edgeId, new double[] { min[0], max[0] }, out double[] ends);
            bool first = GetDistance(vertex, ends, 0) <= GetDistance(vertex, ends, 3);
            Gmsh.Model.GetDerivative(1, edgeId, first ? min : max, out double[] way);
            double length = Math.Sqrt(GetDot(way, way));
            return length > 0 ? way.Select(value => (first ? value : -value) / length).ToArray() : null;
        }
        private static double GetDistance(double[] point, double[] points, int start)
        {
            return Math.Sqrt(Enumerable.Range(0, 3).Sum(d => Math.Pow(points[start + d] - point[d], 2)));
        }
        private static double GetDot(double[] a, double[] b)
        {
            return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        }
    }
}
