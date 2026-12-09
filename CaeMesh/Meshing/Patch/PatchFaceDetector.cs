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
using CaeGlobals;

namespace CaeMesh
{
    /// <summary>
    /// Finds the plane faces of one loop that PatchPartition splits by cuts into patches. A round hole on which the
    /// patches would put a node in a number of elements other than two may be replaced by its circle moved out into
    /// the face before the face is split, which leaves a ring round the hole for rows of quads: no patch then turns
    /// on the hole itself.
    /// </summary>
    public static class PatchFaceDetector
    {
        // Variables
        public const double RoundHoleTolerance = 1E-3;
        public const double MaxRingGapShare = 0.5;
        public const double MinRingRadiusShare = 0.25;
        public const double MinRingPlanQuality = 0.5;
        public const double MinRingPlanQualityShare = 0.9;
        public const double RingGapShareBetweenRings = 1.0 / 3;
        private const double EdgeImageTolerance = 2E-3;


        // Methods
        public static PatchFace[] Detect(FeMesh mesh, BasePart part, IEnumerable<int> faceIds, bool holeRings)
        {
            VisualizationData vis = part.Visualization;
            if (vis == null || vis.FaceCount == 0 || vis.FaceEdgeIds == null || vis.CellIdsByFace == null ||
                vis.FaceTypes == null) return new PatchFace[0];
            //
            Dictionary<int, int[]> edgeIdVertexIds = new Dictionary<int, int[]>();
            List<PatchFace> patchFaces = new List<PatchFace>();
            foreach (var faceId in faceIds)
            {
                PatchFace patchFace = DetectFace(mesh, vis, faceId, edgeIdVertexIds, holeRings);
                if (patchFace != null) patchFaces.Add(patchFace);
            }
            return patchFaces.ToArray();
        }
        private static PatchFace DetectFace(FeMesh mesh, VisualizationData vis, int faceId,
                                            Dictionary<int, int[]> edgeIdVertexIds, bool holeRings)
        {
            if (faceId >= vis.FaceTypes.Length || vis.FaceTypes[faceId] != GeomFaceType.Plane) return null;
            if (vis.FaceEdgeIds[faceId] == null || faceId >= vis.CellIdsByFace.Length) return null;
            int[][] loopsEdgeIds;
            int[][] loopsVertexIds;
            double[][] frame;
            bool mirrored;
            double[][][][] loops = GetPlaneLoops(mesh, vis, faceId, edgeIdVertexIds, out loopsEdgeIds,
                                                 out loopsVertexIds, out frame, out mirrored);
            if (loops == null) return null;
            PatchPlan plan = PatchPartition.Partition(loops);
            // A face its own lattice covers without a cut is left to the detectors of such faces
            if (plan == null || plan.Cuts.Length == 0) return null;
            // The face with its round holes widened is split instead where its trial grids keep MinRingPlanQuality
            // and MinRingPlanQualityShare of the quality of the plain plan: the scaling keeps the shares along the
            // edges, so the plan holds for the edges of the face
            double[] ringDistances = holeRings ? GetRingDistances(loops, plan) : null;
            if (ringDistances != null)
            {
                PatchPlan reducedPlan = PatchPartition.Partition(GetReducedLoops(loops, ringDistances));
                if (reducedPlan != null && reducedPlan.Cuts.Length > 0 &&
                    reducedPlan.MinQuality >= Math.Max(MinRingPlanQuality, MinRingPlanQualityShare * plan.MinQuality))
                    plan = reducedPlan;
                else ringDistances = null;
            }
            int[] edgeImages = plan.MirrorLine != null ? GetEdgeImages(loops, plan.MirrorLine) : null;
            return GetPatchFace(faceId, loopsEdgeIds, loopsVertexIds, frame, mirrored, plan, ringDistances, edgeImages);
        }
        /// <summary>
        /// The index over all loops of the image of every edge across the mirror line: the edge that starts where the
        /// image of its end lies, ends where that of its start lies and passes the image of its middle. Null when an
        /// edge has no image.
        /// </summary>
        private static int[] GetEdgeImages(double[][][][] loops, double[][] line)
        {
            double[][][] polylines = loops.SelectMany(loop => loop).ToArray();
            double[][] points = polylines.SelectMany(polyline => polyline).ToArray();
            double size = Math.Max(points.Max(point => point[0]) - points.Min(point => point[0]),
                                   points.Max(point => point[1]) - points.Min(point => point[1]));
            double tolerance = EdgeImageTolerance * size;
            int numOfEdges = polylines.Length;
            double[][] middles = polylines.Select(polyline => PatchPiece.PointAt(polyline,
                                                              0.5 * PatchPiece.GetLength(polyline))).ToArray();
            int[] images = new int[numOfEdges];
            for (int e = 0; e < numOfEdges; e++)
            {
                double[] start = PatchSymmetry.Reflect(line, polylines[e][0]);
                double[] end = PatchSymmetry.Reflect(line, polylines[e][polylines[e].Length - 1]);
                double[] middle = PatchSymmetry.Reflect(line, middles[e]);
                images[e] = -1;
                for (int i = 0; i < numOfEdges && images[e] < 0; i++)
                {
                    if (PatchPiece.GetDistance(polylines[i][0], end) <= tolerance &&
                        PatchPiece.GetDistance(polylines[i][polylines[i].Length - 1], start) <= tolerance &&
                        PatchPiece.GetDistance(middles[i], middle) <= tolerance) images[e] = i;
                }
                if (images[e] < 0) return null;
            }
            return images;
        }
        /// <summary>
        /// The width of the ring of every loop: of a round hole the plan breaks the boundary rule on
        /// (GetNumbersOfRuleBreaks), half the gap to the nearest other loop, a third of the gap to another such hole,
        /// whose ring takes another third, and no more than its radius; 0 for the other loops and for a ring narrower
        /// than MinRingRadiusShare of the radius. Null when no loop gets a ring.
        /// </summary>
        private static double[] GetRingDistances(double[][][][] loops, PatchPlan plan)
        {
            int numOfLoops = loops.Length;
            List<int> edgeLoops = new List<int>();
            for (int l = 0; l < numOfLoops; l++)
            {
                for (int k = 0; k < loops[l].Length; k++) edgeLoops.Add(l);
            }
            int[] numbersOfRuleBreaks = GetNumbersOfRuleBreaks(plan, edgeLoops, numOfLoops);
            double[][] centres = new double[numOfLoops][];
            double[] radii = new double[numOfLoops];
            bool[] ringLoops = new bool[numOfLoops];
            for (int h = 1; h < numOfLoops; h++)
                ringLoops[h] = numbersOfRuleBreaks[h] > 0 && TryGetCircle(loops[h].SelectMany(polyline => polyline).ToArray(),
                                                           out centres[h], out radii[h]);
            double[] distances = new double[numOfLoops];
            bool any = false;
            for (int h = 1; h < numOfLoops; h++)
            {
                if (!ringLoops[h]) continue;
                double distance = radii[h];
                for (int l = 0; l < numOfLoops; l++)
                {
                    if (l == h) continue;
                    double gap = double.MaxValue;
                    foreach (var polyline in loops[l])
                    {
                        for (int i = 1; i < polyline.Length; i++)
                            gap = Math.Min(gap, GetSegmentDistance(polyline[i - 1], polyline[i], centres[h]) - radii[h]);
                    }
                    distance = Math.Min(distance, (ringLoops[l] ? RingGapShareBetweenRings : MaxRingGapShare) * gap);
                }
                if (distance < MinRingRadiusShare * radii[h]) continue;
                distances[h] = distance;
                any = true;
            }
            return any ? distances : null;
        }
        /// <summary>
        /// The number of points of every loop at which the patches of the plan put a number of elements other than
        /// the two a smooth boundary asks for. A lattice puts one element at a point where it turns a quarter to the
        /// left, two where it runs straight and three where it turns to the right, between two of its pieces or along
        /// one; an annulus two at every point of its cycles. The elements of the patches that meet at the end of a
        /// cut add up.
        /// </summary>
        private static int[] GetNumbersOfRuleBreaks(PatchPlan plan, List<int> edgeLoops, int numOfLoops)
        {
            int[] numbersOfRuleBreaks = new int[numOfLoops];
            Dictionary<int, int> nodeNumOfElements = new Dictionary<int, int>();
            Dictionary<int, int> nodeLoops = new Dictionary<int, int>();
            for (int p = 0; p < plan.Regions.Length; p++)
            {
                PatchEvaluation evaluation = plan.Evaluations[p];
                foreach (var cycle in plan.Regions[p].Cycles)
                {
                    int n = cycle.Length;
                    for (int i = 0; i < n; i++)
                    {
                        PatchPiece piece = cycle[i];
                        PatchPiece next = cycle[(i + 1) % n];
                        int turn = 0;
                        if (!evaluation.IsAnnulus)
                        {
                            if (!piece.IsCut) numbersOfRuleBreaks[edgeLoops[piece.Id]] += Math.Abs(evaluation.EdgeTurns[i]);
                            turn = ((evaluation.Directions[(i + 1) % n] - evaluation.Directions[i] -
                                     evaluation.EdgeTurns[i]) % 4 + 4) % 4;
                            if (turn > 1) turn -= 4;
                        }
                        if (piece.IsCut && next.IsCut) continue;
                        int numOfElements;
                        nodeNumOfElements.TryGetValue(piece.EndNode, out numOfElements);
                        nodeNumOfElements[piece.EndNode] = numOfElements + 2 - turn;
                        nodeLoops[piece.EndNode] = edgeLoops[piece.IsCut ? next.Id : piece.Id];
                    }
                }
            }
            foreach (var entry in nodeNumOfElements)
            {
                if (entry.Value != 2) numbersOfRuleBreaks[nodeLoops[entry.Key]]++;
            }
            return numbersOfRuleBreaks;
        }
        /// <summary>
        /// The loops with every hole of a ring scaled about its centre to its radius and the width of its ring.
        /// </summary>
        private static double[][][][] GetReducedLoops(double[][][][] loops, double[] ringDistances)
        {
            double[][][][] reducedLoops = new double[loops.Length][][][];
            for (int l = 0; l < loops.Length; l++)
            {
                reducedLoops[l] = loops[l];
                if (!(ringDistances[l] > 0)) continue;
                double[] centre;
                double radius;
                TryGetCircle(loops[l].SelectMany(polyline => polyline).ToArray(), out centre, out radius);
                double scale = (radius + ringDistances[l]) / radius;
                double[] loopCentre = centre;
                reducedLoops[l] = loops[l].Select(polyline => polyline.Select(point => new double[] {
                                      loopCentre[0] + scale * (point[0] - loopCentre[0]),
                                      loopCentre[1] + scale * (point[1] - loopCentre[1]) }).ToArray()).ToArray();
            }
            return reducedLoops;
        }
        /// <summary>
        /// The circle fitted to the points by least squares; false when a point lies off it by more than
        /// RoundHoleTolerance of its radius.
        /// </summary>
        public static bool TryGetCircle(double[][] points, out double[] centre, out double radius)
        {
            centre = null;
            radius = 0;
            int n = points.Length;
            if (n < 3) return false;
            double meanX = points.Sum(point => point[0]) / n;
            double meanY = points.Sum(point => point[1]) / n;
            double suu = 0;
            double suv = 0;
            double svv = 0;
            double suw = 0;
            double svw = 0;
            foreach (var point in points)
            {
                double u = point[0] - meanX;
                double v = point[1] - meanY;
                double w = u * u + v * v;
                suu += u * u;
                suv += u * v;
                svv += v * v;
                suw += u * w;
                svw += v * w;
            }
            double determinant = suu * svv - suv * suv;
            if (!(Math.Abs(determinant) > 1E-12 * (suu + svv) * (suu + svv))) return false;
            double a = 0.5 * (suw * svv - svw * suv) / determinant;
            double b = 0.5 * (svw * suu - suw * suv) / determinant;
            centre = new double[] { meanX + a, meanY + b };
            radius = Math.Sqrt(a * a + b * b + (suu + svv) / n);
            foreach (var point in points)
            {
                if (Math.Abs(PatchPiece.GetDistance(centre, point) - radius) > RoundHoleTolerance * radius) return false;
            }
            return true;
        }
        private static double GetSegmentDistance(double[] a, double[] b, double[] point)
        {
            double x = b[0] - a[0];
            double y = b[1] - a[1];
            double lengthSquared = x * x + y * y;
            double t = lengthSquared > 0 ? ((point[0] - a[0]) * x + (point[1] - a[1]) * y) / lengthSquared : 0;
            t = Math.Max(0, Math.Min(1, t));
            return PatchPiece.GetDistance(new double[] { a[0] + t * x, a[1] + t * y }, point);
        }
        private static PatchFace GetPatchFace(int faceId, int[][] loopsEdgeIds, int[][] loopsVertexIds,
                                              double[][] frame, bool mirrored, PatchPlan plan, double[] ringDistances,
                                              int[] edgeImages)
        {
            PatchGraph graph = plan.Graph;
            double[] lengths = graph.CadLengths;
            int numOfCuts = plan.Cuts.Length;
            int[] startVertices = new int[numOfCuts];
            int[] startEdges = new int[numOfCuts];
            double[] startShares = new double[numOfCuts];
            int[] endVertices = new int[numOfCuts];
            int[] endEdges = new int[numOfCuts];
            double[] endShares = new double[numOfCuts];
            for (int c = 0; c < numOfCuts; c++)
            {
                PatchPoint start = plan.Cuts[c].Start;
                PatchPoint end = plan.Cuts[c].End;
                startVertices[c] = start.Vertex;
                startEdges[c] = start.CadEdge;
                startShares[c] = start.IsVertex ? 0 : start.Along / lengths[start.CadEdge];
                endVertices[c] = end.Vertex;
                endEdges[c] = end.CadEdge;
                endShares[c] = end.IsVertex ? 0 : end.Along / lengths[end.CadEdge];
            }
            int numOfPatches = plan.Regions.Length;
            bool[] annuli = new bool[numOfPatches];
            int[][] kinds = new int[numOfPatches][];
            int[][] ids = new int[numOfPatches][];
            double[][] fromShares = new double[numOfPatches][];
            double[][] toShares = new double[numOfPatches][];
            int[][] directions = new int[numOfPatches][];
            int[][] edgeTurns = new int[numOfPatches][];
            int[][] cycles = new int[numOfPatches][];
            for (int p = 0; p < numOfPatches; p++)
            {
                PatchRegion region = plan.Regions[p];
                PatchEvaluation evaluation = plan.Evaluations[p];
                annuli[p] = evaluation.IsAnnulus;
                List<PatchPiece> pieces = region.Outer.ToList();
                List<int> pieceCycles = region.Outer.Select(piece => 0).ToList();
                if (annuli[p])
                {
                    pieces.AddRange(region.Holes[0]);
                    pieceCycles.AddRange(region.Holes[0].Select(piece => 1));
                }
                kinds[p] = pieces.Select(piece => piece.Kind).ToArray();
                ids[p] = pieces.Select(piece => piece.Id).ToArray();
                fromShares[p] = pieces.Select(piece => piece.IsCut ? 0 : piece.From / lengths[piece.Id]).ToArray();
                toShares[p] = pieces.Select(piece => piece.IsCut ? 1 : piece.To / lengths[piece.Id]).ToArray();
                directions[p] = annuli[p] ? new int[pieces.Count] : evaluation.Directions.ToArray();
                edgeTurns[p] = annuli[p] ? new int[pieces.Count] : evaluation.EdgeTurns.ToArray();
                cycles[p] = pieceCycles.ToArray();
            }
            double[] frameValues = new double[] { frame[0][0], frame[0][1], frame[0][2], frame[1][0], frame[1][1],
                                                  frame[1][2], frame[2][0], frame[2][1], frame[2][2], frame[3][0],
                                                  frame[3][1], frame[3][2] };
            double[] cutLengths = plan.Cuts.Select(cut => PatchPiece.GetDistance(graph.GetPoint(cut.Start),
                                                                                 graph.GetPoint(cut.End))).ToArray();
            return new PatchFace(faceId, loopsEdgeIds, loopsVertexIds, frameValues, mirrored, startVertices,
                                 startEdges, startShares, endVertices, endEdges, endShares, cutLengths, annuli, kinds,
                                 ids, fromShares, toShares, directions, edgeTurns, cycles, ringDistances, edgeImages);
        }
        /// <summary>
        /// The loops of the face in the plane of its outer loop, each a list of the polylines of its edges, the outer
        /// loop first and counterclockwise, the holes clockwise, with the edge and vertex ids of every loop in that
        /// order: vertex k starts edge k. Null when the edges do not form loops.
        /// </summary>
        public static double[][][][] GetPlaneLoops(FeMesh mesh, VisualizationData vis, int faceId,
                                                   Dictionary<int, int[]> edgeIdVertexIds, out int[][] loopsEdgeIds,
                                                   out int[][] loopsVertexIds, out double[][] frame, out bool mirrored)
        {
            loopsEdgeIds = null;
            loopsVertexIds = null;
            frame = null;
            mirrored = false;
            List<int[]> edgeIdLoops;
            List<int[]> vertexIdLoops;
            if (!SubmapFaceDetector.GetBoundaryLoops(vis, TransfiniteFaceDetector.GetBoundaryEdgeIds(vis, faceId),
                                                     edgeIdVertexIds, out edgeIdLoops, out vertexIdLoops)) return null;
            int numOfLoops = edgeIdLoops.Count;
            if (numOfLoops == 0 || edgeIdLoops.Sum(loop => loop.Length) > PatchPartition.MaxNumOfLoopEdges) return null;
            List<double[]>[][] polylines = new List<double[]>[numOfLoops][];
            for (int l = 0; l < numOfLoops; l++)
            {
                polylines[l] = new List<double[]>[edgeIdLoops[l].Length];
                for (int k = 0; k < polylines[l].Length; k++)
                {
                    polylines[l][k] = TransfiniteFaceDetector.GetEdgePoints(mesh, vis, edgeIdLoops[l][k],
                                                                            vertexIdLoops[l][k]);
                    if (polylines[l][k] == null || polylines[l][k].Count < 2) return null;
                }
            }
            // The outer loop is the one of the largest area in the plane of all points
            frame = SubmapFaceDetector.GetPlaneFrame(polylines.SelectMany(loop => loop)
                                                               .SelectMany(polyline => polyline).ToList());
            if (frame == null) return null;
            double[][] planeFrame = frame;
            double[][][][] planeLoops = new double[numOfLoops][][][];
            double[] areas = new double[numOfLoops];
            for (int l = 0; l < numOfLoops; l++)
            {
                planeLoops[l] = polylines[l].Select(polyline => polyline.Select(point =>
                                    SubmapFaceDetector.ToPlane(planeFrame, point)).ToArray()).ToArray();
                areas[l] = GetSignedArea(planeLoops[l]);
            }
            int outer = Enumerable.Range(0, numOfLoops).OrderByDescending(l => Math.Abs(areas[l])).First();
            double sign = areas[outer] < 0 ? -1 : 1;
            mirrored = sign < 0;
            int[] order = new int[] { outer }.Concat(Enumerable.Range(0, numOfLoops).Where(l => l != outer)).ToArray();
            double[][][][] loops = new double[numOfLoops][][][];
            loopsEdgeIds = new int[numOfLoops][];
            loopsVertexIds = new int[numOfLoops][];
            for (int o = 0; o < numOfLoops; o++)
            {
                int l = order[o];
                double[][][] loop = planeLoops[l];
                int[] edgeIds = edgeIdLoops[l];
                int[] vertexIds = vertexIdLoops[l];
                if (sign < 0) loop = loop.Select(polyline => polyline.Select(p => new double[] { p[0], -p[1] })
                                                                     .ToArray()).ToArray();
                double area = sign * areas[l];
                if ((o == 0) != (area > 0))
                {
                    int n = loop.Length;
                    loop = Enumerable.Range(0, n).Select(k => loop[n - 1 - k].Reverse().ToArray()).ToArray();
                    edgeIds = Enumerable.Range(0, n).Select(k => edgeIds[n - 1 - k]).ToArray();
                    vertexIds = Enumerable.Range(0, n).Select(k => vertexIds[(n - k) % n]).ToArray();
                }
                loops[o] = loop;
                loopsEdgeIds[o] = edgeIds;
                loopsVertexIds[o] = vertexIds;
            }
            return loops;
        }
        private static double GetSignedArea(double[][][] loop)
        {
            double area = 0;
            foreach (var polyline in loop)
            {
                for (int i = 1; i < polyline.Length; i++)
                    area += polyline[i - 1][0] * polyline[i][1] - polyline[i - 1][1] * polyline[i][0];
            }
            return area / 2;
        }
    }
}
