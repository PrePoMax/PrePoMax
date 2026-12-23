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
    /// A face with complicated ends can still have straight webs. Find two cuts on the free mesh
    /// between opposing straight runs. Only replace a disk bounded by the cuts and equal runs of
    /// CAD intervals. The unstructured parts on either side keep their connectivity.
    /// </summary>
    internal static class PatchStripRecovery
    {
        // Variables                                                                                                                
        private const int MaxRows = 32;
        private const int MaxColumns = 96;


        // Static methods                                                                                                           
        internal static int Map(ref double[][] points, ref int[][] cells, int fixedCount, List<List<int>> loops,
                                List<int>[] incident, double orientation)
        {
            if (cells.Length < 24 || !incident.Skip(fixedCount).Any(items => items.Count != 4)) return 0;
            Dictionary<(int, int), int> owner = new Dictionary<(int, int), int>();
            for (int i = 0; i < cells.Length; i++)
            {
                int[] cell = cells[i];
                for (int k = 0; k < cell.Length; k++)
                {
                    var pair = (cell[k], cell[(k + 1) % cell.Length]);
                    if (owner.ContainsKey(pair)) return 0;
                    owner.Add(pair, i);
                }
            }
            int[] next = new int[fixedCount], previous = new int[fixedCount];
            double[][] axes = new double[fixedCount][];
            foreach (List<int> loop in loops)
            {
                for (int k = 0; k < loop.Count; k++)
                {
                    int n = loop[k];
                    next[n] = loop[(k + 1) % loop.Count];
                    previous[n] = loop[(k + loop.Count - 1) % loop.Count];
                    double[] a = PatchPiece.GetDirection(points[previous[n]], points[n]);
                    double[] b = PatchPiece.GetDirection(points[n], points[next[n]]);
                    if (a[0] * b[0] + a[1] * b[1] > 1 - 1E-10) axes[n] = b;
                }
            }
            var alternatives = new List<int[]>[fixedCount];
            // A hole can turn a row locally. Try both ways around the turn, then
            // require the same number of columns on the two straight boundary runs.
            double[] biases = loops.Count >= 3 ? new[] { 0.0, -0.3, 0.3, -0.6, 0.6 } : new[] { 0.0 };
            for (int n = 0; n < fixedCount; n++)
            {
                if (axes[n] != null && incident[n].Count == 2)
                {
                    alternatives[n] = new List<int[]>();
                    foreach (double bias in biases)
                    {
                        int[] path = Cross(n, axes, points, cells, incident, orientation, bias);
                        if (path == null || alternatives[n].Any(old => old.SequenceEqual(path))) continue;
                        alternatives[n].Add(path);
                    }
                }
            }
            // Prefer a long continuous strip over several short ones. Walk the walls in opposite directions.
            var choices = new List<(int[] Left, int[] Right, int Columns, int Area)>();
            for (int start = 0; start < fixedCount; start++)
            {
                if (alternatives[start] == null) continue;
                foreach (int[] first in alternatives[start])
                {
                    int a = start, b = first.Last();
                    for (int step = 1; step <= MaxColumns; step++)
                    {
                        a = next[a];
                        b = previous[b];
                        if (axes[a] == null || axes[b] == null) break;
                        if (step < 4 || alternatives[a] == null) continue;
                        int rows = first.Length - 1;
                        double pitch = PatchPiece.GetDistance(points[a], points[start]) / step;
                        double depth = PatchPiece.GetDistance(points[a], points[b]) / rows;
                        if (depth < 0.5 * pitch || depth > 2 * pitch) continue;
                        foreach (int[] last in alternatives[a])
                            if (last.Length == first.Length && last.Last() == b)
                                choices.Add((first, last, step, step * rows));
                    }
                }
            }
            if (choices.Count == 0) return 0;
            List<double[]> placed = points.ToList();
            List<int[]> mapped = new List<int[]>();
            HashSet<int> replaced = new HashSet<int>();
            HashSet<int> reserved = new HashSet<int>();
            int count = 0, trials = 0;
            foreach (var choice in choices.OrderByDescending(c => c.Area))
            {
                int[] left = choice.Left, right = choice.Right;
                int[] bottom = Run(next, left[0], choice.Columns);
                int[] top = Run(previous, left.Last(), choice.Columns);
                int[] rim = bottom.Take(choice.Columns).Concat(right.Take(right.Length - 1))
                                  .Concat(top.Skip(1).Reverse()).Concat(left.Skip(1).Reverse()).ToArray();
                if (rim.Any(reserved.Contains) || rim.Distinct().Count() != rim.Length) continue;
                if (++trials > 96) break;
                HashSet<int> patch = Flood(rim, cells, owner, choice.Area * 2);
                if (patch == null || patch.Overlaps(replaced)) continue;
                if (!TryMap(points, cells, fixedCount, incident, orientation, patch, rim, bottom, top, left, right,
                            placed, mapped, reserved)) continue;
                replaced.UnionWith(patch);
                count++;
            }
            if (count == 0) return 0;
            for (int i = 0; i < cells.Length; i++)
                if (!replaced.Contains(i)) mapped.Add(cells[i]);
            // Compact only the interior. References on the original CAD boundary never change.
            int[] ids = new int[placed.Count];
            foreach (int[] cell in mapped)
                foreach (int node in cell) ids[node] = 1;
            List<double[]> used = new List<double[]>();
            for (int n = 0; n < placed.Count; n++)
            {
                if (ids[n] == 0 && n >= fixedCount) continue;
                ids[n] = used.Count;
                used.Add(placed[n]);
            }
            cells = mapped.Select(cell => cell.Select(n => ids[n]).ToArray()).ToArray();
            points = used.ToArray();
            return count;
        }
        private static int[] Run(int[] next, int first, int length)
        {
            int[] run = new int[length + 1];
            run[0] = first;
            for (int i = 1; i <= length; i++) run[i] = next[run[i - 1]];
            return run;
        }
        private static int[] Cross(int start, double[][] axes, double[][] points, int[][] cells, List<int>[] incident,
                                   double orientation, double bias)
        {
            double[] axis = axes[start];
            List<int> path = new List<int> { start };
            int n = start;
            while (path.Count <= MaxRows)
            {
                int next = -1;
                double best = 0;
                foreach (int i in incident[n])
                {
                    int[] cell = cells[i];
                    int k = Array.IndexOf(cell, n);
                    for (int d = -1; d <= 1; d += 2)
                    {
                        int v = cell[(k + d + cell.Length) % cell.Length];
                        double dx = points[v][0] - points[n][0], dy = points[v][1] - points[n][1];
                        double advance = orientation * (axis[0] * dy - axis[1] * dx);
                        if (advance <= 0 || advance * advance < 0.16 * (dx * dx + dy * dy)) continue;
                        double score = advance + bias * (axis[0] * dx + axis[1] * dy);
                        if (score <= best) continue;
                        best = score;
                        next = v;
                    }
                }
                if (next < 0) return null;
                path.Add(next);
                n = next;
                if (n >= axes.Length) continue;
                if (path.Count < 4 || axes[n] == null || incident[n].Count != 2 ||
                    axis[0] * axes[n][0] + axis[1] * axes[n][1] > -0.99999) return null;
                double[] direction = PatchPiece.GetDirection(points[start], points[n]);
                return Math.Abs(axis[0] * direction[0] + axis[1] * direction[1]) < 0.32 ? path.ToArray() : null;
            }
            return null;
        }
        private static HashSet<int> Flood(int[] rim, int[][] cells, Dictionary<(int, int), int> owner, int limit)
        {
            HashSet<(int, int)> boundary = new HashSet<(int, int)>();
            for (int k = 0; k < rim.Length; k++) boundary.Add((rim[k], rim[(k + 1) % rim.Length]));
            HashSet<int> patch = new HashSet<int>();
            Stack<int> todo = new Stack<int>();
            if (!owner.TryGetValue((rim[0], rim[1]), out int first)) return null;
            todo.Push(first);
            while (todo.Count > 0)
            {
                int i = todo.Pop();
                if (!patch.Add(i)) continue;
                if (patch.Count > limit) return null;
                int[] cell = cells[i];
                for (int k = 0; k < cell.Length; k++)
                {
                    int a = cell[k], b = cell[(k + 1) % cell.Length];
                    if (boundary.Remove((a, b))) continue;
                    if (!owner.TryGetValue((b, a), out int other)) return null;
                    todo.Push(other);
                }
            }
            return boundary.Count == 0 ? patch : null;
        }
        private static bool TryMap(double[][] points, int[][] cells, int fixedCount, List<int>[] incident, double orientation,
                                   HashSet<int> patch, int[] rim, int[] bottom, int[] top, int[] left, int[] right,
                                   List<double[]> placed, List<int[]> mapped, HashSet<int> reserved)
        {
            HashSet<int> inside = new HashSet<int>(patch.SelectMany(i => cells[i]));
            inside.ExceptWith(rim);
            if (inside.Any(n => n < fixedCount || reserved.Contains(n) || !incident[n].All(patch.Contains))) return false;
            int width = bottom.Length - 1, height = left.Length - 1;
            if (width * height > 1.25 * patch.Count) return false;
            int[] sides = left.Concat(right).Where(n => n >= fixedCount).ToArray();
            HashSet<int> outside = new HashSet<int>(sides.SelectMany(n => incident[n]));
            outside.ExceptWith(patch);
            if (outside.Any(i => cells[i].Any(reserved.Contains))) return false;
            int removed = inside.Count(n => incident[n].Count != 4);
            foreach (int n in sides)
            {
                if (incident[n].Count != 4) removed++;
                if (incident[n].Count(outside.Contains) != 2) removed--;
            }
            if (removed < 2) return false;
            //
            // The new interior interpolates the two CAD sides. Share a small band with the
            // free mesh during smoothing so a kink cannot simply move to the end of the grid.
            int[,] nodes = new int[width + 1, height + 1];
            double[][] trial = new double[points.Length + (width - 1) * (height - 1)][];
            Array.Copy(points, trial, points.Length);
            int next = points.Length;
            for (int i = 0; i <= width; i++)
            {
                for (int j = 0; j <= height; j++)
                {
                    if (j == 0) nodes[i, j] = bottom[i];
                    else if (j == height) nodes[i, j] = top[i];
                    else
                    {
                        int n = i == 0 ? left[j] : i == width ? right[j] : next++;
                        nodes[i, j] = n;
                        double[] a = points[bottom[i]], b = points[top[i]];
                        double t = (double)j / height;
                        trial[n] = new double[] { a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1]) };
                        if (n < points.Length)
                            for (int d = 0; d < 2; d++) trial[n][d] = (points[n][d] + trial[n][d]) / 2;
                    }
                }
            }
            List<int[]> grid = new List<int[]>();
            for (int i = 0; i < width; i++)
            {
                for (int j = 0; j < height; j++)
                    grid.Add(new int[] { nodes[i, j], nodes[i + 1, j], nodes[i + 1, j + 1], nodes[i, j + 1] });
            }
            int[][] before = patch.Concat(outside).Select(i => cells[i]).ToArray();
            int[][] after = grid.Concat(outside.Select(i => cells[i])).ToArray();
            int[] free = sides.Concat(Enumerable.Range(points.Length, next - points.Length)).ToArray();
            double floor = QuadSmoothing.GetMinScaledJacobian(points, before, orientation);
            double result = QuadSmoothing.SmoothRegion(trial, after, free, orientation, 8, 0.8);
            if (!(result >= Math.Max(0.45, floor - 1E-6))) return false;
            double oldCost = Distortion(points, before, orientation, out double oldWorst);
            double cost = Distortion(trial, after, orientation, out double worst);
            if (!(cost < 0.95 * oldCost && worst <= Math.Max(1.5, oldWorst))) return false;
            //
            foreach (int n in sides) placed[n] = trial[n];
            int shift = placed.Count - points.Length;
            for (int n = points.Length; n < next; n++) placed.Add(trial[n]);
            foreach (int[] cell in grid)
            {
                for (int k = 0; k < 4; k++)
                    if (cell[k] >= points.Length) cell[k] += shift;
                mapped.Add(cell);
            }
            reserved.UnionWith(before.SelectMany(cell => cell));
            return true;
        }
        // Mesh lines in the transition into a free mesh can turn abruptly even with acceptable angles.
        // Hold the original CAD nodes and limit backtracking to the neighbourhood of each bad corner.
        internal static bool SmoothTransitions(double[][] points, int[][] cells, int fixedCount, double orientation,
                                               bool alignWalls)
        {
            if (cells.Any(cell => cell.Length != 4)) return false;
            List<int>[] incident = new List<int>[points.Length];
            for (int i = 0; i < incident.Length; i++) incident[i] = new List<int>();
            for (int i = 0; i < cells.Length; i++)
                foreach (int n in cells[i]) incident[n].Add(i);
            if (!PatchLineSmoothing.GetBends(points.Length, cells, fixedCount, incident, false, out var bends) ||
                !bends.Exists(b => PatchLineSmoothing.LineLimits(points, b).Ratio > 4 ||
                                   PatchLineSmoothing.LineLimits(points, b).Cosine < Math.Cos(Math.PI / 8))) return false;
            double floor = QuadSmoothing.GetMinScaledJacobian(points, cells, orientation);
            if (!(floor > 0)) return false;
            bool changed = ReduceJumps(points, cells, fixedCount, incident, bends, orientation, floor);
            double best = PatchLineSmoothing.FlowCost(points, cells, incident);
            double cost = Distortion(points, cells, orientation, out double worst);
            double[][] kept = null;
            // Where a short trim or the curvature competes with the wall normal, evaluate both
            // smoothing weights against the same starting mesh, including its unchanged option.
            for (int pass = 0; pass < (alignWalls ? 2 : 1); pass++)
            {
                double[][] trial = QuadSmoothing.CopyPoints(points);
                if (!PatchLineSmoothing.Smooth(trial, cells, fixedCount, incident, orientation, false, bends, floor,
                                               true, pass == 1, protectTail: true)) continue;
                for (int step = 0; step < 4; step++)
                {
                    if (QuadSmoothing.GetMinScaledJacobian(trial, cells, orientation) >= floor &&
                        Distortion(trial, cells, orientation, out double nextWorst) <= cost * 1.05 && nextWorst <= worst * 1.02)
                    {
                        double flow = PatchLineSmoothing.FlowCost(trial, cells, incident);
                        if (flow < best)
                        {
                            kept = trial;
                            best = flow;
                        }
                        break;
                    }
                    for (int i = fixedCount; i < points.Length; i++)
                        for (int k = 0; k < 2; k++) trial[i][k] = (points[i][k] + trial[i][k]) / 2;
                }
            }
            if (kept == null) return changed;
            for (int i = fixedCount; i < points.Length; i++) points[i] = kept[i];
            return true;
        }
        // For each remaining abrupt pitch change, test a small slide of one station at a time.
        // Include both crossing lines and the neighbouring stations in the check.
        private static bool ReduceJumps(double[][] points, int[][] cells, int fixedCount, List<int>[] incident,
                                        List<(int A, int B, int C)> bends, double orientation, double floor)
        {
            if (!bends.Exists(b => PatchLineSmoothing.LineLimits(points, b).Ratio > 4)) return false;
            double maxRatio = cells.Max(cell => PatchLineSmoothing.EdgeRatioSquared(points, cell));
            List<int>[] affected = new List<int>[points.Length];
            for (int j = 0; j < bends.Count; j++)
            {
                var b = bends[j];
                foreach (int i in new[] { b.A, b.B, b.C })
                {
                    if (affected[i] == null) affected[i] = new List<int>();
                    affected[i].Add(j);
                }
            }
            bool changed = false;
            for (int pass = 0; pass < 3; pass++)
            {
                foreach (var b in bends)
                {
                    if (PatchLineSmoothing.LineLimits(points, b).Ratio <= 4) continue;
                    double[] a = points[b.A], mid = points[b.B], c = points[b.C];
                    double dx = 0.5 * (a[0] + c[0]) - mid[0], dy = 0.5 * (a[1] + c[1]) - mid[1];
                    foreach (int i in new[] { b.B, b.A, b.C })
                    {
                        if (i < fixedCount) continue;
                        int[][] local = incident[i].ConvertAll(q => cells[q]).ToArray();
                        double min = QuadSmoothing.GetMinScaledJacobian(points, local, orientation);
                        double limit = Math.Max(floor, Math.Min(min, Math.Max(0.55, min - 0.05)));
                        var limits = affected[i].ConvertAll(j => PatchLineSmoothing.LineLimits(points, bends[j]));
                        double cost = Distortion(points, local, orientation, out double worst);
                        double[] old = points[i];
                        bool accepted = false;
                        double step = i == b.B ? 0.6 : -0.6;
                        for (int k = 0; k < 5; k++, step *= 0.5)
                        {
                            points[i] = new[] { old[0] + step * dx, old[1] + step * dy };
                            if (QuadSmoothing.GetMinScaledJacobian(points, local, orientation) < limit ||
                                local.Any(cell => PatchLineSmoothing.EdgeRatioSquared(points, cell) > maxRatio) ||
                                Distortion(points, local, orientation, out double peak) > cost * 1.08 || peak > worst * 1.04)
                                continue;
                            bool valid = true;
                            for (int m = 0; m < limits.Count; m++)
                            {
                                var line = PatchLineSmoothing.LineLimits(points, bends[affected[i][m]]);
                                if (line.Cosine >= limits[m].Cosine - 0.003 && line.Ratio <= limits[m].Ratio) continue;
                                valid = false;
                                break;
                            }
                            if (!valid) continue;
                            changed = accepted = true;
                            break;
                        }
                        if (!accepted) points[i] = old;
                        else break;
                    }
                }
            }
            return changed;
        }
        // Inverse mean ratio at the corners penalizes shear and stretch even on an orthogonal mesh.
        private static double Distortion(double[][] points, int[][] cells, double orientation, out double worst)
        {
            double cost = 0;
            worst = 1;
            foreach (int[] cell in cells)
            {
                int m = cell.Length;
                for (int k = 0; k < m; k++)
                {
                    double[] a = points[cell[(k + m - 1) % m]], b = points[cell[k]], c = points[cell[(k + 1) % m]];
                    double u = PatchPiece.GetDistance(a, b), v = PatchPiece.GetDistance(b, c);
                    double quality = QuadSmoothing.GetElementScaledJacobian(points, cell, k, orientation);
                    double stretch = (u / v + v / u) / (2 * quality);
                    worst = Math.Max(worst, stretch);
                    cost += (stretch - 1) / m;
                }
            }
            return cost / cells.Length;
        }
    }
}
