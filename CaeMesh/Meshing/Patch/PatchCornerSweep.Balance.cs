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
    internal sealed partial class PatchCornerSweep
    {
        // Methods                                                                                                                  
        // A complete sweep can still be twisted by a whole bore interval. The two sides of the
        // strip cannot change that assignment independently. Rebalance the entire single-bore patch.
        internal bool Balance(ref double[][] points, ref int[][] cells, int count, int[] arc, HashSet<int> hole,
                              HashSet<(int, int)> barriers, double orientation, double floor, double minSize,
                              int seam,
                              HashSet<int> held, out int[][] strip, bool align = false)
        {
            strip = null;
            if (arc.Length < 3 || arc.Length >= hole.Count) return false;
            double[][] p = points;
            int[][] original = cells;
            var degree = new int[p.Length];
            var next = new Dictionary<int, int>();
            var bore = new Dictionary<int, int>();
            var owner = new Dictionary<(int, int), int>();
            for (int q = 0; q < cells.Length; q++)
            {
                int[] cell = cells[q];
                for (int k = 0; k < 4; k++)
                {
                    int a = cell[k], b = cell[(k + 1) % 4];
                    degree[a]++;
                    if (owner.ContainsKey((a, b))) return false;
                    owner.Add((a, b), q);
                }
            }
            foreach (var edge in owner.Keys)
            {
                int a = edge.Item1, b = edge.Item2;
                if (a >= count || b >= count || owner.ContainsKey((b, a))) continue;
                if (next.ContainsKey(a)) return false;
                next.Add(a, b);
                if (hole.Contains(a))
                {
                    if (!hole.Contains(b) || bore.ContainsKey(b)) return false;
                    bore.Add(b, a);
                }
            }
            // Trace the two tangent columns to measure their actual phase on the fixed bore.
            int Trace(int a, int from, out int depth)
            {
                depth = 0;
                do
                {
                    if (!owner.TryGetValue((a, from), out int q)) return -1;
                    int[] cell = original[q];
                    int b = cell[(Array.IndexOf(cell, a) + 3) % 4];
                    from = cell[(Array.IndexOf(cell, a) + 2) % 4];
                    a = b;
                    if (++depth > original.Length || a >= count && degree[a] != 4) return -1;
                } while (a >= count);
                return a;
            }
            if (arc.Any(n => degree[n] != 2)) return false;
            int root = Trace(arc[0], arc[1], out int rows);
            int last = arc.Last();
            if (!next.TryGetValue(last, out int beyond)) return false;
            int end = Trace(last, beyond, out int height);
            if (!hole.Contains(root) || !hole.Contains(end) || rows < 2 || rows != height || bore.Count != hole.Count) return false;
            int[] ring = new int[hole.Count];
            ring[0] = root;
            for (int i = 1; i < ring.Length; i++) ring[i] = bore[ring[i - 1]];
            if (ring[arc.Length - 1] != end) return false;
            // Correct a mismatch of nearly one nominal interval or more before trying a pure rotation.
            double mismatch = Math.Abs(arc.Length - 1 - ring.Length * _angle / (2 * Math.PI));
            if (seam >= 0 && (align || mismatch > 0.75) &&
                MatchSpan(ref points, ref cells, count, arc, ring, rows, seam, held, owner, orientation, floor, minSize, out strip))
                return true;
            double[] a0 = _start, a1 = _end;
            if (PatchPiece.GetDistance(p[arc[0]], a0) > PatchPiece.GetDistance(p[arc[0]], a1)) (a0, a1) = (a1, a0);
            int Inner(int j) { return ring[(j % ring.Length + ring.Length) % ring.Length]; }
            double Error(int shift)
            {
                return PatchPiece.GetDistance(p[Inner(shift)], a0) +
                       PatchPiece.GetDistance(p[Inner(shift + arc.Length - 1)], a1);
            }
            int phase = Enumerable.Range(0, ring.Length).OrderBy(Error).First();
            double pitch = PatchPiece.GetDistance(p[root], p[ring[1]]);
            bool rebuilt = false;
            if (phase != 0 && pitch > 0 && Error(0) - Error(phase) >= 0.75 * pitch && Error(phase) <= 1.25 * pitch)
            {
                if (!Rebuild(ref points, ref cells, count, arc, hole, barriers, owner, ring, phase, rows, orientation, floor))
                {
                    var cuts = Isolate(original, owner, next, degree, count, arc, rows, barriers);
                    if (cuts == null ||
                        !Rebuild(ref points, ref cells, count, arc, hole, cuts, owner, ring, phase, rows, orientation, floor))
                        return false;
                }
                rebuilt = true;
            }
            // Even a perfectly aligned bore can leave the outer rim undersampled. Check the final
            // connectivity, since rotating a single-bore patch can change the first column.
            if (seam < 0 || mismatch >= 1E-6 || rows < 3 || !(_boreRadius > 0) || hole.Overlaps(held)) return rebuilt;
            if (rebuilt)
            {
                ring = ring.Skip(phase).Concat(ring.Take(phase)).ToArray();
                owner.Clear();
                for (int q = 0; q < cells.Length; q++)
                    for (int j = 0; j < 4; j++) owner.Add((cells[q][j], cells[q][(j + 1) % 4]), q);
            }
            double start = Angle(points[arc[0]], _cornerCentre);
            int sign = Math.Sin(Angle(points[arc.Last()], _cornerCentre) - start) > 0 ? 1 : -1;
            for (int j = 0; j < arc.Length; j++)
            {
                double a = start + sign * _angle * j / (arc.Length - 1);
                if (Math.Cos(Angle(points[arc[j]], _cornerCentre) - a) < 1 - 1E-10 ||
                    Math.Cos(Angle(points[ring[j]], _boreCentre) - a) < 1 - 1E-10 ||
                    Math.Abs(PatchPiece.GetDistance(points[ring[j]], _boreCentre) / _boreRadius - 1) > 1E-8) return rebuilt;
            }
            var fixedStrip = new HashSet<int>(held);
            strip = TraceStrip(cells, owner, arc, ring, count, rows, fixedStrip);
            if (strip == null) return rebuilt;
            held.UnionWith(fixedStrip);
            return rebuilt;
        }
        private static double Angle(double[] a, double[] c)
        {
            return Math.Atan2(a[1] - c[1], a[0] - c[0]);
        }
        private static int[][] TraceStrip(int[][] cells, Dictionary<(int, int), int> owner, int[] arc, int[] ring,
                                          int count, int rows, HashSet<int> fixedStrip)
        {
            int k = arc.Length - 1;
            int[][] grid = new int[rows + 1][];
            grid[0] = arc;
            int[] top = arc;
            for (int i = 1; i <= rows; i++)
            {
                int[] bottom = new int[k + 1];
                for (int j = 0; j < k; j++)
                {
                    if (!owner.TryGetValue((top[j], top[j + 1]), out int q)) return null;
                    int[] cell = cells[q];
                    int a = Array.IndexOf(cell, top[j]);
                    int u = cell[(a + 3) % 4], v = cell[(a + 2) % 4];
                    if (j > 0 && u != bottom[j]) return null;
                    bottom[j] = u;
                    bottom[j + 1] = v;
                }
                if (i == rows)
                {
                    if (!bottom.SequenceEqual(ring.Take(k + 1))) return null;
                    break;
                }
                foreach (int id in bottom)
                    if (id < count || !fixedStrip.Add(id)) return null;
                grid[i] = bottom;
                top = bottom;
            }
            grid[rows] = ring;
            return grid;
        }
        // Match a complete strip to the angular span of its CAD arc. Fix the seam of the closed
        // curve, rotating the connectivity there if an end column must land on the seam itself.
        private bool MatchSpan(ref double[][] points, ref int[][] cells, int count, int[] arc, int[] ring, int rows,
                               int seam, HashSet<int> held, Dictionary<(int, int), int> owner, double orientation, double floor,
                               double minSize, out int[][] strip)
        {
            strip = null;
            double[][] p = points;
            int k = arc.Length - 1, n = ring.Length;
            int fixedIndex = Array.IndexOf(ring, seam);
            if (rows < 2 || fixedIndex < 0 || ring.Any(held.Contains) || !(_boreRadius > 0)) return false;
            if (rows == 2 && PatchPiece.GetDistance(_cornerCentre, _boreCentre) > 1E-8 * _boreRadius) return false;
            foreach (int id in ring)
                if (Math.Abs(PatchPiece.GetDistance(p[id], _boreCentre) / _boreRadius - 1) > 1E-8) return false;
            double start = Angle(p[arc[0]], _cornerCentre);
            int sign = Math.Sin(Angle(p[arc[k]], _cornerCentre) - start) > 0 ? 1 : -1;
            double turn = 2 * Math.PI;
            double anchor = ((Angle(p[seam], _boreCentre) - start) * sign + turn) % turn;
            if (anchor > turn - 1E-6) anchor = 0;
            double pitch = _angle / k;
            double rest = (turn - _angle) / (n - k);
            int pin = anchor <= _angle ? (int)Math.Round(anchor / pitch) : k + (int)Math.Round((anchor - _angle) / rest);
            if (rows == 2)
            {
                if (fixedIndex <= k || anchor <= _angle || k <= n * _angle / turn) return false;
                pin = fixedIndex;
            }
            // The CAD vertex may lie on the swept span only at a matching station.
            if (pin == n || (pin <= k && Math.Abs(pin * pitch - anchor) > 1E-6)) return false;
            int Index(int j) { return ring[(j + fixedIndex - pin + n) % n]; }
            var trial = (double[][])p.Clone();
            for (int i = count; i < p.Length; i++) trial[i] = (double[])p[i].Clone();
            var fixedStrip = new HashSet<int>(held);
            int[][] grid = TraceStrip(cells, owner, arc, ring, count, rows, fixedStrip);
            if (grid == null) return false;
            int[] stations = Enumerable.Range(0, n).Select(Index).ToArray();
            int[][] joined;
            if (rows == 2)
            {
                // Both rows are attached to a curve. Give the coarser side room for a normal end
                // column without forcing a large interval between the end of the sweep and the seam.
                double left = (turn - anchor) / (n - pin);
                double right = (anchor - _angle) / (pin - k);
                bool first = left > right;
                double step = first ? (turn - anchor) / (n - pin + 2) : (anchor - _angle) / (pin - k + 2);
                if (Math.Max(left, right) < 1.5 * pitch || step < 0.7 * pitch ||
                    2 * _boreRadius * Math.Sin(Math.Min(step, pitch) / 2) < minSize) return false;
                joined = SplitTangentFan(cells, grid, first, count, fixedStrip, ref trial, ref stations);
                if (joined == null) return false;
                if (!first) pin += 2;
                n = stations.Length;
            }
            else
            {
                var map = new Dictionary<int, int>();
                for (int j = 0; j < n; j++) map.Add(ring[j], stations[j]);
                joined = cells.Select(c => c.Any(map.ContainsKey) ?
                    c.Select(i => map.TryGetValue(i, out int id) ? id : i).ToArray() : c).ToArray();
            }
            for (int j = 0; j < n; j++)
            {
                int id = stations[j];
                if (id == seam) continue;
                double t;
                if (j <= k) t = pitch * j;
                else if (pin <= k) t = _angle + (j - k) * rest;
                else if (j < pin) t = _angle + (anchor - _angle) * (j - k) / (pin - k);
                else t = anchor + (turn - anchor) * (j - pin) / (n - pin);
                double a = start + sign * t;
                trial[id] = new[] { _boreCentre[0] + _boreRadius * Math.Cos(a), _boreCentre[1] + _boreRadius * Math.Sin(a) };
            }
            for (int j = 0; j < n; j++)
            {
                double a = PatchPiece.GetDistance(trial[stations[j]], trial[stations[(j + 1) % n]]);
                double b = PatchPiece.GetDistance(trial[stations[j]], trial[stations[(j + n - 1) % n]]);
                if (!(Math.Max(a, b) < 2 * Math.Min(a, b))) return false;
            }
            // Follow every column of the structured sector before changing any node ids.
            // Use geometric radial spacing for similar element shapes. With different centres,
            // keep the first and last interval normal and absorb the offset in the middle rows.
            double outerRadius = PatchPiece.GetDistance(p[arc[0]], _cornerCentre);
            for (int j = 0; j <= k; j++)
            {
                double offset = Angle(p[arc[j]], _cornerCentre) - start - sign * pitch * j;
                if (Math.Cos(offset) < 1 - 1E-10) return false;
            }
            for (int i = 1; i < rows; i++)
            {
                Contour(i, rows, outerRadius, out double x, out double y, out double radius);
                for (int j = 0; j <= k; j++)
                {
                    double a = start + sign * pitch * j;
                    trial[grid[i][j]] = new[] { x + radius * Math.Cos(a), y + radius * Math.Sin(a) };
                }
            }
            var band = new HashSet<int>(stations);
            band.UnionWith(fixedStrip.Except(held));
            // Relax the adjoining cells with the new strip and every shared interface fixed.
            int[] near = joined.Where(c => c.Any(band.Contains)).SelectMany(c => c).Distinct().ToArray();
            foreach (int id in near)
                if (id >= count && !held.Contains(id)) band.Add(id);
            int[] free = band.Where(i => i >= count && !fixedStrip.Contains(i)).ToArray();
            int[][] local = joined.Where(c => c.Any(band.Contains)).ToArray();
            if (free.Length == 0) return false;
            QuadSmoothing.SmoothRegion(trial, local, free, orientation, 30, floor + 0.08);
            double fit = PatchSweepTopology.Fit(trial, local, free, count, orientation, floor, true);
            if (double.IsInfinity(fit) || double.IsNaN(fit)) return false;
            bool valid = Align(trial, joined, fixedStrip, count, new HashSet<int>(free), orientation, true);
            double quality = QuadSmoothing.GetMinScaledJacobian(trial, joined, orientation);
            if (!valid || !(quality >= floor - 1E-8)) return false;
            // Keep the full ring in sweep order so the first unswept intervals are available for grading.
            grid[rows] = stations;
            strip = grid;
            held.UnionWith(fixedStrip);
            points = trial;
            cells = joined;
            return true;
        }

        // A three-quad fan at the bore leaves two quads on the unswept side of the tangent.
        // Split that pair into three, transferring the extra edge to a regular interior node.
        // The two new bore stations are consecutive, in reverse order to the face boundary.
        private static int[][] SplitTangentFan(int[][] cells, int[][] grid, bool first, int count, HashSet<int> held,
                                               ref double[][] points, ref int[] stations)
        {
            int k = grid[0].Length - 1;
            int at = first ? 0 : k, delta = first ? -1 : 1;
            int a = grid[1][at], b = stations[at];
            int next = stations[(at + delta + stations.Length) % stations.Length];
            int flank = -1, outer = -1, incidence = 0;
            for (int q = 0; q < cells.Length; q++)
            {
                int[] cell = cells[q];
                if (!cell.Contains(b)) continue;
                incidence++;
                if (cell.Contains(a) && !cell.Contains(stations[at - delta])) flank = q;
                if (cell.Contains(next)) outer = q;
            }
            if (incidence != 3 || flank < 0 || outer < 0 || flank == outer) return null;
            int[] sideCell = cells[flank], rimCell = cells[outer];
            int index = Array.IndexOf(sideCell, b);
            int direction = sideCell[(index + 1) % 4] == a ? 1 : -1;
            int side = sideCell[(index + 2) % 4], tip = sideCell[(index - direction + 4) % 4];
            if (side < count || tip < count || held.Contains(side) || held.Contains(tip) || !rimCell.Contains(tip) ||
                cells.Count(c => c.Contains(side)) != 4) return null;
            //
            int near = points.Length, far = near + 1;
            Array.Resize(ref points, far + 1);
            held.Add(near);
            held.Add(far);
            int[][] joined = new int[cells.Length + 1][];
            cells.CopyTo(joined, 0);
            joined[flank] = (int[])sideCell.Clone();
            joined[outer] = (int[])rimCell.Clone();
            joined[flank][(index - direction + 4) % 4] = near;
            joined[outer][Array.IndexOf(rimCell, b)] = far;
            joined[cells.Length] = direction > 0 ? new[] { near, side, tip, far } : new[] { near, far, tip, side };
            int split = first ? stations.Length : k + 1;
            int[] extra = first ? new[] { far, near } : new[] { near, far };
            stations = stations.Take(split).Concat(extra).Concat(stations.Skip(split)).ToArray();
            return joined;
        }
        private void Contour(int i, int rows, double outerRadius, out double x, out double y, out double radius)
        {
            double w = rows == 2 ? 0.5 * i : Math.Max(0, Math.Min(1, (double)(i - 1) / (rows - 2)));
            x = (1 - w) * _cornerCentre[0] + w * _boreCentre[0];
            y = (1 - w) * _cornerCentre[1] + w * _boreCentre[1];
            radius = _boreRadius * Math.Pow(outerRadius / _boreRadius, 1 - (double)i / rows);
        }

        // A web can join several bores in one patch. Follow regular transverse rows from
        // either side of the arc to their first common node. Neither cut may cross a seam.
        private static HashSet<(int, int)> Isolate(int[][] cells, Dictionary<(int, int), int> owner,
            Dictionary<int, int> next, int[] degree, int count, int[] arc, int rows, HashSet<(int, int)> barriers)
        {
            var previous = new Dictionary<int, int>();
            foreach (var pair in next)
            {
                if (previous.ContainsKey(pair.Value)) return null;
                previous.Add(pair.Value, pair.Key);
            }
            var held = new HashSet<int>(barriers.Select(edge => edge.Item1));
            List<List<int>> Paths(int start, Dictionary<int, int> along)
            {
                var paths = new List<List<int>>();
                int a = start;
                for (int j = 1; j <= rows + 2; j++)
                {
                    if (!along.TryGetValue(a, out a) || degree[a] != 2 || held.Contains(a) || !next.ContainsKey(a)) break;
                    if (j < 2) continue;
                    var path = new List<int> { a };
                    int from = next[a], n = a;
                    while (path.Count <= 3 * rows)
                    {
                        if (!owner.TryGetValue((n, from), out int q)) break;
                        int[] cell = cells[q];
                        int k = Array.IndexOf(cell, n);
                        from = cell[(k + 2) % 4];
                        n = cell[(k + 3) % 4];
                        if (n < count || degree[n] != 4 || held.Contains(n) || path.Contains(n)) break;
                        path.Add(n);
                    }
                    if (path.Count > rows) paths.Add(path);
                }
                return paths;
            }
            var right = Paths(arc.Last(), next);
            int best = int.MaxValue;
            HashSet<(int, int)> cuts = null;
            foreach (var a in Paths(arc[0], previous))
            {
                foreach (var b in right)
                {
                    int i = a.FindIndex(b.Contains);
                    if (i <= rows) continue;
                    int j = b.IndexOf(a[i]);
                    if (j <= rows || a.Intersect(b).Count() != 1) continue;
                    int score = Math.Abs(i - 2 * rows) + Math.Abs(j - 2 * rows);
                    if (score >= best) continue;
                    best = score;
                    cuts = new HashSet<(int, int)>(barriers);
                    void Add(List<int> path, int end)
                    {
                        for (int k = 1; k <= end; k++)
                        {
                            cuts.Add((path[k - 1], path[k]));
                            cuts.Add((path[k], path[k - 1]));
                        }
                    }
                    Add(a, i);
                    Add(b, j);
                }
            }
            return cuts;
        }
        private static bool Rebuild(ref double[][] points, ref int[][] cells, int count, int[] arc, HashSet<int> hole,
                                    HashSet<(int, int)> barriers, Dictionary<(int, int), int> owner, int[] ring,
                                    int phase, int rows, double orientation, double floor)
        {
            int Inner(int j) { return ring[(j % ring.Length + ring.Length) % ring.Length]; }
            double[][] p = points;
            int[][] original = cells;
            if (!owner.TryGetValue((arc[0], arc[1]), out int first)) return false;
            var region = new List<int> { first };
            var taken = new HashSet<int> { first };
            var next = new Dictionary<int, int>();
            var bore = new Dictionary<int, int>();
            var degree = new Dictionary<int, int>();
            for (int i = 0; i < region.Count; i++)
            {
                int[] cell = original[region[i]];
                for (int k = 0; k < 4; k++)
                {
                    int a = cell[k], b = cell[(k + 1) % 4];
                    degree.TryGetValue(a, out int n);
                    degree[a] = n + 1;
                    if (!barriers.Contains((a, b)) && owner.TryGetValue((b, a), out int q))
                    {
                        if (taken.Add(q)) region.Add(q);
                    }
                    else if (hole.Contains(a))
                    {
                        if (!hole.Contains(b) || bore.ContainsKey(b)) return false;
                        bore.Add(b, a);
                    }
                    else
                    {
                        if (next.ContainsKey(a)) return false;
                        next.Add(a, b);
                    }
                }
            }
            if (bore.Count != hole.Count || hole.Any(n => degree[n] != 2)) return false;
            // Keep the three existing corner transitions and the same number of rows across the arc.
            // Fixed interfaces may end on either the wall or a geometric vertex.
            if (next.Keys.Count(n => degree[n] == 1) != 3 || next.Keys.Any(n => degree[n] > 2) ||
                degree.Any(d => !next.ContainsKey(d.Key) && !hole.Contains(d.Key) && (d.Key < count || d.Value < 4))) return false;
            int[] sides = new int[3];
            var rim = new List<int>();
            int v = arc[0];
            do
            {
                rim.Add(v);
                if (!next.TryGetValue(v, out v) || rim.Count > next.Count) return false;
            } while (v != arc[0]);
            if (rim.Count != next.Count || !rim.Take(arc.Length).SequenceEqual(arc)) return false;
            int start = rim.FindLastIndex(n => degree[n] == 1);
            if (start < arc.Length) return false;
            int lead = rim.Count - start;
            int[] outer = rim.Skip(start).Concat(rim.Take(start)).ToArray();
            int[] at = Enumerable.Range(0, outer.Length).Where(i => degree[outer[i]] == 1).ToArray();
            if (at[1] <= lead + arc.Length - 1) return false;
            for (int i = 0; i < 3; i++) sides[i] = (i == 2 ? outer.Length : at[i + 1]) - at[i];
            //
            // Each extra row on a side consumes one interval at each neighbouring corner.
            // The common inner rings account for the remainder of the measured sweep depth.
            int excess = outer.Length - ring.Length;
            if (excess < 6 || excess % 2 != 0) return false;
            double best = double.MaxValue;
            int[] thickness = null;
            int[] anchors = null;
            for (int r0 = 1; r0 < rows && r0 <= excess / 2 - 2; r0++)
            {
                for (int r2 = 1; r2 < lead && r2 < excess / 2 - r0; r2++)
                {
                    int[] r = { r0, excess / 2 - r0 - r2, r2 };
                    if (r[1] >= sides[0] - lead - arc.Length + 1) continue;
                    int[] offsets = new int[3];
                    int offset = phase - lead + r2;
                    double score = 0;
                    for (int i = 0; i < 3; i++)
                    {
                        int width = sides[i] - r[(i + 2) % 3] - r[(i + 1) % 3];
                        if (width < 2)
                        {
                            score = double.MaxValue;
                            break;
                        }
                        offsets[i] = offset;
                        double distance = PatchPiece.GetDistance(p[outer[at[i]]], p[Inner(offset)]);
                        score += distance * distance;
                        offset += width;
                    }
                    if (score >= best) continue;
                    best = score;
                    thickness = r;
                    anchors = offsets;
                }
            }
            if (thickness == null) return false;
            // The common ring and three side strips meet at three five-valent nodes.
            // Each outer corner is filled by one rectangle between its two neighbouring strips.
            int rings = rows - thickness[0];
            long size = (long)rings * ring.Length;
            for (int i = 0; i < 3; i++)
                size += (long)thickness[i] * (sides[i] - thickness[(i + 1) % 3]);
            if (size > 1.5 * region.Count) return false;
            var uv = new List<double[]>(p);
            var result = new List<int[]>();
            int Wall(int i) { return outer[(i + outer.Length) % outer.Length]; }
            List<int> Chain(int a, int b, int steps)
            {
                var chain = new List<int> { a };
                for (int j = 1; j < steps; j++)
                {
                    chain.Add(uv.Count);
                    double t = (double)j / steps;
                    uv.Add(new[] { (1 - t) * uv[a][0] + t * uv[b][0], (1 - t) * uv[a][1] + t * uv[b][1] });
                }
                chain.Add(b);
                return chain;
            }
            var left = new List<int>[3];
            var right = new List<int>[3];
            for (int i = 0; i < 3; i++)
            {
                int forward = thickness[(i + 2) % 3], back = thickness[i];
                int corner = at[i];
                int[] top = Enumerable.Range(0, forward + 1).Select(j => Wall(corner + j)).ToArray();
                var side = Enumerable.Range(0, back + 1).Select(j => Wall(corner - j)).ToList();
                int inside = Inner(anchors[i]);
                int joint = uv.Count;
                double t = rings / (rings + Math.Sqrt(forward * forward + back * back));
                double[] x = p[inside], y = p[top[0]];
                uv.Add(new[] { (1 - t) * x[0] + t * y[0], (1 - t) * x[1] + t * y[1] });
                left[i] = Chain(top.Last(), joint, back);
                right[i] = Chain(side.Last(), joint, forward);
                result.AddRange(PatchSweepTopology.MappedStrip(uv, top, right[i].ToArray(), side, left[i]));
                int[] spoke = Chain(joint, inside, rings).Skip(1).ToArray();
                left[i].AddRange(spoke);
                right[i].AddRange(spoke);
            }
            for (int i = 0; i < 3; i++)
            {
                int j = (i + 1) % 3, skip = thickness[(i + 2) % 3];
                int width = sides[i] - skip - thickness[j];
                int[] top = Enumerable.Range(0, width + 1).Select(k => Wall(at[i] + skip + k)).ToArray();
                int[] bottom = Enumerable.Range(0, width + 1).Select(k => Inner(anchors[i] + k)).ToArray();
                result.AddRange(PatchSweepTopology.MappedStrip(uv, top, bottom, left[i], right[j]));
            }
            double[][] trial = uv.ToArray();
            int[] free = Enumerable.Range(p.Length, trial.Length - p.Length).ToArray();
            int[][] local = result.ToArray();
            double minimum = Math.Max(floor, 0.705);
            QuadSmoothing.SmoothRegion(trial, local, free, orientation, 22, minimum + 0.08);
            // Fit only sees the patch. Check the final quality after straightening through the shared rows.
            PatchSweepTopology.Fit(trial, local, free, count, orientation, minimum, true);
            if (QuadSmoothing.GetMinScaledJacobian(trial, local, orientation) < minimum) return false;
            int[][] joined = original.Where((cell, q) => !taken.Contains(q)).Concat(result).ToArray();
            if (!Align(trial, joined, new HashSet<int>(next.Keys), count, new HashSet<int>(free), orientation, true) ||
                !(QuadSmoothing.GetMinScaledJacobian(trial, local, orientation) >= minimum) ||
                local.Any(cell => PatchLineSmoothing.EdgeRatioSquared(trial, cell) > 3.2 * 3.2)) return false;
            points = trial;
            cells = joined;
            return true;
        }

    }
}
