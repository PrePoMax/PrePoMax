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

namespace CaeMesh
{
    /// <summary>
    /// Maps a four-sided patch with a two-interval difference between one pair of opposite sides.
    /// Two fine intervals close into a quad between interior rows. Its opposite corners carry the
    /// three- and five-valent nodes, and every other interior node remains four-valent.
    /// </summary>
    internal static class SubmapPatchTransition
    {
        // Variables                                                                                                                
        private const double MinCornerSine = 0.57;
        private const double TargetCornerSine = 0.72;
        private const int NumOfSmoothings = 12;


        // Static methods                                                                                                           
        internal static bool TryMap(double[][] perimeter, int[] counts, out double[][] inner, out int[][] cells)
        {
            return TryMap(perimeter, counts, -1, out inner, out cells);
        }
        /// <summary>
        /// The band at row zero touches the fine side. The transition needs a regular band on either side.
        /// Use a negative index to try several interior rows.
        /// </summary>
        internal static bool TryMap(double[][] perimeter, int[] counts, int transitionRow, out double[][] inner,
                                    out int[][] cells)
        {
            inner = null;
            cells = null;
            if (perimeter == null || counts == null || counts.Length != 4) return false;
            //
            int fineSide = -1;
            int[] offsets = new int[4];
            long count = 0;
            for (int i = 0; i < 4; i++)
            {
                if (counts[i] <= 0 || count > int.MaxValue) return false;
                offsets[i] = (int)count;
                count += counts[i];
                if ((long)counts[i] - counts[(i + 2) % 4] == 2) fineSide = i;
            }
            if (count != perimeter.Length || fineSide < 0) return false;
            int rightSide = (fineSide + 1) % 4;
            int coarseSide = (fineSide + 2) % 4;
            int leftSide = (fineSide + 3) % 4;
            int coarseCount = counts[coarseSide];
            int layers = counts[rightSide];
            if (coarseCount < 2 || layers < 3 || counts[leftSide] != layers || transitionRow == 0 || transitionRow >= layers - 1 ||
                ((long)coarseCount + 2) * layers > int.MaxValue - count) return false;
            foreach (double[] point in perimeter)
            {
                if (point == null || point.Length != 2 || double.IsNaN(point[0]) || double.IsNaN(point[1]) ||
                    double.IsInfinity(point[0]) || double.IsInfinity(point[1])) return false;
            }
            double area = ThreeBlockMapping.GetSignedArea(perimeter, perimeter.Length);
            if (!(Math.Abs(area) > 0) || double.IsInfinity(area)) return false;
            double orientation = area < 0 ? -1 : 1;
            //
            int[] fine = GetSide(offsets[fineSide], counts[fineSide], perimeter.Length, false);
            int[] right = GetSide(offsets[rightSide], layers, perimeter.Length, false);
            int[] coarse = GetSide(offsets[coarseSide], coarseCount, perimeter.Length, true);
            int[] left = GetSide(offsets[leftSide], layers, perimeter.Length, true);
            //
            // Try the middle first, then positions away from poorly shaped parts of the perimeter.
            // Large patches retain a single initial layout before the quality check and smoothing.
            bool large = (long)coarseCount * layers > 8000;
            int[] columns = GetTrialStations(coarseCount, large);
            int[] rows = transitionRow < 0 ? GetTrialStations(layers - 1, large) : new int[] { transitionRow };
            double best = double.NegativeInfinity;
            double[][] keptPoints = null;
            int[][] keptCells = null;
            foreach (int row in rows)
            {
                foreach (int column in columns)
                {
                    GetTrial(perimeter, fine, right, coarse, left, row, column, out double[][] trial, out int[][] quads);
                    double quality = QuadSmoothing.GetMinScaledJacobian(trial, quads, orientation);
                    if (!(quality > best + 1E-8)) continue;
                    best = quality;
                    keptPoints = trial;
                    keptCells = quads;
                }
            }
            if (keptPoints == null || best <= 0) return false;
            //
            int[] free = new int[keptPoints.Length - perimeter.Length];
            for (int i = 0; i < free.Length; i++) free[i] = perimeter.Length + i;
            double smoothed = QuadSmoothing.SmoothRegion(keptPoints, keptCells, free, orientation, NumOfSmoothings,
                                                         TargetCornerSine);
            if (!(smoothed >= MinCornerSine)) return false;
            inner = new double[free.Length][];
            Array.Copy(keptPoints, perimeter.Length, inner, 0, inner.Length);
            cells = keptCells;
            return true;
        }
        private static int[] GetSide(int first, int count, int perimeterCount, bool reverse)
        {
            int[] side = new int[count + 1];
            for (int i = 0; i <= count; i++)
                side[reverse ? count - i : i] = (int)(((long)first + i) % perimeterCount);
            return side;
        }
        private static int[] GetTrialStations(int intervals, bool large)
        {
            int middle = intervals / 2;
            if (large || intervals <= 2) return new int[] { middle };
            int first = Math.Max(1, intervals / 3);
            int last = intervals - first;
            if (first == middle) return new int[] { middle, last };
            if (last == middle) return new int[] { middle, first };
            return new int[] { middle, first, last };
        }
        private static void GetTrial(double[][] perimeter, int[] fine, int[] right, int[] coarse, int[] left,
                                     int row, int column, out double[][] points, out int[][] quads)
        {
            List<double[]> allPoints = new List<double[]>(perimeter);
            List<int[]> allQuads = new List<int[]>();
            int layers = left.Length - 1;
            int fineCount = fine.Length - 1;
            int coarseCount = coarse.Length - 1;
            int[] above = fine;
            double centre = (double)column / coarseCount;
            double shoulder = 0.64 / coarseCount;
            for (int j = 1; j <= layers; j++)
            {
                int count = j <= row ? fineCount : coarseCount;
                int[] below = j == layers ? coarse : new int[count + 1];
                if (j < layers)
                {
                    below[0] = left[j];
                    below[count] = right[j];
                    for (int i = 1; i < count; i++)
                    {
                        double u = (double)i / count;
                        double v = (double)j / layers;
                        if (j <= row)
                        {
                            double target;
                            if (i <= column) target = (centre - shoulder) * i / column;
                            else if (i == column + 1) target = centre;
                            else target = centre + shoulder +
                                          (1 - centre - shoulder) * (i - column - 2) / (coarseCount - column);
                            double share = (double)j / row;
                            u += share * (target - u);
                            if (j == row && i == column + 1) v -= 0.48 / layers;
                        }
                        below[i] = allPoints.Count;
                        allPoints.Add(Interpolate(perimeter, fine, right, coarse, left, u, v));
                    }
                }
                //
                for (int i = 0; i < count; i++)
                {
                    int k = i;
                    if (j == row + 1 && i >= column)
                    {
                        if (i == column) allQuads.Add(new int[] { above[i], above[i + 1], above[i + 2], below[i] });
                        k += 2;
                    }
                    allQuads.Add(new int[] { above[k], above[k + 1], below[i + 1], below[i] });
                }
                above = below;
            }
            points = allPoints.ToArray();
            quads = allQuads.ToArray();
        }
        private static double[] Interpolate(double[][] perimeter, int[] fine, int[] right, int[] coarse, int[] left,
                                            double u, double v)
        {
            double[] bottom = GetPoint(perimeter, fine, u);
            double[] top = GetPoint(perimeter, coarse, u);
            double[] a = GetPoint(perimeter, left, v);
            double[] b = GetPoint(perimeter, right, v);
            double[] point = new double[2];
            for (int d = 0; d < 2; d++)
            {
                double corners = (1 - v) * ((1 - u) * perimeter[fine[0]][d] + u * perimeter[fine[fine.Length - 1]][d]) +
                                 v * ((1 - u) * perimeter[coarse[0]][d] + u * perimeter[coarse[coarse.Length - 1]][d]);
                point[d] = (1 - v) * bottom[d] + v * top[d] + (1 - u) * a[d] + u * b[d] - corners;
            }
            return point;
        }
        private static double[] GetPoint(double[][] perimeter, int[] side, double share)
        {
            double position = share * (side.Length - 1);
            int i = Math.Min((int)position, side.Length - 2);
            double t = position - i;
            double[] a = perimeter[side[i]];
            double[] b = perimeter[side[i + 1]];
            return new double[] { (1 - t) * a[0] + t * b[0], (1 - t) * a[1] + t * b[1] };
        }
    }
}

