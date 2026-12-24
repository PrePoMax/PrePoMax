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
    internal partial class GmshPatchRegions
    {
        // Variables                                                                                                    
        private const int NumOfLengthSamples = 400;
        private const double MirrorSplitTolerance = 0.02;
        private Dictionary<int, int[]> _splitStations = new Dictionary<int, int[]>();


        // Properties                                                                                                   
        public IEnumerable<int> OwnEdgeIds
        {
            get { return _cuts.Values.Concat(_splitEdges.Values.SelectMany(split => split.Pieces)); }
        }
        /// <summary>
        /// The split edges another face shares, whose nodes the pieces take over.
        /// </summary>
        public IEnumerable<int> SharedEdgeIds { get { return _sharedEdges; } }
        public IEnumerable<SubmapFace> MappedRegions { get { return _children.Where(child => child.EdgeDirections != null); } }
        public IEnumerable<SubmapFace> FreeRegions { get { return _children.Where(child => child.EdgeDirections == null); } }


        // Methods                                                                                                      
        /// <summary>
        /// The numbers of elements for the cuts and the pieces of the split edges at the pitch of the edges around the face.
        /// </summary>
        public Dictionary<int, int> GetPartialTargets(int[] rim, Dictionary<int, int> counts, Func<int, double> length)
        {
            Dictionary<int, int> targets = new Dictionary<int, int>();
            foreach (var split in _splitEdges)
            {
                double total = split.Value.Pieces.Sum(length);
                foreach (int id in split.Value.Pieces)
                    targets[id] = Math.Max(1, (int)Math.Round(counts[split.Key] * length(id) / total));
            }
            double pitch = rim.Sum(length) / rim.Sum(id => counts[id]);
            foreach (int id in _cuts.Values) targets[id] = Math.Max(1, (int)Math.Round(length(id) / pitch));
            return targets;
        }
        /// <summary>
        /// Takes the lattice from a region, which is then meshed freely beside the others.
        /// </summary>
        public void Release(SubmapFace region)
        {
            _children[_children.IndexOf(region)] = GetWithoutLattice(region);
        }
        private static SubmapFace GetWithoutLattice(SubmapFace region)
        {
            return new SubmapFace(region.FaceId, region.VertexNodeIds, region.EdgeIds, null, region.VertexAnglesDeg, null,
                                  region.Holes) { Stations = region.Stations };
        }
        /// <summary>
        /// Takes the lattice from the given regions of the face as from those of this layout (Release).
        /// </summary>
        public void ReleaseSame(SubmapFace[] regions)
        {
            for (int i = 0; i < regions.Length; i++)
                if (_children[i].EdgeDirections == null) regions[i] = GetWithoutLattice(regions[i]);
        }
        /// <summary>
        /// Joins the triangles the free regions kept, each region for itself, over the cuts between them (QuadCleanup).
        /// </summary>
        private static void JoinTriangles(ref double[][] uv, ref int[][] cells, int fixedCount)
        {
            int numOfTriangles = cells.Count(cell => cell.Length == 3);
            if (numOfTriangles < 2) return;
            QuadCleanupResult result = QuadCleanup.Clean(uv, cells, Enumerable.Range(0, uv.Length)
                                                                              .Select(node => node < fixedCount).ToArray());
            if (result.NumberOfTriangles >= numOfTriangles || result.NumberOfFoldedElements > 0) return;
            int[] nodes = Enumerable.Range(0, result.Points.Length).Where(node => node < fixedCount || result.IsNodeUsed[node])
                                    .ToArray();
            Dictionary<int, int> index = Enumerable.Range(0, nodes.Length).ToDictionary(k => nodes[k], k => k);
            uv = nodes.Select(node => result.Points[node]).ToArray();
            cells = result.Elements.Select(cell => cell.Select(node => index[node]).ToArray()).ToArray();
        }
        /// <summary>
        /// Moves the stations on the edges the mirror planes split to the points of those splits, which the cuts along a
        /// mirror line end at but for the chords they were planned on. An edge the cuts split elsewhere is left as it is.
        /// </summary>
        private static void SnapToMirrorSplits(SubmapFace[] regions, Dictionary<int, double[]> stations,
                                               GmshMirrorSplits mirrorSplits)
        {
            Dictionary<int, HashSet<int>> edgeIdStations = new Dictionary<int, HashSet<int>>();
            foreach (SubmapFace loop in regions.SelectMany(region => region.Loops))
            {
                for (int i = 0; i < loop.EdgeIds.Length; i++)
                {
                    if (!mirrorSplits.IsSplit(loop.EdgeIds[i])) continue;
                    if (!edgeIdStations.TryGetValue(loop.EdgeIds[i], out HashSet<int> ids))
                        edgeIdStations.Add(loop.EdgeIds[i], ids = new HashSet<int>());
                    ids.UnionWith(new int[] { loop.VertexNodeIds[i], loop.VertexNodeIds[(i + 1) % loop.EdgeIds.Length] }
                                      .Where(stations.ContainsKey));
                }
            }
            foreach (var entry in edgeIdStations.Where(entry => entry.Value.Count > 0))
            {
                double[][] points = mirrorSplits.GetSplitPoints(entry.Key);
                if (points.Length != entry.Value.Count) continue;
                Gmsh.Model.OCC.GetMass(1, entry.Key, out double length);
                foreach (int station in entry.Value)
                {
                    double[] point = points.OrderBy(p => GetDistance(p, stations[station])).First();
                    if (GetDistance(point, stations[station]) > MirrorSplitTolerance * length) continue;
                    stations[station] = point;
                }
            }
        }
        private static double GetDistance(double[] a, double[] b)
        {
            return Math.Sqrt(a.Zip(b, (x, y) => (x - y) * (x - y)).Sum());
        }
        /// <summary>
        /// Asks for the counts of the pieces the mirror planes split an edge into on its pieces between the cuts.
        /// </summary>
        public void AddMirrorRows(GmshMirrorSplits mirrorSplits, MirrorCountRows rows)
        {
            foreach (var split in _splitEdges.Where(split => mirrorSplits.IsSplit(split.Key)))
            {
                int[] pieces = split.Value.Pieces;
                int[] mirrorPieces = mirrorSplits.GetPieceIds(split.Key);
                if (mirrorPieces.Length != pieces.Length) continue;
                Gmsh.Model.GetParametrizationBounds(1, split.Key, out double[] min, out _);
                Gmsh.Model.GetValue(1, split.Key, min, out double[] start);
                Gmsh.Model.GetValue(0, split.Value.Endpoints[0], new double[0], out double[] first);
                Gmsh.Model.GetValue(0, split.Value.Endpoints[1], new double[0], out double[] last);
                if (GetDistance(start, last) < GetDistance(start, first)) mirrorPieces = mirrorPieces.Reverse().ToArray();
                for (int i = 0; i < pieces.Length; i++)
                    rows.EqualSides.Add(new int[][] { new int[] { mirrorPieces[i] }, new int[] { pieces[i] } });
            }
        }
        /// <summary>
        /// Moves the stations inside the shared edges to the nodes the counts put there, so that the pieces divide the
        /// edge as the other face does.
        /// </summary>
        public bool MoveStations(SubmapFace[] regions, Dictionary<int, int> counts)
        {
            Dictionary<int, double[]> moved = new Dictionary<int, double[]>();
            foreach (int edge in _sharedEdges)
            {
                int[] pieces = _splitEdges[edge].Pieces;
                double total = pieces.Sum(id => counts[id]);
                int sum = 0;
                for (int i = 0; i < pieces.Length - 1; i++)
                {
                    sum += counts[pieces[i]];
                    moved[_splitStations[edge][i]] = GetPointAt(edge, sum / total);
                }
            }
            foreach (SubmapFace region in regions)
                region.Stations = region.Stations.ToDictionary(station => station.Key, station =>
                    moved.TryGetValue(station.Key, out double[] point) ? point : station.Value);
            return moved.Count > 0;
        }
        private static double[] GetPointAt(int edge, double share)
        {
            Gmsh.Model.GetParametrizationBounds(1, edge, out double[] min, out double[] max);
            double[] parameters = Enumerable.Range(0, NumOfLengthSamples + 1)
                                            .Select(k => min[0] + (max[0] - min[0]) * k / NumOfLengthSamples).ToArray();
            Gmsh.Model.GetValue(1, edge, parameters, out double[] xyz);
            double[] lengths = new double[parameters.Length];
            for (int k = 1; k < lengths.Length; k++)
                lengths[k] = lengths[k - 1] + Math.Sqrt(Enumerable.Range(0, 3).Sum(j => Math.Pow(xyz[3 * k + j] - xyz[3 * k + j - 3], 2)));
            double target = share * lengths[NumOfLengthSamples];
            int i = 1;
            while (i < NumOfLengthSamples && lengths[i] < target) i++;
            double t = (target - lengths[i - 1]) / (lengths[i] - lengths[i - 1]);
            Gmsh.Model.GetValue(1, edge, new[] { parameters[i - 1] + t * (parameters[i] - parameters[i - 1]) }, out double[] point);
            return point;
        }
    }
}
