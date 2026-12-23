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
    internal static partial class PatchNeckPartition
    {
        // Static methods                                                                                                           
        // Find strips on the material side of opposing walls. The two walls can belong to
        // different openings, the outer contour or the same re-entrant slot.
        private static SubmapFace[] SplitStrips(int id, double[][][][] loops, int[][] edges, int[][] vertices,
                                               double tolerance, HashSet<int> shared)
        {
            var walls = new List<(int Loop, int Index, double[] Axis, double Length)>();
            var angles = new Dictionary<int, double>();
            var points = new Dictionary<int, double[]>();
            var next = new Dictionary<int, int>();
            var locations = new Dictionary<int, (int Loop, int Index)>();
            for (int h = 0; h < loops.Length; h++)
            {
                double[] turns = PatchFaceDetector.GetLoopAnglesDeg(loops[h]);
                for (int j = 0; j < loops[h].Length; j++)
                {
                    int a = vertices[h][j];
                    if (points.ContainsKey(a)) return null;
                    double[][] line = loops[h][j];
                    points.Add(a, line[0]);
                    next.Add(a, vertices[h][(j + 1) % loops[h].Length]);
                    angles.Add(a, turns[j]);
                    locations.Add(a, (h, j));
                    if (Math.Abs(PatchPiece.GetTurnDeg(line)) > 1E-5) continue;
                    double length = PatchPiece.GetDistance(line[0], line.Last());
                    if (length > 0) walls.Add((h, j, PatchPiece.GetDirection(line[0], line.Last()), length));
                }
            }
            var candidates = new List<(double Ratio, int A, int B, int C, int D)>();
            var stations = new Dictionary<int, List<(double T, int Vertex)>>();
            int station = int.MinValue / 2;
            // Preserve a self-contained layout. If it would couple a wide cut to a tiny trim,
            // retry only long webs. Their facing walls may be on different boundary loops.
            bool hasSharedWall = walls.Any(w => shared.Contains(edges[w.Loop][w.Index]));
            double trimLimit = edges.Any(loop => loop.Any(shared.Contains)) ?
                               10 * loops.SelectMany(loop => loop).Min(PatchPiece.GetLength) : double.MaxValue;
            bool localWeb = false;
            bool shortBridge = false;
            var bridges = new List<(int Left, int Right, int A, int B, int C, int D)>();
            FindWalls(false);
            bool tooWide = loops.Length > 1 && candidates.Any(c => PatchPiece.GetDistance(points[c.A], points[c.B]) > trimLimit);
            bool thinArms = hasSharedWall && (candidates.Count == 0 || tooWide);
            if (thinArms)
            {
                candidates.Clear();
                FindWalls(true);
                // A short trim elsewhere on the rim must not suppress a long slot.
                // Retry unobstructed webs locally, including unshared arms on the same rim.
                if (loops.Length > 1 && candidates.Count == 0)
                {
                    localWeb = true;
                    FindWalls(true);
                }
            }
            // The projections of a broad plate can be much longer than the width of
            // an adjacent bridge. Try the two ends of the bridge together before the
            // window extension fallback, even when the bridge is shorter than its width.
            if (loops.Length > 1 && candidates.Count == 0)
            {
                shortBridge = true;
                FindWalls(false);
                shortBridge = candidates.Count > 0;
                if (shortBridge) localWeb = false;
            }
            void FindWalls(bool allowShared)
            {
                for (int i = 0; i < walls.Count; i++)
                {
                    var left = walls[i];
                    int a = vertices[left.Loop][left.Index];
                    double[] u = left.Axis;
                    for (int j = i + 1; j < walls.Count; j++)
                    {
                        var right = walls[j];
                        if (u[0] * right.Axis[0] + u[1] * right.Axis[1] > -ParallelCosine) continue;
                        int b = vertices[right.Loop][right.Index];
                        double x = points[b][0] - points[a][0], y = points[b][1] - points[a][1];
                        double width = u[0] * y - u[1] * x;
                        double end = u[0] * x + u[1] * y;
                        double start = end - right.Length;
                        double overlap = Math.Min(left.Length, end) - Math.Max(0, start);
                        double minimum = shortBridge ? 0.6 : 0.95;
                        if (!(width > 1E-7 * Math.Max(left.Length, right.Length) && overlap >= minimum * width)) continue;
                        if (shortBridge)
                        {
                            if (left.Loop == right.Loop || width > trimLimit || overlap >= 0.95 * width) continue;
                        }
                        else if (localWeb)
                        {
                            bool isolated = !shared.Contains(edges[left.Loop][left.Index]) &&
                                            !shared.Contains(edges[right.Loop][right.Index]);
                            if (isolated && left.Loop == 0 && right.Loop == 0)
                            {
                                if (overlap < (2 - 1E-8) * width) continue;
                            }
                            else if (left.Loop == right.Loop || overlap < (4 - 1E-8) * width) continue;
                        }
                        else if (allowShared && (overlap < (2 - 1E-8) * width || loops.Length > 1 && width > trimLimit)) continue;
                        int p = Land(i, start, width, allowShared);
                        int q = Land(j, end - left.Length, width, allowShared);
                        if (p == int.MinValue || q == int.MinValue) continue;
                        int r = next[b];
                        int s = next[a];
                        if (start < 0) r = Land(j, end, width, allowShared);
                        if (end < left.Length) s = Land(i, end, width, allowShared);
                        if (r == int.MinValue || s == int.MinValue || !Across(p, r) || !Across(q, s)) continue;
                        // A pair of existing rim edges cannot split the face. Counting it
                        // as a candidate suppresses the search for a bridge to an opening.
                        if (loops.Length > 1 && OnRim(p, r) && OnRim(q, s)) continue;
                        double[] middle = { (points[p][0] + points[q][0]) / 2, (points[p][1] + points[q][1]) / 2 };
                        if (!Contains(loops[0], middle) || loops.Skip(1).Any(loop => Contains(loop, middle))) continue;
                        if (shortBridge && (!(Reflex(p) || Reflex(r)) || !(Reflex(q) || Reflex(s)))) continue;
                        if (!allowShared && !shortBridge && left.Loop > 0 && right.Loop > 0 && left.Loop != right.Loop &&
                            (Reflex(p) || Reflex(r)) && (Reflex(q) || Reflex(s)) &&
                            !shared.Contains(edges[left.Loop][left.Index]) && !shared.Contains(edges[right.Loop][right.Index]))
                            bridges.Add((left.Loop, right.Loop, p, r, q, s));
                        candidates.Add((overlap / width, p, r, q, s));
                    }
                }
            }
            bool Reflex(int v)
            {
                return v >= 0 && angles[v] >= 240;
            }
            int Land(int index, double t, double gap, bool allowShared = false)
            {
                var wall = walls[index];
                int a = vertices[wall.Loop][wall.Index];
                // On the second pass prefer a corner within twelve degrees to a sliver.
                double snap = (allowShared ? 0.21 : 0.08) * gap;
                if (t <= snap) return a;
                if (t >= wall.Length - snap) return next[a];
                if (Math.Min(t, wall.Length - t) < 0.28 * gap) return int.MinValue;
                int edge = edges[wall.Loop][wall.Index];
                if (!allowShared && shared.Contains(edge)) return int.MinValue;
                if (!stations.TryGetValue(edge, out var list))
                {
                    list = new List<(double, int)>();
                    stations.Add(edge, list);
                }
                foreach (var item in list)
                    if (Math.Abs(item.T - t) < gap * 1E-6) return item.Vertex;
                int vertex = station--;
                list.Add((t, vertex));
                points.Add(vertex, new[] { points[a][0] + t * wall.Axis[0], points[a][1] + t * wall.Axis[1] });
                return vertex;
            }
            bool Across(int a, int b)
            {
                if (OnRim(a, b)) return true;
                return a != b && (a < 0 || angles[a] >= 150) && (b < 0 || angles[b] >= 150) &&
                       Clear(loops, points[a], points[b], PatchPiece.GetDistance(points[a], points[b]));
            }
            bool OnRim(int a, int b)
            {
                return a >= 0 && b >= 0 && (next[a] == b || next[b] == a);
            }
            var cuts = new List<(int A, int B)>();
            bool Compatible(int a, int b)
            {
                if (OnRim(a, b)) return true;
                double[] u = PatchPiece.GetDirection(points[a], points[b]);
                foreach (var old in cuts)
                {
                    if (a == old.A && b == old.B || a == old.B && b == old.A) return true;
                    if (a == old.A || b == old.A || a == old.B || b == old.B)
                    {
                        double[] v = PatchPiece.GetDirection(points[old.A], points[old.B]);
                        if (Math.Abs(u[0] * v[0] + u[1] * v[1]) > 0.45) return false;
                    }
                    else
                    {
                        if (Opposite(a, b, old.A, old.B) && Opposite(old.A, old.B, a, b)) return false;
                        // Two projections straddling a tiny step would create a sliver.
                        double limit = 0.25 * Math.Min(PatchPiece.GetDistance(points[a], points[b]),
                                                       PatchPiece.GetDistance(points[old.A], points[old.B]));
                        if (PatchPiece.GetDistance(points[a], points[old.A]) < limit ||
                            PatchPiece.GetDistance(points[b], points[old.B]) < limit ||
                            PatchPiece.GetDistance(points[a], points[old.B]) < limit ||
                            PatchPiece.GetDistance(points[b], points[old.A]) < limit) return false;
                    }
                }
                return true;
            }
            bool Opposite(int a, int b, int c, int d)
            {
                double[] u = PatchPiece.GetDirection(points[a], points[b]);
                double Side(int v)
                {
                    return u[0] * (points[v][1] - points[a][1]) - u[1] * (points[v][0] - points[a][0]);
                }
                // Clear has already excluded boundary contacts along the open segment.
                // Collinear projections across opposite ends of a window are disjoint.
                double epsilon = 1E-8 * PatchPiece.GetDistance(points[c], points[d]);
                double first = Side(c), second = Side(d);
                return Math.Min(first, second) < -epsilon && Math.Max(first, second) > epsilon;
            }
            void AddCut(int a, int b)
            {
                if (!OnRim(a, b) && !cuts.Contains((a, b)) && !cuts.Contains((b, a))) cuts.Add((a, b));
            }
            foreach (var c in candidates.OrderByDescending(item => item.Ratio))
            {
                if (!Compatible(c.A, c.B) || !Compatible(c.C, c.D)) continue;
                AddCut(c.A, c.B);
                AddCut(c.C, c.D);
            }
            // A short slot wall can bound a pad even when the gap is too wide for a strip.
            // Project both ends together, leaving the rest of the perforated face independent.
            if (cuts.Count == 0 && loops.Length >= 3 && !hasSharedWall)
            {
                for (int i = 0; i < walls.Count; i++)
                {
                    var wall = walls[i];
                    if (wall.Loop != 0) continue;
                    int first = vertices[0][wall.Index];
                    double[] a = points[first], axis = wall.Axis;
                    double Along(double[] p) { return axis[0] * (p[0] - a[0]) + axis[1] * (p[1] - a[1]); }
                    double Height(double[] p) { return axis[0] * (p[1] - a[1]) - axis[1] * (p[0] - a[0]); }
                    foreach (var slot in walls)
                    {
                        if (slot.Loop == 0 || axis[0] * slot.Axis[0] + axis[1] * slot.Axis[1] > -ParallelCosine) continue;
                        int b = vertices[slot.Loop][slot.Index], c = next[b];
                        double width = Height(points[b]), x = Along(points[c]), y = Along(points[b]);
                        if (!(width > 0 && slot.Length >= 0.45 * width && slot.Length < 0.95 * width &&
                              x >= 0.28 * width && wall.Length - y >= 0.28 * width)) continue;
                        int count = 0;
                        for (int h = 1; h < loops.Length; h++)
                        {
                            if (h == slot.Loop) continue;
                            double[] p = loops[h][0][0];
                            if (Along(p) <= x || Along(p) >= y || Height(p) <= 0 || Height(p) >= width) continue;
                            // Measure the bore in the wall frame, independently of seam position and sampling density.
                            double lo = y, hi = x;
                            foreach (double[][] line in loops[h])
                            {
                                foreach (double[] point in line)
                                {
                                    lo = Math.Min(lo, Along(point));
                                    hi = Math.Max(hi, Along(point));
                                }
                            }
                            count++;
                            if (count > 1 || Math.Abs(lo + hi - x - y) > 0.2 * slot.Length ||
                                Math.Min(lo - x, y - hi) < 0.1 * slot.Length)
                            {
                                count = 0;
                                break;
                            }
                        }
                        if (count != 1) continue;
                        int u = Land(i, x, width), v = Land(i, y, width);
                        if (u == int.MinValue || v == int.MinValue || !Across(u, c) || !Across(v, b) ||
                            !Compatible(u, c) || !Compatible(v, b)) continue;
                        AddCut(u, c);
                        AddCut(v, b);
                    }
                }
            }
            if (cuts.Count == 0 && loops.Length < 2) return null;
            // Continue only nearby shoulders of each opening. Visit shorter cuts
            // first so conflicting extensions do not leave a thin sliver in the pad.
            if (shortBridge && cuts.Count > 0)
            {
                double reach = 6 * cuts.Min(c => PatchPiece.GetDistance(points[c.A], points[c.B]));
                var visited = new HashSet<int>();
                foreach (var item in cuts.ToArray())
                {
                    int vertex = item.A >= 0 ? item.A : item.B;
                    if (!locations.TryGetValue(vertex, out var loc) || loc.Loop == 0 || !visited.Add(loc.Loop)) continue;
                    double[] axis = PatchPiece.GetDirection(points[item.A], points[item.B]);
                    var side = FindCuts(loops, edges[0], vertices[0], PatchFaceDetector.GetLoopAnglesDeg(loops[0]),
                                        loc.Loop, PatchFaceDetector.GetLoopAnglesDeg(loops[loc.Loop]),
                                        new[] { -axis[1], axis[0] });
                    foreach (var entry in side.OrderBy(o => PatchPiece.GetDistance(points[vertices[loc.Loop][o.Corner]], o.Point)))
                    {
                        int a = vertices[loc.Loop][entry.Corner];
                        double gap = PatchPiece.GetDistance(points[a], entry.Point);
                        if (gap > reach) continue;
                        int k = walls.FindIndex(w => w.Loop == 0 && w.Index == entry.Edge);
                        if (k < 0) continue;
                        int b = Land(k, entry.T * walls[k].Length, gap);
                        if (b != int.MinValue && Across(a, b) && Compatible(a, b)) AddCut(a, b);
                    }
                }
            }
            int paired = cuts.Count;
            double widthLimit = 2.5 * candidates.Where(c => c.Ratio >= (thinArms ? 2 : 4))
                .Select(c => PatchPiece.GetDistance(points[c.A], points[c.B])).DefaultIfEmpty(0).Max();
            // A re-entrant shoulder may end one wall before the other starts.
            // Extend its edge to the nearest facing wall along that wall's normal.
            foreach (var corner in angles)
            {
                if (corner.Value < 220) continue;
                int a = corner.Key;
                double[] p = points[a];
                int best = int.MinValue;
                double distance = loops.Length > 1 ? Math.Min(widthLimit, trimLimit) : widthLimit;
                for (int i = 0; i < walls.Count; i++)
                {
                    var wall = walls[i];
                    int b = vertices[wall.Loop][wall.Index];
                    if (a == b || a == next[b]) continue;
                    double[] u = wall.Axis;
                    double x = p[0] - points[b][0], y = p[1] - points[b][1];
                    double gap = u[0] * y - u[1] * x;
                    double t = u[0] * x + u[1] * y;
                    if (!(gap > 0 && gap < distance && gap < wall.Length && t >= 0 && t <= wall.Length)) continue;
                    int target = Land(i, t, gap);
                    if (target == int.MinValue || OnRim(a, target) || !Across(a, target) || !Compatible(a, target)) continue;
                    var anchor = locations[a];
                    if (Deviation(loops[anchor.Loop], anchor.Index, points[target], corner.Value) > 5) continue;
                    best = target;
                    distance = gap;
                }
                if (best != int.MinValue) AddCut(a, best);
            }
            // A single closed hole can be opposite a partial circular rim. End the
            // sweep on the rim's tangent points, keeping the original seam of the hole.
            for (int h = 1; h < loops.Length; h++)
            {
                if (loops[h].Length != 1 || shared.Contains(edges[h][0])) continue;
                double[][] circle = loops[h][0];
                if (circle.Length < 9 || !CircleThrough(circle, out double[] center, out double radius)) continue;
                for (int k = 0; k < loops.Length; k++)
                {
                    if (k == h) continue;
                    for (int j = 0; j < loops[k].Length; j++)
                    {
                        double[][] arc = loops[k][j];
                        if (arc.Length < 5 || PatchPiece.GetTurnDeg(arc) < 70 ||
                            !CircleThrough(arc, out double[] other, out double outer)) continue;
                        double gap = outer - radius;
                        if (!(gap > 0 && gap < radius && PatchPiece.GetDistance(center, other) < 0.35 * gap)) continue;
                        int first = vertices[k][j], last = next[first];
                        if (first == last || Math.Min(angles[first], angles[last]) < 145) continue;
                        var split = new List<(double T, int Vertex)>();
                        foreach (int v in new[] { first, last })
                        {
                            double[] u = PatchPiece.GetDirection(center, points[v]);
                            for (int i = 1; i < circle.Length; i++)
                            {
                                double[] a = circle[i - 1], b = circle[i];
                                double sideA = (a[0] - center[0]) * u[1] - (a[1] - center[1]) * u[0];
                                double sideB = (b[0] - center[0]) * u[1] - (b[1] - center[1]) * u[0];
                                if (sideA * sideB > 0 || sideA == sideB) continue;
                                double t = sideA / (sideA - sideB);
                                double[] p = { a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1]) };
                                double length = PatchPiece.GetDistance(p, points[v]);
                                if (length > 1.5 * gap || PatchPiece.GetDistance(p, circle[0]) < gap * 0.4 ||
                                    !Clear(loops, p, points[v], length)) continue;
                                points.Add(station, p);
                                split.Add((i - 1 + t, station--));
                                break;
                            }
                        }
                        if (split.Count != 2 || !Compatible(first, split[0].Vertex) || !Compatible(last, split[1].Vertex)) continue;
                        stations.Add(edges[h][0], split);
                        AddCut(first, split[0].Vertex);
                        AddCut(last, split[1].Vertex);
                        break;
                    }
                    if (stations.ContainsKey(edges[h][0])) break;
                }
            }
            // At a pointed arm, project the end of the short flank onto the long
            // flank. Keep the acute cap free and the preceding straight web mapped.
            if (loops.Length == 1 && paired > 0)
            {
                foreach (var corner in angles)
                {
                    if (corner.Value < 15 || corner.Value > 55) continue;
                    int tip = corner.Key;
                    int i = walls.FindIndex(w => next[vertices[0][w.Index]] == tip);
                    int j = walls.FindIndex(w => vertices[0][w.Index] == tip);
                    if (i < 0 || j < 0) continue;
                    if (walls[i].Length > walls[j].Length)
                    {
                        int swap = i;
                        i = j;
                        j = swap;
                    }
                    int start = vertices[0][walls[i].Index];
                    int a = start == tip ? next[start] : start;
                    if (angles[a] < 160) continue;
                    double angle = corner.Value * Math.PI / 180;
                    double t = walls[i].Length * Math.Cos(angle);
                    double gap = walls[i].Length * Math.Sin(angle);
                    if (vertices[0][walls[j].Index] != tip) t = walls[j].Length - t;
                    int b = Land(j, t, gap);
                    if (b == int.MinValue || !Across(a, b) || !Compatible(a, b)) continue;
                    AddCut(a, b);
                }
            }
            // A chain of slots can surround a pad. The bridges close the chain together,
            // even when each one is too short to survive the shared-wall retry on its own.
            int ordinary = cuts.Count;
            bool cycle = false;
            if (bridges.Count > 1)
            {
                // Treat each opening as a graph vertex. A bridge belongs to a cycle if
                // its two openings remain connected when this particular link is removed.
                var links = new Dictionary<int, List<(int Loop, int Link)>>();
                void Connect(int a, int b, int link)
                {
                    if (!links.TryGetValue(a, out var neighbours))
                    {
                        neighbours = new List<(int, int)>();
                        links.Add(a, neighbours);
                    }
                    neighbours.Add((b, link));
                }
                for (int i = 0; i < bridges.Count; i++)
                {
                    Connect(bridges[i].Left, bridges[i].Right, i);
                    Connect(bridges[i].Right, bridges[i].Left, i);
                }
                for (int i = 0; i < bridges.Count; i++)
                {
                    var bridge = bridges[i];
                    var reached = new HashSet<int> { bridge.Left };
                    var queue = new Queue<int>();
                    queue.Enqueue(bridge.Left);
                    while (queue.Count > 0 && !reached.Contains(bridge.Right))
                    {
                        foreach (var other in links[queue.Dequeue()])
                            if (other.Link != i && reached.Add(other.Loop)) queue.Enqueue(other.Loop);
                    }
                    if (!reached.Contains(bridge.Right)) continue;
                    if (!Compatible(bridge.A, bridge.B) || !Compatible(bridge.C, bridge.D))
                    {
                        cycle = false;
                        break;
                    }
                    cycle = true;
                    AddCut(bridge.A, bridge.B);
                    AddCut(bridge.C, bridge.D);
                }
                if (cycle)
                {
                    SubmapFace[] islands = StripRegions(id, loops, edges, vertices, tolerance, points, stations, cuts, shared,
                                                       station, thinArms, true);
                    if (islands != null) return islands;
                }
                cuts.RemoveRange(ordinary, cuts.Count - ordinary);
            }
            if (cuts.Count == 0) return null;
            // Even a rejected trial participates in edge balancing on neighbouring faces.
            // Avoid coupling a shared wall to a web an order of magnitude wider than a trim.
            if (localWeb && cuts.Count != paired) return null;
            if (!shortBridge && !localWeb &&
                cuts.Any(c => PatchPiece.GetDistance(points[c.A], points[c.B]) > trimLimit)) return null;
            SubmapFace[] result = StripRegions(id, loops, edges, vertices, tolerance, points, stations, cuts, shared,
                                               station, thinArms);
            if (result == null && paired > 0 && cuts.Count > paired)
            {
                cuts.RemoveRange(paired, cuts.Count - paired);
                result = StripRegions(id, loops, edges, vertices, tolerance, points, stations, cuts, shared, station, thinArms);
            }
            // Two straight rectangles meeting along a full side can share their rows.
            // Rebuild the graph without the divider to discard any orphaned stations.
            if (result != null && !thinArms && result.Length > 2)
            {
                var rectangles = new HashSet<(int, int)>();
                var redundant = new HashSet<(int, int)>();
                foreach (SubmapFace part in result)
                {
                    if (part.EdgeDirections == null || part.HasHoles || part.EdgeIds.Length != 4 ||
                        part.VertexAnglesDeg.Any(angle => Math.Abs(angle - 90) > 1E-5)) continue;
                    for (int i = 0; i < 4; i++)
                    {
                        if (part.EdgeIds[i] != Cut) continue;
                        int a = part.VertexNodeIds[i], b = part.VertexNodeIds[(i + 1) % 4];
                        if (rectangles.Contains((b, a))) redundant.Add((a, b));
                        rectangles.Add((a, b));
                    }
                }
                if (redundant.Count > 0)
                {
                    var reduced = cuts.Where(c => !redundant.Contains(c) && !redundant.Contains((c.B, c.A))).ToList();
                    if (reduced.Count > 0 && reduced.Count < cuts.Count)
                    {
                        SubmapFace[] merged = StripRegions(id, loops, edges, vertices, tolerance, points, stations,
                                                           reduced, shared, station, false);
                        if (merged != null && merged.Length < result.Length &&
                            merged.Count(r => r.EdgeDirections == null) <= result.Count(r => r.EdgeDirections == null))
                            return merged;
                    }
                }
            }
            return result;
        }
        // After the narrowest webs have been cut away, look for a wider rectangle or
        // a neck between openings. Reclassify each child with its own intact holes.
        private static void RefineStrip(int id, double[][][][] loops, int[][] ids, int[][] vertices, double tolerance,
                                        HashSet<int> shared, List<SubmapFace> pieces, ref int station,
                                        double widthLimit, int depth)
        {
            double[][][] rim = loops[0];
            int[] edges = ids[0], nodes = vertices[0];
            double[] angles = PatchFaceDetector.GetLoopAnglesDeg(rim);
            bool rectangle = loops.Length == 1 && IsStripRectangle(rim, angles);
            SubmapFace region = Classify(id, loops, ids, vertices, tolerance, rectangle, true);
            if (region.EdgeDirections != null && ids.Skip(1).Any(hole => hole.Contains(Cut)))
                region = new SubmapFace(id, nodes, edges, null, angles, null, region.Holes);
            int n = rim.Length;
            if (rectangle || region.EdgeDirections != null || depth == 4 || n < 5)
            {
                pieces.Add(region);
                return;
            }
            // Base the initial reach on the local thickness and the incoming cut.
            if (depth == 0)
            {
                widthLimit = 2 * PatchFaceDetector.GetSignedArea(rim) / rim.Sum(PatchPiece.GetLength);
                for (int k = 0; k < n; k++)
                    if (edges[k] == Cut) widthLimit = Math.Max(widthLimit, PatchPiece.GetLength(rim[k]));
            }
            // The first pass has already taken the long, narrow strips. Search up to
            // three local thicknesses now, then allow 50% wider cuts on each smaller rim.
            widthLimit *= depth == 0 ? 3 : 1.5;
            // A small trim on a distant feature says little about this child. Bound the reach
            // by the child's area and perimeter so wider cuts cannot cross an entire shared plate.
            if (loops.Length > 1 && ids.Any(loop => loop.Any(shared.Contains)))
                widthLimit = Math.Min(widthLimit, 2 * PatchFaceDetector.GetSignedArea(rim) / rim.Sum(PatchPiece.GetLength));
            double bestScore = widthLimit;
            double[][][] selected = null;
            bool[] onLeft = null;
            int[] selectedEdges = null, selectedNodes = null;
            int start = -1, end = -1;
            for (int i = 0; i < n; i++)
            {
                if (nodes[i] < 0 || angles[i] < 170) continue;
                double[] a = rim[i][0];
                for (int j = 0; j < n; j++)
                {
                    int next = (j + 1) % n;
                    if (i == j || i == next || Math.Abs(PatchPiece.GetTurnDeg(rim[j])) > 1E-5) continue;
                    double[] b = rim[j][0], c = rim[next][0];
                    double[] axis = PatchPiece.GetDirection(b, c);
                    double t = (a[0] - b[0]) * axis[0] + (a[1] - b[1]) * axis[1];
                    double span = PatchPiece.GetDistance(b, c);
                    double[] p = { b[0] + t * axis[0], b[1] + t * axis[1] };
                    double gap = PatchPiece.GetDistance(a, p);
                    if (!(gap > 1E-7 * span && gap < widthLimit * (1 - 1E-8))) continue;
                    int target = t < span / 2 ? j : next;
                    bool snap = Math.Abs(t - (target == j ? 0 : span)) <= 0.06 * gap;
                    if (snap)
                    {
                        if (nodes[target] < 0 || angles[target] < 170) continue;
                        p = rim[target][0];
                        gap = PatchPiece.GetDistance(a, p);
                        if (gap >= widthLimit * (1 - 1E-8) || Deviation(rim, target, a, angles[target]) > 6) continue;
                    }
                    // A station must be projected from one real CAD vertex. Never split an
                    // interface on just one side or alter a boundary shared with another face.
                    else if (edges[j] == Cut || shared.Contains(edges[j]) || Math.Min(t, span - t) < 0.28 * gap) continue;
                    // On an already divided wall leave enough space for a perforated pad between projections.
                    if (loops.Length > 1 && !snap &&
                        (nodes[j] < 0 && t < 1.25 * gap || nodes[next] < 0 && span - t < 1.25 * gap)) continue;
                    if (Deviation(rim, i, p, angles[i]) > 6 || !Clear(loops, a, p, gap)) continue;
                    double[][][] split = rim;
                    int first = i, last = target;
                    if (!snap)
                    {
                        split = Insert(rim, j, new[] { p, c });
                        split[j] = new[] { b, p };
                        if (first > j) first++;
                        last = j + 1;
                    }
                    double[][][] left = Slice(split, first, last, new[] { p, a });
                    double[][][] right = Slice(split, last, first, new[] { a, p });
                    if (left.Length < 4 || right.Length < 4 ||
                        Math.Min(PatchFaceDetector.GetSignedArea(left), PatchFaceDetector.GetSignedArea(right)) < 0.1 * gap * gap)
                        continue;
                    // A normal cut can either release a clear strip or separate groups of
                    // holes. Test the actual hole loops before treating a side as empty.
                    int inside = 0;
                    bool[] ownership = new bool[loops.Length];
                    for (int h = 1; h < loops.Length; h++)
                    {
                        ownership[h] = Contains(left, loops[h][0][0]);
                        if (ownership[h]) inside++;
                    }
                    bool separates = inside > 0 && inside < loops.Length - 1;
                    if (!separates && !(inside == 0 && IsStripRectangle(left, PatchFaceDetector.GetLoopAnglesDeg(left))) &&
                        !(inside == loops.Length - 1 && IsStripRectangle(right, PatchFaceDetector.GetLoopAnglesDeg(right))))
                        continue;
                    // Prefer the shortest neck, favouring the one with more space for rows
                    // around a bore when several cuts are close in length.
                    double score = gap;
                    if (loops.Length > 1)
                    {
                        double margin = HoleClearance(loops, a, p, gap);
                        if (margin < (snap ? 0.16 : 0.30) * gap) continue;
                        score /= 1 + 0.25 * margin / gap;
                    }
                    if (score >= bestScore * (1 - 1E-8)) continue;
                    bestScore = score;
                    onLeft = ownership;
                    selected = split;
                    selectedEdges = snap ? edges : Insert(edges, j, edges[j]);
                    selectedNodes = snap ? nodes : Insert(nodes, j, station);
                    start = first;
                    end = last;
                }
            }
            if (selected == null)
            {
                int firstChild = pieces.Count;
                if (TryRefineGeometry(id, loops, ids, vertices, tolerance, shared, widthLimit, pieces, ref station))
                {
                    pieces[firstChild].BeforeRefinement = region;
                    pieces[firstChild].RefinementCount = pieces.Count - firstChild;
                }
                else pieces.Add(region);
                return;
            }
            if (selected != rim) station--;
            for (int side = 0; side < 2; side++)
            {
                int i = side == 0 ? start : end, j = side == 0 ? end : start;
                double[][][] child = Slice(selected, i, j, new[] { selected[j][0], selected[i][0] });
                List<double[][][]> contours = new List<double[][][]> { child };
                List<int[]> lines = new List<int[]> { Slice(selectedEdges, i, j, Cut) };
                List<int[]> labels = new List<int[]> { Slice(selectedNodes, i, j, selectedNodes[j]) };
                for (int h = 1; h < loops.Length; h++)
                {
                    if (onLeft[h] != (side == 0)) continue;
                    contours.Add(loops[h]);
                    lines.Add(ids[h]);
                    labels.Add(vertices[h]);
                }
                RefineStrip(id, contours.ToArray(), lines.ToArray(), labels.ToArray(), tolerance, shared, pieces,
                            ref station, widthLimit, depth + 1);
            }
        }
        // Try wider geometry alternatives only where the established strip search leaves a free child.
        private static bool TryRefineGeometry(int id, double[][][][] loops, int[][] ids, int[][] vertices, double tolerance,
                                              HashSet<int> shared, double reach, List<SubmapFace> pieces, ref int station)
        {
            // Preserve a circular ligament already split at a projected station. A second
            // chord there would compete with the station controlling the sweep around the bore.
            for (int i = 0; i < loops[0].Length; i++)
                if ((vertices[0][i] < 0 || vertices[0][(i + 1) % loops[0].Length] < 0) &&
                    Math.Abs(PatchPiece.GetTurnDeg(loops[0][i])) > 1E-5) return false;
            // Leave near-orthogonal steps to the fixed-count mapper. Splitting them into
            // several small grids usually adds interfaces without recovering any more area.
            if (loops.Length == 1 && ids[0].Count(edge => edge == Cut) >= 2 &&
                loops[0].All(edge => Math.Abs(PatchPiece.GetTurnDeg(edge)) < 1E-5) &&
                PatchFaceDetector.GetLoopAnglesDeg(loops[0]).All(angle => Math.Abs(angle - 90 * Math.Round(angle / 90)) <= 22.5))
                return false;
            double patchArea = loops.Sum(PatchFaceDetector.GetSignedArea);
            if (!(patchArea > 0) || !(reach > 0)) return false;
            SubmapFace[] best = null;
            int bestStation = station;
            double bestArea = 0;
            double largestArea = 0;
            double bestAreaTolerance = 0.02 * patchArea;
            double bestRank = double.MaxValue;
            int pairedTrials = 0;
            foreach (var first in GetCuts(loops, ids, vertices, reach, 32))
            {
                int nextStation = station;
                var children = Split(loops, ids, vertices, first.Start, first.End, first.Point, ref nextStation,
                                     out double clearancePenalty);
                if (children == null) continue;
                double mappedArea = children.Where(child => child.Face.EdgeDirections != null).Sum(child => child.Area);
                double firstRank = first.Rank + clearancePenalty;
                Consider(children.Select(child => child.Face).ToArray(), mappedArea, firstRank, nextStation);
                if (pairedTrials++ >= 6) continue;
                // A pair can isolate a shoulder even when the first cut leaves both pieces unresolved.
                foreach (var child in children.Where(child => child.Face.EdgeDirections == null))
                {
                    var neighbour = children.First(other => other.Face != child.Face);
                    if (mappedArea + child.Area < Math.Max(0.08 * patchArea, bestArea + bestAreaTolerance)) continue;
                    foreach (var second in GetCuts(child.Loops, child.Edges, child.Vertices, reach, 4))
                    {
                        int pairStation = nextStation;
                        var pair = Split(child.Loops, child.Edges, child.Vertices, second.Start, second.End, second.Point,
                                         ref pairStation, out double secondClearancePenalty);
                        if (pair == null) continue;
                        double pairArea = mappedArea + pair.Where(part => part.Face.EdgeDirections != null).Sum(part => part.Area);
                        if (pairArea < mappedArea + bestAreaTolerance) continue;
                        var faces = pair.Select(part => part.Face).Append(neighbour.Face).ToArray();
                        Consider(faces, pairArea, firstRank + second.Rank + secondClearancePenalty + 0.25, pairStation);
                    }
                }
            }
            if (best == null) return false;
            pieces.AddRange(best);
            station = bestStation;
            return true;
            //
            void Consider(SubmapFace[] faces, double area, double rank, int nextStation)
            {
                if (area < 0.08 * patchArea || area < largestArea - bestAreaTolerance) return;
                largestArea = Math.Max(largestArea, area);
                if (best != null && bestArea >= largestArea - bestAreaTolerance && rank >= bestRank) return;
                best = faces;
                bestArea = area;
                bestRank = rank;
                bestStation = nextStation;
            }
            //
            bool IsMappable(SubmapFace face, double[][][][] contours)
            {
                if (face.EdgeDirections == null || face.HasTurnEdges) return false;
                if (contours[0].Any(edge => Math.Abs(PatchPiece.GetTurnDeg(edge)) > 30)) return false;
                int corners = 0;
                for (int i = 0; i < face.EdgeIds.Length; i++)
                    if (face.EdgeDirections[i] != face.EdgeDirections[(i + 1) % face.EdgeIds.Length]) corners++;
                if (corners != 4 || face.EdgeIds.Count(edge => edge == Cut) > 2) return false;
                SubmapFace[] faceLoops = face.Loops;
                for (int h = 0; h < faceLoops.Length; h++)
                {
                    SubmapFace loop = faceLoops[h];
                    if (loop.IsRound) continue;
                    int[] directions = loop.LogicalEdgeDirections;
                    if (h > 0) directions = directions.Select(direction => (4 - direction) % 4).ToArray();
                    double[] lengths = loop.GetLogicalEdgeLengths(contours[h].Select(PatchPiece.GetLength).ToArray());
                    if (SubmapFaceDetector.GetProportionalCounts(directions, lengths) == null) return false;
                }
                return true;
            }
            //
            IEnumerable<(int Start, int End, double[] Point, double Rank)> GetCuts(double[][][][] contours, int[][] edges,
                                                                                  int[][] nodes, double limit, int count)
            {
                double[][][] rim = contours[0];
                double[] angles = PatchFaceDetector.GetLoopAnglesDeg(rim);
                var candidates = new List<(int Start, int End, double[] Point, double Rank)>();
                for (int i = 0; i < rim.Length; i++)
                {
                    if (nodes[0][i] < 0 || angles[i] < 170) continue;
                    double[] a = rim[i][0];
                    for (int j = 0; j < rim.Length; j++)
                    {
                        int end = (j + 1) % rim.Length;
                        if (j == i || end == i) continue;
                        double[] b = rim[j][0];
                        if (nodes[0][j] >= 0 && angles[j] >= 134 && (i < j || angles[j] < 170))
                            Add(j, null, b, Deviation(rim, j, a, angles[j]));
                        if (edges[0][j] == Cut || shared.Contains(edges[0][j]) ||
                            Math.Abs(PatchPiece.GetTurnDeg(rim[j])) > 1E-5) continue;
                        double[] c = rim[end][0];
                        double span = PatchPiece.GetDistance(b, c);
                        if (!(span > 0)) continue;
                        double t = ((a[0] - b[0]) * (c[0] - b[0]) + (a[1] - b[1]) * (c[1] - b[1])) / (span * span);
                        if (!(t > 0 && t < 1)) continue;
                        double[] point = { b[0] + t * (c[0] - b[0]), b[1] + t * (c[1] - b[1]) };
                        double gap = PatchPiece.GetDistance(a, point);
                        if (Math.Min(t, 1 - t) * span < 0.30 * gap) continue;
                        Add(j, point, point, 0);
                    }
                    void Add(int target, double[] projection, double[] point, double endError)
                    {
                        double gap = PatchPiece.GetDistance(a, point);
                        if (!(gap > 1E-7 * limit && gap < limit)) return;
                        double error = Deviation(rim, i, point, angles[i]) + endError;
                        if (!(error <= (projection == null ? 46 : 24))) return;
                        candidates.Add((i, target, projection, gap / limit + error / 60));
                    }
                }
                return candidates.OrderBy(cut => cut.Rank).Take(count);
            }
            //
            List<(SubmapFace Face, double[][][][] Loops, int[][] Edges, int[][] Vertices, double Area)> Split(
                double[][][][] contours, int[][] edges, int[][] nodes, int start, int end, double[] projection,
                ref int nextStation, out double clearancePenalty)
            {
                clearancePenalty = 0;
                double[][][] rim = contours[0];
                double[] a = rim[start][0], b = projection ?? rim[end][0];
                double gap = PatchPiece.GetDistance(a, b);
                double[] middle = { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2 };
                if (!Contains(rim, middle) || !Clear(contours, a, b, gap)) return null;
                double clearance = HoleClearance(contours, a, b, gap);
                if (clearance < (projection == null ? 0.22 : 0.32) * gap) return null;
                clearancePenalty = 0.30 * (1 - clearance / gap);
                int[] edgeIds = edges[0], vertexIds = nodes[0];
                if (projection != null)
                {
                    double[] targetEnd = rim[(end + 1) % rim.Length][0];
                    rim = Insert(rim, end, new[] { b, targetEnd });
                    rim[end] = new[] { rim[end][0], b };
                    edgeIds = Insert(edgeIds, end, edgeIds[end]);
                    vertexIds = Insert(vertexIds, end, nextStation--);
                    if (start > end) start++;
                    end++;
                }
                var result = new List<(SubmapFace, double[][][][], int[][], int[][], double)>();
                for (int side = 0; side < 2; side++)
                {
                    int first = side == 0 ? start : end, last = side == 0 ? end : start;
                    double[][][] boundary = Slice(rim, first, last, new[] { rim[last][0], rim[first][0] });
                    double area = PatchFaceDetector.GetSignedArea(boundary);
                    if (boundary.Length < 4 || !(area > 0.25 * gap * gap)) return null;
                    var childLoops = new List<double[][][]> { boundary };
                    var childEdges = new List<int[]> { Slice(edgeIds, first, last, Cut) };
                    var childNodes = new List<int[]> { Slice(vertexIds, first, last, vertexIds[last]) };
                    for (int h = 1; h < contours.Length; h++)
                    {
                        if (!Contains(boundary, contours[h][0][0])) continue;
                        area += PatchFaceDetector.GetSignedArea(contours[h]);
                        childLoops.Add(contours[h]);
                        childEdges.Add(edges[h]);
                        childNodes.Add(nodes[h]);
                    }
                    if (!(area > 0.25 * gap * gap)) return null;
                    double[][][][] child = childLoops.ToArray();
                    int[][] childEdgeIds = childEdges.ToArray(), childVertexIds = childNodes.ToArray();
                    double[] angles = PatchFaceDetector.GetLoopAnglesDeg(boundary);
                    bool rectangle = child.Length == 1 && IsStripRectangle(boundary, angles);
                    SubmapFace face = Classify(id, child, childEdgeIds, childVertexIds, tolerance, rectangle, mixed: true);
                    if (face.EdgeDirections != null &&
                        (childEdgeIds.Skip(1).Any(hole => hole.Contains(Cut)) || !IsMappable(face, child)))
                        face = new SubmapFace(id, childVertexIds[0], childEdgeIds[0], null, angles, null, face.Holes);
                    result.Add((face, child, childEdgeIds, childVertexIds, area));
                }
                double originalArea = contours.Sum(PatchFaceDetector.GetSignedArea);
                if (Math.Abs(result.Sum(part => part.Item5) - originalArea) > 1E-7 * originalArea) return null;
                return result;
            }
        }
        // Clear excludes intersections. Leave room for elements between the cut and each opening as well.
        private static double HoleClearance(double[][][][] loops, double[] a, double[] b, double gap)
        {
            double minimumSquared = gap * gap;
            for (int h = 1; h < loops.Length; h++)
            {
                foreach (double[][] line in loops[h])
                {
                    for (int k = 1; k < line.Length; k++)
                    {
                        double[] p = line[k - 1], q = line[k];
                        Measure(a, p, q);
                        Measure(b, p, q);
                        Measure(p, a, b);
                    }
                }
            }
            return Math.Sqrt(minimumSquared);
            void Measure(double[] p, double[] u, double[] v)
            {
                double x = v[0] - u[0], y = v[1] - u[1];
                double dx = p[0] - u[0], dy = p[1] - u[1];
                double length2 = x * x + y * y;
                double t = length2 > 0 ? Math.Max(0, Math.Min(1, (x * dx + y * dy) / length2)) : 0;
                dx -= t * x;
                dy -= t * y;
                minimumSquared = Math.Min(minimumSquared, dx * dx + dy * dy);
            }
        }
        private static bool IsStripRectangle(double[][][] rim, double[] turns)
        {
            return turns.Count(t => Math.Abs(t - 90) < 6) == 4 &&
                   turns.All(t => Math.Abs(t - 90) < 6 || Math.Abs(t - 180) < 6) &&
                   rim.All(line => Math.Abs(PatchPiece.GetTurnDeg(line)) < 1E-5);
        }
        private static bool CircleThrough(double[][] line, out double[] center, out double radius)
        {
            center = null;
            radius = 0;
            double[] a = line[0], b = line[line.Length / 3], c = line[2 * line.Length / 3];
            double x = b[0] - a[0], y = b[1] - a[1], u = c[0] - a[0], v = c[1] - a[1];
            double scale = 2 * (x * v - y * u);
            double p = x * x + y * y, q = u * u + v * v;
            if (Math.Abs(scale) <= 1E-6 * (p + q)) return false;
            center = new[] { a[0] + (p * v - q * y) / scale, a[1] + (q * x - p * u) / scale };
            radius = PatchPiece.GetDistance(center, a);
            foreach (double[] point in line)
                if (Math.Abs(PatchPiece.GetDistance(center, point) - radius) > 1E-5 * radius) return false;
            return true;
        }
        // Trace the material to the left of each directed edge. A shared cut has two
        // directions and a boundary curve has one. Preserve uncut holes on their owning face.
        private static SubmapFace[] StripRegions(int id, double[][][][] loops, int[][] edges, int[][] vertices,
                                                double tolerance, Dictionary<int, double[]> points,
                                                Dictionary<int, List<(double T, int Vertex)>> stations,
                                                List<(int A, int B)> cuts, HashSet<int> shared, int station,
                                                bool thinArms, bool islands = false)
        {
            HashSet<int> ends = new HashSet<int>();
            var arcs = new List<(int A, int B, int Edge, double[][] Line)>();
            foreach (var cut in cuts)
            {
                ends.Add(cut.A);
                ends.Add(cut.B);
                arcs.Add((cut.A, cut.B, Cut, new[] { points[cut.A], points[cut.B] }));
                arcs.Add((cut.B, cut.A, Cut, new[] { points[cut.B], points[cut.A] }));
            }
            double expected = loops.Sum(PatchFaceDetector.GetSignedArea);
            var holes = new List<(double[][][] Rim, int[] Edges, int[] Nodes)>();
            for (int h = 0; h < loops.Length; h++)
            {
                if (h > 0 && !vertices[h].Any(ends.Contains) &&
                    !edges[h].Any(e => stations.TryGetValue(e, out var list) && list.Any(t => ends.Contains(t.Vertex))))
                {
                    holes.Add((loops[h], edges[h], vertices[h]));
                    continue;
                }
                for (int j = 0; j < edges[h].Length; j++)
                {
                    int edge = edges[h][j], a = vertices[h][j], b = vertices[h][(j + 1) % edges[h].Length];
                    double[][] line = loops[h][j];
                    if (stations.TryGetValue(edge, out var list))
                    {
                        double start = 0;
                        double[][] Part(double end, int target)
                        {
                            if (vertices[h].Length > 1) return new[] { points[a], points[target] };
                            var section = new List<double[]> { points[a] };
                            for (int n = (int)Math.Floor(start) + 1; n < end - 1E-8; n++)
                                if (n > start + 1E-8) section.Add(loops[h][j][n]);
                            section.Add(points[target]);
                            start = end;
                            return section.ToArray();
                        }
                        foreach (var entry in list.OrderBy(item => item.T))
                        {
                            if (!ends.Contains(entry.Vertex)) continue;
                            arcs.Add((a, entry.Vertex, edge, Part(entry.T, entry.Vertex)));
                            a = entry.Vertex;
                        }
                        if (a != vertices[h][j]) line = Part(line.Length - 1, b);
                    }
                    arcs.Add((a, b, edge, line));
                }
            }
            var outgoing = Enumerable.Range(0, arcs.Count).ToLookup(i => arcs[i].A);
            var used = new HashSet<int>();
            var pieces = new List<SubmapFace>();
            double area = 0;
            var contours = new List<(List<int> Path, double[][][] Rim, double Area)>();
            for (int start = 0; start < arcs.Count; start++)
            {
                if (used.Contains(start)) continue;
                int index = start;
                var path = new List<int>();
                var seen = new HashSet<int>();
                do
                {
                    if (index < 0 || !used.Add(index)) return null;
                    var arc = arcs[index];
                    if (!seen.Add(arc.A)) return null;
                    path.Add(index);
                    double[] u = PatchPiece.GetDirection(arc.Line.Last(), arc.Line[arc.Line.Length - 2]);
                    double best = double.MaxValue;
                    index = -1;
                    foreach (int candidate in outgoing[arc.B])
                    {
                        var other = arcs[candidate];
                        if (other.B == arc.A && other.Edge == Cut && arc.Edge == Cut) continue;
                        double[] v = PatchPiece.GetDirection(other.Line[0], other.Line[1]);
                        double angle = Math.Atan2(v[0] * u[1] - v[1] * u[0], v[0] * u[0] + v[1] * u[1]);
                        if (angle < 0) angle += 2 * Math.PI;
                        if (angle >= best) continue;
                        best = angle;
                        index = candidate;
                    }
                }
                while (index != start);
                double[][][] rim = path.Select(i => arcs[i].Line).ToArray();
                double size = PatchFaceDetector.GetSignedArea(rim);
                if (size == 0 || path.Count < 3 || size < 0 && !islands) return null;
                contours.Add((path, rim, size));
            }
            if (islands)
            {
                // A clockwise contour assembled from cuts and slot walls bounds a new opening
                // in the parent. Process the smaller positive contours first so bores stay on the island.
                int original = holes.Count;
                foreach (var opening in contours)
                {
                    if (opening.Area > 0) continue;
                    holes.Add((opening.Rim, opening.Path.Select(i => arcs[i].Edge).ToArray(),
                               opening.Path.Select(i => arcs[i].A).ToArray()));
                }
                if (holes.Count == original) return null;
                contours = contours.Where(c => c.Area > 0).OrderBy(c => c.Area).ToList();
            }
            foreach (var contour in contours)
            {
                var path = contour.Path;
                double[][][] rim = contour.Rim;
                area += contour.Area;
                var children = new List<double[][][]> { rim };
                var lines = new List<int[]> { path.Select(i => arcs[i].Edge).ToArray() };
                var nodes = new List<int[]> { path.Select(i => arcs[i].A).ToArray() };
                foreach (var hole in holes.ToArray())
                {
                    if (islands && contour.Area <= -PatchFaceDetector.GetSignedArea(hole.Rim)) continue;
                    if (!Contains(rim, hole.Rim[0][0])) continue;
                    children.Add(hole.Rim);
                    lines.Add(hole.Edges);
                    nodes.Add(hole.Nodes);
                    area += PatchFaceDetector.GetSignedArea(hole.Rim);
                    holes.Remove(hole);
                }
                double[] turns = PatchFaceDetector.GetLoopAnglesDeg(rim);
                bool rectangle = children.Count == 1 && IsStripRectangle(rim, turns);
                if (children.Count == 1 && lines[0].Count(e => e == Cut) == 2 &&
                    rim.Any(line => PatchPiece.GetTurnDeg(line) > 70) &&
                    path.All(i => arcs[i].Edge == Cut || arcs[i].Line.Length > 2))
                {
                    int[] directions = new int[rim.Length];
                    int direction = 0;
                    for (int k = 0; k < rim.Length; k++)
                    {
                        if (k > 0 && (lines[0][k] == Cut || lines[0][k - 1] == Cut)) direction++;
                        directions[k] = direction;
                    }
                    if (direction != 3) return null;
                    pieces.Add(new SubmapFace(id, nodes[0], lines[0], directions, turns, null));
                    continue;
                }
                if (thinArms && !rectangle && children.Count == 1 && rim.Length == 4 && lines[0].Count(e => e == Cut) == 2 &&
                    rim.All(line => Math.Abs(PatchPiece.GetTurnDeg(line)) < 1E-5) && turns.All(t => Math.Abs(t - 90) < 13))
                {
                    SubmapFace strip = Classify(id, children.ToArray(), lines.ToArray(), nodes.ToArray(), tolerance, true, true);
                    pieces.Add(strip);
                    continue;
                }
                RefineStrip(id, children.ToArray(), lines.ToArray(), nodes.ToArray(), tolerance, shared, pieces,
                            ref station, 0, 0);
            }
            if (holes.Count > 0 || Math.Abs(area - expected) > 1E-7 * expected ||
                pieces.Count < 2 || !pieces.Any(piece => piece.EdgeDirections != null))
                return null;
            return pieces.ToArray();
        }
    }
}
