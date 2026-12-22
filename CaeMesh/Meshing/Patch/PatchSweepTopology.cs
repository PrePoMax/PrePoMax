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
    /// Matching rims form a mapped strip. Transition blocks absorb surplus intervals at the ends.
    /// </summary>
    internal static class PatchSweepTopology
    {
        // Static methods                                                                                                           
        internal static bool Rebuild(ref double[][] points, ref int[][] cells, int fixedCount, List<List<int>> loops,
                                     List<int>[] incident, double orientation, out int firstNew,
                                     bool repairJunctions = false, bool preserveRings = false,
                                     List<int[]> interfaces = null, Func<int[], int, double[][]> resample = null,
                                     HashSet<int> discarded = null)
        {
            firstNew = points.Length;
            double[][] p = points;
            int[][] original = cells;
            var dropped = new HashSet<int>();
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
            var interfaceNodes = new HashSet<int>();
            var interfaceEdges = new List<(int A, int B)>();
            if (interfaces != null)
            {
                foreach (int[] path in interfaces)
                {
                    interfaceNodes.UnionWith(path);
                    for (int j = 1; j < path.Length; j++)
                        if (owner.TryGetValue((path[j - 1], path[j]), out int a) &&
                            owner.TryGetValue((path[j], path[j - 1]), out int b)) interfaceEdges.Add((a, b));
                }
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
                    return (repairJunctions || incident[Node(k)].Count == 2) && turn > 0.02 && turn < 0.8;
                }
                List<int> Across(int k)
                {
                    int i = Node(k);
                    if (incident[i].Count != 2 || !owner.TryGetValue((i, Node(k + 1)), out int q)) return null;
                    int[] cell = original[q];
                    int j = cell[(Array.IndexOf(cell, i) + 3) % 4];
                    List<int> line = Follow(new List<int> { i, j }, false);
                    if (line == null && repairJunctions) line = Follow(new List<int> { i, j }, true);
                    return line;
                }
                List<int> Follow(List<int> line, bool allowJunction)
                {
                    int i = line[line.Count - 2], j = line[line.Count - 1];
                    while (j >= fixedCount)
                    {
                        if (line.Count > 10) return null;
                        if (!next.TryGetValue((i, j), out int v))
                        {
                            if (!allowJunction) return null;
                            // One interrupted line may close a clean cut if it reaches the bore
                            // by following the straightest continuation through the junction.
                            double x = p[j][0] - p[i][0], y = p[j][1] - p[i][1];
                            double bestCosine = 0.6;
                            List<int> bestLine = null;
                            foreach (int q in incident[j])
                            {
                                int[] cell = original[q];
                                int k = cell[(Array.IndexOf(cell, j) + 1) % 4];
                                if (line.Contains(k)) continue;
                                double u = p[k][0] - p[j][0], w = p[k][1] - p[j][1];
                                double cosine = (x * u + y * w) / Math.Sqrt((x * x + y * y) * (u * u + w * w));
                                if (!(cosine > bestCosine)) continue;
                                List<int> trial = Follow(new List<int>(line) { k }, false);
                                if (trial == null) continue;
                                bestCosine = cosine;
                                bestLine = trial;
                            }
                            return bestLine;
                        }
                        if (line.Contains(v)) return null;
                        i = j;
                        j = v;
                        line.Add(j);
                    }
                    return line.Count >= (repairJunctions ? 3 : 4) && holes[j] != null ? line : null;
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
                    int bestColumns = -1;
                    int bestReduction = int.MinValue;
                    List<int[]> replacement = null;
                    HashSet<int> cut = null;
                    double[][] chosen = null;
                    HashSet<int> changed = null;
                    int[] moved = null;
                    int[] unused = null;
                    int extension = resample == null ? 3 : 6;
                    for (int start = first; start >= first - extension; start--)
                    {
                        List<int> left = Across(start);
                        if (left == null)
                        {
                            if (repairJunctions) continue;
                            break;
                        }
                        for (int end = last; end <= last + extension; end++)
                        {
                            List<int> right = Across(end);
                            if (end - start >= n) break;
                            if (right == null)
                            {
                                if (repairJunctions) continue;
                                break;
                            }
                            List<int> hole = holes[left.Last()];
                            if (hole != holes[right.Last()])
                            {
                                if (repairJunctions) continue;
                                break;
                            }
                            int h = hole.IndexOf(left.Last());
                            int m = (h - hole.IndexOf(right.Last()) + hole.Count) % hole.Count;
                            int excess = end - start - m;
                            int a = left.Count - 1, b = right.Count - 1;
                            bool mapped = preserveRings && excess == 0 && a == b;
                            if (m < 4 || m > hole.Count / 2 || excess < 0 || excess == 0 && !mapped) continue;
                            if (preserveRings && Math.Min(a, b) < 3) continue;
                            int[] outer = Enumerable.Range(start, end - start + 1).Select(Node).ToArray();
                            int[] inner = Enumerable.Range(0, m + 1).Select(j => hole[(h - j + hole.Count) % hole.Count]).ToArray();
                            var remove = Cut(original, owner, outer, inner, left, right);
                            if (remove == null || remove.Overlaps(reserved) ||
                                interfaceEdges.Any(edge => remove.Contains(edge.A) && remove.Contains(edge.B))) continue;
                            int[] skip = Array.Empty<int>();
                            double[][] samples = null;
                            if (resample != null)
                            {
                                int count = last - first - excess;
                                if (a != b || excess <= 0 || count < 4 || angle / count > Math.PI / 8 + 1E-8) continue;
                                int[] arc = Enumerable.Range(first, last - first + 1).Select(Node).ToArray();
                                if (arc.Any(interfaceNodes.Contains)) continue;
                                samples = resample(arc, count);
                                if (samples == null) continue;
                                skip = arc.Skip(count).Take(excess).ToArray();
                                outer = outer.Except(skip).ToArray();
                                mapped = true;
                                excess = 0;
                            }
                            bool closesAtSide = repairJunctions && Math.Abs(a - b) == 1 && excess == 1;
                            var counts = new Dictionary<int, int>();
                            foreach (int q in remove)
                                foreach (int i in original[q])
                                    if (i >= fixedCount)
                                    {
                                        counts.TryGetValue(i, out int value);
                                        counts[i] = value + 1;
                                    }
                            int before = counts.Keys.Sum(i => Math.Abs(incident[i].Count - 4));
                            if (before < (closesAtSide || mapped ? 2 : 4)) continue;
                            IEnumerable<int> seamNodes = left.Concat(right).Where(v => v >= fixedCount);
                            if (closesAtSide)
                            {
                                // The transition turns at the longer seam. Relax the first row beyond it as well,
                                // so the pitch change can spread to the adjacent block.
                                seamNodes = seamNodes.SelectMany(v => incident[v]).Where(q => !remove.Contains(q))
                                                     .SelectMany(q => original[q]).Where(v => v >= fixedCount);
                            }
                            int[] seam = seamNodes.Where(i => !interfaceNodes.Contains(i)).Distinct().ToArray();
                            var neighbours = new HashSet<int>(seam.SelectMany(v => incident[v]));
                            neighbours.ExceptWith(remove);
                            if (neighbours.Overlaps(reserved)) continue;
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
                            if (preserveRings && !mapped && (rings < 2 || closesAtSide && Math.Min(a, b) > rings + 1)) continue;
                            bool twoRows = repairJunctions && Math.Min(a, b) == 2 && Math.Max(a, b) <= 3 &&
                                           excess == a + b - 2;
                            int rowLimit = Math.Min(a, b) + (twoRows || closesAtSide || mapped ? 1 : 0);
                            for (int s = 2; s < rowLimit; s++)
                            {
                                int depth = (excess - a - b) / 2 + s;
                                if (depth < 0 || depth == 0 && !closesAtSide && !mapped ||
                                    2 * depth + a + b - 2 * s != excess) continue;
                                for (int top = 1; top <= (mapped ? 1 : s - rings); top++)
                                {
                                    int columns = 0;
                                    if (repairJunctions)
                                    {
                                        // Rank the uninterrupted part of the strip on the curve.
                                        // The cells at the transitions and on the two seams are excluded.
                                        int from = depth == 0 ? start + (a > b ? 3 : 1) : start + depth + a - s + 2;
                                        int through = depth == 0 ? end - (b > a ? 3 : 1) : end - depth - b + s - 2;
                                        columns = Math.Max(0, Math.Min(last, through) - Math.Max(first, from) + 1);
                                    }
                                    var uv = new List<double[]>(p);
                                    foreach (int i in seam) uv[i] = (double[])p[i].Clone();
                                    if (samples != null)
                                        for (int j = 1; j < samples.Length - 1; j++) uv[Node(first + j)] = samples[j];
                                    List<int[]> patch = mapped ? MappedStrip(uv, outer, inner, left, right) :
                                                                 Strip(uv, outer, inner, left, right, top, s - top, depth);
                                    int reduction = 0;
                                    if (mapped)
                                    {
                                        var remaining = new Dictionary<int, int>();
                                        foreach (var pair in counts) remaining[pair.Key] = incident[pair.Key].Count - pair.Value;
                                        foreach (int[] cell in patch)
                                            foreach (int i in cell)
                                                if (i >= fixedCount)
                                                {
                                                    remaining.TryGetValue(i, out int value);
                                                    remaining[i] = value + 1;
                                                }
                                        reduction = before - remaining.Values.Where(v => v > 0).Sum(v => Math.Abs(v - 4));
                                        if (reduction <= 0 || reduction < bestReduction) continue;
                                    }
                                    if (reduction == bestReduction && columns < bestColumns) continue;
                                    int[] free = Enumerable.Range(p.Length, uv.Count - p.Length).ToArray();
                                    double[][] trial = uv.ToArray();
                                    int[][] local = patch.Concat(neighbours.Select(q => original[q])).ToArray();
                                    double quality = QuadSmoothing.SmoothRegion(trial, local, free.Concat(seam).ToArray(),
                                                                                orientation, 22, 0.82);
                                    if (!(quality >= floor && quality >= 0.68)) continue;
                                    double score = Fit(trial, local, free.Concat(seam).ToArray(), fixedCount, orientation,
                                                       Math.Max(floor, 0.705), closesAtSide) + 0.045 * m;
                                    if (double.IsNaN(score) || double.IsInfinity(score) ||
                                        reduction == bestReduction && columns == bestColumns && !(score > best)) continue;
                                    bestReduction = reduction;
                                    bestColumns = columns;
                                    best = score;
                                    chosen = trial;
                                    cut = remove;
                                    replacement = patch;
                                    changed = neighbours;
                                    moved = samples == null ? seam : seam.Concat(outer).ToArray();
                                    unused = skip;
                                }
                            }
                        }
                    }
                    if (chosen == null) continue;
                    dropped.UnionWith(unused);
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
            int[] used = kept.SelectMany(cell => cell).Concat(dropped).Distinct().OrderBy(i => i).ToArray();
            if (used.Length < fixedCount || used[fixedCount - 1] != fixedCount - 1) return false;
            // For an all-quad mesh, V - F changes by half the boundary count change. Keep the
            // unused boundary slots until the curve mesh has been rebuilt with the surviving tags.
            if (2 * (used.Length - p.Length - kept.Length + original.Length) != dropped.Count) return false;
            var edges = new HashSet<(int, int)>();
            foreach (int[] cell in kept)
                for (int j = 0; j < 4; j++)
                    if (!edges.Add((cell[j], cell[(j + 1) % 4]))) return false;
            var rim = new HashSet<(int, int)>();
            foreach (List<int> loop in loops)
            {
                int[] keptLoop = loop.Where(i => !dropped.Contains(i)).ToArray();
                for (int k = 0; k < keptLoop.Length; k++)
                    rim.Add((keptLoop[k], keptLoop[(k + 1) % keptLoop.Length]));
            }
            if (!rim.SetEquals(edges.Where(e => !edges.Contains((e.Item2, e.Item1))))) return false;
            discarded?.UnionWith(dropped);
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
        internal static HashSet<int> Cut(int[][] cells, Dictionary<(int, int), int> owner, params IList<int>[] sides)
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
        internal static double Fit(double[][] p, int[][] local, int[] free, int fixedCount, double orientation, double floor,
                                   bool restoreQuality = false)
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
            if (restoreQuality)
                QuadSmoothing.SmoothRegion(uv, cells, Enumerable.Range(start, free.Length).ToArray(), orientation, 22,
                                           floor + 0.008);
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
        internal static List<int[]> MappedStrip(List<double[]> p, int[] outer, int[] inner, List<int> left, List<int> right)
        {
            int n = outer.Length - 1, layers = left.Count - 1;
            var cells = new List<int[]>(n * layers);
            int[] previous = outer;
            for (int j = 1; j <= layers; j++)
            {
                int[] row = j == layers ? inner : new int[n + 1];
                if (j < layers)
                {
                    row[0] = left[j];
                    row[n] = right[j];
                    double v = (double)j / layers;
                    for (int i = 1; i < n; i++)
                    {
                        double u = (double)i / n;
                        double[] point = new double[2];
                        for (int d = 0; d < 2; d++)
                        {
                            double leftChord = (1 - v) * p[outer[0]][d] + v * p[inner[0]][d];
                            double rightChord = (1 - v) * p[outer[n]][d] + v * p[inner[n]][d];
                            point[d] = (1 - v) * p[outer[i]][d] + v * p[inner[i]][d] +
                                       (1 - u) * (p[left[j]][d] - leftChord) + u * (p[right[j]][d] - rightChord);
                        }
                        row[i] = p.Count;
                        p.Add(point);
                    }
                }
                for (int i = 1; i <= n; i++) cells.Add(new[] { previous[i - 1], previous[i], row[i], row[i - 1] });
                previous = row;
            }
            return cells;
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
            // In two rows the two additional intervals can close into one quad on the middle
            // line. The outer and bore rows each have a continuous sequence of columns.
            if (Math.Min(a, b) == 0 && Math.Max(a, b) <= 1 && n == m + a + b + 2)
            {
                int[] mid = Chain(left[1], right[1], n);
                int k = (m - 1) / 2;
                if (a == 1) k = m - k;
                Join(outer, mid);
                int[] path = mid.Where((v, j) => j <= k || j > k + 2).ToArray();
                // One end can carry a third row. Turn its extra interval into the middle
                // line at that end, away from the quad closing the two fine intervals.
                if (b == 1)
                {
                    cells.Add(new[] { path[m - 1], path[m], path[m + 1], right[2] });
                    path[m] = right[2];
                    Array.Resize(ref path, m + 1);
                }
                else if (a == 1)
                {
                    cells.Add(new[] { path[0], path[1], path[2], left[2] });
                    path[1] = left[2];
                    path = path.Skip(1).ToArray();
                }
                Join(path, inner);
                cells.Add(new[] { mid[k], mid[k + 1], mid[k + 2], mid[k + 3] });
                RelaxStrip();
                return cells;
            }
            int[] fine = outer, coarse = inner;
            for (int j = 1; j <= top; j++)
            {
                int[] row = Chain(left[j], right[j], n);
                Join(fine, row);
                fine = row;
            }
            int boreRows = depth == 0 ? bottom - 1 : bottom;
            for (int j = 1; j <= boreRows; j++)
            {
                int[] row = Chain(left[left.Count - 1 - j], right[right.Count - 1 - j], m);
                Join(row, coarse);
                coarse = row;
            }
            // One surplus outer interval can turn into an extra interval on the longer seam.
            // Close it with a single quad at that end of the front and map the rest through.
            if (depth == 0)
            {
                int[] front;
                if (a == 1)
                {
                    int end = left[top + 1];
                    cells.Add(new[] { fine[0], fine[1], fine[2], end });
                    front = fine.Skip(1).ToArray();
                    front[0] = end;
                }
                else
                {
                    int end = right[top + 1];
                    cells.Add(new[] { fine[n - 2], fine[n - 1], fine[n], end });
                    front = fine.Take(n).ToArray();
                    front[m] = end;
                }
                Join(front, coarse);
                RelaxStrip();
                return cells;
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
            RelaxStrip();
            return cells;
            //
            void RelaxStrip()
            {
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
            }
        }
    }
}
