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
    /// Smooths the two continuous lines through each regular node. Angle and length changes are measured
    /// relative to the local pitch. Boundary nodes are fixed, but their inward edges can turn towards the normal.
    /// </summary>
    internal static class PatchLineSmoothing
    {
        // Static methods                                                                                                           
        internal static bool Improve(double[][] points, int[][] cells, int fixedCount, List<int>[] incident, double orientation,
                                     bool singleLoop, bool alignSweep = false, bool refineCorner = false)
        {
            double floor = QuadSmoothing.GetMinScaledJacobian(points, cells, orientation);
            // Leave well-shaped mapped grids with matched side spacing alone.
            if (!(floor > 0) || fixedCount == points.Length || floor > 0.8 && !refineCorner) return false;
            // Include regular nodes just outside the movable band so a kink cannot migrate onto the fixed row.
            if (!GetBends(points.Length, cells, refineCorner ? 0 : fixedCount, incident, singleLoop, out var bends)) return false;
            // A well-shaped corner can still leave a sharp bend just outside its tangent column.
            if (floor > 0.8 && !bends.Exists(b => LineLimits(points, b).Cosine < Math.Cos(24 * Math.PI / 180)))
                return Smooth(points, cells, fixedCount, incident, orientation, false, bends, floor, true, true);
            if (singleLoop && !bends.Exists(bend =>
            {
                double a = PatchPiece.GetDistance(points[bend.A], points[bend.B]);
                double b = PatchPiece.GetDistance(points[bend.C], points[bend.B]);
                return Math.Max(a, b) > 2.5 * Math.Min(a, b);
            })) return false;
            bool changed = Smooth(points, cells, fixedCount, incident, orientation, singleLoop, bends, floor, false);
            if (!changed || singleLoop) return changed;
            // Put more weight on the wall normals once the rows have settled. Keep the achieved
            // minimum angle quality and bound local changes in row direction and pitch independently.
            floor = QuadSmoothing.GetMinScaledJacobian(points, cells, orientation);
            Smooth(points, cells, fixedCount, incident, orientation, singleLoop, bends, floor, true, alignSweep);
            return true;
        }
        internal static bool GetBends(int nodeCount, int[][] cells, int fixedCount, List<int>[] incident, bool singleLoop,
                                      out List<(int A, int B, int C)> bends)
        {
            bends = new List<(int A, int B, int C)>();
            for (int i = fixedCount; i < nodeCount; i++)
            {
                if (incident[i].Count != 4)
                {
                    if (singleLoop) return false;
                    continue;
                }
                int[] next = new int[4];
                int[] previous = new int[4];
                for (int j = 0; j < 4; j++)
                {
                    int[] cell = cells[incident[i][j]];
                    int k = Array.IndexOf(cell, i);
                    next[j] = cell[(k + 1) % 4];
                    previous[j] = cell[(k + 3) % 4];
                }
                for (int j = 0; j < 4; j++)
                {
                    int k = Array.IndexOf(previous, next[j]);
                    if (k < 0) return false;
                    if (previous[j] < next[k]) bends.Add((previous[j], i, next[k]));
                }
            }
            return true;
        }
        private static bool Smooth(double[][] points, int[][] cells, int fixedCount, List<int>[] incident, double orientation,
                                   bool singleLoop, List<(int A, int B, int C)> bends, double floor, bool refine, bool alignSweep = false)
        {
            double[][] trial = QuadSmoothing.CopyPoints(points);
            double[] lowest = new double[cells.Length];
            double longest = refine ? 1 : 4;
            for (int q = 0; q < cells.Length; q++)
            {
                double quality = 1;
                for (int k = 0; k < 4; k++)
                    quality = Math.Min(quality, QuadSmoothing.GetElementScaledJacobian(points, cells[q], k, orientation));
                lowest[q] = Math.Max(floor, Math.Min(0.8, quality - 0.12));
                longest = Math.Max(longest, EdgeRatioSquared(points, cells[q]));
            }
            double[] dx = new double[points.Length];
            double[] dy = new double[points.Length];
            double[] scale = new double[points.Length];
            var limits = refine ? bends.ConvertAll(bend => LineLimits(points, bend)) : null;
            bool changed = false;
            for (int pass = 0; pass < (refine ? 60 : 140); pass++)
            {
                Array.Clear(dx, 0, dx.Length);
                Array.Clear(dy, 0, dy.Length);
                Array.Clear(scale, 0, scale.Length);
                foreach (var bend in bends)
                    Correct(points, bend.A, bend.B, bend.C, true, singleLoop ? 8 : 2.5, refine, dx, dy, scale);
                foreach (int[] cell in cells)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        int n = cell[k];
                        double normalWeight = singleLoop ? 2 : !refine ? 6 : alignSweep ? 36 : 10;
                        double weight = n < fixedCount && incident[n].Count == 2 ? normalWeight : 0.45;
                        Correct(points, cell[(k + 1) % 4], n, cell[(k + 3) % 4], false, weight, refine,
                                dx, dy, scale);
                    }
                }
                for (int i = fixedCount; i < points.Length; i++)
                {
                    if (!(scale[i] > 0)) continue;
                    trial[i][0] = points[i][0] - 0.32 * dx[i] / scale[i];
                    trial[i][1] = points[i][1] - 0.32 * dy[i] / scale[i];
                }
                // A step can move several corners of the same quad. Back off locally so one tight corner
                // does not prevent the rest of the plate from improving.
                bool valid = false;
                for (int attempt = 0; attempt < (refine ? 18 : 8); attempt++)
                {
                    valid = true;
                    for (int q = 0; q < cells.Length; q++)
                    {
                        int[] cell = cells[q];
                        bool stretched = EdgeRatioSquared(trial, cell) > longest;
                        for (int k = 0; k < 4; k++)
                        {
                            if (!stretched && QuadSmoothing.GetElementScaledJacobian(trial, cell, k, orientation) >= lowest[q])
                                continue;
                            valid = false;
                            if (!stretched && attempt < 3)
                            {
                                RestoreCorner(trial, cell, k, fixedCount, orientation, lowest[q]);
                                continue;
                            }
                            foreach (int n in cell) BackOff(n);
                            break;
                        }
                    }
                    for (int j = 0; refine && j < bends.Count; j++)
                    {
                        var bend = bends[j];
                        var line = LineLimits(trial, bend);
                        if (line.Cosine >= limits[j].Cosine && line.Ratio <= limits[j].Ratio) continue;
                        valid = false;
                        BackOff(bend.A);
                        BackOff(bend.B);
                        BackOff(bend.C);
                    }
                    void BackOff(int n)
                    {
                        if (n < fixedCount) return;
                        for (int d = 0; d < 2; d++)
                            trial[n][d] = attempt < 5 ? 0.5 * (trial[n][d] + points[n][d]) : points[n][d];
                    }
                    if (valid) break;
                }
                if (!valid) break;
                for (int i = fixedCount; i < points.Length; i++)
                {
                    points[i][0] = trial[i][0];
                    points[i][1] = trial[i][1];
                }
                changed = true;
            }
            return changed;
        }
        // Keep turns within 18 degrees and adjacent lengths within a factor of 1.8, or their
        // existing values where the geometry already exceeds these limits.
        internal static (double Cosine, double Ratio) LineLimits(double[][] p, (int A, int B, int C) bend)
        {
            double ux = p[bend.B][0] - p[bend.A][0];
            double uy = p[bend.B][1] - p[bend.A][1];
            double vx = p[bend.C][0] - p[bend.B][0];
            double vy = p[bend.C][1] - p[bend.B][1];
            double u = ux * ux + uy * uy;
            double v = vx * vx + vy * vy;
            if (!(u > 0 && v > 0)) return (-1, double.PositiveInfinity);
            double cosine = (ux * vx + uy * vy) / Math.Sqrt(u * v);
            return (Math.Min(cosine, Math.Cos(Math.PI / 10)), Math.Max(1.8 * 1.8, Math.Max(u, v) / Math.Min(u, v)));
        }
        internal static double EdgeRatioSquared(double[][] points, int[] cell)
        {
            double min = double.MaxValue;
            double max = 0;
            for (int i = 0; i < 4; i++)
            {
                double[] p = points[cell[i]];
                double[] q = points[cell[(i + 1) % 4]];
                double x = p[0] - q[0];
                double y = p[1] - q[1];
                double length = x * x + y * y;
                min = Math.Min(min, length);
                max = Math.Max(max, length);
            }
            return max / min;
        }
        // Project the trial move back along the angle gradient. A limiting corner can then slide
        // without pinning its entire neighbourhood for all subsequent sweeps.
        internal static void RestoreCorner(double[][] p, int[] cell, int k, int fixedCount, double orientation, double floor)
        {
            int a = cell[(k + 1) % 4];
            int b = cell[k];
            int c = cell[(k + 3) % 4];
            double ux = p[a][0] - p[b][0];
            double uy = p[a][1] - p[b][1];
            double vx = p[c][0] - p[b][0];
            double vy = p[c][1] - p[b][1];
            double u = ux * ux + uy * uy;
            double v = vx * vx + vy * vy;
            if (!(u > 0 && v > 0)) return;
            double ax = uy / u;
            double ay = -ux / u;
            double cx = -vy / v;
            double cy = vx / v;
            double bx = -ax - cx;
            double by = -ay - cy;
            double norm = (a < fixedCount ? 0 : 1 / u) + (b < fixedCount ? 0 : bx * bx + by * by) +
                          (c < fixedCount ? 0 : 1 / v);
            if (!(norm > 0)) return;
            double error = Math.Atan2(ux * vx + uy * vy, orientation * (ux * vy - uy * vx));
            double step = orientation * Math.Sign(error) * (Math.Abs(error) - 0.99 * Math.Acos(floor)) / norm;
            if (a >= fixedCount)
            {
                p[a][0] += step * ax;
                p[a][1] += step * ay;
            }
            if (b >= fixedCount)
            {
                p[b][0] += step * bx;
                p[b][1] += step * by;
            }
            if (c >= fixedCount)
            {
                p[c][0] += step * cx;
                p[c][1] += step * cy;
            }
        }
        // Derivatives of the signed angle and the log length ratio at B. Opposite edges should continue
        // straight with similar lengths. Adjacent edges should meet at right angles and may differ in length.
        internal static void Correct(double[][] p, int a, int b, int c, bool line, double weight, bool refine,
                                    double[] dx, double[] dy, double[] scale)
        {
            double ux = p[a][0] - p[b][0];
            double uy = p[a][1] - p[b][1];
            double vx = p[c][0] - p[b][0];
            double vy = p[c][1] - p[b][1];
            double u = ux * ux + uy * uy;
            double v = vx * vx + vy * vy;
            if (!(u > 0 && v > 0)) return;
            double dot = ux * vx + uy * vy;
            double cross = ux * vy - uy * vx;
            double error = line ? Math.Atan2(-cross, -dot) : Math.Atan2(-dot, Math.Abs(cross)) * Math.Sign(cross);
            double ratio = 0.5 * Math.Log(u / v);
            double excess = Math.Max(0, Math.Abs(ratio) - (line ? 0.37 : 0.72));
            double stretch = ((line ? 0.65 : 0.065) * ratio + (refine ? 9 : 5) * Math.Sign(ratio) * excess) / weight;
            double bend = Math.Max(0, Math.Abs(error) - (line ? (refine ? 0.16 : 0.20) : 0.52));
            error += (line ? (refine ? 9 : 5) : 2) * Math.Sign(error) * bend;
            double stiffness = weight * (bend > 0 ? 3 : 1) + (excess > 0 ? 2 : 0);
            double ax = weight * (error * uy + stretch * ux) / u;
            double ay = weight * (-error * ux + stretch * uy) / u;
            double cx = weight * (-error * vy - stretch * vx) / v;
            double cy = weight * (error * vx - stretch * vy) / v;
            dx[a] += ax;
            dy[a] += ay;
            dx[c] += cx;
            dy[c] += cy;
            dx[b] -= ax + cx;
            dy[b] -= ay + cy;
            scale[a] += stiffness / u;
            scale[c] += stiffness / v;
            scale[b] += stiffness * (1 / u + 1 / v);
        }
    }
}
