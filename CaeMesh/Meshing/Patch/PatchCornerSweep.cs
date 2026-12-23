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
    // A CAD arc and its two projections onto a closed bore. At assembly, find compatible
    // side chains and replace only the intervening quads with a conforming mapped strip.
    internal sealed partial class PatchCornerSweep
    {
        // Variables                                                                                                                
        private readonly double[] _start;
        private readonly double[] _end;
        private readonly double _angle;
        private readonly double[] _cornerCentre;
        private readonly double[] _boreCentre;
        private readonly double _boreRadius;


        // Properties                                                                                                               
        public int Arc { get; private set; }
        public int Bore { get; private set; }


        // Constructor                                                                                                              
        public PatchCornerSweep(int arc, int bore, double[] start, double[] end, double angle,
                                double[] cornerCentre, double[] boreCentre, double boreRadius)
        {
            Arc = arc;
            Bore = bore;
            _start = start;
            _end = end;
            _angle = angle;
            _cornerCentre = cornerCentre;
            _boreCentre = boreCentre;
            _boreRadius = boreRadius;
        }


        // Methods                                                                                                                  
        internal bool Map(ref double[][] points, ref int[][] cells, int count, int[] arc, HashSet<int> hole,
                          HashSet<int> seams, HashSet<int> lines, double orientation, double floor, Func<int, double[][]> sample,
                          HashSet<int> removed)
        {
            double[][] p = points;
            int[][] original = cells;
            var fan = new List<int>[p.Length];
            var owner = new Dictionary<(int, int), int>();
            for (int q = 0; q < cells.Length; q++)
            {
                int[] cell = cells[q];
                for (int k = 0; k < 4; k++)
                {
                    int i = cell[k];
                    if (fan[i] == null) fan[i] = new List<int>();
                    fan[i].Add(q);
                    var edge = (i, cell[(k + 1) % 4]);
                    if (owner.ContainsKey(edge)) return false;
                    owner.Add(edge, q);
                }
            }
            var prev = new Dictionary<int, int>();
            var next = new Dictionary<int, int>();
            foreach (var e in owner.Keys)
            {
                if (e.Item1 >= count || e.Item2 >= count || owner.ContainsKey((e.Item2, e.Item1))) continue;
                prev[e.Item2] = e.Item1;
                next[e.Item1] = e.Item2;
            }
            //
            double Distance(int a, int b) { return PatchPiece.GetDistance(p[a], p[b]); }
            for (int i = 1; i < arc.Length; i++)
                if (!next.TryGetValue(arc[i - 1], out int station) || station != arc[i]) return false;
            if (hole.Any(i => !next.ContainsKey(i))) return false;
            // Keep an existing full sweep, including the columns at both tangent points.
            bool Regular()
            {
                int depth = -1;
                foreach (int i in arc)
                {
                    if (fan[i].Count != 2) return false;
                    int[] first = original[owner[(i, next[i])]];
                    int n = first[(Array.IndexOf(first, i) + 3) % 4];
                    int last = i;
                    int d = 1;
                    while (n >= count)
                    {
                        if (fan[n].Count != 4 || d > p.Length) return false;
                        int[] cell = original[owner[(last, n)]];
                        int side = cell[(Array.IndexOf(cell, n) + 1) % 4];
                        cell = original[owner[(side, n)]];
                        last = n;
                        n = cell[(Array.IndexOf(cell, last) + 1) % 4];
                        d++;
                    }
                    if (!hole.Contains(n) || depth >= 0 && d != depth) return false;
                    depth = d;
                }
                return true;
            }
            if (Regular()) return false;
            //
            double[] targetA = _start, targetB = _end;
            if (PatchPiece.GetDistance(p[arc[0]], targetA) > PatchPiece.GetDistance(p[arc[0]], targetB))
                (targetA, targetB) = (targetB, targetA);
            double pitch = hole.Average(i => Distance(i, next[i]));
            double span = hole.Count * _angle / (2 * Math.PI);
            //
            // Allow the sides to leave the rim a few stations beyond the tangencies. A small
            // number of turns lets them cross an old transition without following its defects.
            List<(int Extra, List<int> Chain)> Paths(bool start)
            {
                var paths = new List<(int, List<int>)>();
                int v = start ? arc.First() : arc.Last();
                int visits = 0;
                for (int j = 0; j <= 6; j++)
                {
                    if (seams.Contains(v) || fan[v].Count != 2) break;
                    int first = v;
                    double gap = hole.Min(i => Distance(first, i));
                    var path = new List<int> { first };
                    void Walk(int n, int turns, double length)
                    {
                        if (++visits > 8192 || paths.Count >= 256) return;
                        if (n < count && path.Count > 1)
                        {
                            if (hole.Contains(n) && path.Count >= 3) paths.Add((j, new List<int>(path)));
                            return;
                        }
                        if (path.Count > 10 || fan[n].Count < 2 || fan[n].Count > 5) return;
                        foreach (int q in fan[n])
                        {
                            int[] c = original[q];
                            int u = c[(Array.IndexOf(c, n) + 1) % 4];
                            if (seams.Contains(u) || path.Contains(u) || path.Count == 1 && u < count) continue;
                            double total = length + Distance(n, u);
                            if (total > gap * 1.75) continue;
                            int bent = turns;
                            if (path.Count >= 2 && fan[n].Count == 4)
                            {
                                int a = path[path.Count - 2];
                                if (original[owner[(a, n)]].Contains(u) || original[owner[(n, a)]].Contains(u)) bent++;
                            }
                            if (bent > 2) continue;
                            path.Add(u);
                            Walk(u, bent, total);
                            path.RemoveAt(path.Count - 1);
                        }
                    }
                    Walk(first, 0, 0);
                    v = start ? prev[v] : next[v];
                }
                return paths;
            }
            var left = Paths(true);
            var right = Paths(false);
            if (left.Count == 0 || right.Count == 0) return false;
            double gapA = hole.Min(i => Distance(arc[0], i));
            double gapB = hole.Min(i => Distance(arc.Last(), i));
            if (!(gapA > 0 && gapB > 0 && pitch > 0)) return false;
            //
            // The bore discretization stays fixed. Each extra interval on the straight rim
            // also consumes a bore interval. Limit the chord angle on a coarsened outer arc.
            var options = new List<(int L, int R, int[] Inner, double Score)>();
            for (int l = 0; l < left.Count; l++)
            {
                var a = left[l];
                for (int r = 0; r < right.Count; r++)
                {
                    var b = right[r];
                    if (a.Chain.Count != b.Chain.Count) continue;
                    var inner = new List<int> { a.Chain.Last() };
                    while (inner.Last() != b.Chain.Last() && inner.Count <= hole.Count / 2)
                        inner.Add(prev[inner.Last()]);
                    int k = inner.Count - 1 - a.Extra - b.Extra;
                    if (inner.Last() != b.Chain.Last() || k < 4 || k >= arc.Length || k < 0.8 * span - 1E-8 ||
                        k > span * 1.35 || _angle / k > Math.PI / 8 + 1E-8) continue;
                    int first = inner[a.Extra], last = inner[a.Extra + k];
                    double lean = Distance(arc[0], first) / gapA + Distance(arc.Last(), last) / gapB - 2;
                    if (lean > 0.55) continue;
                    double miss = (PatchPiece.GetDistance(p[first], targetA) + PatchPiece.GetDistance(p[last], targetB)) / pitch;
                    double score = lean * 30 + 0.04 * (a.Extra + b.Extra) + 2 * Math.Abs(k - span) +
                                   0.4 * a.Chain.Count + 0.05 * miss;
                    options.Add((l, r, inner.ToArray(), score));
                }
            }
            //
            // Screen the topology before optimizing any coordinates. No new irregular node
            // may lie on a tangent column or increase the total valence defect.
            var variants = new List<(int L, int R, int[] Inner, double Score, HashSet<int> Cut, int[] Outer)>();
            foreach (var opt in options.OrderBy(o => o.Score).Take(400))
            {
                var a = left[opt.L];
                var b = right[opt.R];
                int[] inner = opt.Inner;
                var all = new List<int>(arc);
                for (int i = 0; i < a.Extra; i++) all.Insert(0, prev[all.First()]);
                for (int i = 0; i < b.Extra; i++) all.Add(next[all.Last()]);
                var cut = PatchSweepTopology.Cut(original, owner, all, inner, a.Chain, b.Chain);
                if (cut == null || cut.Any(q => original[q].Any(seams.Contains))) continue;
                if (new[] { inner[0], inner.Last() }.Any(i => fan[i].Count(q => !cut.Contains(q)) != 1 &&
                                                              fan[i].Count(cut.Contains) != 1)) continue;
                int defects = -cut.SelectMany(q => original[q]).Where(i => i >= count).Distinct()
                                  .Sum(i => Math.Abs(fan[i].Count - 4));
                bool valid = true;
                foreach (int i in a.Chain.Concat(b.Chain))
                {
                    if (i < count) continue;
                    int n = fan[i].Count(q => !cut.Contains(q)) + 2;
                    if (n < 3 || n > 5 || n != 4 && (a.Extra == 0 && a.Chain.Contains(i) || b.Extra == 0 && b.Chain.Contains(i)))
                    {
                        valid = false;
                        break;
                    }
                    defects += Math.Abs(n - 4);
                }
                if (!valid || defects > 0) continue;
                double score = opt.Score * 0.25 + defects + 0.02 * (a.Chain.Count - 2);
                variants.Add((opt.L, opt.R, inner, score, cut, all.ToArray()));
            }
            //
            var samples = new Dictionary<int, double[][]>();
            int accepted = 0, intervals = 0;
            double best = double.MaxValue;
            double[][] chosen = null;
            int[][] result = null;
            HashSet<int> movable = null;
            foreach (var opt in variants.OrderBy(v => v.Score).Take(18))
            {
                if (accepted >= 4) break;
                var a = left[opt.L];
                var b = right[opt.R];
                int k = opt.Inner.Length - 1 - a.Extra - b.Extra;
                if (!samples.TryGetValue(k, out double[][] stations)) samples[k] = stations = sample(k);
                if (stations == null) continue;
                int[] outer = opt.Outer.Take(a.Extra + k).Concat(opt.Outer.Skip(a.Extra + arc.Length - 1)).ToArray();
                var uv = new List<double[]>(p);
                for (int j = 1; j < k; j++) uv[arc[j]] = stations[j];
                var graded = new HashSet<int>();
                if (!Grade(uv, arc[0], arc[1], prev, lines, seams, graded) ||
                    !Grade(uv, arc.Last(), arc[k - 1], next, lines, seams, graded)) continue;
                //
                var side = a.Chain.Concat(b.Chain).Where(i => i >= count);
                var localQuads = new HashSet<int>(side.Concat(graded).SelectMany(i => fan[i]));
                localQuads.ExceptWith(opt.Cut);
                int[] seam = localQuads.SelectMany(q => original[q]).Where(i => i >= count && !seams.Contains(i))
                                       .Distinct().ToArray();
                localQuads.UnionWith(seam.SelectMany(i => fan[i]));
                localQuads.ExceptWith(opt.Cut);
                foreach (int i in seam) uv[i] = (double[])p[i].Clone();
                List<int[]> strip = PatchSweepTopology.MappedStrip(uv, outer, opt.Inner, a.Chain, b.Chain);
                int[] free = seam.Concat(Enumerable.Range(p.Length, uv.Count - p.Length)).ToArray();
                int[][] local = strip.Concat(localQuads.Select(q => original[q])).ToArray();
                double[][] trial = uv.ToArray();
                if (QuadSmoothing.SmoothRegion(trial, local, free, orientation, 20, 0.82) < 0.5) continue;
                double fit = PatchSweepTopology.Fit(trial, local, free, count, orientation, Math.Max(floor, 0.705), true);
                if (double.IsInfinity(fit) || double.IsNaN(fit)) continue;
                accepted++;
                double score = opt.Score - fit * 0.8;
                if (score >= best) continue;
                best = score;
                chosen = trial;
                movable = new HashSet<int>(free);
                intervals = k;
                result = original.Where((c, i) => !opt.Cut.Contains(i)).Concat(strip).ToArray();
            }
            if (chosen == null) return false;
            Align(chosen, result, seams, count, movable, orientation);
            removed.UnionWith(arc.Skip(intervals).Take(arc.Length - 1 - intervals));
            points = chosen;
            cells = result;
            seams.UnionWith(arc);
            return true;
        }
        // Spread the change in pitch along a free straight edge. Stop at vertices and shared cuts.
        private static bool Grade(List<double[]> uv, int end, int beside, Dictionary<int, int> along,
                                  HashSet<int> lines, HashSet<int> seams, HashSet<int> graded)
        {
            var run = new List<int> { end };
            do
            {
                int n = along[run.Last()];
                run.Add(n);
                if (!lines.Contains(n) || seams.Contains(n)) break;
            }
            while (run.Count <= 6);
            int last = run.Count - 1;
            double Distance(int a, int b) { return PatchPiece.GetDistance(uv[a], uv[b]); }
            double chord = Distance(end, beside);
            double step = Distance(end, run[1]);
            if (chord <= 1.98 * step || last < 3) return true;
            double length = Distance(end, run[last]);
            if (Math.Abs(run.Zip(run.Skip(1), Distance).Sum() - length) > 1E-7 * length) return true;
            double first = chord / 1.91;
            double rest = (length - first) / (last - 1);
            if (first > 1.55 * rest) return false;
            for (int j = 1; j < last; j++)
            {
                double u = (first + (j - 1) * rest) / length;
                uv[run[j]] = new[] { uv[end][0] + u * (uv[run[last]][0] - uv[end][0]),
                                     uv[end][1] + u * (uv[run[last]][1] - uv[end][1]) };
                graded.Add(run[j]);
            }
            return true;
        }
        private static bool Align(double[][] points, int[][] cells, HashSet<int> held, int count,
                                  HashSet<int> free, double orientation, bool checkJoin = false)
        {
            // Include the complete fan across the join so a correction cannot transfer a kink one row away.
            for (int pass = 0; pass < 3; pass++)
            {
                int[] next = cells.Where(q => q.Any(free.Contains)).SelectMany(q => q).Distinct().ToArray();
                foreach (int i in next)
                    if (i >= count && !held.Contains(i)) free.Add(i);
            }
            var border = new HashSet<int>(cells.Where(q => q.Any(free.Contains)).SelectMany(q => q));
            int[][] nearby = cells.Where(q => q.Any(border.Contains)).ToArray();
            int[] nodes = nearby.SelectMany(q => q).Distinct().Except(free).Concat(free).ToArray();
            int start = nodes.Length - free.Count;
            var ids = new Dictionary<int, int>();
            var incident = new List<int>[nodes.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                ids.Add(nodes[i], i);
                incident[i] = new List<int>();
            }
            int[][] local = new int[nearby.Length][];
            for (int q = 0; q < nearby.Length; q++)
            {
                local[q] = nearby[q].Select(i => ids[i]).ToArray();
                foreach (int n in local[q]) incident[n].Add(q);
            }
            double[][] uv = nodes.Select(i => points[i]).ToArray();
            PatchLineSmoothing.Improve(uv, local, start, incident, orientation, false, refineCorner: true);
            // Include the row just outside the patch when testing a change in its bore correspondence.
            if (!checkJoin) return true;
            if (!PatchLineSmoothing.GetBends(nodes.Length, local, 0, incident, false, out var bends)) return false;
            foreach (var bend in bends)
            {
                if (bend.A < start && bend.B < start && bend.C < start) continue;
                var limits = PatchLineSmoothing.LineLimits(uv, bend);
                if (!(limits.Cosine >= Math.Cos(Math.PI / 6) && limits.Ratio < 2.1 * 2.1)) return false;
            }
            return true;
        }
    }
}
