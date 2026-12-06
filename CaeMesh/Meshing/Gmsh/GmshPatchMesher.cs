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
using GmshCommon;

namespace CaeMesh
{
    /// <summary>
    /// Meshes a plane face split into patches (PatchFace) on the nodes gmsh meshed on its edges. The numbers of elements
    /// of the parts of the edges the cuts split and of the cuts are solved for the face alone, the numbers of the edges
    /// held: the parts of an edge add up to it, the sides of a lattice that run one way to those that run back, and
    /// the outer cycle of an annulus to its hole. The nodes of a cut are laid once, straight between its ends, and
    /// shared by the patches beside it; every lattice is laid by SubmapMapping, every annulus by straight radial lines
    /// between its two cycles, turned to meet where they are nearest; the joined mesh is smoothed with the nodes of the
    /// edges held, and replaces what gmsh meshed unless it folds or has a corner below MinScaledJacobian.
    /// </summary>
    public static class GmshPatchMesher
    {
        // Variables
        public const double MinScaledJacobian = 0.3;
        private const int NumOfAnnulusSmoothings = 30;
        private const int IntervalTimeoutSeconds = 5;


        // Methods
        public static bool Mesh(PatchFace face, bool quads, out string reason)
        {
            reason = null;
            int surfaceId = face.FaceId;
            // The nodes of every edge in the way its loop runs
            int numOfEdges = face.LoopEdgeIds.Sum(loop => loop.Length);
            List<IntPtr>[] edgeTags = new List<IntPtr>[numOfEdges];
            List<double[]>[] edgeXyz = new List<double[]>[numOfEdges];
            double[][] edgeShares = new double[numOfEdges][];
            double[] edgeLengths = new double[numOfEdges];
            int[] edgeLoops = new int[numOfEdges];
            int first = 0;
            for (int l = 0; l < face.LoopEdgeIds.Length; l++)
            {
                int[] edgeIds = face.LoopEdgeIds[l];
                int[] vertexIds = face.LoopVertexIds[l];
                int n = edgeIds.Length;
                for (int k = 0; k < n; k++)
                {
                    int e = first + k;
                    List<IntPtr> tags;
                    List<double[]> xyz;
                    GmshThreeBlockMesher.GetSideNodes(surfaceId, vertexIds[k], vertexIds[(k + 1) % n],
                                                      new int[] { edgeIds[k] }, out tags, out xyz);
                    // A closed edge runs along its parameter, which may turn against its loop
                    if (n == 1 && (GetSignedArea(xyz.Select(face.ToPlane).ToArray()) > 0) != (l == 0))
                    {
                        tags.Reverse();
                        xyz.Reverse();
                    }
                    edgeTags[e] = tags;
                    edgeXyz[e] = xyz;
                    edgeLoops[e] = l;
                    double[] alongs = new double[xyz.Count];
                    for (int i = 1; i < xyz.Count; i++) alongs[i] = alongs[i - 1] + GetDistance(xyz[i - 1], xyz[i]);
                    edgeLengths[e] = alongs[xyz.Count - 1];
                    if (!(edgeLengths[e] > 0))
                    {
                        reason = "Edge " + edgeIds[k] + " has no length";
                        return false;
                    }
                    edgeShares[e] = alongs.Select(along => along / edgeLengths[e]).ToArray();
                }
                first += n;
            }
            // The boundary nodes loop after loop, every edge but its last node, which starts the next edge
            List<IntPtr> boundaryTags = new List<IntPtr>();
            List<double[]> points = new List<double[]>();
            int[][] edgeNodes = new int[numOfEdges][];
            first = 0;
            for (int l = 0; l < face.LoopEdgeIds.Length; l++)
            {
                int n = face.LoopEdgeIds[l].Length;
                int loopStart = points.Count;
                for (int k = 0; k < n; k++)
                {
                    int e = first + k;
                    int count = edgeTags[e].Count;
                    edgeNodes[e] = new int[count];
                    for (int i = 0; i < count - 1; i++)
                    {
                        edgeNodes[e][i] = points.Count;
                        boundaryTags.Add(edgeTags[e][i]);
                        points.Add(face.ToPlane(edgeXyz[e][i]));
                    }
                }
                for (int k = 0; k < n; k++)
                {
                    int e = first + k;
                    edgeNodes[e][edgeTags[e].Count - 1] = k + 1 < n ? edgeNodes[e + 1][0] : loopStart;
                }
                first += n;
            }
            int numOfBoundaryNodes = points.Count;
            int numOfOuterNodes = Enumerable.Range(0, face.LoopEdgeIds[0].Length).Sum(e => edgeTags[e].Count - 1);
            // The numbers of elements of the parts of the edges and of the cuts, the edges held
            double size = edgeLengths.Sum() / edgeTags.Sum(tags => tags.Count - 1);
            int numOfCuts = face.NumberOfCuts;
            double[] cutLengths = new double[numOfCuts];
            for (int c = 0; c < numOfCuts; c++)
            {
                double[] start = GetPoint(face, face.CutStartVertices[c], face.CutStartEdges[c], face.CutStartShares[c],
                                          edgeXyz, edgeShares);
                double[] end = GetPoint(face, face.CutEndVertices[c], face.CutEndEdges[c], face.CutEndShares[c], edgeXyz,
                                        edgeShares);
                cutLengths[c] = GetDistance(start, end);
            }
            Func<int, int> getEdgeCount = id => edgeTags[id - 1].Count - 1;
            PatchCountLayout layout;
            try
            {
                layout = new PatchCountLayout(face, e => e + 1, getEdgeCount, cutLengths, size, -1);
            }
            catch (ArgumentException ex)
            {
                reason = ex.Message;
                return false;
            }
            IntervalProblem problem = new IntervalProblem(id => id > 0 ? getEdgeCount(id) : layout.Targets[id]);
            for (int e = 0; e < numOfEdges; e++) problem.FixEdge(e + 1, edgeTags[e].Count - 1);
            foreach (var id in layout.Targets.Keys)
            {
                problem.AddEdge(id);
                problem.SetMinimum(id, 1);
            }
            for (int r = 0; r < layout.Rows.Count; r++)
                problem.AddEqualSums("Row " + r, IntervalRowTierEnum.Hard, layout.Rows[r][0], layout.Rows[r][1]);
            IntervalSolution solution = problem.Solve(false, IntervalTimeoutSeconds);
            if (!solution.HasCounts || solution.ViolatedRows.Count > 0)
            {
                reason = "no numbers of elements of its cuts fit the numbers of its edges (" + solution.StatusName + ")";
                return false;
            }
            double[][] splits = layout.Splits;
            int[][] segmentIds = layout.SegmentIds;
            int[] cutIds = layout.CutIds;
            Dictionary<int, int> counts = solution.EdgeIdNumOfElements;
            // The nodes where the cuts end, and the nodes along the cuts
            int[][] splitNodes = new int[numOfEdges][];
            for (int e = 0; e < numOfEdges; e++)
            {
                splitNodes[e] = new int[splits[e].Length];
                int index = 0;
                for (int j = 0; j < splits[e].Length; j++)
                {
                    splitNodes[e][j] = index;
                    if (j < segmentIds[e].Length) index += counts[segmentIds[e][j]];
                }
                if (index != edgeTags[e].Count - 1)
                {
                    reason = "the parts of an edge do not add up to it";
                    return false;
                }
            }
            Func<int, int, double, int> getNode = (vertex, edge, share) =>
            {
                if (vertex >= 0) return edgeNodes[vertex][0];
                int j = layout.GetSplitIndex(edge, share);
                return j < 0 ? -1 : edgeNodes[edge][splitNodes[edge][j]];
            };
            int[][] cutNodes = new int[numOfCuts][];
            for (int c = 0; c < numOfCuts; c++)
            {
                int a = getNode(face.CutStartVertices[c], face.CutStartEdges[c], face.CutStartShares[c]);
                int b = getNode(face.CutEndVertices[c], face.CutEndEdges[c], face.CutEndShares[c]);
                if (a < 0 || b < 0)
                {
                    reason = "a cut does not end at a node of the edges";
                    return false;
                }
                int count = counts[cutIds[c]];
                cutNodes[c] = new int[count + 1];
                cutNodes[c][0] = a;
                cutNodes[c][count] = b;
                for (int i = 1; i < count; i++)
                {
                    double t = (double)i / count;
                    cutNodes[c][i] = points.Count;
                    points.Add(new double[] { points[a][0] + t * (points[b][0] - points[a][0]),
                                              points[a][1] + t * (points[b][1] - points[a][1]) });
                }
            }
            // The patches
            List<int[]> elements = new List<int[]>();
            for (int p = 0; p < face.NumberOfPatches; p++)
            {
                int m = face.PieceKinds[p].Length;
                int[][] pieceNodes = new int[m][];
                for (int i = 0; i < m; i++)
                {
                    int kind = face.PieceKinds[p][i];
                    int id = face.PieceIds[p][i];
                    if (kind == PatchPiece.EdgePart)
                    {
                        int from = splitNodes[id][layout.GetSplitIndex(id, face.PieceFromShares[p][i])];
                        int to = splitNodes[id][layout.GetSplitIndex(id, face.PieceToShares[p][i])];
                        pieceNodes[i] = Enumerable.Range(from, to - from + 1).Select(n => edgeNodes[id][n]).ToArray();
                    }
                    else if (kind == PatchPiece.ForwardCut) pieceNodes[i] = cutNodes[id];
                    else pieceNodes[i] = cutNodes[id].Reverse().ToArray();
                }
                bool laid = face.Annuli[p] ? LayAnnulus(face, p, pieceNodes, points, size, elements, out reason) :
                                             LayLattice(face, p, pieceNodes, layout.SideIds[p], layout.SideDirections[p],
                                                        counts,
                                                        points, elements, out reason);
                if (!laid) return false;
            }
            // Every element turned as the outer loop turns, the joined mesh smoothed with the boundary nodes held
            int[][] quadArray = elements.Select(element =>
                GetSignedArea(element.Select(n => points[n]).ToArray()) < 0 ? element.Reverse().ToArray() : element)
                                        .ToArray();
            double[][] pointArray = points.ToArray();
            int numOfNodes = pointArray.Length;
            int[][] neighbours = ThreeBlockMapping.GetNeighbours(numOfNodes, quadArray.ToList());
            int[] cornerStart;
            int[] cornerQuads;
            int[] cornerIndices;
            QuadSmoothing.GetCorners(quadArray, numOfNodes, numOfBoundaryNodes, out cornerStart, out cornerQuads,
                                     out cornerIndices);
            if (QuadSmoothing.CountFoldedElements(pointArray, quadArray, 1) > 0)
                QuadSmoothing.Untangle(pointArray, neighbours, quadArray, cornerStart, cornerQuads, cornerIndices,
                                       numOfBoundaryNodes, 1);
            QuadSmoothing.LowerConditionEnergy(pointArray, neighbours, quadArray, cornerStart, cornerQuads,
                                               cornerIndices, numOfBoundaryNodes, 1);
            int numOfFolded = QuadSmoothing.CountFoldedElements(pointArray, quadArray, 1);
            if (numOfFolded > 0)
            {
                reason = numOfFolded + " of the " + quadArray.Length + " quads of its patches fold";
                return false;
            }
            double minScaledJacobian = QuadSmoothing.GetMinScaledJacobian(pointArray, quadArray, 1);
            if (!(minScaledJacobian >= MinScaledJacobian))
            {
                reason = "its patches have a quad corner of the scaled Jacobian " + minScaledJacobian.ToString("0.###") +
                         ", below " + MinScaledJacobian;
                return false;
            }
            // The inner nodes in space and on the surface
            List<double[]> innerXyz = new List<double[]>();
            for (int n = numOfBoundaryNodes; n < numOfNodes; n++) innerXyz.Add(face.FromPlane(pointArray[n]));
            double[][] innerUv = innerXyz.Count == 0 ? new double[0][] :
                                 GmshThreeBlockMesher.GetParametricCoordinates(surfaceId, innerXyz);
            List<double[]> outerXyz = Enumerable.Range(0, numOfOuterNodes)
                                                .Select(n => face.FromPlane(pointArray[n])).ToList();
            double[][] outerUv = GmshThreeBlockMesher.GetParametricCoordinates(surfaceId, outerXyz);
            GmshThreeBlockMesher.ReplaceSurfaceMesh(surfaceId, boundaryTags.ToArray(), outerUv, quadArray, innerUv,
                                                    innerXyz.ToArray(), quads);
            return true;
        }
        /// <summary>
        /// Lays the lattice of the patch by SubmapMapping on the nodes of its logical sides, each piece split into its
        /// parts of as many elements, and adds its inner nodes and its quads.
        /// </summary>
        private static bool LayLattice(PatchFace face, int p, int[][] pieceNodes, List<int[]> sideIds,
                                       List<int> sideDirections, Dictionary<int, int> counts, List<double[]> points,
                                       List<int[]> elements, out string reason)
        {
            reason = null;
            int numOfSides = sideIds.Count;
            int[][] sideNodes = new int[numOfSides][];
            for (int s = 0; s < numOfSides; s++)
            {
                int i = sideIds[s][0];
                int q = sideIds[s][1];
                int count = counts[sideIds[s][2]];
                sideNodes[s] = pieceNodes[i].Skip(q * count).Take(count + 1).ToArray();
                if (sideNodes[s].Length != count + 1)
                {
                    reason = "a piece of a patch does not split into its parts";
                    return false;
                }
            }
            double[][][] edgeUv = sideNodes.Select(nodes => nodes.Select(n => points[n]).ToArray()).ToArray();
            double[][][] edgeXyz = edgeUv.Select(uvs => uvs.Select(uv => new double[] { uv[0], uv[1], 0 }).ToArray())
                                         .ToArray();
            SubmapGrid grid;
            try
            {
                grid = SubmapMapping.Map(sideDirections.ToArray(), edgeUv, edgeXyz, null);
            }
            catch (CaeException ex)
            {
                reason = ex.Message;
                return false;
            }
            int[] gridNodes = new int[grid.NumberOfBoundaryNodes + grid.NumberOfInnerNodes];
            for (int s = 0; s < numOfSides; s++)
            {
                for (int i = 0; i < sideNodes[s].Length - 1; i++) gridNodes[grid.GetBoundaryNodeId(s, i)] = sideNodes[s][i];
            }
            for (int n = 0; n < grid.NumberOfInnerNodes; n++)
            {
                gridNodes[grid.NumberOfBoundaryNodes + n] = points.Count;
                points.Add(grid.InnerUv[n]);
            }
            foreach (var quad in grid.Quads) elements.Add(quad.Select(n => gridNodes[n]).ToArray());
            return true;
        }
        /// <summary>
        /// Lays the annulus of the patch between its outer cycle and its hole, the nodes of the hole turned to the
        /// place nearest to those of the outer cycle, in as many rows as the gap holds elements of the given size, and
        /// adds its inner nodes and its quads.
        /// </summary>
        private static bool LayAnnulus(PatchFace face, int p, int[][] pieceNodes, List<double[]> points, double size,
                                       List<int[]> elements, out string reason)
        {
            reason = null;
            List<int> outer = new List<int>();
            List<int> hole = new List<int>();
            for (int i = 0; i < pieceNodes.Length; i++)
            {
                List<int> cycle = face.PieceCycles[p][i] == 0 ? outer : hole;
                for (int n = 0; n < pieceNodes[i].Length - 1; n++) cycle.Add(pieceNodes[i][n]);
            }
            hole.Reverse();
            int count = outer.Count;
            if (hole.Count != count || count < 3)
            {
                reason = "the cycles of an annulus carry different numbers of elements";
                return false;
            }
            double[][] outerPoints = outer.Select(n => points[n]).ToArray();
            double[][] holePoints = hole.Select(n => points[n]).ToArray();
            int shift = PatchPartition.GetAnnulusShift(outerPoints, holePoints, count);
            double outerLength = 0;
            double holeLength = 0;
            for (int i = 0; i < count; i++)
            {
                outerLength += GetDistance(outerPoints[i], outerPoints[(i + 1) % count]);
                holeLength += GetDistance(holePoints[i], holePoints[(i + 1) % count]);
            }
            double area = Math.Abs(GetSignedArea(outerPoints)) - Math.Abs(GetSignedArea(holePoints));
            int numOfRows = Math.Max(1, (int)Math.Round(area / (0.5 * (outerLength + holeLength)) / size));
            int[][] rows = new int[numOfRows + 1][];
            rows[0] = Enumerable.Range(0, count).Select(i => hole[(i + shift) % count]).ToArray();
            rows[numOfRows] = outer.ToArray();
            for (int j = 1; j < numOfRows; j++)
            {
                rows[j] = new int[count];
                double t = (double)j / numOfRows;
                for (int i = 0; i < count; i++)
                {
                    double[] a = points[rows[0][i]];
                    double[] b = points[rows[numOfRows][i]];
                    rows[j][i] = points.Count;
                    points.Add(new double[] { a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1]) });
                }
            }
            for (int iteration = 0; iteration < NumOfAnnulusSmoothings; iteration++)
            {
                for (int j = 1; j < numOfRows; j++)
                {
                    for (int i = 0; i < count; i++)
                    {
                        double[] left = points[rows[j][(i + count - 1) % count]];
                        double[] right = points[rows[j][(i + 1) % count]];
                        double[] below = points[rows[j - 1][i]];
                        double[] above = points[rows[j + 1][i]];
                        points[rows[j][i]] = new double[] { 0.25 * (left[0] + right[0] + below[0] + above[0]),
                                                            0.25 * (left[1] + right[1] + below[1] + above[1]) };
                    }
                }
            }
            for (int j = 0; j < numOfRows; j++)
            {
                for (int i = 0; i < count; i++)
                {
                    int i1 = (i + 1) % count;
                    elements.Add(new int[] { rows[j][i], rows[j][i1], rows[j + 1][i1], rows[j + 1][i] });
                }
            }
            return true;
        }
        /// <summary>
        /// The point in the plane of a vertex, or of the point at the share of the length of an edge.
        /// </summary>
        private static double[] GetPoint(PatchFace face, int vertex, int edge, double share, List<double[]>[] edgeXyz,
                                         double[][] edgeShares)
        {
            if (vertex >= 0) return face.ToPlane(edgeXyz[vertex][0]);
            double[] shares = edgeShares[edge];
            for (int i = 1; i < shares.Length; i++)
            {
                if (shares[i] < share && i < shares.Length - 1) continue;
                double span = shares[i] - shares[i - 1];
                double t = span > 0 ? Math.Max(0, Math.Min(1, (share - shares[i - 1]) / span)) : 0;
                double[] a = edgeXyz[edge][i - 1];
                double[] b = edgeXyz[edge][i];
                return face.ToPlane(new double[] { a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1]),
                                                   a[2] + t * (b[2] - a[2]) });
            }
            return face.ToPlane(edgeXyz[edge][0]);
        }
        private static double GetDistance(double[] a, double[] b)
        {
            double sum = 0;
            for (int d = 0; d < a.Length; d++) sum += (b[d] - a[d]) * (b[d] - a[d]);
            return Math.Sqrt(sum);
        }
        private static double GetSignedArea(double[][] polygon)
        {
            double area = 0;
            for (int i = 0; i < polygon.Length; i++)
            {
                double[] a = polygon[i];
                double[] b = polygon[(i + 1) % polygon.Length];
                area += a[0] * b[1] - b[0] * a[1];
            }
            return 0.5 * area;
        }
    }
}
