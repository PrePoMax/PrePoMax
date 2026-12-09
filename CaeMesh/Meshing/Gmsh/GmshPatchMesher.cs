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
    /// </summary>
    public static class GmshPatchMesher
    {
        // Variables
        public const double MinScaledJacobian = 0.3;
        private const int NumOfAnnulusSmoothings = 30;
        private const int NumOfCornerSweeps = 8;
        private const double RaisedScaledJacobian = 0.7;
        private const int IntervalTimeoutSeconds = 5;
        public const int MinNumOfStripRows = 4;
        /// <summary>
        /// How many times the angle per element the curvature sizing asks for the normal of a curved face may turn
        /// through along an edge of a quad of its patches.
        /// </summary>
        private const double MaxCellTurnFactor = 1.5;


        /// <summary>
        /// The patches laid on one set of numbers of elements, and how good their mesh is.
        /// </summary>
        private sealed class LaidMesh
        {
            public double[][] Points;
            public int[][] Quads;
            public int NumOfFolded;
            public int NumOfRepeatedEdges;
            public double MinScaledJacobian;
            public double[][] InnerXyz;
            public double[][] InnerUv;
            public double MaxCellTurnDeg;
        }

        // Methods
        public static bool Mesh(PatchFace face, bool quads, out string reason,
                                double minScaledJacobian = MinScaledJacobian)
        {
            reason = null;
            int surfaceId = face.FaceId;
            PatchChart chart = null;
            if (face.IsCharted)
            {
                chart = PatchChart.FromGmshSurface(face, out reason);
                if (chart == null) return false;
            }
            Func<double[], double[]> toPlane = chart != null ? chart.ToPlane : (Func<double[], double[]>)face.ToPlane;
            Func<double[], double[]> fromPlane = chart != null ? chart.FromPlane :
                                                                 (Func<double[], double[]>)face.FromPlane;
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
                    if (n == 1 && (GetSignedArea(xyz.Select(toPlane).ToArray()) > 0) != (l == 0))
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
                        points.Add(toPlane(edgeXyz[e][i]));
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
                double[] start = GetPoint(toPlane, face.CutStartVertices[c], face.CutStartEdges[c], face.CutStartShares[c],
                                          edgeXyz, edgeShares);
                double[] end = GetPoint(toPlane, face.CutEndVertices[c], face.CutEndEdges[c], face.CutEndShares[c], edgeXyz,
                                        edgeShares);
                if (chart == null) cutLengths[c] = GetDistance(start, end);
                else chart.Lift(start, end, out cutLengths[c], out _);
            }
            Func<int, int> getEdgeCount = id => edgeTags[id - 1].Count - 1;
            Func<int, int> getCount = edge => edgeTags[edge].Count - 1;
            // The counts and the patches are laid before gmsh's mesh of the face is touched, so a failure of either
            // leaves the free mesh
            LaidMesh laid;
            try
            {
                laid = face.IsLaidAsStrip ?
                       LayStrip(face, chart, edgeNodes, edgeXyz, points, numOfBoundaryNodes, out reason) :
                       LayPatches(face, chart, cutLengths, size, numOfEdges, getEdgeCount, getCount, edgeNodes,
                                  points, numOfBoundaryNodes, out reason);
            }
            catch (Exception ex) when (!(ex is CaeException))
            {
                reason = "its patches could not be laid (" + ex.GetType().Name + ": " + ex.Message + ")";
                return false;
            }
            if (laid == null) return false;
            // A curved face takes at every node of its boundary as many elements as the boundary rule gives its angle in
            // space
            if (chart != null)
            {
                reason = GetBoundaryIncidenceReason(face, laid.Quads, edgeNodes, edgeXyz, laid.Points);
                if (reason != null) return false;
            }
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
            if (!(laid.MinScaledJacobian >= minScaledJacobian))
            {
                reason = "its patches have a quad corner of the scaled Jacobian " +
                         laid.MinScaledJacobian.ToString("0.###") + ", below " + minScaledJacobian.ToString("0.###");
                return false;
            }
            // The quads of a curved face are no coarser across its curvature than the curvature sizing asks
            double elementsPerTurn = Gmsh.Option.GetNumber("Mesh.MeshSizeFromCurvature");
            if (chart != null && elementsPerTurn > 0 && laid.MaxCellTurnDeg > MaxCellTurnFactor * 360 / elementsPerTurn)
            {
                reason = "its surface turns by " + laid.MaxCellTurnDeg.ToString("0.#") + " deg along an edge of a quad " +
                         "of its patches, more than " + MaxCellTurnFactor + " times the " +
                         (360 / elementsPerTurn).ToString("0.#") + " deg per element the curvature sizing asks for";
                return false;
            }
            double[][] pointArray = laid.Points;
            int[][] quadArray = laid.Quads;
            int numOfNodes = pointArray.Length;
            // The inner nodes in space and on the surface; those of a chart were placed on it as they were laid
            List<double[]> innerXyz = new List<double[]>();
            double[][] innerUv;
            if (chart != null)
            {
                innerXyz.AddRange(laid.InnerXyz);
                innerUv = laid.InnerUv;
            }
            else
            {
                for (int n = numOfBoundaryNodes; n < numOfNodes; n++) innerXyz.Add(face.FromPlane(pointArray[n]));
                innerUv = innerXyz.Count == 0 ? new double[0][] :
                          GmshThreeBlockMesher.GetParametricCoordinates(surfaceId, innerXyz);
            }
            List<double[]> outerXyz = Enumerable.Range(0, numOfOuterNodes)
                                                .Select(n => fromPlane(pointArray[n])).ToList();
            double[][] outerUv = GmshThreeBlockMesher.GetParametricCoordinates(surfaceId, outerXyz);
            GmshThreeBlockMesher.ReplaceSurfaceMesh(surfaceId, boundaryTags.ToArray(), outerUv, quadArray, innerUv,
                                                    innerXyz.ToArray(), quads);
            return true;
        }
        /// <summary>
        /// Why the quads leave another number of elements at a node of the boundary than the boundary rule gives its
        /// angle (PatchFace.GetCornerCount): two inside an edge, and at a vertex the number for the angle between the
        /// first segments of its edges in space, the larger angle when the loop turns back there in the plane; null
        /// when every node has its number.
        /// </summary>
        private static string GetBoundaryIncidenceReason(PatchFace face, int[][] quads, int[][] edgeNodes,
                                                         List<double[]>[] edgeXyz, double[][] points)
        {
            int[] numOfNodeElements = new int[points.Length];
            foreach (var quad in quads)
            {
                foreach (var node in quad) numOfNodeElements[node]++;
            }
            int first = 0;
            foreach (var loop in face.LoopEdgeIds)
            {
                int n = loop.Length;
                for (int k = 0; k < n; k++)
                {
                    int e = first + k;
                    int before = first + (k + n - 1) % n;
                    int[] nodes = edgeNodes[e];
                    for (int i = 1; i < nodes.Length - 1; i++)
                    {
                        if (numOfNodeElements[nodes[i]] == 2) continue;
                        return "its patches leave " + numOfNodeElements[nodes[i]] + " elements at a node inside Edge " +
                               loop[k];
                    }
                    double angleDeg = GetVertexAngleDeg(edgeNodes, edgeXyz, points, before, e);
                    int expected = PatchFace.GetCornerCount(angleDeg);
                    if (numOfNodeElements[nodes[0]] == expected) continue;
                    return "its patches leave " + numOfNodeElements[nodes[0]] + " elements at the vertex where Edge " +
                           loop[k] + " starts, whose angle of " + angleDeg.ToString("0.#") + " deg asks for " + expected;
                }
                first += n;
            }
            return null;
        }
        /// <summary>
        /// The angle on the face in space at the vertex between the edges before and after, by their indices over all
        /// loops: between the first segments of the edges, the larger angle when the loop turns back there in the plane.
        /// </summary>
        private static double GetVertexAngleDeg(int[][] edgeNodes, List<double[]>[] edgeXyz, IList<double[]> points,
                                                int before, int after)
        {
            double[] vertex = edgeXyz[after][0];
            double[] a = edgeXyz[before][edgeXyz[before].Count - 2];
            double[] b = edgeXyz[after][1];
            double[] u = new double[] { a[0] - vertex[0], a[1] - vertex[1], a[2] - vertex[2] };
            double[] w = new double[] { b[0] - vertex[0], b[1] - vertex[1], b[2] - vertex[2] };
            double cosine = (u[0] * w[0] + u[1] * w[1] + u[2] * w[2]) /
                            Math.Sqrt((u[0] * u[0] + u[1] * u[1] + u[2] * u[2]) * (w[0] * w[0] + w[1] * w[1] + w[2] * w[2]));
            double angleDeg = Math.Acos(Math.Max(-1, Math.Min(1, cosine))) * 180 / Math.PI;
            int[] beforeNodes = edgeNodes[before];
            double[] pv = points[edgeNodes[after][0]];
            double[] pa = points[beforeNodes[beforeNodes.Length - 2]];
            double[] pb = points[edgeNodes[after][1]];
            double cross = (pb[0] - pv[0]) * (pa[1] - pv[1]) - (pb[1] - pv[1]) * (pa[0] - pv[0]);
            return cross < 0 ? 360 - angleDeg : angleDeg;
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
        /// The counts of the cuts and of the parts of the edges solved for the edges held, and the patches laid on them;
        /// null with the reason when no counts fit or a patch does not.
        /// </summary>
        private static LaidMesh LayPatches(PatchFace face, PatchChart chart, double[] cutLengths, double size,
                                           int numOfEdges, Func<int, int> getEdgeCount, Func<int, int> getCount,
                                           int[][] edgeNodes, List<double[]> points, int numOfBoundaryNodes,
                                           out string reason)
        {
            PatchCountLayout layout;
            try
            {
                layout = new PatchCountLayout(face, e => e + 1, getEdgeCount, cutLengths, size, -1);
            }
            catch (ArgumentException ex)
            {
                reason = ex.Message;
                return null;
            }
            // A face split along its mirror line takes the same counts on both sides of it where its edges allow
            IntervalSolution solution = SolveCounts(face, layout, numOfEdges, getCount, layout.MirrorRows.Count > 0);
            if (layout.MirrorRows.Count > 0 && (!solution.HasCounts || solution.ViolatedRows.Count > 0))
                solution = SolveCounts(face, layout, numOfEdges, getCount, false);
            if (!solution.HasCounts || solution.ViolatedRows.Count > 0)
            {
                reason = "no numbers of elements of its cuts fit the numbers of its edges (" + solution.StatusName + ")";
                return null;
            }
            return Lay(face, chart, layout, solution.EdgeIdNumOfElements, edgeNodes, getCount, points,
                       numOfBoundaryNodes, size, out reason);
        }
        /// <summary>
        /// The numbers of elements of the parts of the edges and of the cuts, the edges held; mirrored, with the
        /// mirror rows of the layout as well.
        /// </summary>
        private static IntervalSolution SolveCounts(PatchFace face, PatchCountLayout layout, int numOfEdges,
                                                    Func<int, int> getCount, bool mirrored)
        {
            IntervalProblem problem = new IntervalProblem(id => id > 0 ? getCount(id - 1) : layout.Targets[id]);
            for (int e = 0; e < numOfEdges; e++) problem.FixEdge(e + 1, getCount(e));
            foreach (var id in layout.Targets.Keys)
            {
                problem.AddEdge(id);
                problem.SetMinimum(id, 1);
            }
            double elementsPerTurn = Gmsh.Option.GetNumber("Mesh.MeshSizeFromCurvature");
            for (int c = 0; c < layout.CutIds.Length; c++)
                problem.SetMinimum(layout.CutIds[c], face.GetCutMinimum(c, elementsPerTurn));
            for (int r = 0; r < layout.Rows.Count; r++)
                problem.AddEqualSums("Row " + r, IntervalRowTierEnum.Hard, layout.Rows[r][0], layout.Rows[r][1]);
            for (int r = 0; mirrored && r < layout.MirrorRows.Count; r++)
                problem.AddEqualSums("Mirror row " + r, IntervalRowTierEnum.Hard, layout.MirrorRows[r][0],
                                     layout.MirrorRows[r][1]);
            return problem.Solve(false, IntervalTimeoutSeconds);
        }
        /// <summary>
        /// Lays the patches on the given numbers of elements: the nodes along the cuts, every lattice and annulus, and
        /// the joined mesh smoothed with the boundary nodes held and its worst corners raised. In the chart of a curved
        /// face the inner nodes are then placed on the surface, and the folds and the worst corner are those in space.
        /// Null, with the reason, when a part of the layout does not fit.
        /// </summary>
        private static LaidMesh Lay(PatchFace face, PatchChart chart, PatchCountLayout layout,
                                    Dictionary<int, int> counts,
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
            return SmoothAndPlace(face, chart, points, elements, numOfBoundaryNodes, out reason);
        }
        /// <summary>
        /// The joined mesh smoothed with the boundary nodes held and its worst corners raised; in the chart of a curved
        /// face the inner nodes are then placed on the surface, and the folds and the worst corner are those in space.
        /// </summary>
        private static LaidMesh SmoothAndPlace(PatchFace face, PatchChart chart, List<double[]> points,
                                               List<int[]> elements, int numOfBoundaryNodes, out string reason)
        {
            reason = null;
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
            if (chart != null && mesh.NumOfFolded == 0)
            {
                int numOfFoldedInSpace;
                double minScaledJacobianInSpace;
                mesh.InnerXyz = chart.MapToSurface(face.FaceId, pointArray, numOfBoundaryNodes, quadArray,
                                                   out mesh.InnerUv, out numOfFoldedInSpace,
                                                   out minScaledJacobianInSpace, out mesh.MaxCellTurnDeg, out reason);
                if (mesh.InnerXyz == null) return null;
                mesh.NumOfFolded = numOfFoldedInSpace;
                mesh.MinScaledJacobian = minScaledJacobianInSpace;
            }
            return mesh;
        }
        /// <summary>
        /// Lays the face as one transition strip between the four corners it names, by the plan of its counts and of the
        /// corners inside its sides, vertices whose angle in space the boundary rule gives one element (PatchStripPlan):
        /// the collar rows along the start side, their corner quads and joins, the transitions, and the rows of the end
        /// side. Every node line is laid by the transfinite map of the four sides in the chart, a collar line segment by
        /// segment. Null with the reason when the plan or the counts leave no strip.
        /// </summary>
        private static LaidMesh LayStrip(PatchFace face, PatchChart chart, int[][] edgeNodes, List<double[]>[] edgeXyz,
                                         List<double[]> boundaryPoints, int numOfBoundaryNodes, out string reason)
        {
            reason = null;
            int[] corners = face.StripCorners;
            if (corners == null || face.LoopEdgeIds.Length != 1)
            {
                reason = "it has no four corners for a transition strip";
                return null;
            }
            int numOfLoopEdges = face.LoopEdgeIds[0].Length;
            // The nodes of every side and the segments its inner corners split it into
            int[][] sideNodes = new int[4][];
            List<int>[] sideCornerNodes = new List<int>[4];
            for (int s = 0; s < 4; s++)
            {
                List<int> nodes = new List<int>();
                sideCornerNodes[s] = new List<int>();
                for (int e = corners[s]; e != corners[(s + 1) % 4]; e = (e + 1) % numOfLoopEdges)
                {
                    if (nodes.Count > 0)
                    {
                        int before = (e + numOfLoopEdges - 1) % numOfLoopEdges;
                        double angleDeg = GetVertexAngleDeg(edgeNodes, edgeXyz, boundaryPoints, before, e);
                        if (PatchFace.GetCornerCount(angleDeg) == 1) sideCornerNodes[s].Add(nodes.Count - 1);
                    }
                    nodes.AddRange(nodes.Count == 0 ? edgeNodes[e] : edgeNodes[e].Skip(1));
                }
                sideNodes[s] = nodes.ToArray();
            }
            int[][] sideSegmentCounts = new int[4][];
            for (int s = 0; s < 4; s++)
            {
                int[] bounds = new int[] { 0 }.Concat(sideCornerNodes[s]).Concat(new int[] { sideNodes[s].Length - 1 })
                                                .ToArray();
                sideSegmentCounts[s] = Enumerable.Range(0, bounds.Length - 1).Select(i => bounds[i + 1] - bounds[i])
                                                 .ToArray();
            }
            PatchStripPlan plan = null;
            for (int rowSide = 0; rowSide < 2 && plan == null; rowSide++)
            {
                string planReason;
                plan = PatchStripPlan.Create(sideSegmentCounts, rowSide, out planReason);
                if (reason == null) reason = planReason;
            }
            if (plan == null) return null;
            reason = null;
            int first = plan.StartSide;
            int[] start = sideNodes[first];
            int[] endSide = sideNodes[(first + 1) % 4];
            int[] end = sideNodes[(first + 2) % 4].Reverse().ToArray();
            int[] startSide = sideNodes[(first + 3) % 4].Reverse().ToArray();
            int numOfRows = plan.NumOfRows;
            int numOfCollarRows = plan.NumOfCollarRows;
            int[] startCorners = new int[] { 0 }.Concat(sideCornerNodes[first])
                                                .Concat(new int[] { start.Length - 1 }).ToArray();
            int m = end.Length - 1;
            List<double[]> points = boundaryPoints.Select(point => (double[])point.Clone()).ToList();
            Func<int[], double[][]> getPolyline = nodes => nodes.Select(node => points[node]).ToArray();
            double[][] startLine = getPolyline(start);
            double[][] endLine = getPolyline(end);
            double[][] startSideLine = getPolyline(startSide);
            double[][] endSideLine = getPolyline(endSide);
            double[] startShares = GetShares(startLine);
            double[] endShares = GetShares(endLine);
            double[] startSideShares = GetShares(startSideLine);
            double[] endSideShares = GetShares(endSideLine);
            Func<double, double, double[]> map = (u, t) =>
            {
                double[] a = GetPointAtShare(startLine, startShares, u);
                double[] b = GetPointAtShare(endLine, endShares, u);
                double[] c = GetPointAtShare(startSideLine, startSideShares, t);
                double[] d = GetPointAtShare(endSideLine, endSideShares, t);
                double[] result = new double[2];
                for (int k = 0; k < 2; k++)
                    result[k] = (1 - t) * a[k] + t * b[k] + (1 - u) * c[k] + u * d[k] -
                                ((1 - u) * (1 - t) * startLine[0][k] + u * (1 - t) * startLine[startLine.Length - 1][k] +
                                 (1 - u) * t * endLine[0][k] + u * t * endLine[m][k]);
                return result;
            };
            // The node lines: the collar lines segment by segment, or line 1 like the start side, then the lines of the
            // end side
            int[][] lines = new int[numOfRows + 1][];
            lines[0] = start;
            lines[numOfRows] = end;
            int lastStartLine = Math.Max(numOfCollarRows, 1);
            for (int j = 1; j < numOfRows; j++)
            {
                double t = (double)j / numOfRows;
                List<int> line = new List<int>() { startSide[j] };
                if (j <= lastStartLine)
                {
                    int[] segmentCounts = numOfCollarRows > 0 ? plan.CollarSegmentCounts[j] :
                                                                new int[] { start.Length - 1 };
                    for (int segment = 0; segment < segmentCounts.Length; segment++)
                    {
                        double u0 = startShares[startCorners[segment]];
                        double u1 = startShares[startCorners[segment + 1]];
                        int count = segmentCounts[segment];
                        for (int i = 1; i <= count; i++)
                        {
                            if (segment == segmentCounts.Length - 1 && i == count) break;
                            line.Add(points.Count);
                            points.Add(numOfCollarRows > 0 ? map(u0 + (u1 - u0) * i / count, t) :
                                                             map(startShares[i], t));
                        }
                    }
                }
                else
                {
                    for (int i = 1; i < m; i++)
                    {
                        line.Add(points.Count);
                        points.Add(map(endShares[i], t));
                    }
                }
                line.Add(endSide[j]);
                lines[j] = line.ToArray();
            }
            List<int[]> elements = new List<int[]>();
            Action<int, int, int, int> addQuad = (a, b, c, d) => elements.Add(new int[] { a, b, c, d });
            // The collar rows: the segments straight, joined at every corner by one corner quad
            for (int j = 0; j < numOfCollarRows; j++)
            {
                int[] above = lines[j];
                int[] below = lines[j + 1];
                int[] aboveJoins = new int[] { 0 }.Concat(j == 0 ? startCorners.Skip(1).Take(startCorners.Length - 2) :
                                                                    plan.CollarJoins[j])
                                                   .Concat(new int[] { above.Length - 1 }).ToArray();
                int[] belowJoins = new int[] { 0 }.Concat(plan.CollarJoins[j + 1])
                                                   .Concat(new int[] { below.Length - 1 }).ToArray();
                int numOfSegments = aboveJoins.Length - 1;
                for (int segment = 0; segment < numOfSegments; segment++)
                {
                    int from = aboveJoins[segment] + (segment > 0 ? 1 : 0);
                    int to = aboveJoins[segment + 1] - (segment < numOfSegments - 1 ? 1 : 0);
                    int belowFrom = belowJoins[segment];
                    if (to - from != belowJoins[segment + 1] - belowFrom)
                        throw new CaeException("The collar of the transition strip of Surface " + face.FaceId +
                                               " does not close.");
                    for (int i = 0; i < to - from; i++)
                        addQuad(above[from + i], above[from + i + 1], below[belowFrom + i + 1], below[belowFrom + i]);
                    if (segment < numOfSegments - 1)
                    {
                        int join = aboveJoins[segment + 1];
                        addQuad(above[join - 1], above[join], above[join + 1], below[belowJoins[segment + 1]]);
                    }
                }
            }
            // Without a collar the first row runs straight along the start side
            if (numOfCollarRows == 0)
            {
                for (int i = 0; i < start.Length - 1; i++)
                    addQuad(lines[0][i], lines[0][i + 1], lines[1][i + 1], lines[1][i]);
            }
            // The transitions between the transition line and the next
            int[] low = lines[plan.TransitionLine];
            int[] high = lines[plan.TransitionLine + 1];
            HashSet<int> startSet = new HashSet<int>(plan.TransitionStarts);
            int ih = 0;
            for (int il = 0; il < low.Length - 1;)
            {
                if (!startSet.Contains(il))
                {
                    addQuad(low[il], low[il + 1], high[ih + 1], high[ih]);
                    il++;
                    ih++;
                    continue;
                }
                if (plan.IsReversed)
                {
                    int b0 = low[il];
                    int b1 = low[il + 1];
                    int t0 = high[ih];
                    int t1 = high[ih + 1];
                    int t2 = high[ih + 2];
                    int t3 = high[ih + 3];
                    int p1 = AddTransitionNode(points, t1, b0, b1, true);
                    int p2 = AddTransitionNode(points, t2, b0, b1, false);
                    addQuad(b0, b1, p2, p1);
                    addQuad(b0, p1, t1, t0);
                    addQuad(p1, p2, t2, t1);
                    addQuad(p2, b1, t3, t2);
                    il += 1;
                    ih += 3;
                }
                else
                {
                    int t0 = low[il];
                    int t1 = low[il + 1];
                    int t2 = low[il + 2];
                    int t3 = low[il + 3];
                    int b0 = high[ih];
                    int b1 = high[ih + 1];
                    int p1 = AddTransitionNode(points, t1, b0, b1, true);
                    int p2 = AddTransitionNode(points, t2, b0, b1, false);
                    addQuad(t0, t1, p1, b0);
                    addQuad(t1, t2, p2, p1);
                    addQuad(t2, t3, b1, p2);
                    addQuad(p1, p2, b1, b0);
                    il += 3;
                    ih += 1;
                }
            }
            if (ih != high.Length - 1)
                throw new CaeException("The transitions of the strip of Surface " + face.FaceId + " end at the " + ih +
                                       "th of " + (high.Length - 1) + " elements.");
            // The rows of the end side
            for (int j = plan.TransitionLine + 1; j < numOfRows; j++)
            {
                for (int i = 0; i < m; i++) addQuad(lines[j][i], lines[j][i + 1], lines[j + 1][i + 1], lines[j + 1][i]);
            }
            double area = 0;
            foreach (var element in elements) area += GetSignedArea(element.Select(node => points[node]).ToArray());
            if (area < 0)
            {
                for (int i = 0; i < elements.Count; i++) elements[i] = elements[i].Reverse().ToArray();
            }
            // No irregular inner node in an element on the boundary
            int[] numOfNodeElements = new int[points.Count];
            foreach (var element in elements)
            {
                foreach (var node in element) numOfNodeElements[node]++;
            }
            foreach (var element in elements)
            {
                if (!element.Any(node => node < numOfBoundaryNodes)) continue;
                if (element.Any(node => node >= numOfBoundaryNodes && numOfNodeElements[node] != 4))
                {
                    reason = "its transition strip puts an irregular node in an element on its boundary";
                    return null;
                }
            }
            return SmoothAndPlace(face, chart, points, elements, numOfBoundaryNodes, out reason);
        }
        /// <summary>
        /// Adds the inner node of a transition of three elements to one by the node of the three it is joined to, toward
        /// the first or the second node of the one, and returns it.
        /// </summary>
        private static int AddTransitionNode(List<double[]> points, int three, int one0, int one1, bool towardFirst)
        {
            double w0 = towardFirst ? 2 : 1;
            double w1 = towardFirst ? 1 : 2;
            points.Add(new double[] { (3 * points[three][0] + w0 * points[one0][0] + w1 * points[one1][0]) / 6,
                                      (3 * points[three][1] + w0 * points[one0][1] + w1 * points[one1][1]) / 6 });
            return points.Count - 1;
        }
        private static double[] GetShares(double[][] polyline)
        {
            double[] shares = new double[polyline.Length];
            for (int i = 1; i < polyline.Length; i++) shares[i] = shares[i - 1] + GetDistance(polyline[i - 1], polyline[i]);
            double length = shares[polyline.Length - 1];
            for (int i = 0; i < polyline.Length; i++) shares[i] = length > 0 ? shares[i] / length : 0;
            return shares;
        }
        private static double[] GetPointAtShare(double[][] polyline, double[] shares, double share)
        {
            for (int i = 1; i < polyline.Length; i++)
            {
                if (share > shares[i] && i < polyline.Length - 1) continue;
                double span = shares[i] - shares[i - 1];
                double t = span > 0 ? Math.Max(0, Math.Min(1, (share - shares[i - 1]) / span)) : 0;
                return new double[] { polyline[i - 1][0] + t * (polyline[i][0] - polyline[i - 1][0]),
                                      polyline[i - 1][1] + t * (polyline[i][1] - polyline[i - 1][1]) };
            }
            return new double[] { polyline[0][0], polyline[0][1] };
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
        private static double[] GetPoint(Func<double[], double[]> toPlane, int vertex, int edge, double share,
                                         List<double[]>[] edgeXyz, double[][] edgeShares)
        {
            if (vertex >= 0) return toPlane(edgeXyz[vertex][0]);
            double[] shares = edgeShares[edge];
            for (int i = 1; i < shares.Length; i++)
            {
                if (shares[i] < share && i < shares.Length - 1) continue;
                double span = shares[i] - shares[i - 1];
                double t = span > 0 ? Math.Max(0, Math.Min(1, (share - shares[i - 1]) / span)) : 0;
                double[] a = edgeXyz[edge][i - 1];
                double[] b = edgeXyz[edge][i];
                return toPlane(new double[] { a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1]),
                                              a[2] + t * (b[2] - a[2]) });
            }
            return toPlane(edgeXyz[edge][0]);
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
