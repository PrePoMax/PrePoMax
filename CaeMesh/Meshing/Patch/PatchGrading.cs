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
    /// Evens the pitch of a planar quad mesh near abrupt changes of cell area and runs of thin cells.
    /// The area ratio is the ratio of mean depths measured from a common edge, independent of its length.
    /// </summary>
    internal static class PatchGrading
    {
        // Static methods                                                                                                           
        internal static bool Improve(double[][] points, int[][] cells, int fixedCount, List<int>[] incident, double orientation,
                                     double[][] tangent)
        {
            if (cells.Length == 0) return false;
            double floor = QuadSmoothing.GetMinScaledJacobian(points, cells, orientation);
            if (!(floor > 0) || !PatchLineSmoothing.GetBends(points.Length, cells, fixedCount, incident, false, out var bends))
                return false;
            var owners = new Dictionary<(int, int), int>();
            var pairs = new List<(int A, int B)>();
            double[] areas = new double[cells.Length];
            for (int q = 0; q < cells.Length; q++)
            {
                int[] cell = cells[q];
                areas[q] = Area(points, cell);
                for (int k = 0; k < 4; k++)
                {
                    int a = cell[k], b = cell[(k + 1) % 4];
                    var edge = (Math.Min(a, b), Math.Max(a, b));
                    if (owners.TryGetValue(edge, out int other)) pairs.Add((other, q));
                    else owners.Add(edge, q);
                }
            }
            double[] sorted = (double[])areas.Clone();
            Array.Sort(sorted);
            double pitch = Math.Sqrt(sorted[sorted.Length / 2]);
            var active = new HashSet<int>();
            var before = Measure(points, cells, pairs, areas, pitch, active);
            if (active.Count == 0) return false;
            for (int layer = 0; layer < 4; layer++)
            {
                foreach (int i in new List<int>(active))
                {
                    foreach (int q in incident[i])
                    {
                        int[] cell = cells[q];
                        int k = Array.IndexOf(cell, i);
                        active.Add(cell[(k + 1) % 4]);
                        active.Add(cell[(k + 3) % 4]);
                    }
                }
            }
            // Keep the middle of a two-row sweep on its radial line, including the tangent stations.
            foreach (var bend in bends)
            {
                if (bend.A < fixedCount && bend.C < fixedCount && tangent[bend.A] == null && tangent[bend.C] == null)
                    active.Remove(bend.B);
            }
            active.RemoveWhere(i => i < fixedCount ? tangent[i] == null : incident[i].Count != 4);
            if (active.Count == 0) return false;
            //
            double[][] trial = QuadSmoothing.CopyPoints(points);
            double[] dx = new double[points.Length], dy = new double[points.Length], scale = new double[points.Length];
            double[] pressure = new double[cells.Length];
            for (int pass = 0; pass < 280; pass++)
            {
                Array.Clear(dx, 0, dx.Length);
                Array.Clear(dy, 0, dy.Length);
                Array.Clear(scale, 0, scale.Length);
                Array.Clear(pressure, 0, pressure.Length);
                // Gradient of the squared log area ratio. Opposite signs on a pair move the common
                // edge towards the larger cell. Angle terms keep rows straight as the spacing changes.
                foreach (var pair in pairs)
                {
                    double change = 2 * Math.Log(areas[pair.A] / areas[pair.B]);
                    pressure[pair.A] += change;
                    pressure[pair.B] -= change;
                }
                foreach (var bend in bends)
                    PatchLineSmoothing.Correct(trial, bend.A, bend.B, bend.C, true, 4, true, dx, dy, scale);
                for (int q = 0; q < cells.Length; q++)
                {
                    int[] cell = cells[q];
                    double factor = orientation * 0.5 * pressure[q] / areas[q];
                    for (int k = 0; k < 4; k++)
                    {
                        int a = cell[(k + 1) % 4], b = cell[k], c = cell[(k + 3) % 4];
                        dx[b] += factor * (trial[a][1] - trial[c][1]);
                        dy[b] -= factor * (trial[a][0] - trial[c][0]);
                        scale[b] += 2 / areas[q];
                        double weight = b < fixedCount && incident[b].Count == 2 ? 9 : 0.5;
                        PatchLineSmoothing.Correct(trial, a, b, c, false, weight, true, dx, dy, scale);
                    }
                }
                foreach (int i in active)
                {
                    if (i < fixedCount)
                    {
                        double[] t = tangent[i];
                        double along = dx[i] * t[0] + dy[i] * t[1];
                        dx[i] = along * t[0];
                        dy[i] = along * t[1];
                    }
                    trial[i][0] -= 0.16 * dx[i] / scale[i];
                    trial[i][1] -= 0.16 * dy[i] / scale[i];
                }
                for (int q = 0; q < cells.Length; q++)
                {
                    areas[q] = Area(trial, cells[q]);
                    if (!(areas[q] > 0) || double.IsInfinity(areas[q])) return false;
                }
            }
            var after = Measure(trial, cells, pairs, areas, pitch, null);
            double quality = QuadSmoothing.GetMinScaledJacobian(trial, cells, orientation);
            if (!(quality >= floor && after.Jump <= before.Jump && after.Thin <= before.Thin &&
                  after.Score < before.Score)) return false;
            // A smoother distribution of areas must not introduce extra sharp turns or increase
            // the worst bend and spacing jump beyond the limits used by line smoothing.
            var oldLines = MeasureLines(points, bends);
            var newLines = MeasureLines(trial, bends);
            if (newLines.Sharp > oldLines.Sharp || newLines.Cosine < oldLines.Cosine ||
                newLines.Ratio > oldLines.Ratio) return false;
            foreach (int i in active) points[i] = trial[i];
            return true;
        }
        private static (int Sharp, double Cosine, double Ratio) MeasureLines(double[][] points,
            List<(int A, int B, int C)> bends)
        {
            double minimum = Math.Cos(Math.PI / 10);
            double cosine = minimum, ratio = 1;
            int sharp = 0;
            foreach (var bend in bends)
            {
                var line = PatchLineSmoothing.LineLimits(points, bend);
                if (line.Cosine < minimum) sharp++;
                cosine = Math.Min(cosine, line.Cosine);
                ratio = Math.Max(ratio, line.Ratio);
            }
            return (sharp, cosine, ratio);
        }
        internal static double Area(double[][] points, int[] cell)
        {
            double[] a = points[cell[0]], b = points[cell[1]], c = points[cell[2]], d = points[cell[3]];
            return Math.Abs((a[0] - c[0]) * (b[1] - d[1]) - (a[1] - c[1]) * (b[0] - d[0])) * 0.5;
        }
        private static (double Jump, int Thin, double Score) Measure(double[][] points, int[][] cells,
            List<(int A, int B)> pairs, double[] areas, double pitch, HashSet<int> active)
        {
            double peak = 1, score = 0;
            int thin = 0;
            foreach (var pair in pairs)
            {
                double a = areas[pair.A], b = areas[pair.B];
                double ratio = Math.Max(a, b) / Math.Min(a, b);
                peak = Math.Max(peak, ratio);
                double excess = Math.Max(0, Math.Log(ratio / 1.5));
                score += excess * excess;
                if (ratio > 1.9)
                {
                    active?.UnionWith(cells[pair.A]);
                    active?.UnionWith(cells[pair.B]);
                }
            }
            // A band of narrow cells can have unit area ratios throughout. Compare its mean
            // thickness to the median pitch, excluding small but equiaxed cells around bores.
            for (int q = 0; q < cells.Length; q++)
            {
                int[] cell = cells[q];
                double longest = 0;
                for (int k = 0; k < 4; k++)
                    longest = Math.Max(longest, PatchPiece.GetDistance(points[cell[k]], points[cell[(k + 1) % 4]]));
                double limit = Math.Min(0.65 * pitch, longest / 1.8);
                double depth = areas[q] / longest;
                if (depth >= limit) continue;
                thin++;
                double excess = Math.Log(limit / depth);
                score += excess * excess;
                active?.UnionWith(cell);
            }
            return (peak, thin, score);
        }
    }
}
