// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using CaeGlobals;

namespace CaeMesh.Sweep
{
    /// <summary>
    /// The structured grid of a flat sweep wall, laid by transfinite interpolation between its four sides as the mesher
    /// lays it. Where the sides turn round a corner of 270 degrees between them, as at the notch a sweep ends in, the
    /// grid leaves the wall and folds, whatever the size of the elements, and every element of the sweep standing on the
    /// fold is inverted.
    /// </summary>
    public static class SweepWallGrid
    {
        // Variables                                                                                                                
        private const int _numOfDivisions = 24;
        private const double _areaTolerance = 1E-3;


        // Methods                                                                                                                  
        /// <summary>
        /// Whether the grid between the four sides folds. The sides are polylines: the source and the target side run
        /// the same way, the first side joins their starts and the second side their ends, both from the source.
        /// </summary>
        public static bool IsFolded(Vec3D[] sourceSide, Vec3D[] targetSide, Vec3D[] firstSide, Vec3D[] secondSide)
        {
            int n = _numOfDivisions;
            Vec3D[] source = Divide(sourceSide);
            Vec3D[] target = Divide(targetSide);
            Vec3D[] first = Divide(firstSide);
            Vec3D[] second = Divide(secondSide);
            Vec3D[,] grid = new Vec3D[n + 1, n + 1];
            for (int i = 0; i <= n; i++)
            {
                double u = (double)i / n;
                for (int j = 0; j <= n; j++)
                {
                    double v = (double)j / n;
                    grid[i, j] = (1 - v) * source[i] + v * target[i] + (1 - u) * first[j] + u * second[j] -
                                 ((1 - u) * (1 - v)) * source[0] - (u * (1 - v)) * source[n] -
                                 ((1 - u) * v) * target[0] - (u * v) * target[n];
                }
            }
            // The areas of the quadrilaterals add up to the area inside the four sides, however the grid lies
            Vec3D[,] areas = new Vec3D[n, n];
            Vec3D wallArea = new Vec3D();
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    areas[i, j] = 0.5 * Vec3D.CrossProduct(grid[i + 1, j + 1] - grid[i, j], grid[i, j + 1] - grid[i + 1, j]);
                    wallArea += areas[i, j];
                }
            }
            double tolerance = _areaTolerance * wallArea.Len2 / (n * n);
            foreach (var area in areas)
            {
                if (Vec3D.DotProduct(area, wallArea) < -tolerance) return true;
            }
            return false;
        }
        /// <summary>
        /// Points at equal distances along a polyline, its two ends included.
        /// </summary>
        private static Vec3D[] Divide(Vec3D[] polyline)
        {
            double[] lengths = new double[polyline.Length];
            for (int i = 1; i < polyline.Length; i++) lengths[i] = lengths[i - 1] + (polyline[i] - polyline[i - 1]).Len;
            //
            int segment = 1;
            Vec3D[] points = new Vec3D[_numOfDivisions + 1];
            for (int i = 0; i <= _numOfDivisions; i++)
            {
                double length = lengths[lengths.Length - 1] * i / _numOfDivisions;
                while (segment < polyline.Length - 1 && lengths[segment] < length) segment++;
                double segmentLength = lengths[segment] - lengths[segment - 1];
                double t = segmentLength > 0 ? Math.Min(1, (length - lengths[segment - 1]) / segmentLength) : 0;
                points[i] = (1 - t) * polyline[segment - 1] + t * polyline[segment];
            }
            return points;
        }
    }
}
