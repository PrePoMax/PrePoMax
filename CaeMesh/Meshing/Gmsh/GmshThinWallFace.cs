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
    /// <summary>
    /// The nodes on the two sides of the walls of a flat face that are thinner than an element. One element spans such a
    /// wall, so its shape is that of the nodes on the two sides: they are paired where each is the nearest to face the
    /// other, by their distance along the middle of the wall. A wall is thin where the distance across it is below
    /// MaxGapFactor of the spacing of the nodes, and a node with two others as near to face it has no pair. With a mesh
    /// laid on the nodes its lines across the walls make the pairs: where the two sides have different numbers of nodes, the
    /// mesh tells which of them it joins.
    /// </summary>
    internal class GmshThinWallFace
    {
        // Variables                                                                                                    
        private const double MaxGapFactor = 1;
        private const double MaxOffsetFactor = 0.75;
        private const double MaxOpposedCosine = -0.5;
        private const double TieTolerance = 1E-6;
        private const double EndTangentFraction = 1E-3;
        //
        private readonly int _surfaceId;
        private readonly int[] _edgeIds;
        private readonly GmshShellSpacingEdge[] _edges;
        private readonly Dictionary<IntPtr, List<(GmshShellSpacingEdge Edge, int Index)>> _tagNodes;
        private readonly List<(GmshShellSpacingNode First, GmshShellSpacingNode Second)> _pairs;
        private double[] _normal;
        private double _maxLean;


        // Properties                                                                                                   
        public int SurfaceId { get { return _surfaceId; } }
        public int[] EdgeIds { get { return _edgeIds; } }
        public List<(GmshShellSpacingNode First, GmshShellSpacingNode Second)> Pairs { get { return _pairs; } }
        /// <summary>
        /// The largest offset along the wall of the two nodes of a pair, by the distance across the wall.
        /// </summary>
        public double MaxLean { get { return _maxLean; } }


        // Constructors                                                                                                 
        private GmshThinWallFace(int surfaceId, int[] edgeIds, GmshShellSpacingEdge[] edges)
        {
            _surfaceId = surfaceId;
            _edgeIds = edgeIds;
            _edges = edges;
            _pairs = new List<(GmshShellSpacingNode First, GmshShellSpacingNode Second)>();
            _tagNodes = new Dictionary<IntPtr, List<(GmshShellSpacingEdge Edge, int Index)>>();
        }


        // Methods                                                                                                      
        /// <summary>
        /// The face with the pairs of its nodes as they lie, when it is flat and its edges are meshed; null for another face
        /// and for one without pairs.
        /// </summary>
        public static GmshThinWallFace Create(int surfaceId, Func<int, GmshShellSpacingEdge> getEdge)
        {
            Gmsh.Model.GetAdjacencies(2, surfaceId, out _, out int[] edgeIds);
            if (edgeIds.Length < 2 || edgeIds.Distinct().Count() != edgeIds.Length ||
                !GmshQuadSurface.IsPlane(surfaceId)) return null;
            GmshShellSpacingEdge[] edges = edgeIds.Select(getEdge).ToArray();
            if (edges.Any(edge => edge == null)) return null;
            GmshThinWallFace face = new GmshThinWallFace(surfaceId, edgeIds, edges);
            face.Pair(null);
            return face._pairs.Count > 0 ? face : null;
        }
        /// <summary>
        /// Where the nodes lie along the edges of the face, as fractions of their lengths.
        /// </summary>
        public double[] GetPlaces()
        {
            return _edges.SelectMany(edge => Enumerable.Range(0, edge.NumOfNodes).Select(edge.GetFraction)).ToArray();
        }
        /// <summary>
        /// Pairs the nodes as they lie now, by the lines a mesh lays across the walls between them where there are any and
        /// by the nearest that face each other elsewhere.
        /// </summary>
        public void Pair(List<(IntPtr First, IntPtr Second)> crossings)
        {
            _pairs.Clear();
            _maxLean = 0;
            List<Station> stations = GetStations(_edges);
            if (stations == null) return;
            if (crossings != null) AddCrossings(stations, crossings);
            AddPairs(stations);
        }
        private void AddCrossings(List<Station> stations, List<(IntPtr First, IntPtr Second)> crossings)
        {
            if (_tagNodes.Count == 0)
            {
                foreach (GmshShellSpacingEdge edge in _edges)
                {
                    for (int k = 0; k < edge.NumOfNodes; k++)
                    {
                        IntPtr tag = edge.GetNodeTag(k);
                        if (!_tagNodes.TryGetValue(tag, out List<(GmshShellSpacingEdge Edge, int Index)> nodes))
                            _tagNodes.Add(tag, nodes = new List<(GmshShellSpacingEdge Edge, int Index)>());
                        nodes.Add((edge, k));
                    }
                }
            }
            Dictionary<(GmshShellSpacingEdge, int), Station> nodeStations = new Dictionary<(GmshShellSpacingEdge, int), Station>();
            foreach (Station station in stations) nodeStations[(station.Edge, station.Index)] = station;
            foreach (var crossing in crossings)
            {
                if (!_tagNodes.TryGetValue(crossing.First, out var firstNodes) ||
                    !_tagNodes.TryGetValue(crossing.Second, out var secondNodes)) continue;
                Station first = null;
                Station second = null;
                double smallest = double.MaxValue;
                foreach (Station a in firstNodes.Where(nodeStations.ContainsKey).Select(node => nodeStations[node]))
                {
                    foreach (Station b in secondNodes.Where(nodeStations.ContainsKey).Select(node => nodeStations[node]))
                    {
                        if (!TryGetOffset(a, b, double.MaxValue, out _, out double offset, out double gap) ||
                            gap > MaxGapFactor * (a.Spacing + b.Spacing) / 2 || Math.Abs(offset) >= smallest) continue;
                        first = a;
                        second = b;
                        smallest = Math.Abs(offset);
                    }
                }
                if (first != null) AddPair(first, second);
            }
        }
        private void AddPair(Station first, Station second)
        {
            first.IsPaired = second.IsPaired = true;
            if (!first.IsInside && !second.IsInside) return;
            TryGetOffset(first, second, double.MaxValue, out double[] along, out double offset, out double gap);
            _pairs.Add((first.GetNode(along), second.GetNode(along)));
            _maxLean = Math.Max(_maxLean, Math.Abs(offset) / gap);
        }
        private List<Station> GetStations(GmshShellSpacingEdge[] edges)
        {
            List<List<(GmshShellSpacingEdge Edge, bool Reversed)>> loops = GetLoops(edges);
            if (loops == null) return null;
            double[][] areas = loops.Select(GetLoopArea).ToArray();
            double[] sizes = areas.Select(area => Math.Sqrt(Dot(area, area))).ToArray();
            int outer = Array.IndexOf(sizes, sizes.Max());
            if (!(sizes[outer] > 0)) return null;
            _normal = areas[outer].Select(value => value / sizes[outer]).ToArray();
            //
            List<Station> stations = new List<Station>();
            for (int l = 0; l < loops.Count; l++)
            {
                bool turned = l != outer && Dot(areas[l], _normal) > 0;
                foreach (var entry in loops[l]) AddStations(entry.Edge, entry.Reversed != turned, stations);
            }
            return stations;
        }
        /// <summary>
        /// The loops of the face, each an ordered list of its edges; null when more than two edges meet at a vertex.
        /// </summary>
        private static List<List<(GmshShellSpacingEdge Edge, bool Reversed)>> GetLoops(GmshShellSpacingEdge[] edges)
        {
            Dictionary<int, List<GmshShellSpacingEdge>> vertexEdges = new Dictionary<int, List<GmshShellSpacingEdge>>();
            foreach (GmshShellSpacingEdge edge in edges)
            {
                foreach (int vertexId in new int[] { edge.StartVertexId, edge.EndVertexId })
                {
                    if (!vertexEdges.TryGetValue(vertexId, out List<GmshShellSpacingEdge> neighbours))
                        vertexEdges.Add(vertexId, neighbours = new List<GmshShellSpacingEdge>());
                    neighbours.Add(edge);
                }
            }
            if (vertexEdges.Values.Any(neighbours => neighbours.Count != 2)) return null;
            //
            var loops = new List<List<(GmshShellSpacingEdge Edge, bool Reversed)>>();
            HashSet<GmshShellSpacingEdge> visited = new HashSet<GmshShellSpacingEdge>();
            foreach (GmshShellSpacingEdge first in edges)
            {
                if (visited.Contains(first)) continue;
                var loop = new List<(GmshShellSpacingEdge Edge, bool Reversed)>();
                GmshShellSpacingEdge edge = first;
                int vertexId = first.StartVertexId;
                while (edge != null && visited.Add(edge))
                {
                    bool reversed = vertexId != edge.StartVertexId;
                    loop.Add((edge, reversed));
                    vertexId = reversed ? edge.StartVertexId : edge.EndVertexId;
                    edge = vertexEdges[vertexId].FirstOrDefault(next => !visited.Contains(next));
                }
                loops.Add(loop);
            }
            return loops;
        }
        private static double[] GetLoopArea(List<(GmshShellSpacingEdge Edge, bool Reversed)> loop)
        {
            List<double[]> points = new List<double[]>();
            foreach (var entry in loop)
            {
                int last = entry.Edge.NumOfNodes - 1;
                for (int k = 0; k < last; k++) points.Add(entry.Edge.GetPoint(entry.Reversed ? last - k : k));
                // Two nodes of a closed edge, or two edges of one element each, enclose nothing
                if (last < 3) points.Add(entry.Edge.EvaluatePoint(entry.Reversed ? 0.5 / last : 1 - 0.5 / last));
            }
            double[] area = new double[3];
            for (int k = 1; k < points.Count - 1; k++)
            {
                double[] cross = Cross(Subtract(points[k], points[0]), Subtract(points[k + 1], points[0]));
                for (int c = 0; c < 3; c++) area[c] += cross[c];
            }
            return area;
        }
        private void AddStations(GmshShellSpacingEdge edge, bool reversed, List<Station> stations)
        {
            int last = edge.NumOfNodes - 1;
            double[][] points = new double[last + 1][];
            for (int k = 0; k <= last; k++) points[k] = edge.GetPoint(k);
            for (int k = 0; k <= last; k++)
            {
                double[] tangent;
                if (k == 0) tangent = Subtract(edge.EvaluatePoint(EndTangentFraction), points[0]);
                else if (k == last) tangent = Subtract(points[last], edge.EvaluatePoint(1 - EndTangentFraction));
                else tangent = Subtract(points[k + 1], points[k - 1]);
                double length = Math.Sqrt(Dot(tangent, tangent));
                if (!(length > 0)) continue;
                double before = k > 0 ? GetDistance(points[k - 1], points[k]) : GetDistance(points[0], points[1]);
                double after = k < last ? GetDistance(points[k], points[k + 1]) : before;
                double sign = reversed ? -1 : 1;
                stations.Add(new Station
                {
                    Edge = edge,
                    Index = k,
                    Point = points[k],
                    Tangent = tangent.Select(value => sign * value / length).ToArray(),
                    Sign = sign,
                    Spacing = (before + after) / 2
                });
            }
        }
        private void AddPairs(List<Station> stations)
        {
            double maxSpacing = MaxGapFactor * stations.Max(station => station.Spacing);
            maxSpacing *= Math.Sqrt(1 + MaxOffsetFactor * MaxOffsetFactor / (MaxGapFactor * MaxGapFactor));
            Station[] sorted = stations.Where(station => !station.IsPaired).OrderBy(station => station.Point[0]).ToArray();
            for (int i = 0; i < sorted.Length; i++)
            {
                for (int j = i + 1; j < sorted.Length && sorted[j].Point[0] - sorted[i].Point[0] <= maxSpacing; j++)
                {
                    if (!TryGetOffset(sorted[i], sorted[j], MaxOffsetFactor, out _, out double offset, out _)) continue;
                    sorted[i].Offer(sorted[j], Math.Abs(offset));
                    sorted[j].Offer(sorted[i], Math.Abs(offset));
                }
            }
            foreach (Station first in stations)
            {
                Station second = first.Partner;
                if (second == null || first.IsPaired || second.IsPaired || first.IsTied || second.IsTied ||
                    !(second.Partner == first || second.Partner.IsAt(first))) continue;
                AddPair(first, second);
            }
        }
        /// <summary>
        /// Whether two nodes face each other across a thin wall, with the direction along the middle of the wall, the
        /// offset of the second node along it and the distance across.
        /// </summary>
        private bool TryGetOffset(Station first, Station second, double maxOffsetFactor, out double[] along,
                                  out double offset, out double gap)
        {
            along = null;
            offset = gap = 0;
            if (Dot(first.Tangent, second.Tangent) > MaxOpposedCosine) return false;
            double spacing = (first.Spacing + second.Spacing) / 2;
            double[] vector = Subtract(second.Point, first.Point);
            if (Dot(vector, Cross(_normal, first.Tangent)) <= 0 || Dot(vector, Cross(_normal, second.Tangent)) >= 0)
                return false;
            along = Subtract(first.Tangent, second.Tangent);
            double length = Math.Sqrt(Dot(along, along));
            for (int c = 0; c < 3; c++) along[c] /= length;
            offset = Dot(vector, along);
            gap = Dot(vector, Cross(_normal, along));
            return gap > 0 && gap <= MaxGapFactor * spacing && Math.Abs(offset) <= maxOffsetFactor * spacing;
        }
        private static double[] Subtract(double[] a, double[] b)
        {
            return new double[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };
        }
        private static double[] Cross(double[] a, double[] b)
        {
            return new double[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        }
        private static double Dot(double[] a, double[] b)
        {
            return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        }
        private static double GetDistance(double[] a, double[] b)
        {
            double[] vector = Subtract(a, b);
            return Math.Sqrt(Dot(vector, vector));
        }


        // Classes                                                                                                      
        /// <summary>
        /// A node of an edge, an end of the edge included, with the direction the loop runs in there and the nearest node
        /// that faces it.
        /// </summary>
        private class Station
        {
            // Variables                                                                                                
            private double _offset;
            public GmshShellSpacingEdge Edge;
            public int Index;
            public double[] Point;
            public double[] Tangent;
            public double Sign;
            public double Spacing;
            public Station Partner;
            public bool IsTied;
            public bool IsPaired;


            // Properties                                                                                               
            public bool IsInside { get { return Index > 0 && Index < Edge.NumOfNodes - 1; } }


            // Methods                                                                                                  
            public void Offer(Station station, double offset)
            {
                double tolerance = TieTolerance * Spacing;
                if (Partner != null && offset > _offset + tolerance) return;
                if (Partner != null && offset >= _offset - tolerance)
                {
                    IsTied |= !Partner.IsAt(station);
                    return;
                }
                Partner = station;
                IsTied = false;
                _offset = offset;
            }
            public bool IsAt(Station station)
            {
                return GetDistance(Point, station.Point) <= TieTolerance * Spacing;
            }
            public GmshShellSpacingNode GetNode(double[] along)
            {
                double scale = Sign * Edge.Length * Dot(Tangent, along);
                return new GmshShellSpacingNode(Edge, Index, Dot(Point, along) - scale * Edge.GetFraction(Index), scale);
            }
        }
    }
}
