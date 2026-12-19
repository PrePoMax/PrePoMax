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
            // An uneven split of a straight CAD edge can survive a full-face smoothing pass.
            // Test a slide along the line before relaxing the surrounding patch.
            if (before.Jump > 3)
            {
                foreach (var pair in pairs)
                {
                    if (Math.Max(areas[pair.A], areas[pair.B]) <= 3 * Math.Min(areas[pair.A], areas[pair.B])) continue;
                    foreach (int i in cells[pair.A])
                    {
                        if (i >= fixedCount || tangent[i] == null || !active.Contains(i) || Array.IndexOf(cells[pair.B], i) < 0)
                            continue;
                        BalanceEdge(points, trial, cells, incident[i], i, fixedCount, tangent[i]);
                    }
                }
                for (int q = 0; q < cells.Length; q++) areas[q] = Area(trial, cells[q]);
                var slide = Measure(trial, cells, pairs, areas, pitch, null);
                var originalLines = MeasureLines(points, bends);
                var shiftedLines = MeasureLines(trial, bends);
                if (shiftedLines.Sharp <= originalLines.Sharp && shiftedLines.Cosine >= originalLines.Cosine &&
                    shiftedLines.Ratio <= originalLines.Ratio &&
                    slide.Jump < before.Jump && slide.Thin <= before.Thin && slide.Score < before.Score &&
                    QuadSmoothing.GetMinScaledJacobian(trial, cells, orientation) >= floor)
                {
                    foreach (int i in active)
                        if (i < fixedCount) points[i] = trial[i];
                    return true;
                }
                trial = QuadSmoothing.CopyPoints(points);
                for (int q = 0; q < cells.Length; q++) areas[q] = Area(points, cells[q]);
            }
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
        private static void BalanceEdge(double[][] points, double[][] trial, int[][] cells, List<int> incident,
                                        int i, int fixedCount, double[] tangent)
        {
            double[] p = points[i];
            double low = 0, high = 0;
            foreach (int q in incident)
            {
                int[] cell = cells[q];
                int k = Array.IndexOf(cell, i);
                foreach (int j in new[] { cell[(k + 1) % 4], cell[(k + 3) % 4] })
                {
                    if (j >= fixedCount) continue;
                    double x = points[j][0] - p[0], y = points[j][1] - p[1];
                    double along = x * tangent[0] + y * tangent[1];
                    if (Math.Abs(x * tangent[1] - y * tangent[0]) > 1E-7 * Math.Abs(along)) continue;
                    low = Math.Min(low, along);
                    high = Math.Max(high, along);
                }
            }
            if (low >= 0 || high <= 0) return;
            // Move a quarter of the way to the midpoint, leaving the adjacent rows room to turn.
            double shift = (high + low) / 8;
            trial[i][0] = p[0] + shift * tangent[0];
            trial[i][1] = p[1] + shift * tangent[1];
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
        internal static double RelativeDepth(double[][] points, int[] cell, double area, double pitch)
        {
            double longest = 0;
            for (int k = 0; k < 4; k++)
                longest = Math.Max(longest, PatchPiece.GetDistance(points[cell[k]], points[cell[(k + 1) % 4]]));
            return area / longest / Math.Min(0.65 * pitch, longest / 1.8);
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
                double relative = RelativeDepth(points, cell, areas[q], pitch);
                if (relative >= 1) continue;
                thin++;
                double excess = -Math.Log(relative);
                score += excess * excess;
                active?.UnionWith(cell);
            }
            return (peak, thin, score);
        }
    }
}
