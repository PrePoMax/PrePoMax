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
    /// Sweep between facing curved boundaries of a plane quad mesh. Regular columns give the correspondence
    /// between curves. Where their counts differ the two fronts terminate on the existing transition nodes.
    /// </summary>
    internal static class PatchCurveSweep
    {
        // Variables                                                                                                                
        // Keep this a local strip. Longer lines can cross unrelated patches of the plate.
        private const int MaxLayers = 12;


        // Static methods                                                                                                           
        internal static bool Improve(double[][] points, int[][] cells, int fixedCount, List<List<int>> loops,
                                     List<int>[] incident, double orientation)
        {
            if (points.Length == fixedCount || cells.Length == 0) return false;
            var normals = new double[fixedCount][];
            var loopId = new int[fixedCount];
            var columns = new List<int>[fixedCount];
            var curvature = new double[fixedCount];
            for (int l = 0; l < loops.Count; l++)
            {
                List<int> loop = loops[l];
                for (int k = 0; k < loop.Count; k++)
                {
                    int i = loop[k];
                    loopId[i] = l;
                    if (incident[i].Count != 2) continue;
                    int a = loop[(k + loop.Count - 1) % loop.Count], b = loop[(k + 1) % loop.Count];
                    int[] cell = cells[incident[i][0]];
                    int j = Array.IndexOf(cell, i);
                    int next = cell[(j + 1) % 4];
                    if (next == a || next == b) next = cell[(j + 3) % 4];
                    if (next < fixedCount) continue;
                    double[] left = Unit(points[a], points[i]), right = Unit(points[i], points[b]);
                    if (Dot(left, right) < 0.7) continue;
                    double[] normal = Unit(new[] { 0.0, 0.0 }, new[] { left[1] + right[1], -left[0] - right[0] });
                    if (Dot(normal, Unit(points[i], points[next])) < 0)
                    {
                        normal[0] *= -1;
                        normal[1] *= -1;
                    }
                    double turn = Dot(normal, right) - Dot(normal, left);
                    if (Math.Abs(turn) < 1E-5) continue;
                    curvature[i] = turn;
                    normals[i] = normal;
                    columns[i] = new List<int> { i, next };
                }
            }
            if (!Array.Exists(curvature, value => value > 0) || !Array.Exists(curvature, value => value < 0)) return false;
            if (!PatchLineSmoothing.GetBends(points.Length, cells, fixedCount, incident, false, out var bends)) return false;
            var opposite = new Dictionary<(int, int), int>();
            foreach (var bend in bends)
            {
                opposite[(bend.A, bend.B)] = bend.C;
                opposite[(bend.C, bend.B)] = bend.A;
            }
            // Only a continuous line of mesh edges can certify a clear passage between the two loops.
            bool[] paired = new bool[fixedCount];
            for (int i = 0; i < fixedCount; i++)
            {
                List<int> line = columns[i];
                if (line == null) continue;
                while (line.Count <= MaxLayers && opposite.TryGetValue((line[line.Count - 2], line[line.Count - 1]), out int n))
                    line.Add(n);
                int end = line[line.Count - 1];
                if (end >= fixedCount || loopId[i] == loopId[end] || curvature[i] * curvature[end] >= 0) continue;
                double[] direction = Unit(points[i], points[end]);
                if (Dot(normals[i], direction) < 0.8 || Dot(normals[end], direction) > -0.8 ||
                    Dot(normals[i], normals[end]) > -0.7) continue;
                paired[i] = true;
            }
            if (!Array.Exists(paired, match => match)) return false;
            double[][] trial = (double[][])points.Clone();
            foreach (List<int> loop in loops)
            {
                for (int k = 0; k < loop.Count; k++)
                {
                    int i = loop[k];
                    List<int> line = columns[i];
                    if (line == null || line.Count < 3) continue;
                    int end = line[line.Count - 1];
                    if (end < fixedCount)
                    {
                        if (!paired[i] || curvature[i] < 0) continue;
                    }
                    else
                    {
                        // A run of interrupted columns must be bracketed by through columns on the same pair of curves.
                        if (incident[end].Count == 4 || Dot(normals[i], Unit(points[i], points[end])) < 0.85) continue;
                        int left = Partner(loop, k, -1, paired, columns, curvature, loopId);
                        if (left < 0 || left != Partner(loop, k, 1, paired, columns, curvature, loopId)) continue;
                    }
                    Sweep(points, trial, line, normals[i], end < fixedCount ? normals[end] : null);
                }
            }
            double floor = QuadSmoothing.GetMinScaledJacobian(points, cells, orientation);
            if (!(floor > 0) || !(Lean(points, columns, normals) > 1E-8)) return false;
            if (Accept(points, trial, cells, fixedCount, orientation, bends, columns, normals, floor, 0)) return true;
            Fit(points, trial, cells, fixedCount, bends, incident, orientation);
            return Accept(points, trial, cells, fixedCount, orientation, bends, columns, normals, floor, 16);
        }
        private static int Partner(List<int> loop, int k, int step, bool[] paired, List<int>[] columns, double[] turn, int[] loopId)
        {
            for (int j = 1; j < Math.Min(MaxLayers, loop.Count); j++)
            {
                int i = loop[(k + step * j + loop.Count) % loop.Count];
                if (turn[i] * turn[loop[k]] <= 0) break;
                if (paired[i]) return loopId[columns[i][columns[i].Count - 1]];
            }
            return -1;
        }
        private static double Dot(double[] a, double[] b)
        {
            return a[0] * b[0] + a[1] * b[1];
        }
        private static double[] Unit(double[] a, double[] b)
        {
            double length = PatchPiece.GetDistance(a, b);
            if (!(length > 0)) return new double[2];
            return new[] { (b[0] - a[0]) / length, (b[1] - a[1]) / length };
        }
        private static void Sweep(double[][] points, double[][] trial, List<int> line, double[] start, double[] end)
        {
            int n = line.Count - 1;
            double[] a = points[line[0]], b = points[line[n]];
            double width = PatchPiece.GetDistance(a, b);
            bool partial = end == null;
            if (partial) end = Unit(b, a);
            // Cubic Hermite interpolation in the plane uses an inward tangent from each end.
            double[][] targets = new double[n][];
            for (int j = 1; j < n; j++)
            {
                int i = line[j];
                double t = (double)j / n;
                double s = t * t * (3 - 2 * t);
                double[] target = new double[2];
                for (int d = 0; d < 2; d++)
                    target[d] = (1 - s) * a[d] + s * b[d] + width * t * (1 - t) * ((1 - t) * start[d] + t * end[d]);
                // The first and last intervals sample the normals, not just the derivative at the wall.
                if (n > 2 && (j == 1 || j == n - 1 && !partial))
                {
                    double[] wall = j == 1 ? a : b;
                    double[] inward = j == 1 ? start : end;
                    double step = width / n;
                    for (int d = 0; d < 2; d++) target[d] = wall[d] + step * inward[d];
                }
                if (PatchPiece.GetDistance(points[i], target) > width / n) return;
                targets[j] = target;
            }
            for (int j = 1; j < n; j++) trial[line[j]] = targets[j];
        }
        // Fit both fronts together. At a count transition the incident columns end at different
        // depths, so moving them independently can put a kink in the circumferential row.
        private static void Fit(double[][] p, double[][] trial, int[][] cells, int fixedCount,
                                List<(int A, int B, int C)> bends, List<int>[] incident, double orientation)
        {
            var active = new HashSet<int>();
            double[][] guide = (double[][])trial.Clone();
            for (int i = fixedCount; i < p.Length; i++)
            {
                if (ReferenceEquals(p[i], guide[i])) continue;
                active.Add(i);
                foreach (int q in incident[i])
                    foreach (int j in cells[q])
                        if (j >= fixedCount) active.Add(j);
            }
            if (active.Count == 0) return;
            var region = new HashSet<int>();
            foreach (int i in active)
            {
                trial[i] = (double[])p[i].Clone();
                region.UnionWith(incident[i]);
            }
            foreach (int q in region)
                foreach (int i in cells[q])
                    if (i >= fixedCount && !active.Contains(i)) trial[i] = (double[])p[i].Clone();
            var lines = bends.FindAll(line => active.Contains(line.A) || active.Contains(line.B) || active.Contains(line.C));
            double[] dx = new double[p.Length], dy = new double[p.Length], scale = new double[p.Length];
            double floor = QuadSmoothing.GetMinScaledJacobian(p, cells, orientation);
            for (int pass = 0; pass < 115; pass++)
            {
                foreach (int i in active) dx[i] = dy[i] = scale[i] = 0;
                foreach (var line in lines)
                    PatchLineSmoothing.Correct(trial, line.A, line.B, line.C, true, 5, true, dx, dy, scale);
                foreach (int q in region)
                {
                    int[] cell = cells[q];
                    for (int k = 0; k < 4; k++)
                    {
                        int i = cell[k];
                        double weight = i < fixedCount && incident[i].Count == 2 ? 75 : 0.8;
                        PatchLineSmoothing.Correct(trial, cell[(k + 1) % 4], i, cell[(k + 3) % 4], false,
                                                   weight, true, dx, dy, scale);
                    }
                }
                foreach (int i in active)
                {
                    if (!(scale[i] > 0)) continue;
                    double attraction = ReferenceEquals(p[i], guide[i]) ? 0.012 : 0.06;
                    trial[i][0] += 0.28 * (attraction * (guide[i][0] - trial[i][0]) - dx[i] / scale[i]);
                    trial[i][1] += 0.28 * (attraction * (guide[i][1] - trial[i][1]) - dy[i] / scale[i]);
                }
                foreach (int q in region)
                {
                    int[] cell = cells[q];
                    for (int k = 0; k < 4; k++)
                    {
                        double before = QuadSmoothing.GetElementScaledJacobian(p, cell, k, orientation);
                        double limit = Math.Max(floor, Math.Min(0.8, before - 0.1));
                        if (QuadSmoothing.GetElementScaledJacobian(trial, cell, k, orientation) < limit)
                            PatchLineSmoothing.RestoreCorner(trial, cell, k, fixedCount, orientation, limit);
                    }
                }
            }
        }
        private static double Lean(double[][] p, List<int>[] columns, double[][] normals)
        {
            double sum = 0;
            for (int i = 0; i < columns.Length; i++)
            {
                if (columns[i] == null) continue;
                sum += 1 - Dot(normals[i], Unit(p[i], p[columns[i][1]]));
            }
            return sum;
        }
        private static bool Accept(double[][] p, double[][] trial, int[][] cells, int fixedCount, double orientation,
                                   List<(int A, int B, int C)> bends, List<int>[] columns, double[][] normals,
                                   double floor, int attempts)
        {
            if (!(Lean(trial, columns, normals) < Lean(p, columns, normals) - 1E-8)) return false;
            // Adjacent cell areas measure the change in depth across their common edge.
            var owners = new Dictionary<(int, int), int[]>();
            var pairs = new List<(int[] A, int[] B, double Limit)>();
            foreach (int[] cell in cells)
            {
                for (int k = 0; k < 4; k++)
                {
                    int a = cell[k], b = cell[(k + 1) % 4];
                    if (owners.TryGetValue((b, a), out int[] other))
                    {
                        double ratio = PatchGrading.Area(p, cell) / PatchGrading.Area(p, other);
                        pairs.Add((cell, other, Math.Max(1.8, Math.Max(ratio, 1 / ratio))));
                    }
                    else owners[(a, b)] = cell;
                }
            }
            bool[] reduce = new bool[p.Length];
            for (int pass = 0; pass <= attempts; pass++)
            {
                Array.Clear(reduce, 0, reduce.Length);
                foreach (int[] cell in cells)
                {
                    bool valid = PatchLineSmoothing.EdgeRatioSquared(trial, cell) <=
                                 Math.Max(4, PatchLineSmoothing.EdgeRatioSquared(p, cell));
                    for (int j = 0; j < 4 && valid; j++)
                    {
                        double before = QuadSmoothing.GetElementScaledJacobian(p, cell, j, orientation);
                        double after = QuadSmoothing.GetElementScaledJacobian(trial, cell, j, orientation);
                        valid = after >= Math.Max(floor, Math.Min(0.76, before - 0.14));
                    }
                    if (!valid)
                        foreach (int i in cell) reduce[i] = true;
                }
                foreach (var bend in bends)
                {
                    var before = PatchLineSmoothing.LineLimits(p, bend);
                    var after = PatchLineSmoothing.LineLimits(trial, bend);
                    if (after.Cosine < before.Cosine || after.Ratio > before.Ratio)
                        reduce[bend.A] = reduce[bend.B] = reduce[bend.C] = true;
                }
                foreach (var pair in pairs)
                {
                    double ratio = PatchGrading.Area(trial, pair.A) / PatchGrading.Area(trial, pair.B);
                    if (Math.Max(ratio, 1 / ratio) <= pair.Limit) continue;
                    foreach (int i in pair.A) reduce[i] = true;
                    foreach (int i in pair.B) reduce[i] = true;
                }
                // A short strip can have just one free node between its rims. Do not straighten
                // its outer end at the expense of the incidence angle on the bore.
                for (int i = 0; i < columns.Length; i++)
                {
                    if (columns[i] == null) continue;
                    int first = columns[i][1];
                    double before = Dot(normals[i], Unit(p[i], p[first]));
                    double after = Dot(normals[i], Unit(trial[i], trial[first]));
                    if (after + 1E-8 < before) reduce[first] = true;
                }
                bool validMesh = true;
                for (int i = fixedCount; i < p.Length; i++)
                {
                    if (!reduce[i] || ReferenceEquals(p[i], trial[i])) continue;
                    validMesh = false;
                    if (attempts == 0) return false;
                    if (pass >= 4) trial[i] = p[i];
                    else
                        for (int d = 0; d < 2; d++) trial[i][d] = 0.5 * (p[i][d] + trial[i][d]);
                }
                if (validMesh)
                {
                    if (!(Lean(trial, columns, normals) < Lean(p, columns, normals) - 1E-8)) return false;
                    Array.Copy(trial, p, p.Length);
                    return true;
                }
            }
            return false;
        }
    }
}
