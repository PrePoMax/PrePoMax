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
    internal class GmshPatchRegions
    {
        // Variables                                                                                                                
        private int _parent;
        private int[] _boundary;
        private List<int> _surfaces = new List<int>();
        private Dictionary<Tuple<int, int>, int> _cuts = new Dictionary<Tuple<int, int>, int>();
        private Dictionary<int, (int[] Pieces, int[] Endpoints)> _splitEdges =
            new Dictionary<int, (int[], int[])>();
        private HashSet<int> _windowCuts = new HashSet<int>();
        private List<int> _cutPoints = new List<int>();
        private List<(IntPtr A, IntPtr B)> _projected = new List<(IntPtr, IntPtr)>();


        // Properties                                                                                                               
        public (IntPtr Start, IntPtr End, int NumOfIntervals)[] Interfaces { get; private set; } =
            Array.Empty<(IntPtr, IntPtr, int)>();
        public (IntPtr Start, IntPtr End, int NumOfIntervals)[] WindowInterfaces { get; private set; }
        public int Parent { get { return _parent; } }
        public bool HasProjectedCuts { get { return _cutPoints.Count > 0; } }
        public IEnumerable<int> Surfaces { get { return _surfaces; } }


        // Static methods                                                                                                           
        public static GmshPatchRegions Create(int parent, IEnumerable<SubmapFace> regions, List<SubmapFace> submapped,
                                              Func<int, bool> canSplit)
        {
            SubmapFace[] children = regions.ToArray();
            Gmsh.Model.GetBoundary(new[] { Tuple.Create(2, parent) }, out Tuple<int, int>[] boundary, false, false, false);
            int[] edges = boundary.Select(tag => tag.Item2).OrderBy(id => id).ToArray();
            if (!GetSplits(parent, children, canSplit, out var splits)) return null;
            IEnumerable<int> expected = edges.Concat(splits.Select(split => split.Edge)).OrderBy(id => id);
            if (!expected.SequenceEqual(children.SelectMany(r => r.AllEdgeIds).Where(id => id != PatchNeckPartition.Cut)
                                                .OrderBy(id => id))) return null;
            //
            // Recover boundary components before adding the shared cuts. A bridge joins two
            // different loops, whereas a neck connects two points on the same loop.
            var next = new Dictionary<int, int>();
            foreach (SubmapFace child in children)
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
            GmshPatchRegions group = new GmshPatchRegions();
            group._parent = parent;
            Dictionary<int, int> points = new Dictionary<int, int>();
            var pieces = new Dictionary<Tuple<int, int>, int>();
            foreach (var chain in splits.GroupBy(split => split.Edge))
            {
                int[] ends = chain.First().Endpoints;
                int a = ends[0];
                var parts = new List<int>();
                // Create one ordered chain per source curve. Two cuts can land on the same wall,
                // so the middle piece may have no original CAD vertex at either end.
                foreach (var split in chain.OrderBy(item => item.Parameter))
                {
                    double[] p = split.Point;
                    int point = Gmsh.Model.OCC.AddPoint(p[0], p[1], p[2]);
                    points.Add(split.Vertex, point);
                    group._cutPoints.Add(point);
                    AddPiece(point);
                }
                AddPiece(ends[1]);
                group._splitEdges.Add(chain.Key, (parts.ToArray(), ends));
                void AddPiece(int b)
                {
                    int id = Gmsh.Model.OCC.AddLine(a, b);
                    parts.Add(id);
                    pieces.Add(Edge(a, b), id);
                    a = b;
                }
            }
            group._boundary = edges.SelectMany(edge => group._splitEdges.TryGetValue(edge, out var split) ?
                                                       split.Pieces : new[] { edge }).ToArray();
            foreach (SubmapFace region in children)
            {
                int[] outer = (int[])region.EdgeIds.Clone();
                int[] vertices = region.VertexNodeIds.Select(id => id < 0 ? points[id] : id).ToArray();
                for (int i = 0; i < outer.Length; i++)
                {
                    int a = vertices[i];
                    int b = vertices[(i + 1) % outer.Length];
                    if (outer[i] == PatchNeckPartition.Cut)
                    {
                        Tuple<int, int> key = Edge(a, b);
                        if (!group._cuts.TryGetValue(key, out int edge))
                        {
                            edge = Gmsh.Model.OCC.AddLine(a, b);
                            group._cuts.Add(key, edge);
                            int[] ids = region.VertexNodeIds;
                            if (loop[ids[i]] != loop[ids[(i + 1) % ids.Length]]) group._windowCuts.Add(edge);
                        }
                        outer[i] = edge;
                    }
                    else if (group.IsSplitEdge(outer[i])) outer[i] = pieces[Edge(a, b)];
                }
                List<int> wires = new List<int> { Gmsh.Model.OCC.AddCurveLoop(outer) };
                SubmapFace[] inner = region.Holes ?? Array.Empty<SubmapFace>();
                foreach (SubmapFace hole in inner) wires.Add(Gmsh.Model.OCC.AddCurveLoop(hole.EdgeIds));
                int surface = Gmsh.Model.OCC.AddPlaneSurface(wires.ToArray());
                group._surfaces.Add(surface);
                if (region.EdgeDirections == null) continue;
                SubmapFace[] holes = inner.Select(h => new SubmapFace(surface, h.VertexNodeIds, h.EdgeIds,
                    h.EdgeDirections, h.VertexAnglesDeg, h.EdgeTurns, null, h.IsRound, h.HasUnequalRoundEdges)).ToArray();
                submapped.Add(new SubmapFace(surface, vertices, outer, region.EdgeDirections,
                                             region.VertexAnglesDeg, region.EdgeTurns, holes));
            }
            return group;
        }
        private static bool GetSplits(int parent, SubmapFace[] regions, Func<int, bool> canSplit,
                                      out List<(int Edge, int Vertex, int[] Endpoints, double[] Point, double Parameter)> splits)
        {
            splits = new List<(int, int, int[], double[], double)>();
            Dictionary<int, List<(int Edge, int Other)>> uses = new Dictionary<int, List<(int, int)>>();
            foreach (SubmapFace region in regions)
            {
                for (int i = 0; i < region.EdgeIds.Length; i++)
                {
                    int a = region.VertexNodeIds[i];
                    int b = region.VertexNodeIds[(i + 1) % region.EdgeIds.Length];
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
            foreach (var entry in uses)
            {
                var cuts = entry.Value.Where(use => use.Edge == PatchNeckPartition.Cut).ToArray();
                var rim = entry.Value.Where(use => use.Edge != PatchNeckPartition.Cut).ToArray();
                if (cuts.Length != 2 || cuts[0].Other < 0 || cuts[0].Other != cuts[1].Other || rim.Length != 2 ||
                    rim[0].Edge != rim[1].Edge || rim[0].Other == rim[1].Other) return false;
                int edge = rim[0].Edge;
                if (!canSplit(edge) || Gmsh.Model.GetType(1, edge) != "Line") return false;
                Gmsh.Model.GetAdjacencies(1, edge, out int[] faces, out int[] endpoints);
                if (faces.Length != 1 || faces[0] != parent || endpoints.Length != 2) return false;
                Gmsh.Model.GetValue(0, endpoints[0], Array.Empty<double>(), out double[] a);
                Gmsh.Model.GetValue(0, endpoints[1], Array.Empty<double>(), out double[] b);
                Gmsh.Model.GetValue(0, cuts[0].Other, Array.Empty<double>(), out double[] anchor);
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
                    last = station.Parameter;
                    previous = station.Vertex;
                }
                if (!Connected(previous, ends[1])) return false;
                bool Connected(int a, int b)
                {
                    return (a >= 0 || uses[a].Contains((chain.Key, b))) && (b >= 0 || uses[b].Contains((chain.Key, a)));
                }
            }
            return true;
        }


        // Methods                                                                                                                  
        public bool IsSplitEdge(int edgeId)
        {
            return _splitEdges.ContainsKey(edgeId);
        }
        public void SetCutTargets(Dictionary<int, int> targets, Func<int, double> length, double maxSize)
        {
            if (!(maxSize > 0) || _cutPoints.Count == 0 && _windowCuts.Count == 0) return;
            // Keep the pitch comparable on both sides of a T junction. Give the free cells at the
            // projection three intervals per two target lengths, subject to the parity constraints.
            double pitch = maxSize * (2.0 / 3);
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
                    int step = projected ? 1 : 2;
                    targets[pair.Value] = step * Math.Max(1, (int)Math.Ceiling(length(pair.Value) / (step * maxSize) - 1E-8));
                }
                else if (projected)
                {
                    double step = web ? maxSize : pitch;
                    targets[pair.Value] = Math.Max(1, (int)Math.Ceiling(length(pair.Value) / step - 1E-8));
                }
            }
            foreach (var split in _splitEdges.Values)
            {
                double target = split.Pieces.Length > 2 ? maxSize : pitch;
                foreach (int id in split.Pieces) targets[id] = Math.Max(1, (int)Math.Ceiling(length(id) / target - 1E-8));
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
        public int Join(HashSet<int> structured)
        {
            try
            {
                int mapped = _surfaces.Count(structured.Contains);
                if (mapped == 0 || !TryJoin()) return 0;
                structured.Add(_parent);
                return mapped;
            }
            finally
            {
                Tuple<int, int>[] faces = _surfaces.Select(id => Tuple.Create(2, id)).ToArray();
                Tuple<int, int>[] edges = _cuts.Values.Concat(_splitEdges.Values.SelectMany(split => split.Pieces))
                                                     .Select(id => Tuple.Create(1, id)).ToArray();
                Gmsh.Model.Mesh.Clear(faces);
                Gmsh.Model.RemoveEntities(faces, false);
                Gmsh.Model.Mesh.Clear(edges);
                Gmsh.Model.RemoveEntities(edges, false);
                if (_cutPoints.Count > 0)
                {
                    Tuple<int, int>[] points = _cutPoints.Select(id => Tuple.Create(0, id)).ToArray();
                    Gmsh.Model.Mesh.Clear(points);
                    Gmsh.Model.RemoveEntities(points, false);
                }
                structured.ExceptWith(_surfaces);
            }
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
        private bool TryJoin()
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
                if (types.Length != 1 || types[0] != (int)GmshElementType.LinearQuadrilateral ||
                    nodes[0].Length == 0) return false;
                for (int k = 0; k < nodes[0].Length; k += 4)
                {
                    int[] cell = new int[4];
                    for (int j = 0; j < 4; j++) cell[j] = ids[nodes[0][k + j]];
                    for (int j = 0; j < 4; j++)
                    {
                        Tuple<int, int> key = Edge(cell[j], cell[(j + 1) % 4]);
                        incidence.TryGetValue(key, out int count);
                        incidence[key] = count + 1;
                    }
                    cells.Add(cell);
                }
            }
            if (incidence.Values.Any(n => n != 2) || xyz.Contains(null)) return false;
            Gmsh.Model.GetParametrization(2, _parent, xyz.SelectMany(p => p).ToArray(), out double[] parameters);
            if (parameters.Length != 2 * xyz.Count) return false;
            double[][] uv = new double[xyz.Count][];
            for (int k = 0; k < xyz.Count; k++) uv[k] = new double[] { parameters[2 * k], parameters[2 * k + 1] };
            var directed = new HashSet<(int, int)>();
            foreach (int[] cell in cells)
            {
                if (QuadSmoothing.GetScaledJacobian(uv, cell, 0, 1) < 0) Array.Reverse(cell);
                for (int k = 0; k < 4; k++)
                {
                    if (!(QuadSmoothing.GetScaledJacobian(uv, cell, k, 1) >= 0.20) ||
                        !directed.Add((cell[k], cell[(k + 1) % 4]))) return false;
                }
            }
            // Rebuild congested fillets while the original edge loops are still known. The shared
            // stations can now relax together, leaving their connectivity and the CAD boundary intact.
            int[][] quads = cells.ToArray();
            if (!Sweep(ref uv, ref quads, boundary.Count)) return false;
            int[] free = Enumerable.Range(boundary.Count, uv.Length - boundary.Count).ToArray();
            double quality = QuadSmoothing.SmoothRegion(uv, quads, free, 1, 12, 0.70);
            if (!(quality >= 0.60)) return false;
            double[][] inner = uv.Skip(boundary.Count).ToArray();
            Gmsh.Model.GetValue(2, _parent, inner.SelectMany(point => point).ToArray(), out double[] coordinates);
            if (coordinates.Length != inner.Length * 3) return false;
            double[][] innerXyz = new double[inner.Length][];
            for (int i = 0; i < inner.Length; i++)
                innerXyz[i] = new double[] { coordinates[3 * i], coordinates[3 * i + 1], coordinates[3 * i + 2] };
            if (!GetBoundaryTransfers(boundaryElements, ids, xyz, out var transfers)) return false;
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
            TransferBoundary(transfers, boundary, xyz);
            Interfaces = paths.Select(path => (boundary[path.A], boundary[path.B], path.Count)).ToArray();
            if (windows.Count > 0) WindowInterfaces = windows.Select(i => Interfaces[i]).ToArray();
            foreach (var pair in projected) _projected.Add((boundary[pair.A], boundary[pair.B]));
            GmshThreeBlockMesher.ReplaceSurfaceElements(_parent, boundary.ToArray(), quads, inner, innerXyz, reverse, true);
            return true;
        }
        private bool GetBoundaryTransfers(Dictionary<int, IntPtr[]> boundaryElements, Dictionary<IntPtr, int> ids,
                                          List<double[]> xyz,
                                          out List<(int Edge, int[] Nodes, double[] Parameters)> transfers)
        {
            transfers = new List<(int, int[], double[])>();
            foreach (var entry in _splitEdges)
            {
                var split = entry.Value;
                IntPtr[] elements = split.Pieces.SelectMany(id => boundaryElements[id]).ToArray();
                IntPtr[] tags = elements.Distinct().ToArray();
                if (tags.Length < 3 || elements.Length != 2 * (tags.Length - 1)) return false;
                int[] nodes = tags.Select(tag => ids[tag]).ToArray();
                double[] coordinates = nodes.SelectMany(n => xyz[n]).ToArray();
                Gmsh.Model.GetParametrization(1, entry.Key, coordinates, out double[] parameters);
                if (parameters.Length != nodes.Length || parameters.Any(t => double.IsInfinity(t) || double.IsNaN(t))) return false;
                IntPtr[] ends = new IntPtr[2];
                for (int k = 0; k < ends.Length; k++)
                {
                    Gmsh.Model.Mesh.GetNodes(out IntPtr[] pointNodes, out _, 0, split.Endpoints[k], false, false);
                    if (pointNodes.Length != 1) return false;
                    ends[k] = pointNodes[0];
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
                transfers.Add((entry.Key, nodes, parameters));
            }
            return true;
        }
        private void TransferBoundary(List<(int Edge, int[] Nodes, double[] Parameters)> transfers,
                                      List<IntPtr> boundary, List<double[]> xyz)
        {
            if (transfers.Count == 0) return;
            // Keep the original CAD vertices and give the copied stations and line elements to the original curves.
            Gmsh.Model.Mesh.GetMaxNodeTag(out IntPtr maxNode);
            Gmsh.Model.Mesh.GetMaxElementTag(out IntPtr maxElement);
            long nodeTag = maxNode.ToInt64();
            long elementTag = maxElement.ToInt64();
            Gmsh.Model.Mesh.Clear(new[] { Tuple.Create(2, _parent) });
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
