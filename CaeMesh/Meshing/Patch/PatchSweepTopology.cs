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
    /// Replaces the quads between a rounded shoulder and a facing hole. Four existing chains close the cut.
    /// Two transition blocks absorb the excess shoulder intervals and leave a mapped strip in between.
    /// </summary>
    internal static class PatchSweepTopology
    {
        // Static methods                                                                                                           
        internal static bool Rebuild(ref double[][] points, ref int[][] cells, int fixedCount, List<List<int>> loops,
                                     List<int>[] incident, double orientation, out int firstNew)
        {
            firstNew = points.Length;
            double[][] p = points;
            int[][] original = cells;
            double floor = QuadSmoothing.GetMinScaledJacobian(p, original, orientation);
            if (!(floor > 0) || !PatchLineSmoothing.GetBends(p.Length, cells, fixedCount, incident, false, out var bends))
                return false;
            var next = new Dictionary<(int, int), int>();
            foreach (var b in bends)
            {
                next[(b.A, b.B)] = b.C;
                next[(b.C, b.B)] = b.A;
            }
            var owner = new Dictionary<(int, int), int>();
            for (int q = 0; q < cells.Length; q++)
            {
                int[] cell = cells[q];
                for (int j = 0; j < 4; j++) owner[(cell[j], cell[(j + 1) % 4])] = q;
            }
            var holes = new List<int>[fixedCount];
            foreach (var loop in loops)
            {
                if (loop.Count >= 8 && loop.All(i => incident[i].Count == 2) &&
                    Enumerable.Range(0, loop.Count).All(k => Turn(p, loop, k, orientation) < 0))
                    foreach (int i in loop) holes[i] = loop;
            }
            var deleted = new HashSet<int>();
            var added = new List<int[]>();
            var result = new List<double[]>(p);
            var reserved = new HashSet<int>();
            foreach (var loop in loops)
            {
                int n = loop.Count;
                if (holes[loop[0]] != null) continue;
                int Node(int k) { return loop[(k + n) % n]; }
                bool Curved(int k)
                {
                    double turn = Turn(p, loop, (k + n) % n, orientation);
                    return incident[Node(k)].Count == 2 && turn > 0.02 && turn < 0.8;
                }
                List<int> Across(int k)
                {
                    int i = Node(k);
                    if (incident[i].Count != 2 || !owner.TryGetValue((i, Node(k + 1)), out int q)) return null;
                    int[] cell = original[q];
                    int j = cell[(Array.IndexOf(cell, i) + 3) % 4];
                    var line = new List<int> { i, j };
                    while (j >= fixedCount)
                    {
                        if (line.Count > 10 || !next.TryGetValue((i, j), out int v)) return null;
                        i = j;
                        j = v;
                        line.Add(j);
                    }
                    return line.Count >= 4 && holes[j] != null ? line : null;
                }
                for (int first = 0; first < n; first++)
                {
                    if (!Curved(first) || Curved(first - 1)) continue;
                    int last = first;
                    while (last - first < n && Curved(last + 1)) last++;
                    if (last - first < 4 || last - first > n - 2) continue;
                    double angle = 0;
                    for (int k = first; k <= last; k++) angle += Turn(p, loop, k % n, orientation);
                    if (angle < 0.7 || angle > 2.8) continue;
                    double best = double.NegativeInfinity;
                    List<int[]> replacement = null;
                    HashSet<int> cut = null;
                    double[][] chosen = null;
                    HashSet<int> changed = null;
                    int[] moved = null;
                    for (int start = first; start >= first - 3; start--)
                    {
                        List<int> left = Across(start);
                        if (left == null) break;
                        for (int end = last; end <= last + 3; end++)
                        {
                            List<int> right = Across(end);
                            if (right == null || end - start >= n) break;
                            List<int> hole = holes[left.Last()];
                            if (hole != holes[right.Last()]) break;
                            int h = hole.IndexOf(left.Last());
                            int m = (h - hole.IndexOf(right.Last()) + hole.Count) % hole.Count;
                            if (m < 4 || m > hole.Count / 2 || end - start <= m) continue;
                            int[] outer = Enumerable.Range(start, end - start + 1).Select(Node).ToArray();
                            int[] inner = Enumerable.Range(0, m + 1).Select(j => hole[(h - j + hole.Count) % hole.Count]).ToArray();
                            var remove = Cut(original, owner, outer, inner, left, right);
                            if (remove == null || remove.Overlaps(reserved)) continue;
                            if (remove.SelectMany(q => original[q]).Where(i => i >= fixedCount).Distinct()
                                      .Sum(i => Math.Abs(incident[i].Count - 4)) < 4) continue;
                            var seam = left.Concat(right).Where(v => v >= fixedCount).ToArray();
                            var neighbours = new HashSet<int>(seam.SelectMany(v => incident[v]));
                            neighbours.ExceptWith(remove);
                            if (neighbours.Overlaps(reserved)) continue;
                            int a = left.Count - 1, b = right.Count - 1;
                            // Preserve a second continuous ring when the bore already has one.
                            int rings = hole.All(i =>
                            {
                                int[] cell = original[incident[i][0]];
                                int k = Array.IndexOf(cell, i);
                                int j = cell[(k + 1) % 4];
                                if (j < fixedCount) j = cell[(k + 3) % 4];
                                return j >= fixedCount && incident[j].Count == 4;
                            }) ? 2 : 1;
                            // With s contour rows, the shoulders consume (a - s) + (b - s) + 2 * depth intervals.
                            int excess = end - start - m;
                            for (int s = 2; s < Math.Min(a, b); s++)
                            {
                                int depth = (excess - a - b) / 2 + s;
                                if (depth < 1 || 2 * depth + a + b - 2 * s != excess) continue;
                                for (int top = 1; top <= s - rings; top++)
                                {
                                    var uv = new List<double[]>(p);
                                    foreach (int i in seam) uv[i] = (double[])p[i].Clone();
                                    var patch = Strip(uv, outer, inner, left, right, top, s - top, depth);
                                    int[] free = Enumerable.Range(p.Length, uv.Count - p.Length).ToArray();
                                    double[][] trial = uv.ToArray();
                                    int[][] local = patch.Concat(neighbours.Select(q => original[q])).ToArray();
                                    double quality = QuadSmoothing.SmoothRegion(trial, local, free.Concat(seam).ToArray(),
                                                                                orientation, 22, 0.82);
                                    if (!(quality >= floor && quality >= 0.68)) continue;
                                    double score = Fit(trial, local, free.Concat(seam).ToArray(), fixedCount, orientation,
                                                       Math.Max(floor, 0.705)) + 0.045 * m;
                                    if (!(score > best)) continue;
                                    best = score;
                                    chosen = trial;
                                    cut = remove;
                                    replacement = patch;
                                    changed = neighbours;
                                    moved = seam;
                                }
                            }
                        }
                    }
                    if (chosen == null) continue;
                    foreach (int i in moved) result[i] = chosen[i];
                    int offset = result.Count - p.Length;
                    result.AddRange(chosen.Skip(p.Length));
                    foreach (var cell in replacement) added.Add(cell.Select(i => i < p.Length ? i : i + offset).ToArray());
                    deleted.UnionWith(cut);
                    reserved.UnionWith(cut);
                    reserved.UnionWith(changed);
                }
            }
            if (deleted.Count == 0) return false;
            var kept = original.Where((cell, q) => !deleted.Contains(q)).Concat(added).ToArray();
            int[] used = kept.SelectMany(cell => cell).Distinct().OrderBy(i => i).ToArray();
            if (used.Length < fixedCount || used[fixedCount - 1] != fixedCount - 1) return false;
            // A conforming all-quad replacement preserves V - F and every directed boundary edge.
            if (used.Length - p.Length != kept.Length - original.Length) return false;
            var edges = new HashSet<(int, int)>();
            foreach (int[] cell in kept)
                for (int j = 0; j < 4; j++)
                    if (!edges.Add((cell[j], cell[(j + 1) % 4]))) return false;
            foreach (var edge in owner.Keys)
                if (!owner.ContainsKey((edge.Item2, edge.Item1)) && !edges.Contains(edge)) return false;
            foreach (var edge in edges)
                if (!edges.Contains((edge.Item2, edge.Item1)) &&
                    (!owner.ContainsKey(edge) || owner.ContainsKey((edge.Item2, edge.Item1)))) return false;
            int[] map = new int[result.Count];
            for (int i = 0; i < used.Length; i++) map[used[i]] = i;
            firstNew = used.Length - (result.Count - p.Length);
            points = used.Select(i => result[i]).ToArray();
            cells = kept.Select(cell => cell.Select(i => map[i]).ToArray()).ToArray();
            return true;
        }
        internal static double Turn(double[][] p, List<int> loop, int k, double orientation)
        {
            double[] a = p[loop[(k + loop.Count - 1) % loop.Count]], b = p[loop[k]], c = p[loop[(k + 1) % loop.Count]];
            double u = b[0] - a[0], v = b[1] - a[1], x = c[0] - b[0], y = c[1] - b[1];
            return Math.Atan2(orientation * (u * y - v * x), u * x + v * y);
        }
        private static HashSet<int> Cut(int[][] cells, Dictionary<(int, int), int> owner, params IList<int>[] sides)
        {
            var rim = new HashSet<(int, int)>();
            for (int k = 0; k < 4; k++)
            {
                IList<int> side = sides[k];
                for (int j = 1; j < side.Count; j++)
                {
                    int a = side[j - 1], b = side[j];
                    if (!rim.Add(k == 1 || k == 2 ? (b, a) : (a, b))) return null;
                }
            }
            if (rim.Select(pair => pair.Item1).Distinct().Count() != rim.Count) return null;
            var stack = new Stack<int>();
            stack.Push(owner[(sides[0][0], sides[0][1])]);
            var remove = new HashSet<int>();
            int reached = 0;
            while (stack.Count > 0)
            {
                int q = stack.Pop();
                if (!remove.Add(q)) continue;
                if (remove.Count > sides[0].Count * 16) return null;
                int[] cell = cells[q];
                for (int j = 0; j < 4; j++)
                {
                    int a = cell[j], b = cell[(j + 1) % 4];
                    if (rim.Contains((a, b))) reached++;
                    else if (owner.TryGetValue((b, a), out int other)) stack.Push(other);
                    else return null;
                }
            }
            return reached == rim.Count ? remove : null;
        }
        // Relax the new patch and its two seams together. The neighbouring strip is fixed beyond the
        // seam. Include its quads in the angle and pitch checks, since this is where rows can jump.
        internal static double Fit(double[][] p, int[][] local, int[] free, int fixedCount, double orientation, double floor)
        {
            int[] nodes = local.SelectMany(c => c).Distinct().Except(free).Concat(free).ToArray();
            int start = nodes.Length - free.Length;
            var index = new Dictionary<int, int>();
            double[][] uv = new double[nodes.Length][];
            var incident = new List<int>[nodes.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                index.Add(nodes[i], i);
                uv[i] = p[nodes[i]];
                incident[i] = new List<int>();
            }
            int[][] cells = new int[local.Length][];
            for (int q = 0; q < local.Length; q++)
            {
                cells[q] = local[q].Select(i => index[i]).ToArray();
                foreach (int i in cells[q]) incident[i].Add(q);
            }
            if (!PatchLineSmoothing.GetBends(nodes.Length, cells, start, incident, false, out var bends))
                return double.NegativeInfinity;
            double[] dx = new double[nodes.Length], dy = new double[nodes.Length], scale = new double[nodes.Length];
            for (int pass = 0; pass < 65; pass++)
            {
                for (int i = start; i < nodes.Length; i++) dx[i] = dy[i] = scale[i] = 0;
                foreach (var line in bends)
                    PatchLineSmoothing.Correct(uv, line.A, line.B, line.C, true, 4, true, dx, dy, scale);
                foreach (int[] cell in cells)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        int i = cell[k];
                        double weight = nodes[i] < fixedCount && incident[i].Count == 2 ? 18 : 0.7;
                        PatchLineSmoothing.Correct(uv, cell[(k + 1) % 4], i, cell[(k + 3) % 4], false, weight, true, dx, dy, scale);
                    }
                }
                for (int i = start; i < nodes.Length; i++)
                {
                    uv[i][0] -= 0.28 * dx[i] / scale[i];
                    uv[i][1] -= 0.28 * dy[i] / scale[i];
                }
                foreach (int[] cell in cells)
                {
                    for (int k = 0; k < 4; k++)
                    {
                        if (QuadSmoothing.GetElementScaledJacobian(uv, cell, k, orientation) < floor)
                            PatchLineSmoothing.RestoreCorner(uv, cell, k, start, orientation, floor);
                    }
                }
            }
            double lean = 0, worst = 0, turn = 0, jump = 1;
            foreach (var line in bends)
            {
                var limits = PatchLineSmoothing.LineLimits(uv, line);
                turn = Math.Max(turn, Math.Acos(Math.Max(-1, limits.Cosine)));
                jump = Math.Max(jump, Math.Sqrt(limits.Ratio));
            }
            for (int i = 0; i < start; i++)
            {
                if (nodes[i] >= fixedCount || incident[i].Count != 2) continue;
                int[] one = cells[incident[i][0]], two = cells[incident[i][1]];
                int k = Array.IndexOf(one, i), j = Array.IndexOf(two, i);
                int a = one[(k + 1) % 4], b = one[(k + 3) % 4];
                if (nodes[a] >= fixedCount) (a, b) = (b, a);
                int c = two[(j + 1) % 4];
                if (c == b) c = two[(j + 3) % 4];
                double x = uv[a][0] - uv[c][0], y = uv[a][1] - uv[c][1];
                double dx1 = uv[b][0] - uv[i][0], dy1 = uv[b][1] - uv[i][1];
                double angle = Math.Atan2(Math.Abs(x * dx1 + y * dy1), Math.Abs(x * dy1 - y * dx1));
                lean += angle;
                worst = Math.Max(worst, angle);
            }
            double ratio = Math.Sqrt(cells.Max(c => PatchLineSmoothing.EdgeRatioSquared(uv, c)));
            double minimum = QuadSmoothing.GetMinScaledJacobian(uv, cells, orientation);
            if (!(minimum >= floor && ratio <= 3.2 && jump < 2.1)) return double.NegativeInfinity;
            if (turn > Math.PI / 6) return double.NegativeInfinity;
            return minimum - 0.12 * ratio - 0.13 * lean - 0.4 * worst - 0.9 * turn - 0.5 * (jump - 1.8);
        }
        private static List<int[]> Strip(List<double[]> p, int[] outer, int[] inner, List<int> left, List<int> right,
                                         int top, int bottom, int depth)
        {
            int m = inner.Length - 1, n = outer.Length - 1;
            int a = left.Count - 1 - top - bottom, b = right.Count - 1 - top - bottom;
            int first = p.Count;
            var cells = new List<int[]>();
            int Add(int i, int j, double t)
            {
                p.Add(new[] { (1-t)*p[i][0]+t*p[j][0], (1-t)*p[i][1]+t*p[j][1] });
                return p.Count - 1;
            }
            int[] Chain(int i, int j, int count)
            {
                int[] line = new int[count + 1];
                line[0] = i;
                line[count] = j;
                for (int k = 1; k < count; k++) line[k] = Add(i, j, (double)k / count);
                return line;
            }
            void Join(int[] above, int[] lower)
            {
                for (int i = 1; i < above.Length; i++)
                    cells.Add(new[] { above[i-1], above[i], lower[i], lower[i-1] });
            }
            int[] fine = outer, coarse = inner;
            for (int j = 1; j <= top; j++)
            {
                int[] row = Chain(left[j], right[j], n);
                Join(fine, row);
                fine = row;
            }
            for (int j = 1; j <= bottom; j++)
            {
                int[] row = Chain(left[left.Count - 1 - j], right[right.Count - 1 - j], m);
                Join(row, coarse);
                coarse = row;
            }
            // Each shoulder consumes the difference between the lengths of its two rims.
            // A rectangular block wraps around the three-valent node on the fine side.
            int[] upper = fine.Skip(depth + a + 1).Take(m - 1).ToArray();
            int[] column = Chain(upper[0], coarse[1], depth);
            int[] last = Chain(upper[m - 2], coarse[m - 1], depth);
            int[] l = Chain(fine[1], coarse[1], a);
            int[] r = Chain(fine[n - 1], coarse[m - 1], b);
            for (int j = 0; j < a; j++) cells.Add(new[] { left[top + j], l[j], l[j + 1], left[top + j + 1] });
            for (int j = 0; j < b; j++) cells.Add(new[] { r[j], right[top + j], right[top + j + 1], r[j + 1] });
            for (int j = 0; j < depth; j++)
            {
                int[] row = j == depth - 1 ? coarse.Skip(1).Take(m - 1).ToArray() : Chain(column[j + 1], last[j + 1], m - 2);
                Join(upper, row);
                upper = row;
            }
            void Shoulder(int side, int[] edge, int[] innerEdge)
            {
                int w = edge.Length - 1;
                int Index(int i) { return fine[side > 0 ? 1 + i : n - 1 - i]; }
                int[] previous = Enumerable.Range(0, depth + 1).Select(Index).ToArray();
                for (int j = 1; j <= w; j++)
                {
                    int[] row = j == w ? innerEdge.Reverse().ToArray() : Chain(edge[j], Index(depth + j), depth);
                    for (int i = 0; i < depth; i++)
                    {
                        int[] cell = { previous[i], previous[i + 1], row[i + 1], row[i] };
                        if (side < 0) Array.Reverse(cell);
                        cells.Add(cell);
                    }
                    previous = row;
                }
            }
            Shoulder(1, l, column);
            Shoulder(-1, r, last);
            var neighbours = new List<int>[p.Count - first];
            for (int i = 0; i < neighbours.Length; i++) neighbours[i] = new List<int>();
            foreach (var cell in cells)
                for (int i = 0; i < 4; i++)
                    if (cell[i] >= first) neighbours[cell[i] - first].Add(cell[(i + 1) % 4]);
            for (int pass = 0; pass < 40; pass++)
            {
                for (int i = 0; i < neighbours.Length; i++)
                {
                    double x = 0, y = 0;
                    foreach (int k in neighbours[i]) { x += p[k][0]; y += p[k][1]; }
                    p[first + i][0] = x / neighbours[i].Count;
                    p[first + i][1] = y / neighbours[i].Count;
                }
            }
            return cells;
        }
    }
}
