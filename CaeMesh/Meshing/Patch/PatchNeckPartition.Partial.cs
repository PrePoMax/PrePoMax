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
        // Variables                                                                                                    
        // The ids of the stations with a point of their own lie below those made of an edge id
        private const int FirstStation = int.MinValue / 2;


        // Methods                                                                                                      
        /// <summary>
        /// The regions of a face no other partition covers whose cuts leave the largest share of it to patches
        /// (PatchPartition.PartitionPartly), those without a lattice without logical directions; null when there are none.
        /// </summary>
        public static SubmapFace[] SplitPartly(FeMesh mesh, VisualizationData vis, int index, int faceId, double tolerance,
                                               Func<int, int> edgeId)
        {
            double[][][][] loops = PatchFaceDetector.GetPlaneLoops(mesh, vis, index, new Dictionary<int, int[]>(),
                out int[][] edges, out int[][] vertices, out double[][] frame, out bool mirrored);
            if (loops == null) return null;
            PatchPlan plan = PatchPartition.PartitionPartly(loops);
            if (plan == null) return null;
            //
            int[] edgeIds = edges.SelectMany(loop => loop).Select(edgeId).ToArray();
            int[] vertexIds = vertices.SelectMany(loop => loop).ToArray();
            Dictionary<int, double[]> stations = new Dictionary<int, double[]>();
            for (int node = vertexIds.Length; node < plan.Graph.NodePoints.Count; node++)
            {
                double[] p = plan.Graph.NodePoints[node];
                double v = mirrored ? -p[1] : p[1];
                stations.Add(FirstStation - node, Enumerable.Range(0, 3)
                        .Select(k => frame[0][k] + p[0] * frame[2][k] + v * frame[3][k]).ToArray());
            }
            SubmapFace[] regions = new SubmapFace[plan.Regions.Length];
            for (int r = 0; r < regions.Length; r++)
            {
                PatchPiece[][] cycles = plan.Regions[r].Cycles.ToArray();
                double[][][][] rims = cycles.Select(cycle => cycle.Select(piece => piece.Points).ToArray()).ToArray();
                int[][] ids = cycles.Select(cycle => cycle.Select(piece => piece.IsCut ? Cut : edgeIds[piece.Id])
                                                          .ToArray()).ToArray();
                int[][] nodes = cycles.Select(cycle => cycle.Select(piece => piece.StartNode < vertexIds.Length ?
                                                                             vertexIds[piece.StartNode] :
                                                                             FirstStation - piece.StartNode).ToArray()).ToArray();
                PatchEvaluation evaluation = plan.Evaluations[r];
                double[] angles = PatchFaceDetector.GetLoopAnglesDeg(rims[0]);
                SubmapFace[] holes = Classify(faceId, rims, ids, nodes, tolerance, false).Holes;
                bool turns = evaluation != null && evaluation.EdgeTurns.Any(turn => turn != 0);
                regions[r] = new SubmapFace(faceId, nodes[0], ids[0], evaluation?.Directions, angles,
                                            turns ? evaluation.EdgeTurns : null, holes)
                {
                    Stations = nodes.SelectMany(ring => ring).Where(stations.ContainsKey).ToDictionary(id => id, id => stations[id])
                };
            }
            return regions;
        }
    }
}
