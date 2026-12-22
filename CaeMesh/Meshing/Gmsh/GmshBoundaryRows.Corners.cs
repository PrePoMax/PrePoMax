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
        // Pair circular corners and complete bores in the CAD plane before any face grid exists.
        // On import, even an exact circular bore may be represented as a closed ellipse.
        internal static List<PatchCornerSweep> PlanCorners(int surface)
        {
            var plans = new List<PatchCornerSweep>();
            if (!GmshQuadSurface.IsPlane(surface)) return plans;
            Gmsh.Model.GetAdjacencies(2, surface, out _, out int[] edges);
            var bores = new List<(int Id, double[] Centre, double Radius)>();
            var arcs = new List<(int Id, double[] Centre, double Radius, double[] A, double[] B, double Angle)>();
            foreach (int id in edges)
            {
                string type = Gmsh.Model.GetType(1, id);
                if (type != "Circle" && type != "Ellipse") continue;
                Gmsh.Model.GetParametrizationBounds(1, id, out double[] lower, out double[] upper);
                if (lower.Length != 1 || upper.Length != 1 || !(upper[0] > lower[0])) continue;
                double[] t = new double[5];
                for (int j = 0; j < t.Length; j++) t[j] = lower[0] + (upper[0] - lower[0]) * j / 4;
                Gmsh.Model.GetValue(1, id, t, out double[] xyz);
                Gmsh.Model.GetParametrization(2, surface, xyz, out double[] uv);
                if (uv.Length != 10) continue;
                double[] Point(int j) { return new[] { uv[2 * j], uv[2 * j + 1] }; }
                double[] a = Point(0), b = Point(4), mid = Point(2);
                double Distance(double[] u, double[] v) { return PatchPiece.GetDistance(u, v); }
                double chord = Distance(a, b);
                if (chord < 1E-7 * Distance(a, mid))
                {
                    double[] centre = { (a[0] + mid[0]) / 2, (a[1] + mid[1]) / 2 };
                    double radius = Distance(a, centre);
                    if (Math.Abs(Distance(Point(1), centre) - radius) < 1E-5 * radius &&
                        Math.Abs(Distance(Point(3), centre) - radius) < 1E-5 * radius)
                        bores.Add((id, centre, radius));
                }
                else if (type == "Circle")
                {
                    double[] half = { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2 };
                    double sag = Distance(mid, half);
                    double angle = 4 * Math.Atan2(2 * sag, chord);
                    if (angle < 0.7 || angle > 2.8) continue;
                    double radius = 0.5 * sag + chord * chord / (8 * sag);
                    double[] centre = { mid[0] + (half[0] - mid[0]) * radius / sag,
                                        mid[1] + (half[1] - mid[1]) * radius / sag };
                    arcs.Add((id, centre, radius, a, b, angle));
                }
            }
            foreach (var arc in arcs)
            {
                double nearest = double.MaxValue;
                PatchCornerSweep choice = null;
                foreach (var bore in bores)
                {
                    double offset = PatchPiece.GetDistance(arc.Centre, bore.Centre);
                    if (!(offset < nearest && offset + bore.Radius < arc.Radius)) continue;
                    // Project each end independently. The two cuts need not meet at the corner centre.
                    double[] Project(double[] end)
                    {
                        double share = bore.Radius / PatchPiece.GetDistance(bore.Centre, end);
                        return new[] { bore.Centre[0] + share * (end[0] - bore.Centre[0]),
                                       bore.Centre[1] + share * (end[1] - bore.Centre[1]) };
                    }
                    choice = new PatchCornerSweep(arc.Id, bore.Id, Project(arc.A), Project(arc.B), arc.Angle,
                                                  arc.Centre, bore.Centre, bore.Radius);
                    nearest = offset;
                }
                if (choice != null) plans.Add(choice);
            }
            return plans;
        }
        internal static void MapCorners(int surface, List<PatchCornerSweep> plans,
                                        (IntPtr Start, IntPtr End, int NumOfIntervals)[] interfaces, Func<int, bool> canMove,
                                        bool align = false)
        {
            if (plans.Count == 0 || !TryReadFace(surface, GmshBoundaryLayerEnum.All, out RowFace face, out _) ||
                face.SeamTags.Count > 0 || face.Loops.Count < 2 || face.Elements.Any(q => q.Length != 4) ||
                face.NodeLoop.Count != face.NumOfFixedNodes || face.NodeTags.Distinct().Count() != face.NodeTags.Count) return;
            int count = face.NumOfFixedNodes;
            var ids = new Dictionary<IntPtr, int>();
            for (int n = 0; n < count; n++) ids.Add(face.NodeTags[n], n);
            // Hold the original patch interfaces fixed through both remapping and smoothing.
            var held = new HashSet<int>();
            var barriers = new HashSet<(int, int)>();
            foreach (var cut in interfaces)
            {
                if (!ids.TryGetValue(cut.Start, out int a) || !ids.TryGetValue(cut.End, out int b)) continue;
                held.Add(a);
                held.Add(b);
                int[] path = SubmapRectangles.RecoverInterface(face.Elements, face.NodeElements, count, a, b, cut.NumOfIntervals);
                if (path == null) continue;
                held.UnionWith(path);
                for (int j = 1; j < path.Length; j++)
                {
                    barriers.Add((path[j - 1], path[j]));
                    barriers.Add((path[j], path[j - 1]));
                }
            }
            var lines = new Dictionary<int, int>();
            Gmsh.Model.GetAdjacencies(2, surface, out _, out int[] edges);
            foreach (int id in edges)
            {
                if (Gmsh.Model.GetType(1, id) != "Line" || !canMove(id)) continue;
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] tags, out _, 1, id, false, false);
                foreach (IntPtr tag in tags)
                    if (ids.TryGetValue(tag, out int n)) lines.Add(n, id);
            }
            double orientation = QuadSmoothing.GetElementScaledJacobian(face.Uv, face.Elements[0], 0, 1) > 0 ? 1 : -1;
            double floor = QuadSmoothing.GetMinScaledJacobian(face.Uv, face.Elements, orientation);
            if (!(floor > 0)) return;
            double minSize = Gmsh.Option.GetNumber("Mesh.MeshSizeMin");
            int initialCells = face.Elements.Length;
            double[][] original = (double[][])face.Uv.Clone();
            var arcs = new Dictionary<IntPtr, int>();
            var affected = new HashSet<int>();
            var discarded = new HashSet<int>();
            var free = new HashSet<int>(lines.Keys);
            var strips = new List<(PatchCornerSweep Plan, int[][] Grid, int Seam)>();
            var additions = new List<(int Edge, int A, int B, int[] Nodes)>();
            foreach (PatchCornerSweep plan in plans)
            {
                if (!canMove(plan.Arc)) continue;
                Gmsh.Model.Mesh.GetElements(out int[] types, out _, out IntPtr[][] nodes, 1, plan.Arc);
                if (types.Length != 1 || types[0] != 1 || nodes[0].Length < 8) continue;
                var arcNodes = new HashSet<int>();
                foreach (IntPtr tag in nodes[0])
                    if (ids.TryGetValue(tag, out int n)) arcNodes.Add(n);
                if (arcNodes.Count != nodes[0].Length / 2 + 1 || arcNodes.Overlaps(held)) continue;
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] bore, out _, 1, plan.Bore, true, false);
                if (bore.Length < 8 || bore.Any(tag => !ids.ContainsKey(tag))) continue;
                var hole = new HashSet<int>(bore.Select(tag => ids[tag]));
                if (!face.Loops.Any(loop => loop.Count == hole.Count && loop.All(hole.Contains))) continue;
                List<int> rim = face.Loops.Find(loop => loop.Contains(arcNodes.First()));
                if (rim == null) continue;
                int start = rim.FindIndex(n => !arcNodes.Contains(n));
                if (start < 0) continue;
                int[] arc = rim.Skip(start).Concat(rim.Take(start)).Where(arcNodes.Contains).ToArray();
                if (arc.Length != arcNodes.Count || !face.VertexTags.Contains(face.NodeTags[arc[0]]) ||
                    !face.VertexTags.Contains(face.NodeTags[arc.Last()])) continue;
                bool mapped = plan.Map(ref face.Uv, ref face.Elements, count, arc, hole, held, free, orientation, floor,
                                       k => SampleCorner(face, plan.Arc, arc, k), discarded);
                int[] keptArc = arc.Where(n => !discarded.Contains(n)).ToArray();
                // Respect fixed counts, shared curves and local sizing. The closed edge keeps its CAD seam.
                int seam = -1;
                if (canMove(plan.Bore) && plans.Count(p => p.Bore == plan.Bore) == 1)
                {
                    int vertex = Array.FindIndex(bore, tag => face.VertexTags.Contains(tag));
                    if (vertex >= 0) seam = ids[bore[vertex]];
                }
                if (plan.Balance(ref face.Uv, ref face.Elements, count, keptArc, hole, barriers, orientation, floor,
                                 minSize, seam, held, out int[][] strip, align))
                {
                    if (strip != null)
                    {
                        foreach (int i in hole)
                            if (i != seam) lines[i] = plan.Bore;
                    }
                    held.UnionWith(arc);
                    mapped = true;
                }
                // An already aligned strip can be refined without first modifying either curve.
                if (strip != null) strips.Add((plan, strip, seam));
                if (!mapped) continue;
                foreach (int i in arc.Skip(1).Take(arc.Length - 2)) arcs.Add(face.NodeTags[i], plan.Arc);
                affected.Add(plan.Arc);
            }
            // Optimize whole strips after all plans have finished moving their existing boundary nodes.
            if (strips.Count > 0)
            {
                double size = Gmsh.Option.GetNumber("Mesh.MeshSizeMax");
                foreach (var strip in strips)
                {
                    int[] outer = strip.Grid[0], inner = strip.Grid.Last();
                    int k = outer.Length - 1;
                    // A split tangent fan already supplied a pair of new bore stations.
                    int insertedAt = Array.FindIndex(inner, n => n >= count);
                    if (insertedAt >= 0)
                    {
                        additions.Add((strip.Plan.Bore, inner[(insertedAt + 2) % inner.Length], inner[insertedAt - 1],
                                       new[] { inner[insertedAt + 1], inner[insertedAt] }));
                    }
                    else
                    {
                        List<int> rim = face.Loops[face.NodeLoop[outer[0]]];
                        int a = rim[(rim.IndexOf(outer[0]) + rim.Count - 1) % rim.Count];
                        int b = rim[(rim.IndexOf(outer[k]) + 1) % rim.Count];
                        double before = PatchPiece.GetDistance(face.Uv[outer[0]], face.Uv[a]);
                        double after = PatchPiece.GetDistance(face.Uv[outer[k]], face.Uv[b]);
                        if (!strip.Plan.Optimize(ref face.Uv, ref face.Elements, strip.Grid, strip.Seam, count, held,
                                                 size, minSize, before, after, orientation, floor, out int divisions,
                                                 out int[][] extra)) continue;
                        if (affected.Add(strip.Plan.Arc))
                            for (int j = 1; j < k; j++) arcs.Add(face.NodeTags[outer[j]], strip.Plan.Arc);
                        if (divisions > k)
                        {
                            additions.Add((strip.Plan.Arc, outer[k - 1], outer[k], extra[0]));
                            additions.Add((strip.Plan.Bore, inner[k], inner[k - 1], extra[1].Reverse().ToArray()));
                        }
                        for (int j = divisions; j < k; j++)
                        {
                            discarded.Add(outer[j]);
                            discarded.Add(inner[j]);
                        }
                    }
                    affected.Add(strip.Plan.Bore);
                    foreach (int n in face.Loops[face.NodeLoop[inner[0]]])
                    {
                        if (n == strip.Seam) continue;
                        lines.Remove(n);
                        arcs.Add(face.NodeTags[n], strip.Plan.Bore);
                    }
                }
            }
            if (affected.Count == 0) return;
            // Keep the new normal columns and the cut paths fixed while grading their neighbours.
            if (align && strips.Count > 0 && additions.Count == 0 && discarded.Count == 0)
            {
                var incident = Enumerable.Range(0, face.Uv.Length).Select(i => new List<int>()).ToArray();
                for (int q = 0; q < face.Elements.Length; q++)
                    foreach (int i in face.Elements[q]) incident[i].Add(q);
                PatchLineSmoothing.LimitTurns(face.Uv, face.Elements, count, incident, held, orientation);
            }
            var used = new HashSet<int>(face.Elements.SelectMany(cell => cell));
            // Check the whole face before modifying the Gmsh mesh. In a conforming all-quad mesh,
            // V - F changes by half the change in boundary stations. A fan split adds two stations on one rim.
            int inserted = additions.Sum(a => a.Nodes.Length);
            if (used.Overlaps(discarded) ||
                2 * (original.Length - used.Count - initialCells + face.Elements.Length) != discarded.Count - inserted ||
                !(QuadSmoothing.GetMinScaledJacobian(face.Uv, face.Elements, orientation) >= floor - 1E-8)) return;
            var directed = new HashSet<(int, int)>();
            foreach (int[] cell in face.Elements)
                for (int j = 0; j < 4; j++)
                    if (!directed.Add((cell[j], cell[(j + 1) % 4]))) return;
            var boundary = new HashSet<(int, int)>();
            foreach (List<int> loop in face.Loops)
            {
                int[] kept = loop.Where(n => !discarded.Contains(n)).ToArray();
                for (int i = 0; i < kept.Length; i++) boundary.Add((kept[i], kept[(i + 1) % kept.Length]));
            }
            foreach (var split in additions)
            {
                if (!boundary.Remove((split.A, split.B))) return;
                int a = split.A;
                foreach (int b in split.Nodes)
                {
                    boundary.Add((a, b));
                    a = b;
                }
                boundary.Add((a, split.B));
            }
            if (!boundary.SetEquals(directed.Where(e => !directed.Contains((e.Item2, e.Item1))))) return;
            for (int i = count; i < face.Uv.Length; i++)
                if (!used.Contains(i)) discarded.Add(i);
            var splits = new Dictionary<(IntPtr, IntPtr), IntPtr[]>();
            if (inserted > 0)
            {
                // Place the new curve nodes before the surface nodes, retaining the tags of all CAD vertices.
                Gmsh.Model.Mesh.GetMaxNodeTag(out IntPtr maximum);
                long tag = maximum.ToInt64();
                var order = Enumerable.Range(0, count).ToList();
                var tags = face.NodeTags.Take(count).ToList();
                foreach (var split in additions)
                {
                    IntPtr[] chain = new IntPtr[split.Nodes.Length];
                    for (int j = 0; j < chain.Length; j++)
                    {
                        chain[j] = new IntPtr(++tag);
                        arcs.Add(chain[j], split.Edge);
                    }
                    splits.Add((tags[split.A], tags[split.B]), chain);
                    splits.Add((tags[split.B], tags[split.A]), chain.Reverse().ToArray());
                    tags.AddRange(chain);
                    order.AddRange(split.Nodes);
                }
                var fixedNodes = new HashSet<int>(order);
                for (int i = count; i < face.Uv.Length; i++)
                    if (!fixedNodes.Contains(i)) order.Add(i);
                int[] map = new int[order.Count];
                for (int i = 0; i < order.Count; i++) map[order[i]] = i;
                face.Uv = order.Select(i => face.Uv[i]).ToArray();
                face.Elements = face.Elements.Select(cell => cell.Select(i => map[i]).ToArray()).ToArray();
                discarded = new HashSet<int>(discarded.Select(i => map[i]));
                face.NodeTags = tags;
                face.NumOfFixedNodes = tags.Count;
                Array.Resize(ref original, tags.Count);
            }
            Action update = PrepareSweepEdges(face, arcs, affected, discarded, splits);
            WritePatches(surface, face, original, lines, true, update);
        }
    }
}
