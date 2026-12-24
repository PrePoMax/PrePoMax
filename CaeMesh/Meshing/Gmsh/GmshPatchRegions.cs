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
using CaeMesh.Sweep;
using GmshCommon;

namespace CaeMesh
{
    /// <summary>
    /// Temporary plane surfaces share the original boundary curves or their pieces, and one curve per cut. Only the parent
    /// is exported. Its own mesh remains available until the complete union has passed validation.
    /// </summary>
    internal partial class GmshPatchRegions
    {
        // Variables                                                                                                                
        private const int NumOfCurveParts = 48;
        private const double MaxPinchedRatio = 10;
        private int _parent;
        private int[] _boundary;
        private List<int> _surfaces = new List<int>();
        private List<SubmapFace> _children = new List<SubmapFace>();
        private Dictionary<Tuple<int, int>, int> _cuts = new Dictionary<Tuple<int, int>, int>();
        private Dictionary<int, (int[] Pieces, int[] Endpoints)> _splitEdges =
            new Dictionary<int, (int[], int[])>();
        private HashSet<int> _sharedEdges = new HashSet<int>();
        private HashSet<int> _windowCuts = new HashSet<int>();
        private List<(int Edge, int[] Bore)> _padBores = new List<(int, int[])>();
        private List<(int[] Cuts, int[] Sides)> _islandRims = new List<(int[], int[])>();
        private bool _gradeWindowCuts;
        private List<int> _cutPoints = new List<int>();
        private List<(IntPtr A, IntPtr B)> _projected = new List<(IntPtr, IntPtr)>();


        // Properties                                                                                                               
        public (IntPtr Start, IntPtr End, int NumOfIntervals)[] Interfaces { get; private set; } =
            Array.Empty<(IntPtr, IntPtr, int)>();
        public (IntPtr Start, IntPtr End, int NumOfIntervals)[] AlignmentInterfaces { get; private set; }
        public int Parent { get { return _parent; } }
        public HashSet<int> Chamfers { get; private set; } = new HashSet<int>();
        public HashSet<int> IslandSurfaces { get; private set; } = new HashSet<int>();
        public bool HasPerforatedCut { get; private set; }
        public bool IsPartial { get; private set; }
        /// <summary>The finished mesh of the face to judge the joined one by, where it is judged by the caller.</summary>
        public (double[][] Uv, int[][] Elements)? Finished { get; set; }
        public bool HasProjectedPads { get { return _padBores.Count > 0; } }
        public bool HasProjectedCuts { get { return _cutPoints.Count > 0; } }
        public IEnumerable<int> Surfaces { get { return _surfaces; } }


