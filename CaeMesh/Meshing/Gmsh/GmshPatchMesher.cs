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
using CaeMesh.Sweep;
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
    /// edges held, its corners below RaisedScaledJacobian raised by moving the inner nodes, and replaces what gmsh meshed unless it folds or has a corner below MinScaledJacobian.
    /// A hole with a ring is laid on its nodes moved out by the width of the ring; they become inner nodes, and rows
    /// of quads round the hole join them to the nodes of the hole; such a face must reach MinRingScaledJacobian.
    /// </summary>
    public static class GmshPatchMesher
    {
        // Variables
        public const double MinScaledJacobian = 0.3;
        private const int NumOfAnnulusSmoothings = 30;
        private const int NumOfCornerSweeps = 8;
        private const double RaisedScaledJacobian = 0.7;
        private const int IntervalTimeoutSeconds = 5;
        private const int MinNumOfRingRows = 2;
        public const double MinRingScaledJacobian = 0.5;


        /// <summary>
        /// The patches laid on one set of numbers of elements, and how good their mesh is.
        /// </summary>
        private sealed class LaidMesh
        {
            public double[][] Points;
            public int[][] Quads;
            public int NumOfFolded;
            public int NumOfRepeatedEdges;
            public int NumOfOpenRingEdges;
            public double MinScaledJacobian;
        }

        // Methods
        public static bool Mesh(PatchFace face, bool quads, out string reason,
                                double minScaledJacobian = MinScaledJacobian)
        {
            reason = null;
            int surfaceId = face.FaceId;
            // The nodes of every edge in the way its loop runs
            int numOfEdges = face.LoopEdgeIds.Sum(loop => loop.Length);
            List<IntPtr>[] edgeTags = new List<IntPtr>[numOfEdges];
            List<double[]>[] edgeXyz = new List<double[]>[numOfEdges];
            double[][] edgeShares = new double[numOfEdges][];
            double[] edgeLengths = new double[numOfEdges];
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
            // The nodes of a hole with a ring are moved out by its width, and the patches are laid on those
            int numOfLoops = face.LoopEdgeIds.Length;
            double[] ringDistances = new double[numOfLoops];
            if (face.LoopRingDistances != null) Array.Copy(face.LoopRingDistances, ringDistances, numOfLoops);
            bool hasRings = ringDistances.Any(distance => distance > 0);
            List<double[]>[] holeXyz = edgeXyz;
            if (hasRings)
            {
                edgeXyz = (List<double[]>[])holeXyz.Clone();
                first = 0;
                for (int l = 0; l < numOfLoops; l++)
                {
                    int n = face.LoopEdgeIds[l].Length;
                    if (ringDistances[l] > 0)
                    {
                        double[] centre;
                        double radius;
                        int firstEdge = first;
                        if (!PatchFaceDetector.TryGetCircle(Enumerable.Range(0, n).SelectMany(k =>
                                holeXyz[firstEdge + k].Select(face.ToPlane)).ToArray(), out centre, out radius))
                        {
                            reason = "the nodes of its hole with a ring do not lie on a circle";
                            return false;
                        }
                        double ringRadius = radius + ringDistances[l];
                        for (int k = 0; k < n; k++)
                            edgeXyz[first + k] = holeXyz[first + k].Select(xyz => face.FromPlane(
                                                     GetPointAtRadius(face.ToPlane(xyz), centre, ringRadius))).ToList();
                    }
                    first += n;
                }
            }
            // The boundary nodes loop after loop, every edge but its last node, which starts the next edge
            List<IntPtr> boundaryTags = new List<IntPtr>();
            List<double[]> points = new List<double[]>();
            List<double[]> holePoints = new List<double[]>();
            int[][] edgeNodes = new int[numOfEdges][];
            int[] loopStarts = new int[numOfLoops];
            int[] loopCounts = new int[numOfLoops];
            first = 0;
            for (int l = 0; l < face.LoopEdgeIds.Length; l++)
            {
                int n = face.LoopEdgeIds[l].Length;
                int loopStart = points.Count;
                loopStarts[l] = loopStart;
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
                        holePoints.Add(face.ToPlane(holeXyz[e][i]));
                    }
                }
                loopCounts[l] = points.Count - loopStart;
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
            Func<int, int> getCount = edge => edgeTags[edge].Count - 1;
            // The counts and the patches are laid before gmsh's mesh of the face is touched, so a failure of either
            // leaves the free mesh
            LaidMesh laid;
            try
            {
                // A face split along its mirror line takes the same counts on both sides of it where its edges allow
                IntervalSolution solution = SolveCounts(layout, numOfEdges, getCount, layout.MirrorRows.Count > 0);
                if (layout.MirrorRows.Count > 0 && (!solution.HasCounts || solution.ViolatedRows.Count > 0))
                    solution = SolveCounts(layout, numOfEdges, getCount, false);
                if (!solution.HasCounts || solution.ViolatedRows.Count > 0)
                {
                    reason = "no numbers of elements of its cuts fit the numbers of its edges (" + solution.StatusName +
                             ")";
                    return false;
                }
                laid = Lay(face, layout, solution.EdgeIdNumOfElements, edgeNodes, getCount, points, numOfBoundaryNodes,
                           size, out reason);
                if (laid != null && hasRings) laid = AddRings(laid, holePoints, loopStarts, loopCounts, ringDistances);
            }
            catch (Exception ex) when (!(ex is CaeException))
            {
                reason = "its patches could not be laid (" + ex.GetType().Name + ": " + ex.Message + ")";
                return false;
            }
            if (laid == null) return false;
            if (laid.NumOfFolded > 0)
            {
                reason = laid.NumOfFolded + " of the " + laid.Quads.Length + " quads of its patches fold";
                return false;
            }
            if (laid.NumOfRepeatedEdges > 0)
            {
                reason = "its patches do not join along " + laid.NumOfRepeatedEdges + " edges";
                return false;
            }
            if (laid.NumOfOpenRingEdges > 0)
            {
                reason = "the rings round its holes do not join its patches along " + laid.NumOfOpenRingEdges + " edges";
                return false;
            }
            // A face with a ring is worth its rows only with a better worst corner than the ordinary floor
            if (hasRings) minScaledJacobian = Math.Max(minScaledJacobian, MinRingScaledJacobian);
            if (!(laid.MinScaledJacobian >= minScaledJacobian))
            {
                reason = "its patches have a quad corner of the scaled Jacobian " +
                         laid.MinScaledJacobian.ToString("0.###") + ", below " + minScaledJacobian.ToString("0.###");
                return false;
            }
            double[][] pointArray = laid.Points;
            int[][] quadArray = laid.Quads;
            int numOfNodes = pointArray.Length;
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
        /// The worst scaled Jacobian of the mesh the face carries, in its plane, and whether it has triangles.
        /// </summary>
        public static double GetMeshMinScaledJacobian(PatchFace face, out bool hasTriangles)
        {
            int[] elementTypes;
            IntPtr[][] elementTags;
            IntPtr[][] elementNodeTags;
            Gmsh.Model.Mesh.GetElements(out elementTypes, out elementTags, out elementNodeTags, 2, face.FaceId);
            IntPtr[] tags;
            double[] coor;
            Gmsh.Model.Mesh.GetNodes(out tags, out coor, 2, face.FaceId, true, false);
            Dictionary<IntPtr, int> tagIndex = new Dictionary<IntPtr, int>();
            double[][] points = new double[tags.Length][];
            for (int i = 0; i < tags.Length; i++)
            {
                tagIndex[tags[i]] = i;
                points[i] = face.ToPlane(new double[] { coor[3 * i], coor[3 * i + 1], coor[3 * i + 2] });
            }
            hasTriangles = false;
            List<int[]> elements = new List<int[]>();
            for (int t = 0; t < elementTypes.Length; t++)
            {
                int n = elementTypes[t] == (int)GmshElementType.LinearTriangle ? 3 :
                        elementTypes[t] == (int)GmshElementType.LinearQuadrilateral ? 4 : 0;
                if (n == 0) continue;
                if (n == 3 && elementTags[t].Length > 0) hasTriangles = true;
                for (int e = 0; e < elementTags[t].Length; e++)
                    elements.Add(Enumerable.Range(0, n).Select(k => tagIndex[elementNodeTags[t][e * n + k]]).ToArray());
            }
            int[][] elementArray = elements.ToArray();
            return Math.Max(QuadSmoothing.GetMinScaledJacobian(points, elementArray, 1),
                            QuadSmoothing.GetMinScaledJacobian(points, elementArray, -1));
        }
        /// <summary>
        /// The numbers of elements of the parts of the edges and of the cuts, the edges held; mirrored, with the
        /// mirror rows of the layout as well.
        /// </summary>
        private static IntervalSolution SolveCounts(PatchCountLayout layout, int numOfEdges, Func<int, int> getCount,
                                                    bool mirrored)
        {
            IntervalProblem problem = new IntervalProblem(id => id > 0 ? getCount(id - 1) : layout.Targets[id]);
            for (int e = 0; e < numOfEdges; e++) problem.FixEdge(e + 1, getCount(e));
            foreach (var id in layout.Targets.Keys)
            {
                problem.AddEdge(id);
                problem.SetMinimum(id, 1);
            }
            for (int r = 0; r < layout.Rows.Count; r++)
                problem.AddEqualSums("Row " + r, IntervalRowTierEnum.Hard, layout.Rows[r][0], layout.Rows[r][1]);
            for (int r = 0; mirrored && r < layout.MirrorRows.Count; r++)
                problem.AddEqualSums("Mirror row " + r, IntervalRowTierEnum.Hard, layout.MirrorRows[r][0],
                                     layout.MirrorRows[r][1]);
            return problem.Solve(false, IntervalTimeoutSeconds);
        }
        /// <summary>
        /// Lays the patches on the given numbers of elements: the nodes along the cuts, every lattice and annulus, and
        /// the joined mesh smoothed with the boundary nodes held and its worst corners raised. Null, with the reason,
        /// when a part of the layout does not fit.
        /// </summary>
        private static LaidMesh Lay(PatchFace face, PatchCountLayout layout, Dictionary<int, int> counts,
                                    int[][] edgeNodes, Func<int, int> getCount, List<double[]> boundaryPoints,
                                    int numOfBoundaryNodes, double size, out string reason)
        {
            reason = null;
            int numOfEdges = edgeNodes.Length;
            double[][] splits = layout.Splits;
            int[][] segmentIds = layout.SegmentIds;
            int[] cutIds = layout.CutIds;
            List<double[]> points = boundaryPoints.Select(point => (double[])point.Clone()).ToList();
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
                if (index != getCount(e))
                {
                    reason = "the parts of an edge do not add up to it";
                    return null;
                }
            }
            Func<int, int, double, int> getNode = (vertex, edge, share) =>
            {
                if (vertex >= 0) return edgeNodes[vertex][0];
                int j = layout.GetSplitIndex(edge, share);
                return j < 0 ? -1 : edgeNodes[edge][splitNodes[edge][j]];
            };
            int numOfCuts = face.NumberOfCuts;
            int[][] cutNodes = new int[numOfCuts][];
            for (int c = 0; c < numOfCuts; c++)
            {
                int a = getNode(face.CutStartVertices[c], face.CutStartEdges[c], face.CutStartShares[c]);
                int b = getNode(face.CutEndVertices[c], face.CutEndEdges[c], face.CutEndShares[c]);
                if (a < 0 || b < 0)
                {
                    reason = "a cut does not end at a node of the edges";
                    return null;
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
                int firstElement = elements.Count;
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
                                                        counts, points, elements, out reason);
                if (!laid) return null;
                // Every patch turned as the outer loop turns, as a whole, so that a quad of it that folds stays folded
                double area = 0;
                for (int i = firstElement; i < elements.Count; i++)
                    area += GetSignedArea(elements[i].Select(n => points[n]).ToArray());
                if (area < 0)
                {
                    for (int i = firstElement; i < elements.Count; i++) elements[i] = elements[i].Reverse().ToArray();
                }
            }
            // The joined mesh smoothed with the boundary nodes held
            int[][] quadArray = elements.ToArray();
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
            int[] innerNodes = Enumerable.Range(numOfBoundaryNodes, numOfNodes - numOfBoundaryNodes).ToArray();
            if (innerNodes.Length > 0)
                QuadSmoothing.SmoothRegion(pointArray, quadArray, innerNodes, 1, NumOfCornerSweeps, RaisedScaledJacobian);
            LaidMesh mesh = new LaidMesh();
            mesh.Points = pointArray;
            mesh.Quads = quadArray;
            mesh.NumOfFolded = QuadSmoothing.CountFoldedElements(pointArray, quadArray, 1);
            mesh.NumOfRepeatedEdges = CountRepeatedEdges(quadArray);
            mesh.MinScaledJacobian = QuadSmoothing.GetMinScaledJacobian(pointArray, quadArray, 1);
            return mesh;
        }
        /// <summary>
        /// Moves the nodes of every hole with a ring back onto the hole: the nodes the patches were laid on, moved out
        /// by the width of the ring, become inner nodes, and the ring between the two is filled with rows of quads
        /// round the hole, as many as the ring holds elements of the node spacing of the hole and no fewer than
        /// MinNumOfRingRows, their nodes on the straight line from every node of the hole to its node moved out. The
        /// counts of the folded quads and of the repeated edges and the worst corner are those of the whole mesh;
        /// every edge between a ring and the patches must lie in two quads.
        /// </summary>
        private static LaidMesh AddRings(LaidMesh laid, List<double[]> holePoints, int[] loopStarts, int[] loopCounts,
                                         double[] ringDistances)
        {
            List<double[]> points = laid.Points.ToList();
            int[] nodes = Enumerable.Range(0, points.Count).ToArray();
            List<int[]> ringQuads = new List<int[]>();
            List<long> ringEdges = new List<long>();
            for (int l = 0; l < loopStarts.Length; l++)
            {
                if (!(ringDistances[l] > 0)) continue;
                int start = loopStarts[l];
                int count = loopCounts[l];
                double length = 0;
                for (int i = 0; i < count; i++)
                    length += GetDistance(holePoints[start + i], holePoints[start + (i + 1) % count]);
                int numOfRows = Math.Max(MinNumOfRingRows, (int)Math.Round(ringDistances[l] / (length / count)));
                int[][] rows = new int[numOfRows + 1][];
                rows[0] = Enumerable.Range(start, count).ToArray();
                for (int j = 1; j <= numOfRows; j++)
                {
                    rows[j] = new int[count];
                    double t = (double)j / numOfRows;
                    for (int i = 0; i < count; i++)
                    {
                        double[] a = holePoints[start + i];
                        double[] b = laid.Points[start + i];
                        rows[j][i] = points.Count;
                        points.Add(new double[] { a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1]) });
                    }
                }
                for (int i = 0; i < count; i++)
                {
                    points[start + i] = holePoints[start + i];
                    nodes[start + i] = rows[numOfRows][i];
                }
                int firstQuad = ringQuads.Count;
                double area = 0;
                for (int i = 0; i < count; i++)
                {
                    int i1 = (i + 1) % count;
                    ringEdges.Add(GetEdgeKey(rows[numOfRows][i], rows[numOfRows][i1]));
                    for (int j = 0; j < numOfRows; j++)
                    {
                        int[] quad = new int[] { rows[j][i], rows[j][i1], rows[j + 1][i1], rows[j + 1][i] };
                        area += GetSignedArea(quad.Select(n => points[n]).ToArray());
                        ringQuads.Add(quad);
                    }
                }
                if (area < 0)
                {
                    for (int i = firstQuad; i < ringQuads.Count; i++) ringQuads[i] = ringQuads[i].Reverse().ToArray();
                }
            }
            int[][] quadArray = laid.Quads.Select(quad => quad.Select(n => nodes[n]).ToArray()).Concat(ringQuads)
                                    .ToArray();
            double[][] pointArray = points.ToArray();
            Dictionary<long, int> edgeUses = new Dictionary<long, int>();
            foreach (var quad in quadArray)
            {
                for (int i = 0; i < quad.Length; i++)
                {
                    long edge = GetEdgeKey(quad[i], quad[(i + 1) % quad.Length]);
                    int uses;
                    edgeUses.TryGetValue(edge, out uses);
                    edgeUses[edge] = uses + 1;
                }
            }
            LaidMesh mesh = new LaidMesh();
            mesh.Points = pointArray;
            mesh.Quads = quadArray;
            mesh.NumOfFolded = QuadSmoothing.CountFoldedElements(pointArray, quadArray, 1);
            mesh.NumOfRepeatedEdges = CountRepeatedEdges(quadArray);
            mesh.NumOfOpenRingEdges = ringEdges.Count(edge => edgeUses[edge] != 2);
            mesh.MinScaledJacobian = QuadSmoothing.GetMinScaledJacobian(pointArray, quadArray, 1);
            return mesh;
        }
        private static long GetEdgeKey(int a, int b)
        {
            return ((long)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
        }
        private static double[] GetPointAtRadius(double[] point, double[] centre, double radius)
        {
            double scale = radius / GetDistance(centre, point);
            return new double[] { centre[0] + scale * (point[0] - centre[0]), centre[1] + scale * (point[1] - centre[1]) };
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
        /// The edges two quads run along the same way: none when the quads beside every edge run along it in opposite
        /// directions, as on a joined mesh turned one way.
        /// </summary>
        private static int CountRepeatedEdges(int[][] quads)
        {
            HashSet<long> directedEdges = new HashSet<long>();
            int count = 0;
            foreach (var quad in quads)
            {
                for (int i = 0; i < quad.Length; i++)
                {
                    long edge = ((long)quad[i] << 32) | (uint)quad[(i + 1) % quad.Length];
                    if (!directedEdges.Add(edge)) count++;
                }
            }
            return count;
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
