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
    /// <summary>
    /// Finds the sides of the elements along the edges of a flat face that cross each other, as those of a hole do whose
    /// nodes were moved close to another edge. Gmsh cannot mesh such a face: it splits the crossing sides in two, again and
    /// again, also on the faces beside it.
    /// </summary>
    internal static class GmshSideCrossings
    {
        // Variables                                                                                                     
        private const double Tolerance = 1E-9;


        // Methods                                                                                                       
        public static bool Exist(GmshShellSpacingEdge[] edges)
        {
            List<(IntPtr First, IntPtr Second, double[] Start, double[] End)> sides =
                new List<(IntPtr First, IntPtr Second, double[] Start, double[] End)>();
            foreach (GmshShellSpacingEdge edge in edges)
            {
                for (int k = 1; k < edge.NumOfNodes; k++)
                    sides.Add((edge.GetNodeTag(k - 1), edge.GetNodeTag(k), edge.GetPoint(k - 1), edge.GetPoint(k)));
            }
            Func<double[], double[]> flatten = GetFrame(sides.Select(side => side.Start).ToArray());
            if (flatten == null) return false;
            var flat = sides.Select(side => (side.First, side.Second, A: flatten(side.Start), B: flatten(side.End)))
                            .OrderBy(side => Math.Min(side.A[0], side.B[0])).ToArray();
            for (int i = 0; i < flat.Length; i++)
            {
                double end = Math.Max(flat[i].A[0], flat[i].B[0]);
                for (int j = i + 1; j < flat.Length && Math.Min(flat[j].A[0], flat[j].B[0]) <= end; j++)
                {
                    if (flat[i].First == flat[j].First || flat[i].First == flat[j].Second || flat[i].Second == flat[j].First ||
                        flat[i].Second == flat[j].Second) continue;
                    if (AreApart(flat[i].A, flat[i].B, flat[j].A, flat[j].B) ||
                        AreApart(flat[j].A, flat[j].B, flat[i].A, flat[i].B)) continue;
                    return true;
                }
            }
            return false;
        }
        /// <summary>
        /// Whether both ends of the second side lie on one side of the line through the first one.
        /// </summary>
        private static bool AreApart(double[] a, double[] b, double[] c, double[] d)
        {
            double x = b[0] - a[0];
            double y = b[1] - a[1];
            double first = x * (c[1] - a[1]) - y * (c[0] - a[0]);
            double second = x * (d[1] - a[1]) - y * (d[0] - a[0]);
            double tolerance = Tolerance * (x * x + y * y);
            return first > tolerance && second > tolerance || first < -tolerance && second < -tolerance;
        }
        private static Func<double[], double[]> GetFrame(double[][] points)
        {
            if (points.Length < 3) return null;
            double[] origin = points[0];
            double[] first = points.Select(point => Subtract(point, origin))
                                   .OrderByDescending(vector => Dot(vector, vector)).First();
            double[] normal = points.Select(point => Cross(first, Subtract(point, origin)))
                                    .OrderByDescending(vector => Dot(vector, vector)).First();
            if (!(Dot(first, first) > 0) || !(Dot(normal, normal) > 0)) return null;
            double[] second = Cross(normal, first);
            double firstLength = Math.Sqrt(Dot(first, first));
            double secondLength = Math.Sqrt(Dot(second, second));
            return point =>
            {
                double[] vector = Subtract(point, origin);
                return new double[] { Dot(vector, first) / firstLength, Dot(vector, second) / secondLength };
            };
        }
        private static double[] Subtract(double[] a, double[] b)
        {
            return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        }
        private static double[] Cross(double[] a, double[] b)
        {
            return new double[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        }
        private static double Dot(double[] a, double[] b)
        {
            return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        }
    }
}
