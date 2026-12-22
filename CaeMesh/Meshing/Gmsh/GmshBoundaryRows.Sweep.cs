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
using GmshCommon;

namespace CaeMesh
{
    public static partial class GmshBoundaryRows
    {
        // Static methods                                                                                                           
        // Merge the two rim quads at a three-valent node, then collapse the triangle and the merged
        // quad together. Keep the CAD vertex if present, otherwise keep the middle of the three rim nodes.
        private static Action CollapseSweepPairs(RowFace face, int[] edges, Func<int, bool> canCoarsen, double orientation,
                                                 int firstNew)
        {
            var curves = new Dictionary<IntPtr, int>();
            foreach (int edge in edges)
            {
                if (!canCoarsen(edge)) continue;
                Gmsh.Model.GetAdjacencies(1, edge, out int[] adjacent, out _);
                if (adjacent.Length != 1) continue;
                string type = Gmsh.Model.GetType(1, edge);
                if (type != "Line" && type != "Circle") continue;
                Gmsh.Model.Mesh.GetElements(out int[] types, out _, out _, 1, edge);
                if (types.Length != 1 || types[0] != 1) continue;
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] tags, out _, 1, edge, false, false);
                foreach (IntPtr tag in tags) curves[tag] = edge;
            }
            var removed = new HashSet<int>();
            var affected = new HashSet<int>();
            // Prefer removing a pair. Then bring separated pairs together across a regular corner.
            // Neighbouring collapses can overlap. Rebuild the fans between passes so the next
            // candidate sees the current rim. Each successful direct collapse removes two singularities.
            int count;
            do
            {
                count = removed.Count;
                CollapseSweepFans(face, firstNew, orientation, curves, removed, affected, false);
            }
            while (count != removed.Count);
            CollapseSweepFans(face, firstNew, orientation, curves, removed, affected, true);
            return removed.Count == 0 ? null : PrepareSweepEdges(face, curves, affected, removed);
        }
        private static void CollapseSweepFans(RowFace face, int firstNew, double orientation, Dictionary<IntPtr, int> curves,
                                              HashSet<int> removed, HashSet<int> affected, bool compact)
        {
            int fixedCount = face.NumOfFixedNodes;
            var locked = new HashSet<int>();
            var fan = new List<int[]>[face.Uv.Length];
            for (int i = 0; i < fan.Length; i++) fan[i] = new List<int[]>();
            foreach (int[] cell in face.Elements)
                foreach (int v in cell) fan[v].Add(cell);
            double floor = Math.Max(0.705, QuadSmoothing.GetMinScaledJacobian(face.Uv, face.Elements, orientation));
            var bores = new HashSet<int>();
            foreach (List<int> boundary in face.Loops)
            {
                if (boundary.Count >= 8 && boundary.All(i => fan[i].Count == 2) &&
                    Enumerable.Range(0, boundary.Count).All(k => PatchSweepTopology.Turn(face.Uv, boundary, k, orientation) < 0))
                    bores.UnionWith(boundary);
            }
            foreach (List<int> original in face.Loops)
            {
                if (bores.Contains(original[0])) continue;
                List<int> loop = original.Where(i => !removed.Contains(i)).ToList();
                int n = loop.Count;
                if (n < 8) continue;
                for (int k = 0; k < n; k++)
                {
                    int mid = loop[k], a = loop[(k + n - 1) % n], b = loop[(k + 1) % n];
                    if (removed.Contains(mid) || removed.Contains(a) || removed.Contains(b) ||
                        locked.Contains(mid) || locked.Contains(a) || locked.Contains(b) ||
                        fan[mid].Count != 2 || fan[a].Count != 2 || fan[b].Count != 2) continue;
                    bool hasLeft = curves.TryGetValue(face.NodeTags[a], out int left);
                    bool hasRight = curves.TryGetValue(face.NodeTags[b], out int right);
                    bool movable = curves.TryGetValue(face.NodeTags[mid], out int centre);
                    if (!hasLeft && (!hasRight || !movable || centre != right || !face.VertexTags.Contains(face.NodeTags[a])))
                        continue;
                    if (!hasRight && (!movable || centre != left || !face.VertexTags.Contains(face.NodeTags[b]))) continue;
                    List<int[]> pair = fan[mid];
                    int u = pair[0][(Array.IndexOf(pair[0], mid) + 2) % 4];
                    int v = pair[1][(Array.IndexOf(pair[1], mid) + 2) % 4];
                    if (u < fixedCount || v < fixedCount || fan[u].Count != 4 || fan[v].Count != 4) continue;
                    int three = pair[0].FirstOrDefault(i => i != mid && pair[1].Contains(i));
                    if (three < fixedCount || fan[three].Count != 3) continue;
                    int[] diamond = fan[three].FirstOrDefault(c => c.Contains(u) && c.Contains(v));
                    if (diamond == null) continue;
                    int opposite = diamond[(Array.IndexOf(diamond, three) + 2) % 4];
                    if (opposite < fixedCount || fan[opposite].Count != (compact ? 4 : 5) || locked.Contains(opposite)) continue;
                    if (three < firstNew || opposite < firstNew)
                    {
                        // A pre-existing diamond may belong to another patch. Only remove it if its
                        // five-valent corner lies in the first two layers next to a bore.
                        if (compact) continue;
                        bool nearBore = false;
                        foreach (int i in fan[opposite].SelectMany(c => c))
                        {
                            if (bores.Contains(i) || (i >= fixedCount && fan[i].Any(c => c.Any(bores.Contains))))
                            {
                                nearBore = true;
                                break;
                            }
                        }
                        if (!nearBore) continue;
                    }
                    int five = opposite;
                    if (compact)
                    {
                        // Losing one incident quad makes the opposite corner three-valent. Only allow
                        // this when it ends up one edge away from a five-valent node of the sweep.
                        five = fan[opposite].Select(c => c[(Array.IndexOf(c, opposite) + 1) % 4])
                                            .FirstOrDefault(i => i >= firstNew && fan[i].Count == 5);
                        if (five < firstNew || left != right ||
                            !curves.TryGetValue(face.NodeTags[mid], out int id) || id != left) continue;
                    }
                    // Only the diamond may contain both of the nodes we identify.
                    if (fan[u].Intersect(fan[v]).Count() != 1 || fan[u].Concat(fan[v]).Any(c => c.Any(locked.Contains)))
                        continue;
                    // When a flank is a vertex, merge into that vertex and spread only on the free side.
                    int directionToSpread = 0;
                    if (!hasLeft)
                    {
                        (a, mid) = (mid, a);
                        left = right;
                        directionToSpread = 1;
                    }
                    else if (!hasRight)
                    {
                        (b, mid) = (mid, b);
                        right = left;
                        directionToSpread = -1;
                    }
                    var trial = (double[][])face.Uv.Clone();
                    var moved = new HashSet<int>();
                    List<int> Chain(int direction, int edge)
                    {
                        var chain = new List<int> { mid };
                        for (int j = 2; j <= (directionToSpread == 0 ? 5 : Math.Min(n - 2, 8)); j++)
                        {
                            int node = loop[(k + direction * j + n) % n];
                            if (locked.Contains(node) || removed.Contains(node) || node == a || node == b) return null;
                            chain.Add(node);
                            if (!curves.TryGetValue(face.NodeTags[node], out int id) || id != edge) break;
                        }
                        return chain;
                    }
                    bool Spread(List<int> chain, int edge)
                    {
                        if (chain.Count < 3 || chain.Distinct().Count() != chain.Count) return false;
                        double[] uv = face.Uv[chain[0]].Concat(face.Uv[chain.Last()]).ToArray();
                        Gmsh.Model.GetValue(2, face.SurfaceId, uv, out double[] xyz);
                        Gmsh.Model.GetParametrization(1, edge, xyz, out double[] t);
                        if (t.Length != 2) return false;
                        for (int j = 1; j < chain.Count - 1; j++)
                        {
                            int node = chain[j];
                            if (!moved.Add(node)) return false;
                            double value = t[0] + (t[1] - t[0]) * j / (chain.Count - 1);
                            Gmsh.Model.GetValue(1, edge, new[] { value }, out double[] point);
                            Gmsh.Model.GetParametrization(2, face.SurfaceId, point, out trial[node]);
                            if (trial[node].Length != 2) return false;
                        }
                        return true;
                    }
                    // On a single curve the middle node may slide. Redistribute both sides
                    // together even when only one interval remains next to the CAD vertex.
                    bool slide = left == right && curves.TryGetValue(face.NodeTags[mid], out int curve) && curve == left;
                    if (directionToSpread != 0)
                    {
                        List<int> side = Chain(directionToSpread, left);
                        if (side == null || !Spread(side, left)) continue;
                    }
                    else
                    {
                        List<int> before = Chain(-1, left), after = Chain(1, right);
                        if (before == null || after == null) continue;
                        if (slide)
                        {
                            before.Reverse();
                            before.AddRange(after.Skip(1));
                            if (!Spread(before, left)) continue;
                        }
                        else if (!Spread(before, left) || !Spread(after, right)) continue;
                    }
                    moved.Add(mid);
                    int Merge(int i) { return i == a || i == b ? mid : i == v ? u : i; }
                    var cells = new List<int[]>();
                    foreach (int[] cell in face.Elements)
                    {
                        if (cell.Contains(three)) continue;
                        if (cell.Contains(a) || cell.Contains(b) || cell.Contains(v)) cells.Add(cell.Select(Merge).ToArray());
                        else cells.Add(cell);
                    }
                    trial[u] = new[] { (trial[u][0] + trial[v][0]) / 2, (trial[u][1] + trial[v][1]) / 2 };
                    moved.Add(u);
                    moved.Add(opposite);
                    moved.Add(five);
                    var free = new HashSet<int>(cells.Where(c => c.Any(moved.Contains)).SelectMany(c => c)
                                                     .Where(i => i >= fixedCount));
                    var incident = new List<int>[trial.Length];
                    for (int i = 0; i < trial.Length; i++) incident[i] = new List<int>();
                    int[][] grid = cells.ToArray();
                    for (int q = 0; q < grid.Length; q++)
                        foreach (int i in grid[q]) incident[i].Add(q);
                    if (incident[mid].Count != 2 || incident[u].Count != 4 || incident[opposite].Count != (compact ? 3 : 4) ||
                        (compact && incident[five].Count != 5) ||
                        !PatchLineSmoothing.GetBends(trial.Length, grid, fixedCount, incident, false, out var bends)) continue;
                    // Try a small relaxation region first. Widen it only if the new pitch would
                    // introduce a kink where the relaxed rows meet the untouched mesh.
                    bool accepted = false;
                    for (int ring = 0; ring <= 3; ring++)
                    {
                        if (ring > 0)
                        {
                            int[] neighbours = cells.Where(c => c.Any(free.Contains)).SelectMany(c => c).ToArray();
                            free.UnionWith(neighbours.Where(i => i >= fixedCount));
                        }
                        if (ring == 0 && (slide || directionToSpread != 0)) continue;
                        int[][] local = cells.Where(c => c.Any(i => free.Contains(i) || moved.Contains(i))).ToArray();
                        if (local.Any(c => c.Distinct().Count() != 4 || c.Any(locked.Contains))) break;
                        var relaxed = (double[][])trial.Clone();
                        foreach (int i in free) relaxed[i] = (double[])trial[i].Clone();
                        int[] nodes = free.ToArray();
                        QuadSmoothing.SmoothRegion(relaxed, local, nodes, orientation, 22, 0.83);
                        double score = PatchSweepTopology.Fit(relaxed, local, nodes, fixedCount, orientation, floor);
                        if (!(score > double.NegativeInfinity)) continue;
                        if (compact && PatchPiece.GetDistance(relaxed[opposite], relaxed[five]) >=
                            PatchPiece.GetDistance(face.Uv[three], face.Uv[five])) continue;
                        if (bends.Any(line => (free.Contains(line.A) || free.Contains(line.C)) &&
                            PatchLineSmoothing.LineLimits(relaxed, line).Cosine < Math.Cos(Math.PI / 6))) continue;
                        face.Uv = relaxed;
                        face.Elements = grid;
                        locked.UnionWith(local.SelectMany(c => c));
                        accepted = true;
                        break;
                    }
                    if (!accepted) continue;
                    removed.UnionWith(new[] { a, b, three, v });
                    affected.Add(left);
                    affected.Add(right);
                }
            }
        }
        // Recreate only affected curve meshes, retaining the tags of every surviving boundary node.
        private static Action PrepareSweepEdges(RowFace face, Dictionary<IntPtr, int> curves, HashSet<int> affected,
                                                HashSet<int> removed,
                                                Dictionary<(IntPtr, IntPtr), IntPtr[]> splits = null)
        {
            int fixedCount = face.NumOfFixedNodes;
            var skip = new HashSet<IntPtr>(removed.Where(i => i < fixedCount).Select(i => face.NodeTags[i]));
            var actions = new List<Action>();
            foreach (int edge in affected)
            {
                Gmsh.Model.Mesh.GetElements(out int[] types, out _, out IntPtr[][] nodes, 1, edge);
                var line = new List<IntPtr>();
                var next = new Dictionary<IntPtr, IntPtr>();
                for (int j = 0; j < nodes[0].Length; j += 2) next.Add(nodes[0][j], nodes[0][j + 1]);
                foreach (var segment in next)
                {
                    if (skip.Contains(segment.Key)) continue;
                    IntPtr end = segment.Value;
                    while (skip.Contains(end)) end = next[end];
                    line.Add(segment.Key);
                    if (splits != null && splits.TryGetValue((segment.Key, end), out IntPtr[] extra))
                    {
                        // Each interior station ends one line element and starts the next.
                        foreach (IntPtr node in extra)
                        {
                            line.Add(node);
                            line.Add(node);
                        }
                    }
                    line.Add(end);
                }
                int[] ids = Enumerable.Range(0, fixedCount).Where(i => !removed.Contains(i) &&
                    curves.TryGetValue(face.NodeTags[i], out int id) && id == edge).ToArray();
                var tags = ids.Select(i => face.NodeTags[i]).ToArray();
                Gmsh.Model.GetValue(2, face.SurfaceId, ids.SelectMany(i => face.Uv[i]).ToArray(), out double[] xyz);
                Gmsh.Model.GetParametrization(1, edge, xyz, out double[] parameters);
                actions.Add(() =>
                {
                    Gmsh.Model.Mesh.AddNodes(1, edge, tags, xyz, parameters);
                    Gmsh.Model.Mesh.GetMaxElementTag(out IntPtr tag);
                    var elementTags = new IntPtr[line.Count / 2];
                    for (int i = 0; i < elementTags.Length; i++) elementTags[i] = new IntPtr(tag.ToInt64() + 1 + i);
                    Gmsh.Model.Mesh.AddElements(1, edge, types, new[] { elementTags }, new[] { line.ToArray() });
                });
            }
            int[] used = Enumerable.Range(fixedCount, face.Uv.Length - fixedCount).Where(i => !removed.Contains(i)).ToArray();
            int[] map = new int[face.Uv.Length];
            for (int i = 0; i < used.Length; i++) map[used[i]] = fixedCount + i;
            face.Elements = face.Elements.Select(c => c.Select(i => i < fixedCount ? i : map[i]).ToArray()).ToArray();
            face.Uv = face.Uv.Take(fixedCount).Concat(used.Select(i => face.Uv[i])).ToArray();
            return () =>
            {
                Gmsh.Model.Mesh.Clear(new[] { Tuple.Create(2, face.SurfaceId) });
                Gmsh.Model.Mesh.Clear(affected.Select(edge => Tuple.Create(1, edge)).ToArray());
                foreach (Action apply in actions) apply();
            };
        }
    }
}