        // Static methods                                                                                                           
        public static GmshPatchRegions Create(int parent, IEnumerable<SubmapFace> regions, List<SubmapFace> submapped,
                                              Func<int, bool> canSplit, GmshMirrorSplits mirrorSplits = null)
        {
            SubmapFace[] children = regions.ToArray();
            Dictionary<int, double[]> stations = new Dictionary<int, double[]>();
            foreach (var station in children.Where(child => child.Stations != null).SelectMany(child => child.Stations))
                stations[station.Key] = station.Value;
            Gmsh.Model.GetBoundary(new[] { Tuple.Create(2, parent) }, out Tuple<int, int>[] boundary, false, false, false);
            int[] edges = boundary.Select(tag => tag.Item2).OrderBy(id => id).ToArray();
            if (mirrorSplits != null) SnapToMirrorSplits(children, stations, mirrorSplits);
            if (!GetSplits(parent, children, canSplit, stations, out var splits)) return null;
            IEnumerable<int> expected = edges.Concat(splits.Select(split => split.Edge)).OrderBy(id => id);
            if (!expected.SequenceEqual(children.SelectMany(r => r.AllEdgeIds).Where(id => id != PatchNeckPartition.Cut)
                                                .OrderBy(id => id))) return null;
            //
            // Recover boundary components before adding the shared cuts. A bridge joins two
            // different loops, whereas a neck connects two points on the same loop.
            var next = new Dictionary<int, int>();
            // An island's outer cuts also occur on a compound inner wire of the parent.
            // Include that wire when recovering the original CAD boundary components.
            foreach (SubmapFace child in children.SelectMany(r => r.Loops))
            {
                int[] ids = child.VertexNodeIds;
                for (int i = 0; i < ids.Length; i++)
                {
                    if (child.EdgeIds[i] == PatchNeckPartition.Cut) continue;
                    if (next.ContainsKey(ids[i])) return null;
                    next.Add(ids[i], ids[(i + 1) % ids.Length]);
                }
            }
            var loop = new Dictionary<int, int>();
            foreach (int start in next.Keys)
            {
                if (loop.ContainsKey(start)) continue;
                int v = start;
                while (!loop.ContainsKey(v))
                {
                    loop.Add(v, start);
                    if (!next.TryGetValue(v, out v)) return null;
                }
                if (v != start) return null;
            }
            var islandLoops = new HashSet<int>();
            foreach (SubmapFace child in children)
            {
                if (!child.HasHoles) continue;
                foreach (SubmapFace hole in child.Holes)
                {
                    if (!hole.EdgeIds.Contains(PatchNeckPartition.Cut)) continue;
                    if (child.EdgeDirections != null) return null;
                    foreach (int vertex in hole.VertexNodeIds) islandLoops.Add(loop[vertex]);
                }
            }
            GmshPatchRegions group = new GmshPatchRegions();
            group._parent = parent;
            group.IsPartial = children.Any(child => child.Stations != null);
            Dictionary<int, int> points = new Dictionary<int, int>();
            var pieces = new Dictionary<Tuple<int, int>, int>();
            foreach (var chain in splits.GroupBy(split => split.Edge))
            {
                Gmsh.Model.GetAdjacencies(1, chain.Key, out int[] adjacent, out _);
                if (adjacent.Length > 1) group._sharedEdges.Add(chain.Key);
                int[] ends = chain.First().Endpoints;
                int a = ends[0];
                double start = 0;
                string type = Gmsh.Model.GetType(1, chain.Key);
                var parts = new List<int>();
                // Create one ordered chain per source curve. Two cuts can land on the same wall,
                // so the middle piece may have no original CAD vertex at either end.
                foreach (var split in chain.OrderBy(item => item.Parameter))
                {
                    double[] p = split.Point;
                    int point = Gmsh.Model.OCC.AddPoint(p[0], p[1], p[2]);
                    points.Add(split.Vertex, point);
                    group._cutPoints.Add(point);
                    AddPiece(point, split.Parameter);
                }
                AddPiece(ends[1]);
                group._splitEdges.Add(chain.Key, (parts.ToArray(), ends));
                group._splitStations.Add(chain.Key, chain.OrderBy(item => item.Parameter).Select(item => item.Vertex).ToArray());
                void AddPiece(int b, double end = 1)
                {
                    int id;
                    if (type == "Line") id = Gmsh.Model.OCC.AddLine(a, b);
                    else if (type != "Circle") id = AddCurvePart(chain.Key, a, b, start, end, group._cutPoints);
                    else
                    {
                        Gmsh.Model.GetParametrizationBounds(1, chain.Key, out double[] min, out double[] max);
                        double t = min[0] + (start + end) / 2 * (max[0] - min[0]);
                        Gmsh.Model.GetValue(1, chain.Key, new[] { t }, out double[] mid);
                        int middle = Gmsh.Model.OCC.AddPoint(mid[0], mid[1], mid[2]);
                        group._cutPoints.Add(middle);
                        id = Gmsh.Model.OCC.AddCircleArc(a, middle, b, false);
                    }
                    start = end;
                    parts.Add(id);
                    pieces.Add(Edge(a, b), id);
                    a = b;
                }
            }
            group._boundary = edges.SelectMany(edge => group._splitEdges.TryGetValue(edge, out var split) ?
                                                       split.Pieces : new[] { edge }).ToArray();
            HashSet<int> openingEdges = new HashSet<int>();
            foreach (SubmapFace region in children)
            {
                int[] Wire(SubmapFace rim, out int[] nodes)
                {
                    int[] wire = (int[])rim.EdgeIds.Clone();
                    nodes = rim.VertexNodeIds.Select(id => id < 0 ? points[id] : id).ToArray();
                    for (int i = 0; i < wire.Length; i++)
                    {
                        int a = nodes[i];
                        int b = nodes[(i + 1) % wire.Length];
                        if (wire[i] == PatchNeckPartition.Cut)
                        {
                            Tuple<int, int> key = Edge(a, b);
                            if (!group._cuts.TryGetValue(key, out int edge))
                            {
                                edge = Gmsh.Model.OCC.AddLine(a, b);
                                group._cuts.Add(key, edge);
                                int[] ids = rim.VertexNodeIds;
                                if (loop[ids[i]] != loop[ids[(i + 1) % ids.Length]]) group._windowCuts.Add(edge);
                            }
                            // Keep the balanced division counts of any incident mapped pad or sweep.
                            if (region.HasHoles && region.EdgeDirections == null && !openingEdges.Add(edge))
                                group.HasPerforatedCut = true;
                            wire[i] = edge;
                        }
                        else if (group.IsSplitEdge(wire[i])) wire[i] = pieces[Edge(a, b)];
                    }
                    return wire;
                }
                int[] outer = Wire(region, out int[] vertices);
                for (int k = 0; k < outer.Length; k++)
                    if (region.EdgeIds[k] != PatchNeckPartition.Cut && region.GetEdgeTurn(k) == 1 &&
                        Gmsh.Model.GetType(1, region.EdgeIds[k]) == "Line") group.Chamfers.Add(region.EdgeIds[k]);
                List<int> wires = new List<int> { Gmsh.Model.OCC.AddCurveLoop(outer) };
                SubmapFace[] inner = region.Holes ?? Array.Empty<SubmapFace>();
                int[][] holeEdges = new int[inner.Length][];
                int[][] holeNodes = new int[inner.Length][];
                for (int h = 0; h < inner.Length; h++)
                {
                    holeEdges[h] = Wire(inner[h], out holeNodes[h]);
                    wires.Add(Gmsh.Model.OCC.AddCurveLoop(holeEdges[h]));
                }
                int surface = Gmsh.Model.OCC.AddPlaneSurface(wires.ToArray());
                group._surfaces.Add(surface);
                // Keep the bridge pitch on an island even when it balances its own rows.
                if (region.HasHoles && islandLoops.Count > 0 && region.VertexNodeIds.All(v => islandLoops.Contains(loop[v])))
                {
                    group.IslandSurfaces.Add(surface);
                    int[] cuts = outer.Where(group._windowCuts.Contains).ToArray();
                    if (cuts.Length > 1) group._islandRims.Add((cuts, outer.Except(cuts).ToArray()));
                }
                SubmapFace[] holes = new SubmapFace[inner.Length];
                for (int h = 0; h < holes.Length; h++)
                {
                    SubmapFace hole = inner[h];
                    holes[h] = new SubmapFace(surface, holeNodes[h], holeEdges[h], hole.EdgeDirections, hole.VertexAnglesDeg,
                                              hole.EdgeTurns, null, hole.IsRound, hole.HasUnequalRoundEdges);
                }
                SubmapFace child = new SubmapFace(surface, vertices, outer, region.EdgeDirections,
                                                  region.VertexAnglesDeg, region.EdgeTurns, holes)
                { WithoutArcStrips = region.WithoutArcStrips };
                group._children.Add(child);
                if (region.EdgeDirections == null) continue;
                if (inner.Length == 1 && inner[0].IsRound && outer.Length == 4 && outer.Count(group._windowCuts.Contains) == 2)
                {
                    // Couple only the two cuts and their receiving wall to the bore pitch.
                    foreach (int wall in region.EdgeIds)
                    {
                        if (!group.IsSplitEdge(wall)) continue;
                        group._padBores.Add((wall, inner[0].EdgeIds));
                        foreach (int edge in outer)
                            if (group._windowCuts.Contains(edge)) group._padBores.Add((edge, inner[0].EdgeIds));
                    }
                }
                if (!group.IsPartial) submapped.Add(child);
            }
            // A long strip and its free neighbour must use comparable pitch on the same
            // window. Leave coupled bore counts alone when any perforated pad is mapped.
            group._gradeWindowCuts = group.HasPerforatedCut && !children.Any(r => r.HasHoles && r.EdgeDirections != null);
            return group;
        }
        // A region can miss the first balance because of a projected endpoint or a neighbouring
        // strip. After recombination its actual boundary is fixed and its free mesh is still intact.
        private Dictionary<int, Action> TryFixedSubmaps(HashSet<int> structured)
        {
            Dictionary<int, Action> restores = new Dictionary<int, Action>();
            Dictionary<int, int> counts = new Dictionary<int, int>();
            foreach (SubmapFace child in _children)
            {
                if (structured.Contains(child.FaceId)) continue;
                foreach (int edge in child.AllEdgeIds)
                {
                    if (counts.ContainsKey(edge)) continue;
                    Gmsh.Model.Mesh.GetElements(out _, out IntPtr[][] tags, out _, 1, edge);
                    counts.Add(edge, tags.Sum(group => group.Length));
                }
                SubmapFace candidate = FixedSubmap(child, counts);
                if (candidate == null && (child.HasHoles || child.HasTurnEdges)) continue;
                Action restore = GmshBoundaryRows.GetFreeMeshRestore(child.FaceId);
                if (restore == null) continue;
                bool mapped = candidate != null &&
                              GmshSubmapMesher.Mesh(candidate, true, out _, false, true, false, out _, compareFree: true);
                if (!mapped && !child.HasHoles) mapped = GmshSubmapMesher.TryFixedFan(child);
                if (!mapped) continue;
                restores.Add(child.FaceId, restore);
                structured.Add(child.FaceId);
            }
            return restores;
        }
        private static SubmapFace FixedSubmap(SubmapFace child, Dictionary<int, int> counts, bool plan = false,
                                               bool checkAlignment = true)
        {
            SubmapFace[] loops = child.Loops;
            SubmapFace[] holes = new SubmapFace[loops.Length - 1];
            SubmapFace candidate = null;
            for (int h = loops.Length - 1; h >= 0; h--)
            {
                SubmapFace loop = loops[h];
                if (loop.IsRound)
                {
                    holes[h - 1] = loop;
                    continue;
                }
                if (loop.VertexAnglesDeg == null) return null;
                int[] divisions = loop.EdgeIds.Select(edge => counts[edge]).ToArray();
                int[] directions = plan ? PatchNeckPartition.FindDirections(loop.VertexAnglesDeg, loop.EdgeTurns, divisions,
                                                                             h > 0, true) :
                                          PatchNeckPartition.GetFixedDirections(loop.VertexAnglesDeg, loop.EdgeTurns,
                                                                                 divisions, h > 0);
                if (directions == null) return null;
                candidate = new SubmapFace(child.FaceId, loop.VertexNodeIds, loop.EdgeIds, directions, loop.VertexAnglesDeg,
                                           loop.EdgeTurns, h == 0 ? holes : null);
                if (h > 0) holes[h - 1] = candidate;
            }
            if (plan) return candidate;
            if (!ValidDivisions(candidate, counts)) return null;
            if (checkAlignment && holes.Any(h => !h.IsRound) && !GmshSubmapMesher.AlignFixedHoles(candidate)) return null;
            return candidate;
        }
        private static bool GetSplits(int parent, SubmapFace[] regions, Func<int, bool> canSplit,
                                      Dictionary<int, double[]> stations,
                                      out List<(int Edge, int Vertex, int[] Endpoints, double[] Point, double Parameter)> splits)
        {
            splits = new List<(int, int, int[], double[], double)>();
            Dictionary<int, List<(int Edge, int Other)>> uses = new Dictionary<int, List<(int, int)>>();
            HashSet<(int Edge, int A, int B)> mappedSides = new HashSet<(int, int, int)>();
            foreach (SubmapFace region in regions.SelectMany(r => r.Loops))
            {
                for (int i = 0; i < region.EdgeIds.Length; i++)
                {
                    int a = region.VertexNodeIds[i];
                    int b = region.VertexNodeIds[(i + 1) % region.EdgeIds.Length];
                    if ((a < 0 || b < 0) && !region.HasHoles && region.EdgeDirections != null)
                        mappedSides.Add((region.EdgeIds[i], Math.Min(a, b), Math.Max(a, b)));
                    if (a < 0) Record(a, b);
                    if (b < 0) Record(b, a);
                    void Record(int vertex, int other)
                    {
                        if (!uses.TryGetValue(vertex, out var edges))
                        {
                            edges = new List<(int, int)>();
                            uses.Add(vertex, edges);
                        }
                        edges.Add((region.EdgeIds[i], other));
                    }
                }
            }
            // With openings, a shared station must bound a mapped strip. A bridge
            // between two free regions provides no control over the boundary counts.
            bool singleRim = !regions.Any(r => r.HasHoles) &&
                             regions.Sum(r => r.EdgeIds.Count(e => e == PatchNeckPartition.Cut)) == 2 * (regions.Length - 1);
            Dictionary<int, double> requiredSpan = new Dictionary<int, double>();
            foreach (var entry in uses)
            {
                var cuts = entry.Value.Where(use => use.Edge == PatchNeckPartition.Cut).ToArray();
                var rim = entry.Value.Where(use => use.Edge != PatchNeckPartition.Cut).ToArray();
                double[] station = null;
                bool given = stations.TryGetValue(entry.Key, out station);
                // Several cuts may end at a given station, each of them a side of two regions
                if (cuts.Length == 0 || cuts.GroupBy(use => use.Other).Any(cut => cut.Count() != 2) ||
                    !given && (cuts.Length != 2 || cuts[0].Other < 0) || rim.Length != 2 ||
                    rim[0].Edge != rim[1].Edge || rim[0].Other == rim[1].Other) return false;
                int edge = rim[0].Edge;
                if (!canSplit(edge)) return false;
                string type = Gmsh.Model.GetType(1, edge);
                Gmsh.Model.GetAdjacencies(1, edge, out int[] faces, out int[] endpoints);
                if (!faces.Contains(parent)) return false;
                if (faces.Length != 1 && !given && (faces.Length != 2 || type != "Line")) return false;
                if (type == "Circle" && endpoints.Length == 1) endpoints = new[] { endpoints[0], endpoints[0] };
                if (endpoints.Length != 2) return false;
                if (given)
                {
                    if (!GetFraction(edge, station, out double[] landing, out double share)) return false;
                    splits.Add((edge, entry.Key, endpoints, landing, share));
                    continue;
                }
                Gmsh.Model.GetValue(0, endpoints[0], Array.Empty<double>(), out double[] a);
                Gmsh.Model.GetValue(0, endpoints[1], Array.Empty<double>(), out double[] b);
                Gmsh.Model.GetValue(0, cuts[0].Other, Array.Empty<double>(), out double[] anchor);
                if (type == "Circle" && endpoints[0] == endpoints[1])
                {
                    if (!GetFraction(edge, anchor, out double[] projected, out double fraction)) return false;
                    splits.Add((edge, entry.Key, endpoints, projected, fraction));
                    continue;
                }
                if (type != "Line") return false;
                double lengthSquared = 0;
                double along = 0;
                for (int k = 0; k < 3; k++)
                {
                    double direction = b[k] - a[k];
                    lengthSquared += direction * direction;
                    along += direction * (anchor[k] - a[k]);
                }
                double t = along / lengthSquared;
                if (!(t > 1E-8 && t < 1 - 1E-8)) return false;
                double[] point = new double[3];
                double distanceSquared = 0;
                for (int k = 0; k < 3; k++)
                {
                    point[k] = a[k] + t * (b[k] - a[k]);
                    double delta = point[k] - anchor[k];
                    distanceSquared += delta * delta;
                }
                if (!(distanceSquared > 1E-16 * lengthSquared)) return false;
                // A shared station must bound the long side of a web. A projection across
                // a broad pad onto a short side of a window would constrain unrelated faces.
                if (!singleRim && faces.Length == 2) requiredSpan.Add(entry.Key, 2 * Math.Sqrt(distanceSquared / lengthSquared));
                splits.Add((edge, entry.Key, endpoints, point, t));
            }
            // Validate every planned piece before creating temporary CAD entities.
            foreach (var chain in splits.GroupBy(split => split.Edge))
            {
                int[] ends = chain.First().Endpoints;
                int previous = ends[0];
                double last = 0;
                foreach (var station in chain.OrderBy(item => item.Parameter))
                {
                    if (station.Parameter - last <= 1E-8 || !Connected(previous, station.Vertex)) return false;
                    CheckSpan(previous, station.Vertex, station.Parameter - last);
                    last = station.Parameter;
                    previous = station.Vertex;
                }
                if (!Connected(previous, ends[1])) return false;
                CheckSpan(previous, ends[1], 1 - last);
                void CheckSpan(int a, int b, double span)
                {
                    if (!mappedSides.Contains((chain.Key, Math.Min(a, b), Math.Max(a, b)))) return;
                    if (requiredSpan.TryGetValue(a, out double left) && span >= left - 1E-8) requiredSpan.Remove(a);
                    if (requiredSpan.TryGetValue(b, out double right) && span >= right - 1E-8) requiredSpan.Remove(b);
                }
                bool Connected(int a, int b)
                {
                    return (a >= 0 || uses[a].Contains((chain.Key, b))) && (b >= 0 || uses[b].Contains((chain.Key, a)));
                }
            }
            return requiredSpan.Count == 0;
        }
        // The nearest point of a curve and its share of the parameter range, counted from the first endpoint
        private static bool GetFraction(int edge, double[] point, out double[] projected, out double fraction)
        {
            fraction = 0;
            Gmsh.Model.GetClosestPoint(1, edge, point, out projected, out _);
            if (projected.Length != 3) return false;
            Gmsh.Model.GetParametrization(1, edge, projected, out double[] parameter);
            Gmsh.Model.GetParametrizationBounds(1, edge, out double[] min, out double[] max);
            if (parameter.Length != 1) return false;
            fraction = (parameter[0] - min[0]) / (max[0] - min[0]);
            return fraction > 1E-8 && fraction < 1 - 1E-8;
        }
        // A part of a curve without a primitive of its own, through points of the curve. The nodes laid on it go to the
        // curve by their parameters (GetBoundaryTransfers).
        private static int AddCurvePart(int edge, int a, int b, double start, double end, List<int> points)
        {
            Gmsh.Model.GetParametrizationBounds(1, edge, out double[] min, out double[] max);
            double[] parameters = Enumerable.Range(1, NumOfCurveParts - 1)
                .Select(k => min[0] + (start + (end - start) * k / NumOfCurveParts) * (max[0] - min[0])).ToArray();
            Gmsh.Model.GetValue(1, edge, parameters, out double[] xyz);
            int[] tags = new int[NumOfCurveParts + 1];
            tags[0] = a;
            tags[NumOfCurveParts] = b;
            for (int k = 1; k < NumOfCurveParts; k++)
            {
                tags[k] = Gmsh.Model.OCC.AddPoint(xyz[3 * k - 3], xyz[3 * k - 2], xyz[3 * k - 1]);
                points.Add(tags[k]);
            }
            return Gmsh.Model.OCC.AddBSpline(tags, -1, 1, new double[0]);
        }


