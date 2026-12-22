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
    /// Maps the regions separated by the planned chords. The whole face supplies an initial guess and
    /// a quality reference. Shared nodes have a single position and never move in either patch solve.
    /// </summary>
    internal static class SubmapPatchMapping
    {
        // Static methods                                                                                                           
        internal static int[][] Map(double[][] points, int[][] cells, int boundaryCount, int[][] interfaces,
                                    int[] middleNodes)
        {
            double orientation = QuadSmoothing.GetMinScaledJacobian(points, cells, 1) >=
                                 QuadSmoothing.GetMinScaledJacobian(points, cells, -1) ? 1 : -1;
            double floor = QuadSmoothing.GetMinScaledJacobian(points, cells, orientation);
            if (!(floor > 0)) return Array.Empty<int[]>();
            // A corner repair may have replaced an edge of the logical lattice. Use only intact interfaces.
            var owners = new Dictionary<(int, int), int>();
            var shared = new Dictionary<(int, int), (int A, int B)>();
            for (int q = 0; q < cells.Length; q++)
            {
                for (int k = 0; k < 4; k++)
                {
                    int a = cells[q][k], b = cells[q][(k + 1) % 4];
                    var edge = (Math.Min(a, b), Math.Max(a, b));
                    if (owners.TryGetValue(edge, out int other)) shared.Add(edge, (other, q));
                    else owners.Add(edge, q);
                }
            }
            var cuts = new List<(int[] Path, double Move)>();
            double[][] trial = QuadSmoothing.CopyPoints(points);
            SetGradedInterfaces(points, trial, interfaces);
            foreach (int[] path in interfaces)
            {
                bool fits = true;
                double move = 0;
                for (int k = 1; k < path.Length; k++)
                {
                    int a = path[k - 1], b = path[k];
                    double step = PatchPiece.GetDistance(trial[a], trial[b]);
                    move = Math.Max(move, PatchPiece.GetDistance(points[b], trial[b]) / step);
                    if (!shared.ContainsKey((Math.Min(a, b), Math.Max(a, b))) || move > 0.8)
                    {
                        fits = false;
                        break;
                    }
                }
                if (fits) cuts.Add((path, move));
            }
            // Drop one disruptive cut at a time. A pair of cuts to a window may split the surface
            // even though neither one alone would make two patches.
            if (cuts.Count == 0) return Array.Empty<int[]>();
            double distortion = Distortion(points, cells);
            for (int attempt = 0; attempt < 8 && cuts.Count > 0; attempt++)
            {
                int[][] kept = GetSeparatingCuts(cells.Length, shared, cuts);
                if (kept.Length == 0) break;
                if (TryMap(points, cells, boundaryCount, kept, middleNodes, orientation, floor, distortion)) return kept;
                int remove = -1;
                for (int i = 0; i < cuts.Count; i++)
                {
                    if (!kept.Contains(cuts[i].Path)) continue;
                    if (remove < 0 || cuts[i].Move > cuts[remove].Move) remove = i;
                }
                cuts.RemoveAt(remove);
            }
            return Array.Empty<int[]>();
        }
        // Project the starting distribution onto the chord so a graded row does not abruptly
        // become uniform at the cut. A small uniform contribution damps short intervals.
        private static void SetGradedInterfaces(double[][] points, double[][] trial, int[][] cuts)
        {
            SubmapGeometryPartition.SetInterfacePoints(trial, cuts);
            foreach (int[] path in cuts)
            {
                double[] start = points[path[0]], end = points[path[path.Length - 1]];
                double dx = end[0] - start[0], dy = end[1] - start[1];
                for (int k = 1; k < path.Length - 1; k++)
                {
                    int n = path[k];
                    double tx = points[n][0] - trial[n][0], ty = points[n][1] - trial[n][1];
                    double delta = 0.85 * (tx * dx + ty * dy) / (dx * dx + dy * dy);
                    trial[n][0] += dx * delta;
                    trial[n][1] += dy * delta;
                }
            }
        }
        private static int[][] GetSeparatingCuts(int count, Dictionary<(int, int), (int A, int B)> edges,
                                                 List<(int[] Path, double Move)> cuts)
        {
            // Unite cells across uncut sides. A cut with the same component on both sides
            // would simply open a loop, leaving a dangling seam in one patch.
            int[] region = Enumerable.Range(0, count).ToArray();
            int Root(int q)
            {
                while (q != region[q])
                {
                    region[q] = region[region[q]];
                    q = region[q];
                }
                return q;
            }
            var barriers = new HashSet<(int, int)>();
            foreach (var cut in cuts)
            {
                int[] path = cut.Path;
                for (int k = 1; k < path.Length; k++)
                {
                    int a = path[k - 1], b = path[k];
                    barriers.Add((Math.Min(a, b), Math.Max(a, b)));
                }
            }
            foreach (var edge in edges)
            {
                if (barriers.Contains(edge.Key)) continue;
                region[Root(edge.Value.A)] = Root(edge.Value.B);
            }
            List<int[]> kept = new List<int[]>();
            foreach (var cut in cuts)
            {
                int a = cut.Path[0], b = cut.Path[1];
                var pair = edges[(Math.Min(a, b), Math.Max(a, b))];
                if (Root(pair.A) != Root(pair.B)) kept.Add(cut.Path);
            }
            return kept.ToArray();
        }
        private static bool TryMap(double[][] points, int[][] cells, int boundaryCount, int[][] kept, int[] middleNodes,
                                   double orientation, double floor, double distortion)
        {
            double[][] trial = QuadSmoothing.CopyPoints(points);
            SetGradedInterfaces(points, trial, kept);
            // The common interface is Dirichlet data for both patches. With these nodes fixed the
            // harmonic displacement solves are independent, so all patches can advance in one sweep.
            bool[] held = new bool[points.Length];
            foreach (int[] path in kept)
                foreach (int n in path) held[n] = true;
            if (middleNodes != null)
                foreach (int n in middleNodes) held[n] = true;
            List<int>[] neighbours = new List<int>[points.Length];
            for (int n = boundaryCount; n < points.Length; n++)
                if (!held[n]) neighbours[n] = new List<int>(4);
            foreach (int[] cell in cells)
            {
                for (int i = 0; i < 4; i++)
                {
                    int n = cell[i];
                    if (neighbours[n] != null) neighbours[n].Add(cell[(i + 1) % 4]);
                }
            }
            double[][] next = QuadSmoothing.CopyPoints(trial);
            for (int sweep = 0; sweep < 24; sweep++)
            {
                for (int n = boundaryCount; n < points.Length; n++)
                {
                    if (held[n] || neighbours[n].Count == 0) continue;
                    double dx = 0, dy = 0;
                    foreach (int j in neighbours[n])
                    {
                        dx += trial[j][0] - points[j][0];
                        dy += trial[j][1] - points[j][1];
                    }
                    next[n][0] = points[n][0] + dx / neighbours[n].Count;
                    next[n][1] = points[n][1] + dy / neighbours[n].Count;
                }
                double[][] previous = trial;
                trial = next;
                next = previous;
            }
            if (!(QuadSmoothing.GetMinScaledJacobian(trial, cells, orientation) >= floor - 0.005) ||
                Distortion(trial, cells) > 1.05 * distortion + 1E-10) return false;
            Array.Copy(trial, boundaryCount, points, boundaryCount, points.Length - boundaryCount);
            return true;
        }
        // The condition number penalizes both skew and a jump in the two local pitches.
        private static double Distortion(double[][] points, int[][] cells)
        {
            double sum = 0;
            foreach (int[] cell in cells)
            {
                for (int i = 0; i < 4; i++)
                {
                    double[] p = points[cell[i]], a = points[cell[(i + 1) % 4]], b = points[cell[(i + 3) % 4]];
                    double ax = a[0] - p[0], ay = a[1] - p[1], bx = b[0] - p[0], by = b[1] - p[1];
                    double area = Math.Abs(ax * by - ay * bx);
                    sum += (ax * ax + ay * ay + bx * bx + by * by) / (2 * area) - 1;
                }
            }
            return sum;
        }
    }
}
