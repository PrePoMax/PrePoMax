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
        private const double MinHeldCountShare = 0.75;


        // Methods                                                                                                      
        /// <summary>
        /// Splits a face whose edges are meshed into its regions on the nodes these have: the cuts end at the nodes nearest to
        /// their planned ends that let the numbers of elements of the regions agree, or at those the solved numbers of the
        /// pieces and the cuts give, and a region they leave no lattice is meshed freely with its free neighbours. The cuts
        /// are meshed, the regions are not. Null when no region keeps a lattice.
        /// </summary>
        public static GmshPatchRegions CreateOnNodes(int surfaceId, ref SubmapFace[] regions, GmshMirrorSplits mirrorSplits,
                                                     Func<SubmapFace, List<SubmapSeparation>> getRoomRows,
                                                     Func<int[], bool> isRectangular, int[] solvedCounts)
        {
            while (true)
            {
                GmshPatchRegions group = Create(surfaceId, regions, new List<SubmapFace>(), id => true, mirrorSplits);
                if (group == null) return null;
                Dictionary<int, int> counts;
                SubmapFace[] placed;
                try
                {
                    Gmsh.Model.OCC.Synchronize();
                    counts = group.BalanceRegions(getRoomRows, isRectangular, true, solvedCounts, out _, out _);
                    if (counts == null) return null;
                    if (group.MergeReleased(ref regions))
                    {
                        solvedCounts = null;
                        continue;
                    }
                    placed = group.PlaceStations(regions, counts);
                }
                finally
                {
                    group.Remove();
                }
                GmshPatchRegions moved = Create(surfaceId, placed, new List<SubmapFace>(), id => true);
                if (moved == null) return null;
                Gmsh.Model.OCC.Synchronize();
                moved.MeshCurves(group.OwnEdgeIds.Zip(moved.OwnEdgeIds, (before, after) => (Before: before, After: after))
                                                 .ToDictionary(pair => pair.After, pair => counts[pair.Before]));
                return moved;
            }
        }
        /// <summary>
        /// Takes the lattice from the regions this layout has released, and those given, and joins the free ones beside one
        /// another (MergeFreeRegions). Returns whether any were joined.
        /// </summary>
        public bool MergeReleased(ref SubmapFace[] regions, HashSet<int> refusedSurfaceIds = null)
        {
            foreach (SubmapFace region in MappedRegions.Where(region => refusedSurfaceIds != null &&
                                                                        refusedSurfaceIds.Contains(region.FaceId)).ToArray())
                Release(region);
            regions = (SubmapFace[])regions.Clone();
            ReleaseSame(regions);
            int numOfRegions = regions.Length;
            regions = MergeFreeRegions(regions);
            return regions.Length < numOfRegions;
        }
        /// <summary>
        /// Joins the free regions that share a single cut: it steers neither of them, and its nodes bind both.
        /// </summary>
        public static SubmapFace[] MergeFreeRegions(SubmapFace[] regions)
        {
            List<SubmapFace> merged = regions.ToList();
            for (int a = 0; a < merged.Count; a++)
            {
                for (int b = a + 1; b < merged.Count; b++)
                {
                    if (merged[a].EdgeDirections != null || merged[b].EdgeDirections != null) continue;
                    SubmapFace region = Merge(merged[a], merged[b]);
                    if (region == null) continue;
                    merged.RemoveAt(b);
                    merged[a] = region;
                    HashSet<int> others = new HashSet<int>(merged.Where(other => other != region).SelectMany(other => other.Loops)
                                                                 .SelectMany(loop => loop.VertexNodeIds));
                    merged[a] = JoinPieces(region, others);
                    // The joined region may now share a single cut with one that was passed
                    b = a;
                }
            }
            return merged.ToArray();
        }
        private static SubmapFace Merge(SubmapFace a, SubmapFace b)
        {
            List<(int A, int B)> shared = new List<(int, int)>();
            int numOfShared = 0;
            foreach (SubmapFace loopA in a.Loops)
            {
                foreach (SubmapFace loopB in b.Loops)
                {
                    for (int i = 0; i < loopA.EdgeIds.Length; i++)
                    {
                        for (int j = 0; j < loopB.EdgeIds.Length; j++)
                        {
                            if (loopA.EdgeIds[i] != PatchNeckPartition.Cut || loopB.EdgeIds[j] != PatchNeckPartition.Cut) continue;
                            int startA = loopA.VertexNodeIds[i];
                            int endA = loopA.VertexNodeIds[(i + 1) % loopA.EdgeIds.Length];
                            int startB = loopB.VertexNodeIds[j];
                            int endB = loopB.VertexNodeIds[(j + 1) % loopB.EdgeIds.Length];
                            if (!Edge(startA, endA).Equals(Edge(startB, endB))) continue;
                            numOfShared++;
                            if (startA == endB && loopA == a.Loops[0] && loopB == b.Loops[0]) shared.Add((i, j));
                        }
                    }
                }
            }
            if (numOfShared != 1 || shared.Count != 1 || a.VertexAnglesDeg == null || b.VertexAnglesDeg == null) return null;
            // Both loops from the end of the cut on, the edge along it last
            int[] orderA = Enumerable.Range(1, a.EdgeIds.Length).Select(k => (shared[0].A + k) % a.EdgeIds.Length).ToArray();
            int[] orderB = Enumerable.Range(1, b.EdgeIds.Length).Select(k => (shared[0].B + k) % b.EdgeIds.Length).ToArray();
            int[] keptA = orderA.Take(orderA.Length - 1).ToArray();
            int[] keptB = orderB.Take(orderB.Length - 1).ToArray();
            double[] angles = keptA.Select(k => a.VertexAnglesDeg[k]).Concat(keptB.Select(k => b.VertexAnglesDeg[k])).ToArray();
            angles[0] += b.VertexAnglesDeg[orderB[orderB.Length - 1]];
            angles[keptA.Length] += a.VertexAnglesDeg[orderA[orderA.Length - 1]];
            Dictionary<int, double[]> stations = new Dictionary<int, double[]>();
            foreach (var station in new[] { a, b }.Where(region => region.Stations != null).SelectMany(region => region.Stations))
                stations[station.Key] = station.Value;
            int[] vertexNodeIds = keptA.Select(k => a.VertexNodeIds[k]).Concat(keptB.Select(k => b.VertexNodeIds[k])).ToArray();
            int[] edgeIds = keptA.Select(k => a.EdgeIds[k]).Concat(keptB.Select(k => b.EdgeIds[k])).ToArray();
            SubmapFace[] holes = (a.Holes ?? new SubmapFace[0]).Concat(b.Holes ?? new SubmapFace[0]).ToArray();
            return new SubmapFace(a.FaceId, vertexNodeIds, edgeIds, null, angles, null, holes) { Stations = stations };
        }
        // The region without the stations no cut ends at any more, the pieces of the edge beside each of them joined
        private static SubmapFace JoinPieces(SubmapFace region, HashSet<int> otherVertexIds)
        {
            List<int> vertices = region.VertexNodeIds.ToList();
            List<int> edges = region.EdgeIds.ToList();
            List<double> angles = region.VertexAnglesDeg.ToList();
            for (int k = vertices.Count - 1; k >= 0 && vertices.Count > 2; k--)
            {
                int previous = (k + vertices.Count - 1) % vertices.Count;
                if (vertices[k] >= 0 || otherVertexIds.Contains(vertices[k]) || edges[k] == PatchNeckPartition.Cut ||
                    edges[previous] != edges[k]) continue;
                vertices.RemoveAt(k);
                edges.RemoveAt(k);
                angles.RemoveAt(k);
            }
            return new SubmapFace(region.FaceId, vertices.ToArray(), edges.ToArray(), null, angles.ToArray(), null, region.Holes)
            {
                Stations = region.Stations.Where(station => vertices.Contains(station.Key) || otherVertexIds.Contains(station.Key))
                                          .ToDictionary(station => station.Key, station => station.Value)
            };
        }
        /// <summary>
        /// Adds what the regions planned for a face ask of the numbers of elements of its edges to the problem, at the
        /// preferred tier: the cuts and the pieces of the split edges join it under ids from the given one down, which is
        /// moved past them, with the numbers they aim at. The regions that keep no lattice are joined where they lie beside
        /// one another. Returns the ids, null when no region keeps a lattice.
        /// </summary>
        public static int[] AddCountRows(IntervalProblem problem, string name, int surfaceId, ref SubmapFace[] regions,
                                         GmshMirrorSplits mirrorSplits, Func<SubmapFace, List<SubmapSeparation>> getRoomRows,
                                         Func<int[], bool> isRectangular, Dictionary<int, int> pieceTargets, ref int nextId)
        {
            regions = MergeFreeRegions(regions);
            GmshPatchRegions group;
            Dictionary<int, int> targets;
            Dictionary<int, int> minimums;
            while (true)
            {
                group = Create(surfaceId, regions, new List<SubmapFace>(), id => true, mirrorSplits);
                if (group == null) return null;
                Gmsh.Model.OCC.Synchronize();
                bool isBalanced = group.BalanceRegions(getRoomRows, isRectangular, false, null, out targets, out minimums) != null;
                if (isBalanced && !group.MergeReleased(ref regions)) break;
                group.Remove();
                Gmsh.Model.OCC.Synchronize();
                if (!isBalanced) return null;
            }
            try
            {
                int[] ownIds = group.OwnEdgeIds.ToArray();
                int[] ids = new int[ownIds.Length];
                Dictionary<int, int> variables = new Dictionary<int, int>();
                for (int k = 0; k < ids.Length; k++)
                {
                    ids[k] = nextId--;
                    variables.Add(ownIds[k], ids[k]);
                    pieceTargets[ids[k]] = targets[ownIds[k]];
                    problem.AddEdge(ids[k]);
                    problem.SetMinimum(ids[k], minimums.TryGetValue(ownIds[k], out int minimum) ? minimum : 1);
                }
                int[] Variables(IEnumerable<int> edges)
                {
                    return edges.Select(id => variables.TryGetValue(id, out int variable) ? variable : id).ToArray();
                }
                foreach (var split in group._splitEdges)
                    problem.AddEqualSums(name + " pieces of Edge " + split.Key, IntervalRowTierEnum.Structured,
                                         new[] { split.Key }, Variables(split.Value.Pieces), surfaceId);
                SubmapFace[] mapped = group.MappedRegions.ToArray();
                group.GetRows(mapped, getRoomRows, isRectangular, out var pairRegion, out var separationRegion, out var multiples);
                foreach (var pair in pairRegion.Keys)
                    problem.AddEqualSums(name + " sides", IntervalRowTierEnum.Preferred, Variables(pair.SideA),
                                         Variables(pair.SideB), surfaceId, pair.Offset);
                foreach (var separation in separationRegion.Keys)
                    problem.AddAtLeastDifference(name + " room", IntervalRowTierEnum.Preferred,
                                                 Variables(separation.TowardsEdgeIds), Variables(separation.BackEdgeIds),
                                                 separation.Bound, surfaceId);
                foreach (var entry in multiples.Where(entry => entry.Value > 1))
                    problem.AddEvenSum(name + " multiple", IntervalRowTierEnum.Preferred, Variables(new[] { entry.Key }),
                                       entry.Value);
                foreach (SubmapFace region in group.FreeRegions)
                    problem.AddEvenSum(name + " free region", IntervalRowTierEnum.Preferred, Variables(region.AllEdgeIds));
                return ids;
            }
            finally
            {
                group.Remove();
                Gmsh.Model.OCC.Synchronize();
            }
        }
        /// <summary>
        /// The numbers of elements for the cuts and the pieces of the split edges with which every region that keeps its
        /// lattice can be laid, the numbers of the edges of the face held or left to move with them. Null when there are none.
        /// </summary>
        private Dictionary<int, int> BalanceRegions(Func<SubmapFace, List<SubmapSeparation>> getRoomRows,
                                                    Func<int[], bool> isRectangular, bool onNodes, int[] solvedCounts,
                                                    out Dictionary<int, int> targets, out Dictionary<int, int> minimums)
        {
            minimums = null;
            Gmsh.Model.GetBoundary(new[] { Tuple.Create(2, _parent) }, out Tuple<int, int>[] boundary, false, false, false);
            int[] rim = boundary.Select(tag => tag.Item2).ToArray();
            HashSet<int> rimIds = new HashSet<int>(rim);
            Dictionary<int, int> rimCounts = rim.Distinct().ToDictionary(id => id, SweepWallTopology.GetElementCount);
            Func<int, double> length = id => { Gmsh.Model.OCC.GetMass(1, id, out double mass); return mass; };
            Dictionary<int, int> goals = new Dictionary<int, int>(rimCounts);
            targets = goals;
            foreach (var target in GetPartialTargets(rim, rimCounts, length)) targets[target.Key] = target.Value;
            int[] ownIds = OwnEdgeIds.ToArray();
            Dictionary<int, int> solved = null;
            if (solvedCounts != null && solvedCounts.Length == ownIds.Length)
            {
                solved = Enumerable.Range(0, ownIds.Length).ToDictionary(k => ownIds[k], k => solvedCounts[k]);
                if (_splitEdges.Any(split => split.Value.Pieces.Sum(id => solved[id]) != rimCounts[split.Key])) solved = null;
                else foreach (var entry in solved) targets[entry.Key] = entry.Value;
            }
            foreach (var split in _splitEdges.Where(split => onNodes && solved == null))
            {
                int[] indices = GetNearestNodes(split.Key);
                if (indices == null) return null;
                for (int i = 0; i <= indices.Length; i++)
                    targets[split.Value.Pieces[i]] = (i < indices.Length ? indices[i] : rimCounts[split.Key]) -
                                                     (i > 0 ? indices[i - 1] : 0);
            }
            Dictionary<int, int> least = _cuts.Values.ToDictionary(id => id, id =>
                Math.Max(1, (int)Math.Ceiling(MinHeldCountShare * goals[id])));
            minimums = least;
            List<TransfiniteSidePair> splitPairs = _splitEdges.Select(split =>
                new TransfiniteSidePair(_parent, new[] { split.Key }, split.Value.Pieces)).ToList();
            foreach (SubmapFace region in MappedRegions)
                region.WithoutArcStrips = region.WithoutArcStrips || region.HasSearchedTurns ||
                                          region.GetBalancedArcStripRoundedEdgeIds()
                                                .Any(id => goals[id] < GmshAPI.MinRoundedStripCount);
            while (MappedRegions.Any())
            {
                SubmapFace[] mapped = MappedRegions.ToArray();
                int numOfMisses = Balance(mapped, out Dictionary<int, int> counts, out HashSet<SubmapFace> refused);
                if (numOfMisses == 0) return counts;
                SubmapFace[] strips = refused.Where(region => region.HasBalancedArcStrip).ToArray();
                foreach (SubmapFace region in strips) region.WithoutArcStrips = true;
                if (strips.Length > 0) continue;
                // The region without which the others come closest to agreeing is meshed freely, the smallest one of several
                Release(mapped.OrderBy(region => { Gmsh.Model.OCC.GetMass(2, region.FaceId, out double area); return area; })
                              .OrderBy(region => Balance(mapped.Where(other => other != region).ToArray(), out _, out _)).First());
            }
            return null;
            //
            // The number of the rows of the regions and the split edges that cannot be kept
            int Balance(SubmapFace[] mapped, out Dictionary<int, int> counts, out HashSet<SubmapFace> refused)
            {
                counts = new Dictionary<int, int>(goals);
                Dictionary<int, int> balanced = counts;
                List<TransfiniteSidePair> pairs = new List<TransfiniteSidePair>(splitPairs);
                GetRows(mapped, getRoomRows, isRectangular, out var pairRegion, out var separationRegion, out var multiples);
                pairs.AddRange(pairRegion.Keys);
                List<TransfiniteSidePair> unbalanced = TransfiniteEdgeCountBalancer.Balance(
                    counts, goals, onNodes ? rimIds : new HashSet<int>(), pairs, new List<TransfiniteSideTriple>(),
                    separationRegion.Keys.ToList(), out _, out List<SubmapSeparation> unbalancedSeparations,
                    edgeIdMultiples: multiples,
                    evenSides: _children.Where(region => !mapped.Contains(region)).Select(region => region.AllEdgeIds.ToArray())
                                        .ToList(),
                    minimumCounts: least);
                refused = new HashSet<SubmapFace>(unbalanced.Where(pairRegion.ContainsKey).Select(pair => pairRegion[pair]));
                refused.UnionWith(unbalancedSeparations.Select(separation => separationRegion[separation]));
                refused.UnionWith(mapped.Where(region => !ValidDivisions(region, balanced)));
                return refused.Count + unbalanced.Count(pair => !pairRegion.ContainsKey(pair));
            }
        }
        /// <summary>
        /// The regions that share a cut with the given one.
        /// </summary>
        public int[] GetNeighbours(int regionId)
        {
            HashSet<int> cuts = new HashSet<int>(_children.Single(region => region.FaceId == regionId).AllEdgeIds
                                                          .Intersect(_cuts.Values));
            return _children.Where(region => region.FaceId != regionId && region.AllEdgeIds.Any(cuts.Contains))
                            .Select(region => region.FaceId).ToArray();
        }
        // The rows the lattices of the regions ask for, each with its region, and the multiples of the edges
        private void GetRows(SubmapFace[] mapped, Func<SubmapFace, List<SubmapSeparation>> getRoomRows,
                             Func<int[], bool> isRectangular, out Dictionary<TransfiniteSidePair, SubmapFace> pairRegion,
                             out Dictionary<SubmapSeparation, SubmapFace> separationRegion, out Dictionary<int, int> multiples)
        {
            pairRegion = new Dictionary<TransfiniteSidePair, SubmapFace>();
            separationRegion = new Dictionary<SubmapSeparation, SubmapFace>();
            multiples = new Dictionary<int, int>();
            foreach (SubmapFace region in mapped)
            {
                foreach (var pair in region.GetAllSidePairs()) pairRegion.Add(pair, region);
                double[] lengths = region.EdgeIds.Select(id => { Gmsh.Model.OCC.GetMass(1, id, out double mass); return mass; })
                                                 .ToArray();
                foreach (var separation in region.GetSeparations(lengths, 1)) separationRegion.Add(separation, region);
                if (region.HasHoles)
                    foreach (var separation in getRoomRows(region)) separationRegion.Add(separation, region);
                foreach (var entry in region.GetAllEdgeMultiples(isRectangular))
                {
                    multiples.TryGetValue(entry.Key, out int multiple);
                    multiples[entry.Key] = Math.Max(multiple, entry.Value);
                }
            }
        }
        /// <summary>
        /// The nodes of a meshed split edge nearest to the ends of the cuts on it, counted from its first vertex on. Null when
        /// it has too few of them.
        /// </summary>
        private int[] GetNearestNodes(int edge)
        {
            double[][] nodes = GetOrderedNodes(edge, out double[] lengths);
            int[] pieces = _splitEdges[edge].Pieces;
            int numOfElements = nodes.Length - 1;
            if (numOfElements < pieces.Length) return null;
            int[] indices = new int[pieces.Length - 1];
            double[] masses = pieces.Select(id => { Gmsh.Model.OCC.GetMass(1, id, out double mass); return mass; }).ToArray();
            double scale = lengths[numOfElements] / masses.Sum();
            double place = 0;
            for (int i = 0; i < indices.Length; i++)
            {
                place += masses[i] * scale;
                int first = i == 0 ? 1 : indices[i - 1] + 1;
                int last = numOfElements - (indices.Length - i);
                indices[i] = Enumerable.Range(first, last - first + 1).OrderBy(k => Math.Abs(lengths[k] - place)).First();
            }
            return indices;
        }
        // The nodes of a meshed edge from its first vertex to its last, which a closed edge has twice, and the lengths of the
        // polyline through them
        private double[][] GetOrderedNodes(int edge, out double[] lengths)
        {
            Gmsh.Model.Mesh.GetNodes(out _, out double[] coor, 1, edge, false, false);
            double[] parameters = new double[0];
            if (coor.Length > 0) Gmsh.Model.GetParametrization(1, edge, coor, out parameters);
            double[][] inner = Enumerable.Range(0, parameters.Length)
                                         .Select(k => new[] { coor[3 * k], coor[3 * k + 1], coor[3 * k + 2] }).ToArray();
            Array.Sort(parameters, inner);
            Gmsh.Model.GetParametrizationBounds(1, edge, out double[] min, out double[] max);
            Gmsh.Model.GetValue(1, edge, new[] { min[0], max[0] }, out double[] ends);
            double[][] nodes = new[] { ends.Take(3).ToArray() }.Concat(inner).Concat(new[] { ends.Skip(3).ToArray() }).ToArray();
            lengths = new double[nodes.Length];
            for (int k = 1; k < nodes.Length; k++) lengths[k] = lengths[k - 1] + GetDistance(nodes[k - 1], nodes[k]);
            return nodes;
        }
        /// <summary>
        /// The regions as those of this layout, the cuts ending at the nodes the numbers of elements of the pieces give.
        /// </summary>
        private SubmapFace[] PlaceStations(SubmapFace[] regions, Dictionary<int, int> counts)
        {
            Dictionary<int, double[]> points = new Dictionary<int, double[]>();
            foreach (var split in _splitEdges)
            {
                double[][] nodes = GetOrderedNodes(split.Key, out _);
                int index = 0;
                for (int i = 0; i < split.Value.Pieces.Length - 1; i++)
                {
                    index += counts[split.Value.Pieces[i]];
                    points[_splitStations[split.Key][i]] = nodes[index];
                }
            }
            return regions.Select((region, k) => new SubmapFace(
                region.FaceId, region.VertexNodeIds, region.EdgeIds, region.EdgeDirections, region.VertexAnglesDeg,
                region.EdgeTurns, region.Holes)
            {
                HasSearchedTurns = region.HasSearchedTurns,
                Stations = region.Loops.SelectMany(loop => loop.VertexNodeIds).Where(points.ContainsKey).Distinct()
                                 .ToDictionary(id => id, id => points[id])
            }).ToArray();
        }
        /// <summary>
        /// Lays the nodes of the cuts evenly on them and those of the pieces of the split edges where the nodes of the edges lie.
        /// gmsh would clear the surfaces to mesh the curves.
        /// </summary>
        private void MeshCurves(Dictionary<int, int> counts)
        {
            Gmsh.Model.Mesh.GetMaxNodeTag(out IntPtr maxNode);
            Gmsh.Model.Mesh.GetMaxElementTag(out IntPtr maxElement);
            long nodeTag = maxNode.ToInt64();
            long elementTag = maxElement.ToInt64();
            foreach (int point in _cuts.Keys.SelectMany(cut => new[] { cut.Item1, cut.Item2 }).Where(_cutPoints.Contains).Distinct())
            {
                Gmsh.Model.GetValue(0, point, new double[0], out double[] coor);
                Gmsh.Model.Mesh.AddNodes(0, point, new[] { new IntPtr(++nodeTag) }, coor, new double[0]);
            }
            foreach (int cut in _cuts.Values)
            {
                Gmsh.Model.GetParametrizationBounds(1, cut, out double[] min, out double[] max);
                double[] parameters = Enumerable.Range(1, counts[cut] - 1)
                                                .Select(k => min[0] + (max[0] - min[0]) * k / counts[cut]).ToArray();
                double[] coor = new double[0];
                if (parameters.Length > 0) Gmsh.Model.GetValue(1, cut, parameters, out coor);
                AddLineElements(cut, coor, parameters);
            }
            foreach (var split in _splitEdges)
            {
                double[][] nodes = GetOrderedNodes(split.Key, out _);
                int index = 0;
                foreach (int piece in split.Value.Pieces)
                {
                    double[] coor = nodes.Skip(index + 1).Take(counts[piece] - 1).SelectMany(point => point).ToArray();
                    double[] parameters = new double[0];
                    if (coor.Length > 0) Gmsh.Model.GetParametrization(1, piece, coor, out parameters);
                    AddLineElements(piece, coor, parameters);
                    index += counts[piece];
                }
            }
            void AddLineElements(int curve, double[] coor, double[] parameters)
            {
                Gmsh.Model.GetAdjacencies(1, curve, out _, out int[] ends);
                List<IntPtr> tags = new List<IntPtr> { GetNode(ends[0]) };
                IntPtr[] inner = parameters.Select(parameter => new IntPtr(++nodeTag)).ToArray();
                if (inner.Length > 0) Gmsh.Model.Mesh.AddNodes(1, curve, inner, coor, parameters);
                tags.AddRange(inner);
                tags.Add(GetNode(ends[1]));
                Gmsh.Model.Mesh.AddElements(1, curve, new[] { (int)GmshElementType.LinearBeam },
                    new[] { Enumerable.Range(1, tags.Count - 1).Select(k => new IntPtr(++elementTag)).ToArray() },
                    new[] { Enumerable.Range(1, tags.Count - 1).SelectMany(k => new[] { tags[k - 1], tags[k] }).ToArray() });
            }
            IntPtr GetNode(int vertex)
            {
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] tags, out _, 0, vertex, false, false);
                return tags[0];
            }
        }
    }
}