        // Methods                                                                                                                  
        public void MatchSharedDivisions(Dictionary<int, int> counts, Dictionary<int, int> targets, Func<int, double> length,
                                         double size, ref HashSet<int> pins)
        {
            if (IsPartial || _sharedEdges.Count == 0 || !(size > 0)) return;
            pins = new HashSet<int>(pins);
            foreach (int id in _sharedEdges)
            {
                int[] pieces = _splitEdges[id].Pieces;
                double total = length(id);
                // Test a few finer divisions. Minimize the largest cut offset in intervals,
                // with a small cost for each extra column. Pin only the temporary pieces.
                if (!(total > 0) || total / size > int.MaxValue - 5) continue;
                int start = Math.Max(pieces.Length, (int)Math.Ceiling(total / size));
                double[] spans = pieces.Select(length).ToArray();
                int[] best = null;
                double score = double.MaxValue;
                for (int n = start; n <= start + 4; n++)
                {
                    double distance = 0, error = 0;
                    int previous = 0;
                    int[] trial = new int[pieces.Length];
                    for (int i = 0; i < pieces.Length; i++)
                    {
                        distance += spans[i];
                        double index = n * distance / total;
                        int next = (int)Math.Round(index);
                        if (next <= previous)
                        {
                            error = double.MaxValue;
                            break;
                        }
                        trial[i] = next - previous;
                        previous = next;
                        error = Math.Max(error, Math.Abs(index - next));
                    }
                    error += 0.04 * (n - start);
                    if (error >= score) continue;
                    score = error;
                    best = trial;
                }
                if (best == null) continue;
                for (int i = 0; i < pieces.Length; i++)
                {
                    counts[pieces[i]] = targets[pieces[i]] = best[i];
                    pins.Add(pieces[i]);
                }
            }
        }
        // Work only on private curves of this partition. Original CAD interfaces, held
        // divisions and externally sized edges keep the result of the shell balance.
        public void BalanceChildren(Dictionary<int, int> counts, HashSet<int> pins, Dictionary<int, int> sized,
                                    HashSet<int> graded, Func<int, double> length, Dictionary<int, int> minimums, int[] parentRim)
        {
            HashSet<int> movable = new HashSet<int>();
            foreach (int edge in _children.SelectMany(child => child.AllEdgeIds).Distinct())
            {
                if (!counts.ContainsKey(edge)) return;
                if (pins.Contains(edge) || sized.ContainsKey(edge) || graded.Contains(edge)) continue;
                Gmsh.Model.GetAdjacencies(1, edge, out int[] faces, out _);
                if (faces.All(id => id == _parent || _surfaces.Contains(id))) movable.Add(edge);
            }
            foreach (int edge in _sharedEdges) movable.ExceptWith(_splitEdges[edge].Pieces);
            // Preserve room for holes and separations in existing non-rectangular submaps.
            foreach (SubmapFace child in _children)
            {
                if (child.EdgeDirections == null) continue;
                if (child.HasHoles || child.HasTurnEdges || child.EdgeIds.Length != 4)
                    movable.ExceptWith(child.AllEdgeIds);
            }
            foreach (SubmapFace child in _children)
                if (child.HasHoles)
                    foreach (SubmapFace hole in child.Holes) movable.ExceptWith(hole.EdgeIds);
            if (!_cuts.Values.Any(movable.Contains)) return;
            OptimizeDivisions(_children.ToArray(), counts, movable, length, minimums, parentRim);
        }
        internal static void OptimizeDivisions(SubmapFace[] children, Dictionary<int, int> counts, HashSet<int> movable,
                                               Func<int, double> length, Dictionary<int, int> minimums, int[] parentRim)
        {
            if (movable.Count == 0) return;
            movable = new HashSet<int>(movable);
            List<SubmapFace> required = new List<SubmapFace>();
            List<SubmapFace> options = new List<SubmapFace>();
            foreach (SubmapFace child in children)
            {
                if (!child.AllEdgeIds.Any(movable.Contains)) continue;
                if (child.EdgeDirections != null)
                {
                    required.Add(child);
                    continue;
                }
                SubmapFace existing = FixedSubmap(child, counts, checkAlignment: false);
                if (existing != null)
                {
                    required.Add(existing);
                    continue;
                }
                SubmapFace candidate = FixedSubmap(child, counts, plan: true);
                if (candidate != null) options.Add(candidate);
            }
            if (options.Count == 0) return;
            int[] edges = children.SelectMany(child => child.AllEdgeIds).Distinct().OrderBy(id => id).ToArray();
            HashSet<int> cuts = new HashSet<int>(children.SelectMany(child => child.AllEdgeIds)
                                                        .GroupBy(id => id).Where(g => g.Count() == 2).Select(g => g.Key));
            double[] pitches = edges.Select(edge => length(edge) / counts[edge]).OrderBy(x => x).ToArray();
            double pitch = pitches[pitches.Length * 3 / 4];
            // Count a cut only once. An existing grid carries any change through its
            // opposite side. Unstructured neighbours keep their even perimeter.
            for (int pass = 0; pass < 3 && options.Count > 0; pass++)
            {
                IntervalProblem problem = new IntervalProblem(edge => counts[edge]);
                foreach (int edge in edges)
                {
                    int n = counts[edge];
                    if (!movable.Contains(edge)) problem.FixEdge(edge, n);
                    else
                    {
                        int delta = Math.Min(4, Math.Max(1, n / 4));
                        minimums.TryGetValue(edge, out int minimum);
                        int floor = Math.Min(n, Math.Max(2, minimum));
                        problem.SetMinimum(edge, Math.Max(floor, n - delta));
                        problem.SetMaximum(edge, n == 1 ? 1 : n + Math.Min(4, (n + 1) / 2));
                        if (length(edge) > n * pitch) problem.SetDownWeight(edge, 2);
                    }
                }
                // The original face can still be needed if assembly fails. Its perimeter
                // includes the original curves instead of their temporary pieces.
                if (parentRim.Length > 0 && parentRim.Sum(id => counts[id]) % 2 == 0)
                {
                    foreach (int id in parentRim)
                        if (!movable.Contains(id)) problem.FixEdge(id, counts[id]);
                    problem.AddEvenSum("Parent perimeter", IntervalRowTierEnum.Hard, parentRim);
                }
                foreach (SubmapFace child in children)
                {
                    int[] rim = child.AllEdgeIds;
                    if (rim.Sum(edge => counts[edge]) % 2 == 0)
                        problem.AddEvenSum("Patch perimeter", IntervalRowTierEnum.Hard, rim);
                }
                foreach (SubmapFace face in required.Concat(options))
                {
                    IntervalRowTierEnum tier = required.Contains(face) ? IntervalRowTierEnum.Hard : IntervalRowTierEnum.Structured;
                    foreach (TransfiniteSidePair pair in face.GetAllSidePairs())
                        problem.AddEqualSums("Patch sides", tier, pair.SideA, pair.SideB, face.FaceId, pair.Offset);
                    int span = BoreSpan(face, counts);
                    if (span > 0 && tier == IntervalRowTierEnum.Structured)
                    {
                        foreach (TransfiniteSidePair pair in face.GetSidePairs())
                        {
                            problem.AddAtLeastSum("Bore clearance", tier, pair.SideA, span);
                            problem.AddAtLeastSum("Second row", IntervalRowTierEnum.Preferred, pair.SideA, span + 2);
                        }
                    }
                    foreach (SubmapFace loop in face.Loops)
                    {
                        if (loop.IsRound) problem.AddEvenSum("Bore", tier, loop.EdgeIds, 4);
                        for (int i = 0; i < loop.EdgeIds.Length; i++)
                        {
                            int turn = Math.Abs(loop.GetEdgeTurn(i));
                            if (turn > 0) problem.AddEvenSum("Bend", tier, new[] { loop.EdgeIds[i] }, 1 << turn);
                        }
                    }
                }
                AddStripPitch(problem, options, required, counts, movable, cuts, length);
                IntervalSolution solution = problem.Solve(false, 1);
                if (!solution.HasCounts) return;
                Dictionary<int, int> trial = solution.EdgeIdNumOfElements;
                if (required.Any(face => !ValidDivisions(face, trial))) return;
                // Discard partially satisfied proposals and solve again without their
                // influence. Never transfer an incomplete set of changes into the mesh.
                bool retry = false;
                for (int i = options.Count - 1; i >= 0; i--)
                {
                    SubmapFace face = options[i];
                    bool closed = ValidDivisions(face, trial) && HasBoreClearance(face, trial);
                    if (closed && face.EdgeIds.Any(id => cuts.Contains(id) && counts[id] != trial[id])) continue;
                    // Do not carry a change through a strip into a patch that failed to close.
                    if (!closed)
                        foreach (int id in face.EdgeIds)
                            if (cuts.Contains(id)) movable.Remove(id);
                    options.RemoveAt(i);
                    retry = true;
                }
                if (retry) continue;
                foreach (int edge in edges)
                    if (movable.Contains(edge)) counts[edge] = trial[edge];
                return;
            }
        }
        private static int BoreSpan(SubmapFace face, Dictionary<int, int> counts)
        {
            // Reserve one row on either side of the logical square around the bore.
            if (!face.HasHoles || face.Holes.Length != 1 || !face.Holes[0].IsRound || face.HasTurnEdges) return 0;
            return face.Holes[0].EdgeIds.Sum(id => counts[id]) / 4 + 2;
        }
        private static bool HasBoreClearance(SubmapFace face, Dictionary<int, int> counts)
        {
            int span = BoreSpan(face, counts);
            if (span == 0) return true;
            foreach (TransfiniteSidePair pair in face.GetSidePairs())
                if (pair.SideA.Sum(id => counts[id]) < span) return false;
            return true;
        }
        private static void AddStripPitch(IntervalProblem problem, List<SubmapFace> options, List<SubmapFace> required,
                                          Dictionary<int, int> counts, HashSet<int> movable, HashSet<int> cuts,
                                          Func<int, double> length)
        {
            // A straight strip starting at the end of a fillet should not immediately
            // double the spacing. Limit the extra work to a few divisions on the strip.
            Dictionary<int, double> endPitch = new Dictionary<int, double>();
            foreach (SubmapFace face in options)
            {
                for (int i = 0; i < face.EdgeIds.Length; i++)
                {
                    if (face.GetEdgeTurn(i) == 0) continue;
                    int edge = face.EdgeIds[i];
                    for (int k = i; k <= i + 1; k++)
                    {
                        int vertex = face.VertexNodeIds[k % face.EdgeIds.Length];
                        double step = length(edge) / counts[edge];
                        if (!endPitch.TryGetValue(vertex, out double old) || step < old) endPitch[vertex] = step;
                    }
                }
            }
            foreach (SubmapFace face in required)
            {
                if (face.HasTurnEdges || face.EdgeIds.Length != 4) continue;
                for (int i = 0; i < face.EdgeIds.Length; i++)
                {
                    int id = face.EdgeIds[i];
                    if (cuts.Contains(id) || !movable.Contains(id)) continue;
                    for (int k = i; k <= i + 1; k++)
                    {
                        if (!endPitch.TryGetValue(face.VertexNodeIds[k % 4], out double step) || !(step > 0)) continue;
                        int n = counts[id];
                        if (length(id) <= 2 * n * step) continue;
                        int target = Math.Min(n + Math.Min(4, n / 8), (int)Math.Ceiling(length(id) / (1.95 * step)));
                        if (target > n) problem.AddAtLeastSum("Strip pitch", IntervalRowTierEnum.Preferred, new[] { id }, target);
                    }
                }
            }
        }
        public void Remove()
        {
            Tuple<int, int>[] faces = _surfaces.Select(id => Tuple.Create(2, id)).ToArray();
            Tuple<int, int>[] edges = OwnEdgeIds.Select(id => Tuple.Create(1, id)).ToArray();
            Gmsh.Model.Mesh.Clear(faces);
            Gmsh.Model.RemoveEntities(faces, false);
            Gmsh.Model.OCC.Remove(faces);
            Gmsh.Model.Mesh.Clear(edges);
            Gmsh.Model.RemoveEntities(edges, false);
            Gmsh.Model.OCC.Remove(edges);
            if (_cutPoints.Count > 0)
            {
                Tuple<int, int>[] points = _cutPoints.Select(id => Tuple.Create(0, id)).ToArray();
                Gmsh.Model.Mesh.Clear(points);
                Gmsh.Model.RemoveEntities(points, false);
                Gmsh.Model.OCC.Remove(points);
            }
        }
        private static bool ValidDivisions(SubmapFace face, Dictionary<int, int> counts)
        {
            return face.GetIndivisibleCountReason(counts) == null && face.AreCountsValid(counts, out _);
        }
        public void AddSharedPairs(List<TransfiniteSidePair> pairs)
        {
            foreach (int edge in _sharedEdges)
                pairs.Add(new TransfiniteSidePair(_parent, new[] { edge }, _splitEdges[edge].Pieces));
        }
        public bool IsSplitEdge(int edgeId)
        {
            return _splitEdges.ContainsKey(edgeId);
        }
        public void SetCutTargets(Dictionary<int, int> targets, Func<int, double> length, double maxSize)
        {
            if (IsPartial || !(maxSize > 0) || _cutPoints.Count == 0 && _windowCuts.Count == 0) return;
            // Keep the pitch comparable on both sides of a T junction. Give the free cells at the
            // projection three intervals per two target lengths, subject to the parity constraints.
            double pitch = maxSize * (2.0 / 3);
            // Follow the nominal bore divisions, bounding the refinement for tiny holes.
            // If several pads land on one wall, its pitch must not depend on their discovery order.
            Dictionary<int, double> padSizes = new Dictionary<int, double>();
            foreach (var pad in _padBores)
            {
                double size = Math.Max(0.1 * maxSize, pad.Bore.Sum(length) / SubmapFace.MinNumberOfElementsRound);
                if (!padSizes.TryGetValue(pad.Edge, out double current) || size < current) padSizes[pad.Edge] = size;
            }
            // Where two window cuts share a corner, match the shoulder to the web pitch.
            // Refining the shoulder independently also forces extra columns through the pad.
            var ends = new HashSet<int>();
            bool web = false;
            foreach (var cut in _cuts)
            {
                if (!_windowCuts.Contains(cut.Value)) continue;
                if (!ends.Add(cut.Key.Item1) || !ends.Add(cut.Key.Item2)) web = true;
            }
            foreach (var pair in _cuts)
            {
                bool projected = _cutPoints.Contains(pair.Key.Item1) || _cutPoints.Contains(pair.Key.Item2);
                if (_windowCuts.Contains(pair.Value))
                {
                    int step = projected || Chamfers.Count > 0 ? 1 : 2;
                    // Long projections into a perforated web meet short intervals around the openings.
                    // Give them the same pitch as the other projected cuts, keeping short strips independent.
                    double span = length(pair.Value);
                    double size = _gradeWindowCuts && projected && span > 4 * maxSize ? pitch : maxSize;
                    if (padSizes.TryGetValue(pair.Value, out double padSize)) size = Math.Min(size, padSize);
                    targets[pair.Value] = step * Math.Max(1, (int)Math.Ceiling(span / (step * size) - 1E-8));
                }
                else if (projected)
                {
                    double step = web ? maxSize : pitch;
                    targets[pair.Value] = Math.Max(1, (int)Math.Ceiling(length(pair.Value) / step - 1E-8));
                }
            }
            foreach (var pair in _splitEdges)
            {
                var split = pair.Value;
                double target = Chamfers.Count > 0 || split.Pieces.Length > 2 ? maxSize : pitch;
                if (padSizes.TryGetValue(pair.Key, out double padSize)) target = Math.Min(target, 1.5 * padSize);
                foreach (int id in split.Pieces) targets[id] = Math.Max(1, (int)Math.Ceiling(length(id) / target - 1E-8));
            }
            // Let the island approach the bridge pitch without imposing that density on the
            // surrounding plate. Keep finer edge targets and limit refinement for tiny connections.
            foreach (var rim in _islandRims)
            {
                double target = Math.Min(maxSize, Math.Max(maxSize / 4, 0.8 * rim.Cuts.Min(length)));
                foreach (int id in rim.Sides)
                {
                    targets.TryGetValue(id, out int count);
                    targets[id] = Math.Max(count, (int)Math.Ceiling(length(id) / target - 1E-8));
                }
            }
        }
        public bool AlignEnds(List<IntPtr> tags, double[][] uv, int[][] elements, List<int>[] incident, int fixedCount,
                              double orientation)
        {
            if (_projected.Count == 0) return false;
            double floor = QuadSmoothing.GetMinScaledJacobian(uv, elements, orientation);
            if (!(floor > 0)) return false;
            bool changed = false;
            foreach (var pair in _projected)
            {
                int a = tags.IndexOf(pair.A);
                int b = tags.IndexOf(pair.B);
                if (a < 0 || b < 0) continue;
                // The middle of a cut can relax around a bore. Keep its first interval at each
                // wall on the original normal if doing so preserves the worst corner.
                for (int end = 0; end < 2; end++)
                {
                    int i = end == 0 ? a : b;
                    double[] axis = PatchPiece.GetDirection(uv[i], uv[end == 0 ? b : a]);
                    double best = 0.9;
                    int node = -1;
                    foreach (int q in incident[i])
                    {
                        int[] cell = elements[q];
                        int k = Array.IndexOf(cell, i);
                        for (int j = 1; j <= 3; j += 2)
                        {
                            int next = cell[(k + j) % 4];
                            if (next < fixedCount) continue;
                            double[] dir = PatchPiece.GetDirection(uv[i], uv[next]);
                            double cosine = dir[0] * axis[0] + dir[1] * axis[1];
                            if (cosine <= best) continue;
                            best = cosine;
                            node = next;
                        }
                    }
                    if (node < 0) continue;
                    double[] p = uv[node];
                    double t = (p[0] - uv[i][0]) * axis[0] + (p[1] - uv[i][1]) * axis[1];
                    uv[node] = new double[] { uv[i][0] + t * axis[0], uv[i][1] + t * axis[1] };
                    bool valid = true;
                    foreach (int q in incident[node])
                        for (int k = 0; k < 4; k++)
                            if (!(QuadSmoothing.GetScaledJacobian(uv, elements[q], k, orientation) >= floor)) valid = false;
                    if (valid) changed = true;
                    else uv[node] = p;
                }
            }
            return changed;
        }
        public int Join(HashSet<int> structured, Dictionary<int, Action> rowRestores)
        {
            try
            {
                int mapped = TryJoinRegions(structured);
                Action[] restores = _surfaces.Where(rowRestores.ContainsKey).Select(id => rowRestores[id]).ToArray();
                if (mapped == 0 && restores.Length > 0)
                {
                    // The rows laid in the regions can crowd the seams between them
                    foreach (Action restore in restores) restore();
                    mapped = TryJoinRegions(structured);
                }
                if (mapped > 0) structured.Add(_parent);
                return mapped;
            }
            finally
            {
                Remove();
                structured.ExceptWith(_surfaces);
            }
        }
        private int TryJoinRegions(HashSet<int> structured)
        {
            Dictionary<int, Action> restores = TryFixedSubmaps(structured);
            int mapped = _surfaces.Count(structured.Contains);
            if (mapped > 0 && TryJoin(structured)) return mapped;
            foreach (var pair in restores)
            {
                pair.Value();
                structured.Remove(pair.Key);
            }
            // A local improvement can still crowd a different patch when the shared
            // seams relax. Retry the original hybrid before giving up the entire face.
            if (restores.Count == 0 || restores.Count == mapped) return 0;
            return TryJoin(structured) ? mapped - restores.Count : 0;
        }
        private static Tuple<int, int> Edge(int i, int j)
        {
            return Tuple.Create(Math.Min(i, j), Math.Max(i, j));
        }
        private static bool Sweep(ref double[][] points, ref int[][] cells, int count)
        {
            List<int>[] incident = Enumerable.Range(0, points.Length).Select(i => new List<int>()).ToArray();
            var edges = new HashSet<(int, int)>();
            for (int q = 0; q < cells.Length; q++)
            {
                for (int k = 0; k < 4; k++)
                {
                    int i = cells[q][k];
                    incident[i].Add(q);
                    int j = cells[q][(k + 1) % 4];
                    if (i < count && j < count && !edges.Remove((j, i))) edges.Add((i, j));
                }
            }
            if (edges.Count != count || edges.Select(e => e.Item1).Distinct().Count() != count ||
                edges.Select(e => e.Item2).Distinct().Count() != count) return false;
            var next = edges.ToDictionary(e => e.Item1, e => e.Item2);
            List<List<int>> loops = new List<List<int>>();
            while (next.Count > 0)
            {
                var loop = new List<int>();
                int i = next.Keys.First();
                do
                {
                    loop.Add(i);
                    int j = next[i];
                    next.Remove(i);
                    i = j;
                } while (i != loop[0]);
                loops.Add(loop);
            }
            PatchSweepTopology.Rebuild(ref points, ref cells, count, loops, incident, 1, out _, true);
            return true;
        }
        internal static double EdgeRatio(double[][] uv, int[] cell)
        {
            double low = double.MaxValue, high = 0;
            for (int k = 0; k < cell.Length; k++)
            {
                double length = PatchPiece.GetDistance(uv[cell[k]], uv[cell[(k + 1) % cell.Length]]);
                low = Math.Min(low, length);
                high = Math.Max(high, length);
            }
            return high / low;
        }
        // Angle smoothing can leave one edge pinched at a junction. Only move interior
        // nodes of stretched quads, checking every incident cell before accepting a move.
        // Only a node pinched onto another one may lower the worst corner, to pinchedFloor.
        private void RelaxJunctions(double[][] uv, int[][] cells, int fixedCount, double floor, double limit,
                                    double pinchedFloor = 1)
        {
            int[][] affected = cells.Where(cell => EdgeRatio(uv, cell) > limit).ToArray();
            var incident = new Dictionary<int, List<int[]>>();
            foreach (int[] cell in affected)
                foreach (int n in cell)
                    if (n >= fixedCount) incident[n] = new List<int[]>();
            foreach (int[] cell in cells)
                foreach (int n in cell)
                    if (incident.TryGetValue(n, out var star)) star.Add(cell);
            // A node smoothed nearly onto another one is freed neither by steps of the side between them nor without a lower
            // corner
            HashSet<int> pinched = new HashSet<int>(incident.Where(pair => IsPartial &&
                pair.Value.Max(cell => EdgeRatio(uv, cell)) > MaxPinchedRatio).Select(pair => pair.Key));
            for (int pass = 0; pass < 12; pass++)
            {
                bool changed = false;
                foreach (var pair in incident)
                {
                    int n = pair.Key;
                    List<int[]> star = pair.Value;
                    double worst = star.Max(cell => EdgeRatio(uv, cell));
                    if (worst <= 0.8 * limit) continue;
                    double[] p = uv[n];
                    double step = double.MaxValue;
                    double longest = 0;
                    foreach (int[] cell in star)
                    {
                        int next = cell[(Array.IndexOf(cell, n) + 1) % cell.Length];
                        step = Math.Min(step, 0.25 * PatchPiece.GetDistance(p, uv[next]));
                        longest = Math.Max(longest, 0.25 * PatchPiece.GetDistance(p, uv[next]));
                    }
                    bool isPinched = pinched.Contains(n);
                    if (isPinched) step = longest;
                    double least = isPinched ? Math.Min(floor, pinchedFloor) : floor;
                    int[][] local = star.ToArray();
                    double[] best = p;
                    // Near an acute corner only a small fraction of an edge may be available.
                    int directions = _sharedEdges.Count > 0 || isPinched ? 80 : 16;
                    for (int k = 0; k < directions; k++)
                    {
                        if (k > 0 && k % 16 == 0) step *= 0.4;
                        double angle = (k % 16) * Math.PI / 8;
                        uv[n] = new[] { p[0] + step * Math.Cos(angle), p[1] + step * Math.Sin(angle) };
                        double score = star.Max(cell => EdgeRatio(uv, cell));
                        if (score < worst && QuadSmoothing.GetMinScaledJacobian(uv, local, 1) >= least - 1E-10)
                        {
                            changed = true;
                            worst = score;
                            best = uv[n];
                        }
                    }
                    uv[n] = best;
                }
                if (!changed) break;
            }
        }
        private bool TryJoin(HashSet<int> structured)
        {
            Dictionary<IntPtr, int> ids = new Dictionary<IntPtr, int>();
            Dictionary<Tuple<int, int>, int> incidence = new Dictionary<Tuple<int, int>, int>();
            List<IntPtr> boundary = new List<IntPtr>();
            Dictionary<int, IntPtr[]> boundaryElements = new Dictionary<int, IntPtr[]>();
            foreach (int edge in _boundary)
            {
                Gmsh.Model.Mesh.GetElements(out int[] types, out _, out IntPtr[][] nodes, 1, edge);
                if (types.Length != 1 || types[0] != (int)GmshElementType.LinearBeam) return false;
                boundaryElements.Add(edge, nodes[0]);
                foreach (IntPtr node in nodes[0])
                {
                    if (ids.ContainsKey(node)) continue;
                    ids.Add(node, ids.Count);
                    boundary.Add(node);
                }
                // Count the missing neighbour outside the face.
                for (int k = 0; k < nodes[0].Length; k += 2)
                    incidence.Add(Edge(ids[nodes[0][k]], ids[nodes[0][k + 1]]), 1);
            }
            List<double[]> xyz = new List<double[]>(new double[boundary.Count][]);
            List<int[]> cells = new List<int[]>();
            var mappedCells = new List<int[]>();
            foreach (int surface in _surfaces)
            {
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] tags, out double[] coor, 2, surface, true, false);
                for (int k = 0; k < tags.Length; k++)
                {
                    if (!ids.TryGetValue(tags[k], out int id))
                    {
                        id = ids.Count;
                        ids.Add(tags[k], id);
                        xyz.Add(null);
                    }
                    xyz[id] = new double[] { coor[3 * k], coor[3 * k + 1], coor[3 * k + 2] };
                }
                Gmsh.Model.Mesh.GetElements(out int[] types, out _, out IntPtr[][] nodes, 2, surface);
                if (types.Length == 0) return false;
                for (int t = 0; t < types.Length; t++)
                {
                    int size = types[t] == (int)GmshElementType.LinearQuadrilateral ? 4 :
                               types[t] == (int)GmshElementType.LinearTriangle ? 3 : 0;
                    if (size == 0 || nodes[t].Length == 0 || nodes[t].Length % size != 0) return false;
                    for (int k = 0; k < nodes[t].Length; k += size)
                    {
                        int[] cell = new int[size];
                        for (int j = 0; j < size; j++)
                            if (!ids.TryGetValue(nodes[t][k + j], out cell[j])) return false;
                        for (int j = 0; j < size; j++)
                        {
                            Tuple<int, int> key = Edge(cell[j], cell[(j + 1) % size]);
                            incidence.TryGetValue(key, out int count);
                            incidence[key] = count + 1;
                        }
                        cells.Add(cell);
                        if (structured.Contains(surface)) mappedCells.Add(cell);
                    }
                }
            }
            if (incidence.Values.Any(n => n != 2) || xyz.Contains(null)) return false;
            if (!GetBoundaryTransfers(boundaryElements, ids, xyz, boundary, out var transfers)) return false;
            double[] parameters = GmshSurfaceProjector.GetParameters(_parent, xyz.SelectMany(p => p).ToArray());
            if (parameters.Length != 2 * xyz.Count) return false;
            double[][] uv = new double[xyz.Count][];
            for (int k = 0; k < xyz.Count; k++) uv[k] = new double[] { parameters[2 * k], parameters[2 * k + 1] };
            var directed = new HashSet<(int, int)>();
            foreach (int[] cell in cells)
            {
                if (QuadSmoothing.GetElementScaledJacobian(uv, cell, 0, 1) < 0) Array.Reverse(cell);
                for (int k = 0; k < cell.Length; k++)
                {
                    if (!(QuadSmoothing.GetElementScaledJacobian(uv, cell, k, 1) >= (IsPartial ? 0.05 : 0.20)) ||
                        !directed.Add((cell[k], cell[(k + 1) % cell.Length]))) return false;
                }
            }
            // Rebuild congested fillets while the original edge loops are still known. The shared
            // stations can now relax together, leaving their connectivity and the CAD boundary intact.
            // Sweep may compact node indices. Check the original children while their indices are valid.
            double mappedMinimum = QuadSmoothing.GetMinScaledJacobian(uv, mappedCells.ToArray(), 1);
            int[][] joined = cells.ToArray();
            if (IsPartial) JoinTriangles(ref uv, ref joined, boundary.Count);
            // The fillet sweep follows opposite edges of quads. A free child can retain triangles in
            // quad-dominant mode. Smooth the mixed mesh directly and keep the same acceptance floor.
            if (joined.All(cell => cell.Length == 4) && !Sweep(ref uv, ref joined, boundary.Count)) return false;
            int[] free = Enumerable.Range(boundary.Count, uv.Length - boundary.Count).ToArray();
            double quality = QuadSmoothing.SmoothRegion(uv, joined, free, 1, 12, 0.70);
            if (!IsPartial && _cutPoints.Count > 0 && mappedCells.Count < cells.Count)
            {
                double limit = quality >= 0.60 ? 5 : 4;
                if (joined.Any(cell => EdgeRatio(uv, cell) > limit))
                {
                    if (joined.Any(cell => cell.Length != 4) || !(quality >= 0.30)) return false;
                    RelaxJunctions(uv, joined, boundary.Count, Math.Min(0.60, quality), limit);
                    quality = QuadSmoothing.GetMinScaledJacobian(uv, joined, 1);
                    if (joined.Any(cell => EdgeRatio(uv, cell) > limit)) return false;
                }
            }
            // A narrow free junction may already be the limiting corner on the uncut face.
            // Compare against that mesh before transferring any nodes. Keep the usual floor
            // for the mapped children and reject pervasive distortion or long, thin cells.
            if (IsPartial)
            {
                GmshBoundaryRows.PushIrregularNodesInward(_parent, uv, joined, boundary.Count);
                RelaxJunctions(uv, joined, boundary.Count, Math.Min(0.60, QuadSmoothing.GetMinScaledJacobian(uv, joined, 1)),
                               GmshBoundaryRows.MaxLayoutRatio, GmshBoundaryRows.GetLayoutFloor(_parent, Finished));
                GmshBoundaryRows.RaiseInPlane(uv, joined, boundary.Count, 1);
                if (Finished == null && !GmshBoundaryRows.IsBetterLayout(_parent, uv, joined)) return false;
            }
            else if (!(quality >= 0.60))
            {
                GmshBoundaryRows.RaiseInPlane(uv, joined, boundary.Count, 1);
                quality = QuadSmoothing.GetMinScaledJacobian(uv, joined, 1);
                if (_cutPoints.Count == 0 || !(quality >= 0.30) || joined.Any(cell => cell.Length != 4) ||
                    !(mappedMinimum >= 0.60) ||
                    !GmshBoundaryRows.ImprovesFreeFace(_parent, quality, uv, joined, _sharedEdges.Count > 0, true))
                    return false;
            }
            double[][] inner = uv.Skip(boundary.Count).ToArray();
            Gmsh.Model.GetValue(2, _parent, inner.SelectMany(point => point).ToArray(), out double[] coordinates);
            if (coordinates.Length != inner.Length * 3) return false;
            double[][] innerXyz = new double[inner.Length][];
            for (int i = 0; i < inner.Length; i++)
                innerXyz[i] = new double[] { coordinates[3 * i], coordinates[3 * i + 1], coordinates[3 * i + 2] };
            bool reverse = GmshThreeBlockMesher.GetGmshOrientation(_parent) < 0;
            List<(int A, int B)> projected = new List<(int, int)>();
            var paths = new List<(int A, int B, int Count)>();
            var windows = new List<int>();
            foreach (var pair in _cuts.Keys)
            {
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] a, out _, 0, pair.Item1, false, false);
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] b, out _, 0, pair.Item2, false, false);
                if (a.Length != 1 || b.Length != 1 || !ids.ContainsKey(a[0]) || !ids.ContainsKey(b[0]))
                {
                    if (_cutPoints.Contains(pair.Item1) || _cutPoints.Contains(pair.Item2)) return false;
                    continue;
                }
                Gmsh.Model.Mesh.GetElements(out _, out IntPtr[][] tags, out _, 1, _cuts[pair]);
                if (_windowCuts.Contains(_cuts[pair])) windows.Add(paths.Count);
                paths.Add((ids[a[0]], ids[b[0]], tags.Sum(group => group.Length)));
                if (_cutPoints.Contains(pair.Item1) || _cutPoints.Contains(pair.Item2))
                    projected.Add((ids[a[0]], ids[b[0]]));
            }
            TransferBoundary(_parent, transfers, boundary, xyz);
            Interfaces = paths.Select(path => (boundary[path.A], boundary[path.B], path.Count)).ToArray();
            // Fit the shoulders as well as the web so smoothing cannot bow a straight cut into the wider pad.
            if (_sharedEdges.Count > 0) AlignmentInterfaces = Interfaces;
            else if (windows.Count > 0) AlignmentInterfaces = windows.Select(i => Interfaces[i]).ToArray();
            foreach (var pair in projected) _projected.Add((boundary[pair.A], boundary[pair.B]));
            GmshThreeBlockMesher.ReplaceSurfaceElements(_parent, boundary.ToArray(), joined, inner, innerXyz, reverse, true);
            return true;
        }
        private bool GetBoundaryTransfers(Dictionary<int, IntPtr[]> boundaryElements, Dictionary<IntPtr, int> ids,
                                          List<double[]> xyz, List<IntPtr> boundary,
                                          out List<(int Edge, int[] Nodes, double[] Parameters)> transfers)
        {
            transfers = new List<(int, int[], double[])>();
            foreach (var entry in _splitEdges)
            {
                var split = entry.Value;
                IntPtr[] elements = split.Pieces.SelectMany(id => boundaryElements[id]).ToArray();
                IntPtr[] tags = elements.Distinct().ToArray();
                bool closed = split.Endpoints[0] == split.Endpoints[1];
                if (tags.Length < 3 || elements.Length != 2 * (closed ? tags.Length : tags.Length - 1)) return false;
                int[] nodes = tags.Select(tag => ids[tag]).ToArray();
                double[] coordinates = nodes.SelectMany(n => xyz[n]).ToArray();
                Gmsh.Model.GetParametrization(1, entry.Key, coordinates, out double[] parameters);
                if (parameters.Length != nodes.Length || parameters.Any(t => double.IsInfinity(t) || double.IsNaN(t))) return false;
                string type = Gmsh.Model.GetType(1, entry.Key);
                if (type != "Line" && type != "Circle")
                {
                    Gmsh.Model.GetValue(1, entry.Key, parameters, out double[] exact);
                    for (int k = 0; k < nodes.Length; k++) Array.Copy(exact, 3 * k, xyz[nodes[k]], 0, 3);
                }
                IntPtr[] ends = new IntPtr[2];
                for (int k = 0; k < ends.Length; k++)
                {
                    Gmsh.Model.Mesh.GetNodes(out IntPtr[] pointNodes, out _, 0, split.Endpoints[k], false, false);
                    if (pointNodes.Length != 1) return false;
                    ends[k] = pointNodes[0];
                }
                if (closed)
                {
                    int seam = Array.IndexOf(tags, ends[0]);
                    if (seam < 0) return false;
                    Gmsh.Model.GetParametrizationBounds(1, entry.Key, out double[] min, out double[] max);
                    parameters[seam] = min[0];
                    parameters = parameters.Concat(new[] { max[0] }).ToArray();
                    nodes = nodes.Concat(new[] { nodes[seam] }).ToArray();
                }
                Array.Sort(parameters, nodes);
                if (!ids.TryGetValue(ends[0], out int a) || !ids.TryGetValue(ends[1], out int b) ||
                    !Edge(nodes[0], nodes[nodes.Length - 1]).Equals(Edge(a, b))) return false;
                HashSet<Tuple<int, int>> segments = new HashSet<Tuple<int, int>>();
                for (int k = 0; k < elements.Length; k += 2)
                    segments.Add(Edge(ids[elements[k]], ids[elements[k + 1]]));
                for (int k = 1; k < nodes.Length; k++)
                {
                    if (!(parameters[k] > parameters[k - 1]) || !segments.Remove(Edge(nodes[k - 1], nodes[k])))
                        return false;
                }
                if (_sharedEdges.Contains(entry.Key))
                {
                    // Match the temporary chain to the original nodes before measuring the joined
                    // elements. A neighbouring face already uses those tags and coordinates.
                    Gmsh.Model.Mesh.GetNodes(out IntPtr[] original, out double[] coords, 1, entry.Key, false, false);
                    if (original.Length != nodes.Length - 2) return false;
                    double[] source = new double[0];
                    if (original.Length > 0) Gmsh.Model.GetParametrization(1, entry.Key, coords, out source);
                    if (source.Length != original.Length || source.Any(t => double.IsNaN(t) || double.IsInfinity(t)))
                        return false;
                    int[] order = Enumerable.Range(0, original.Length).ToArray();
                    Array.Sort(source, order);
                    for (int k = 1; k < nodes.Length - 1; k++)
                    {
                        if (k > 1 && source[k - 1] <= source[k - 2]) return false;
                        int j = order[k - 1];
                        boundary[nodes[k]] = original[j];
                        xyz[nodes[k]] = new[] { coords[3 * j], coords[3 * j + 1], coords[3 * j + 2] };
                    }
                }
                else transfers.Add((entry.Key, nodes, parameters));
            }
            return true;
        }
        internal static void TransferBoundary(int surface, List<(int Edge, int[] Nodes, double[] Parameters)> transfers,
                                      List<IntPtr> boundary, List<double[]> xyz)
        {
            if (transfers.Count == 0) return;
            // Keep the original CAD vertices and give the copied stations and line elements to the original curves.
            Gmsh.Model.Mesh.GetMaxNodeTag(out IntPtr maxNode);
            Gmsh.Model.Mesh.GetMaxElementTag(out IntPtr maxElement);
            long nodeTag = maxNode.ToInt64();
            long elementTag = maxElement.ToInt64();
            Gmsh.Model.Mesh.Clear(new[] { Tuple.Create(2, surface) });
            Gmsh.Model.Mesh.Clear(transfers.Select(transfer => Tuple.Create(1, transfer.Edge)).ToArray());
            foreach (var transfer in transfers)
            {
                int count = transfer.Nodes.Length;
                int[] interior = transfer.Nodes.Skip(1).Take(count - 2).ToArray();
                IntPtr[] newTags = new IntPtr[interior.Length];
                for (int k = 0; k < newTags.Length; k++)
                {
                    newTags[k] = new IntPtr(++nodeTag);
                    boundary[interior[k]] = newTags[k];
                }
                double[] coordinates = interior.SelectMany(n => xyz[n]).ToArray();
                double[] parameters = transfer.Parameters.Skip(1).Take(count - 2).ToArray();
                Gmsh.Model.Mesh.AddNodes(1, transfer.Edge, newTags, coordinates, parameters);
                IntPtr[] elements = new IntPtr[count - 1];
                IntPtr[] connectivity = new IntPtr[2 * elements.Length];
                for (int k = 0; k < elements.Length; k++)
                {
                    elements[k] = new IntPtr(++elementTag);
                    connectivity[2 * k] = boundary[transfer.Nodes[k]];
                    connectivity[2 * k + 1] = boundary[transfer.Nodes[k + 1]];
                }
                Gmsh.Model.Mesh.AddElements(1, transfer.Edge, new[] { (int)GmshElementType.LinearBeam },
                                             new[] { elements }, new[] { connectivity });
            }
        }
    }
}
