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
    public partial class PatchPartition
    {
        // The nearest point of a wall this near to one of its ends is the end
        private const double MinLandingShare = 0.05;
        private readonly HashSet<PatchCut> _vertexCuts = new HashSet<PatchCut>();
        private readonly bool _withVertexCuts;


        // Methods
        /// <summary>
        /// The cuts from the vertices that the rule of the boundary nodes gives two elements or more: square onto every
        /// wall they see, and to every such vertex they see. The shortest come first.
        /// </summary>
        private void AddVertexCuts(PatchGraph graph, PatchRegion region, Action<List<PatchCut>> add)
        {
            List<Tuple<double, PatchCut>> cuts = new List<Tuple<double, PatchCut>>();
            foreach (var cycle in region.Cycles)
            {
                for (int k = 0; k < cycle.Length; k++)
                {
                    int node = cycle[k].StartNode;
                    if (node >= graph.NumberOfVertices || !CanSplitCorner(cycle, k)) continue;
                    AddLandings(graph, region, cycle, k, cuts);
                    AddChords(graph, region, cycle, k, cuts);
                }
            }
            foreach (var cut in cuts.OrderBy(cut => cut.Item1)) add(new List<PatchCut> { cut.Item2 });
        }
        private void AddLandings(PatchGraph graph, PatchRegion region, PatchPiece[] cycle, int k,
                                 List<Tuple<double, PatchCut>> cuts)
        {
            PatchPiece previous = cycle[(k - 1 + cycle.Length) % cycle.Length];
            PatchPiece next = cycle[k];
            foreach (var piece in region.Pieces)
            {
                if (piece.IsCut || piece.StartNode == next.StartNode || piece.EndNode == next.StartNode) continue;
                double along = GetNearestAlong(piece, next.Start, out double distance);
                if (!(distance > Epsilon) || along < MinLandingShare * piece.Length ||
                    along > (1 - MinLandingShare) * piece.Length) continue;
                double[] direction = PatchPiece.GetDirection(next.Start, PatchPiece.PointAt(piece.Points, along));
                if (!IsInsideCorner(previous, next, direction)) continue;
                PatchCut cut = CastCut(graph, region, next.Start, new PatchPoint(next.StartNode), direction,
                                       next.StartNode);
                if (cut != null) cuts.Add(new Tuple<double, PatchCut>(distance, cut));
            }
        }
        private void AddChords(PatchGraph graph, PatchRegion region, PatchPiece[] cycle, int k,
                               List<Tuple<double, PatchCut>> cuts)
        {
            PatchPiece previous = cycle[(k - 1 + cycle.Length) % cycle.Length];
            PatchPiece next = cycle[k];
            int node = next.StartNode;
            foreach (var other in region.Cycles)
            {
                for (int j = 0; j < other.Length; j++)
                {
                    int end = other[j].StartNode;
                    if (end <= node || end >= graph.NumberOfVertices || end == previous.StartNode || end == next.EndNode ||
                        !CanSplitCorner(other, j)) continue;
                    double[] direction = PatchPiece.GetDirection(next.Start, other[j].Start);
                    double[] back = new double[] { -direction[0], -direction[1] };
                    if (!IsInsideCorner(previous, next, direction) ||
                        !IsInsideCorner(other[(j - 1 + other.Length) % other.Length], other[j], back) ||
                        DoesSegmentCross(region, next.Start, other[j].Start, node, end)) continue;
                    double[] middle = new double[] { 0.5 * (next.Start[0] + other[j].Start[0]),
                                                     0.5 * (next.Start[1] + other[j].Start[1]) };
                    if (!PatchRegion.Contains(region.Outer, middle) ||
                        region.Holes.Any(hole => PatchRegion.Contains(hole, middle))) continue;
                    cuts.Add(new Tuple<double, PatchCut>(PatchPiece.GetDistance(next.Start, other[j].Start),
                                                         new PatchCut(new PatchPoint(node), new PatchPoint(end))));
                }
            }
        }
        private static bool CanSplitCorner(PatchPiece[] cycle, int k)
        {
            return IsCornerCount(GetAngleDeg(cycle[(k - 1 + cycle.Length) % cycle.Length], cycle[k]), 2);
        }
        private static double GetNearestAlong(PatchPiece piece, double[] point, out double distance)
        {
            double nearest = 0;
            double along = 0;
            distance = double.MaxValue;
            for (int i = 1; i < piece.Points.Length; i++)
            {
                double[] a = piece.Points[i - 1];
                double[] b = piece.Points[i];
                double x = b[0] - a[0];
                double y = b[1] - a[1];
                double square = x * x + y * y;
                if (!(square > 0)) continue;
                double t = Math.Max(0, Math.Min(1, ((point[0] - a[0]) * x + (point[1] - a[1]) * y) / square));
                double d = PatchPiece.GetDistance(point, new double[] { a[0] + t * x, a[1] + t * y });
                if (d < distance)
                {
                    distance = d;
                    nearest = along + t * Math.Sqrt(square);
                }
                along += Math.Sqrt(square);
            }
            return nearest;
        }
    }
}
