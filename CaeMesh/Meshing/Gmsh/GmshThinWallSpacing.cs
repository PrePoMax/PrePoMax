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
    /// Lets the nodes on the two sides of every thin wall of the faces that are meshed free face each other
    /// (GmshThinWallFace), before the faces are meshed: one element spans the wall, and where the nodes are offset it leans,
    /// between a hole and the edge of a plate or along the web of a profile, whatever the mesher does inside. The numbers
    /// of nodes stay. Only a face with a lean over MinLean starts a chain, which is meshed for a trial on the nodes as they
    /// are, on the nearest pairs and then on the pairs the last trial joined, and keeps the nodes of the best of them. The
    /// walls of a sweep carry the spacing of its sources to its targets. An edge beside any other face, whose grid is laid
    /// on its nodes, stays as it is. Nodes that make the sides of the elements along the edges of a flat face cross are not
    /// tried (GmshSideCrossings), nor are those that pull the two sides of a wall of a sweep apart, and the nodes of a part
    /// with mirror planes stay mirror images (GmshSpacingMirror).
    /// </summary>
    internal static class GmshThinWallSpacing
    {
        // Variables                                                                                                    
        private const int NumOfTrials = 3;
        private const double MinGain = 0.02;
        private const double MinGainShare = 0.1;
        private const int ShapeSamples = 9;
        private const double ShapeTolerance = 0.02;
        private const double MinLean = 0.35;
        private const double FractionTolerance = 1E-8;
        private const double SplitNodeTolerance = 1E-6;
        private const double MismatchShare = 0.5;


        // Methods                                                                                                      
        /// <summary>
        /// Moves the nodes of the edges of the free surfaces, and of those with a grid that is refused, which is only asked
        /// for where a wall leans. The following surfaces take the mesh of others and hold no edge back. The two edges of an
        /// edge pair are the ends of the same sweep lines without a wall between them and move together. A trial meshes one
        /// surface, whose mesh is cleared again.
        /// </summary>
        public static bool Match(IEnumerable<int> freeSurfaceIds, IEnumerable<int> gridSurfaceIds,
                                 Func<int, bool> isGridRefused, IEnumerable<int> followingSurfaceIds,
                                 Func<IEnumerable<GmshShellSpacingPatch>> getWallPatches,
                                 List<(int First, int Second)> edgePairs, List<GmshMirrorPlane> mirrorPlanes,
                                 Action<int> meshSurface)
        {
            HashSet<int> looseSurfaceIds = new HashSet<int>(freeSurfaceIds);
            int[] surfaceIds = looseSurfaceIds.Concat(gridSurfaceIds).Distinct().OrderBy(id => id).ToArray();
            Dictionary<int, GmshShellSpacingEdge> edges = new Dictionary<int, GmshShellSpacingEdge>();
            Func<int, GmshShellSpacingEdge> getEdge = edgeId =>
            {
                if (!edges.TryGetValue(edgeId, out GmshShellSpacingEdge edge))
                {
                    SweepSideNodes nodes = SweepSideNodes.CreateForShellEdge(edgeId, true);
                    edges.Add(edgeId, edge = nodes != null ? new GmshShellSpacingEdge(nodes) : null);
                }
                return edge;
            };
            List<GmshThinWallFace> faces = new List<GmshThinWallFace>();
            foreach (int surfaceId in surfaceIds)
            {
                GmshThinWallFace face = GmshThinWallFace.Create(surfaceId, getEdge);
                if (face == null) continue;
                if (!looseSurfaceIds.Contains(surfaceId))
                {
                    if (face.MaxLean <= MinLean || !isGridRefused(surfaceId)) continue;
                    looseSurfaceIds.Add(surfaceId);
                }
                faces.Add(face);
            }
            if (!faces.Any(face => face.MaxLean > MinLean)) return false;
            looseSurfaceIds.UnionWith(followingSurfaceIds);
            //
            List<GmshShellSpacingPatch> patches = faces.Select(face => new GmshShellSpacingPatch(face)).ToList();
            HashSet<(int, int)> wallEdges = new HashSet<(int, int)>();
            foreach (GmshShellSpacingPatch patch in getWallPatches().Concat(edgePairs.Select(CreatePairPatch)
                                                                                     .Where(patch => patch != null)))
            {
                if (patch.EdgeIds.Distinct().Count() != patch.EdgeIds.Length) continue;
                foreach (int edgeId in patch.EdgeIds) getEdge(edgeId);
                if (!patch.Prepare(edges, ShapeSamples, ShapeTolerance)) continue;
                patches.Add(patch);
                foreach (int edgeId in patch.EdgeIds) wallEdges.Add((patch.FaceId, edgeId));
            }
            Dictionary<int, List<GmshShellSpacingPatch>> edgePatches = new Dictionary<int, List<GmshShellSpacingPatch>>();
            foreach (GmshShellSpacingPatch patch in patches)
            {
                foreach (int edgeId in patch.EdgeIds)
                {
                    if (!edgePatches.TryGetValue(edgeId, out List<GmshShellSpacingPatch> neighbours))
                        edgePatches.Add(edgeId, neighbours = new List<GmshShellSpacingPatch>());
                    neighbours.Add(patch);
                }
            }
            GmshMirrorSplits mirrorSplits = mirrorPlanes.Count > 0 ? mirrorPlanes[0].Splits : null;
            foreach (int edgeId in edgePatches.Keys)
            {
                GmshShellSpacingEdge edge = edges[edgeId];
                IEnumerable<int> pairIds = Enumerable.Range(0, edgePairs.Count)
                    .Where(p => edgePairs[p].First == edgeId || edgePairs[p].Second == edgeId).Select(GetPairPatchId);
                edge.SetMovable(GetSurfaceIds(edgeId).Concat(pairIds).All(id => looseSurfaceIds.Contains(id) ||
                                                                                wallEdges.Contains((id, edgeId))) &&
                                (mirrorSplits == null || !mirrorSplits.IsSplit(edgeId) ||
                                 edge.HoldNodesAt(mirrorSplits.GetSplitPoints(edgeId), SplitNodeTolerance * edge.Length)));
            }
            GmshSpacingMirror mirror = new GmshSpacingMirror(mirrorPlanes, edges.Values.Where(edge => edge != null).ToArray());
            Dictionary<GmshShellSpacingEdge, int> edgeIds = edges.Where(entry => entry.Value != null)
                                                                .ToDictionary(entry => entry.Value, entry => entry.Key);
            //
            bool moved = false;
            HashSet<GmshShellSpacingPatch> visited = new HashSet<GmshShellSpacingPatch>();
            for (int f = 0; f < faces.Count; f++)
            {
                if (faces[f].MaxLean <= MinLean || !visited.Add(patches[f])) continue;
                List<GmshShellSpacingPatch> chain = new List<GmshShellSpacingPatch>();
                Queue<GmshShellSpacingPatch> pending = new Queue<GmshShellSpacingPatch>();
                pending.Enqueue(patches[f]);
                while (pending.Count > 0)
                {
                    GmshShellSpacingPatch patch = pending.Dequeue();
                    chain.Add(patch);
                    foreach (GmshShellSpacingEdge edge in patch.EdgeIds.Select(id => edges[id]).Where(edge => edge.IsMovable))
                    {
                        foreach (GmshShellSpacingPatch neighbour in mirror.GetImages(edge).Append(edge)
                                                                          .SelectMany(other => edgePatches[edgeIds[other]]))
                        {
                            if (visited.Add(neighbour)) pending.Enqueue(neighbour);
                        }
                    }
                }
                GmshShellSpacingEdge[] chainEdges = chain.SelectMany(patch => patch.EdgeIds).Distinct().OrderBy(id => id)
                                                         .Select(id => edges[id]).ToArray();
                if (!chainEdges.Any(edge => edge.IsMovable)) continue;
                List<GmshShellSpacingEdge[]> outlines =
                    chain.SelectMany(patch => patch.EdgeIds).Distinct().Where(id => edges[id].IsMovable)
                         .SelectMany(GetSurfaceIds).Distinct().OrderBy(id => id).Where(GmshQuadSurface.IsPlane)
                         .Select(id => GetEdgeIds(id).Select(getEdge).ToArray())
                         .Where(outline => outline.All(edge => edge != null)).ToList();
                GmshThinWallTrial[] trials = faces.Where((_, k) => chain.Contains(patches[k]))
                                                  .Select(face => new GmshThinWallTrial(face, meshSurface)).ToArray();
                GmshShellSpacingPatch[] matchedWalls =
                    chain.Where(patch => patch.HasSides && !patch.HasMismatch(MismatchShare / patch.Pairs.Count)).ToArray();
                moved |= MatchChain(chain, chainEdges, trials, outlines, matchedWalls, mirror);
            }
            return moved;
        }
        private static int GetPairPatchId(int pair)
        {
            return -1 - pair;
        }
        private static GmshShellSpacingPatch CreatePairPatch((int First, int Second) pair, int index)
        {
            SweepSideNodes first = SweepSideNodes.CreateForShellEdge(pair.First, false);
            SweepSideNodes second = SweepSideNodes.CreateForShellEdge(pair.Second, false);
            if (first == null || second == null || first.StartVertexId == first.EndVertexId ||
                second.StartVertexId == second.EndVertexId ||
                !GmshAPI.IsTranslatedSide(first.StartPoint, first.EndPoint, second.StartPoint, second.EndPoint,
                                          out bool sameDirection)) return null;
            return new GmshShellSpacingPatch(GetPairPatchId(index),
                new int[][] { new int[] { pair.First }, new int[] { pair.Second } },
                new int[][] { new int[] { first.StartVertexId, first.EndVertexId },
                              sameDirection ? new int[] { second.EndVertexId, second.StartVertexId } :
                                              new int[] { second.StartVertexId, second.EndVertexId } }, true);
        }
        private static int[] GetSurfaceIds(int edgeId)
        {
            Gmsh.Model.GetAdjacencies(1, edgeId, out int[] surfaceIds, out _);
            return surfaceIds;
        }
        private static int[] GetEdgeIds(int surfaceId)
        {
            Gmsh.Model.GetAdjacencies(2, surfaceId, out _, out int[] edgeIds);
            return edgeIds.Select(Math.Abs).Distinct().ToArray();
        }
        private static bool MatchChain(List<GmshShellSpacingPatch> chain, GmshShellSpacingEdge[] chainEdges,
                                       GmshThinWallTrial[] trials, List<GmshShellSpacingEdge[]> outlines,
                                       GmshShellSpacingPatch[] matchedWalls, GmshSpacingMirror mirror)
        {
            if (outlines.Any(GmshSideCrossings.Exist)) return false;
            double[][] best = null;
            double lowest = GetCost(trials);
            bool refused = false;
            for (int trial = 0; trial < NumOfTrials && lowest < double.MaxValue; trial++)
            {
                if (trial > 0)
                {
                    foreach (GmshThinWallTrial face in trials) face.Pair();
                    if (trials.Max(face => face.MaxLean) <= MinLean) break;
                }
                GmshShellSideSpacing.RelaxAndEven(chain, chainEdges);
                mirror.Apply(chainEdges);
                PlaceNodes(chainEdges);
                if (matchedWalls.Any(wall => wall.HasMismatch(MismatchShare / wall.Pairs.Count)) ||
                    outlines.Any(GmshSideCrossings.Exist))
                {
                    if (refused) break;
                    refused = true;
                    RestoreNodes(chainEdges);
                    continue;
                }
                double cost = GetCost(trials);
                if (cost == double.MaxValue) break;
                if (cost > (1 - MinGainShare) * lowest - MinGain) continue;
                lowest = cost;
                best = chainEdges.Select(edge => Enumerable.Range(0, edge.NumOfNodes).Select(edge.GetFraction).ToArray())
                                 .ToArray();
            }
            RestoreNodes(chainEdges);
            for (int e = 0; best != null && e < chainEdges.Length; e++)
            {
                for (int k = 0; k < best[e].Length; k++) chainEdges[e].SetFraction(k, best[e][k]);
            }
            PlaceNodes(chainEdges);
            return best != null;
        }
        private static void RestoreNodes(GmshShellSpacingEdge[] edges)
        {
            foreach (GmshShellSpacingEdge edge in edges)
            {
                edge.RestoreNodes();
                edge.ResetNodes();
            }
        }
        private static void PlaceNodes(GmshShellSpacingEdge[] edges)
        {
            foreach (GmshShellSpacingEdge edge in edges)
            {
                edge.RestoreNodes();
                edge.PrepareNodes(FractionTolerance);
                edge.ApplyNodes();
            }
        }
        private static double GetCost(GmshThinWallTrial[] trials)
        {
            double sum = 0;
            foreach (GmshThinWallTrial trial in trials)
            {
                double cost = trial.GetCost();
                if (cost == double.MaxValue) return cost;
                sum += cost;
            }
            return sum;
        }
    }
}
