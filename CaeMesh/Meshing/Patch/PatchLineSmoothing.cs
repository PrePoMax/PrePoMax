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
        // For two consecutive line segments, the squared difference of their vectors divided by
        // their combined squared lengths is zero for a straight uniform row, 0.2 for a 2:1 jump
        // and 1 for a right-angle turn. At a wall measure departure from its normal separately.
        internal static double FlowCost(double[][] points, int[][] cells)
        {
            List<int>[] incident = new List<int>[points.Length];
            for (int i = 0; i < incident.Length; i++) incident[i] = new List<int>();
            for (int i = 0; i < cells.Length; i++)
                foreach (int n in cells[i]) incident[n].Add(i);
            return FlowCost(points, cells, incident);
        }
        internal static double FlowCost(double[][] points, int[][] cells, List<int>[] incident)
        {
            double cost = 0, worst = 0;
            int samples = 0;
            for (int n = 0; n < points.Length; n++)
            {
                List<int> fan = incident[n];
                if (fan.Count != 4 && fan.Count != 2) continue;
                foreach (int i in fan)
                {
                    int[] cell = cells[i];
                    int k = Array.IndexOf(cell, n);
                    int a = cell[(k + 3) % 4], b = cell[(k + 1) % 4];
                    if (fan.Count == 4)
                    {
                        // Cross the next spoke to the opposite segment. Count each pair once.
                        int opposite = -1;
                        foreach (int j in fan)
                        {
                            int[] other = cells[j];
                            int c = Array.IndexOf(other, n);
                            if (other[(c + 3) % 4] == b) opposite = other[(c + 1) % 4];
                        }
                        if (opposite < 0 || a >= opposite) continue;
                        b = opposite;
                    }
                    double ux = points[n][0] - points[a][0], uy = points[n][1] - points[a][1];
                    double vx = points[b][0] - points[n][0], vy = points[b][1] - points[n][1];
                    double u = ux * ux + uy * uy, v = vx * vx + vy * vy;
                    if (!(u > 0 && v > 0)) return double.PositiveInfinity;
                    double dot = ux * vx + uy * vy;
                    double penalty = fan.Count == 4 ? 1 - 2 * dot / (u + v) : dot * dot / (u * v);
                    worst = Math.Max(worst, penalty);
                    cost += penalty + 2 * Math.Max(0, penalty - 0.2);
                    samples++;
                }
            }
            return samples > 0 ? cost / samples + 0.05 * worst : 0;
        }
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
        // A remeshed corner has a short transition between the two regular grids. Limit the
        // change of direction on the continuing lines, keeping the shared interfaces in place.
        internal static bool LimitTurns(double[][] points, int[][] cells, int count, List<int>[] incident,
                                        HashSet<int> held, double orientation)
        {
            if (!GetBends(points.Length, cells, count, incident, false, out var bends)) return false;
            if (!bends.Exists(b =>
            {
                var limits = LineLimits(points, b);
                return limits.Cosine < Math.Cos(Math.PI / 10) || limits.Ratio > 1.8 * 1.8;
            })) return false;
            double floor = Math.Min(0.72, QuadSmoothing.GetMinScaledJacobian(points, cells, orientation));
            double[][] trial = QuadSmoothing.CopyPoints(points);
            double angle = 17 * Math.PI / 180;
            double ratio = Math.Log(1.65);
            bool Free(int n) { return n >= count && !held.Contains(n); }
            for (int pass = 0; pass < 48; pass++)
            {
                foreach (var bend in bends)
                {
                    int a = bend.A, b = bend.B, c = bend.C;
                    double ux = trial[b][0] - trial[a][0], uy = trial[b][1] - trial[a][1];
                    double vx = trial[c][0] - trial[b][0], vy = trial[c][1] - trial[b][1];
                    double u = ux * ux + uy * uy, v = vx * vx + vy * vy;
                    if (!(u > 0 && v > 0)) return false;
                    double turn = Math.Atan2(ux * vy - uy * vx, ux * vx + uy * vy);
                    double jump = 0.5 * Math.Log(u / v);
                    double excess = Math.Sign(turn) * Math.Max(0, Math.Abs(turn) - angle);
                    double stretch = Math.Sign(jump) * Math.Max(0, Math.Abs(jump) - ratio);
                    if (excess == 0 && stretch == 0) continue;
                    // The gradients of turn and log length ratio differ by a quarter turn.
                    // Project their excesses together, sharing the move among the free nodes.
                    double bx = ux / u + vx / v, by = uy / u + vy / v;
                    double scale = (Free(a) ? 1 / u : 0) + (Free(b) ? bx * bx + by * by : 0) + (Free(c) ? 1 / v : 0);
                    if (!(scale > 0)) continue;
                    void Move(int n, double x, double y)
                    {
                        if (!Free(n)) return;
                        trial[n][0] += 0.85 * (excess * y + stretch * x) / scale;
                        trial[n][1] += 0.85 * (stretch * y - excess * x) / scale;
                    }
                    Move(a, ux / u, uy / u);
                    Move(b, -bx, -by);
                    Move(c, vx / v, vy / v);
                }
                foreach (int[] cell in cells)
                    for (int k = 0; k < 4; k++)
                        if (QuadSmoothing.GetElementScaledJacobian(trial, cell, k, orientation) < floor + 0.005)
                            RestoreCorner(trial, cell, k, count, orientation, floor + 0.005);
                foreach (int n in held)
                {
                    trial[n][0] = points[n][0];
                    trial[n][1] = points[n][1];
                }
            }
            if (!(QuadSmoothing.GetMinScaledJacobian(trial, cells, orientation) >= floor)) return false;
            for (int i = count; i < trial.Length; i++) points[i] = trial[i];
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
        internal static bool Smooth(double[][] points, int[][] cells, int fixedCount, List<int>[] incident, double orientation,
                                   bool singleLoop, List<(int A, int B, int C)> bends, double floor, bool refine,
                                    bool alignSweep = false, bool protectTail = false)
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
                if (protectTail) lowest[q] = Math.Max(lowest[q], Math.Min(0.55, quality));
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
