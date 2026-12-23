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
        public const double MinRecombinedScaledJacobian = 0.5;
        // Patches with no corner below this one replace the free mesh whatever it is: FreeMeshShare of a free mesh of quads
        // is hardly ever more
        private const double GoodScaledJacobian = 0.65;
        // The same for the trial of a layout without further bands, which has another to follow it
        private const double BandlessScaledJacobian = 0.75;
        public const double FreeMeshShare = 0.9;
        /// <summary>
        /// How many times the angle per element the curvature sizing asks for the normal of a curved face may turn
        /// through along an edge of a quad of its patches.
        /// </summary>
        private const double MaxCellTurnFactor = 1.5;
        internal const double MaxGradedEdgeRatio = 3.5;
        private const double MaxOpeningEdgeRatio = 5;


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
        public static bool Mesh(PatchFace face, bool quads, out string reason)
        {
            return Mesh(face, quads, out reason, new Lazy<double>(MinScaledJacobian));
        }
        /// <summary>
        /// Meshes the face with its patches. The worst scaled Jacobian they must reach is only asked for when they have a
        /// corner below GoodScaledJacobian, as the free mesh of the face may have to be made for it.
        /// </summary>
        internal static bool Mesh(PatchFace face, bool quads, out string reason, Lazy<double> minScaledJacobian)
        {
            return Mesh(face, quads, out reason, minScaledJacobian, null);
        }
        internal static bool Mesh(PatchFace face, bool quads, out string reason, Lazy<double> minScaledJacobian,
                                  Func<int, bool> canMove, bool allowRefinement = false, bool widenGrade = false,
                                  bool skipBands = false, bool preferBalanced = false)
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
            bool alignWebs = canMove != null && chart != null && !face.HasSmoothOpenings && !face.HasWindow && !face.HasRoundRim;
            Action moveEdges = canMove == null || alignWebs ? null :
                               GradeCurveEnds(face, canMove, edgeTags, edgeXyz, allowRefinement && chart != null && quads);
            if (moveEdges != null)
                for (int e = 0; e < numOfEdges; e++) edgeShares[e] = GetShares(edgeXyz[e].ToArray());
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
            // leaves the face as it was
            List<(int Before, int Edge, int After)> seams = new List<(int, int, int)>();
            double trimLimit = face.HasWindow ? (widenGrade ? 0.23 : 0.16) : 0.005;
            if (face.RadialSweeps && !face.HasScallops && !widenGrade) trimLimit = 0.06;
            bool extraBand = false;
            // Small trims facing a very fine band can pinch a narrow web from both ends.
            double shortest = edgeLengths.Min();
            bool singleSideBand = face.HasWindow && shortest < 0.02 * size;
            bool pairedBands = face.HasWindow && face.HasNarrowWeb && shortest < 0.005 * size;
            // Use a temporary width only in the flattened layout. The physical band is rebuilt on the
            // original CAD endpoints after count assignment, before any changes to Gmsh.
            if (!skipBands && allowRefinement && chart != null && canMove != null && face.HasSmoothOpenings &&
                quads && !face.IsLaidAsStrip)
            {
                first = 0;
                foreach (int[] loop in face.LoopEdgeIds)
                {
                    int n = loop.Length;
                    for (int j = 0; j < n; j++)
                    {
                        int e = first + j, left = first + (j + n - 1) % n, right = first + (j + 1) % n;
                        int startCorner = PatchFace.GetCornerCount(face.VertexAnglesDeg[e]);
                        int endCorner = PatchFace.GetCornerCount(face.VertexAnglesDeg[right]);
                        // Two adjacent short trims can share one band. Preserve their common CAD vertex.
                        if (n >= 4 && pairedBands && startCorner == 2 && endCorner == 2 &&
                            edgeNodes[e].Length == 2 && edgeNodes[right].Length == 2 &&
                            Math.Max(edgeLengths[e], edgeLengths[right]) < 0.11 * size &&
                            Math.Max(edgeLengths[e], edgeLengths[right]) <= 2 * Math.Min(edgeLengths[e], edgeLengths[right]))
                        {
                            int far = first + (j + 2) % n;
                            if (edgeNodes[left].Length >= 3 && edgeNodes[far].Length >= 3 &&
                                PatchFace.GetCornerCount(face.VertexAnglesDeg[far]) == 2 &&
                                canMove(loop[j]) && canMove(loop[(j + 1) % n]) &&
                                canMove(loop[(j + n - 1) % n]) && canMove(loop[(j + 2) % n]))
                            {
                                int x = edgeNodes[e][0], y = edgeNodes[right][1];
                                int u = edgeNodes[left][edgeNodes[left].Length - 2], v = edgeNodes[far][1];
                                points[x] = new double[] { (2 * points[x][0] + points[u][0]) / 3,
                                                           (2 * points[x][1] + points[u][1]) / 3 };
                                points[y] = new double[] { (2 * points[y][0] + points[v][0]) / 3,
                                                           (2 * points[y][1] + points[v][1]) / 3 };
                                seams.Add((left, e, far));
                                continue;
                            }
                        }
                        // A single interval can carry the end of a compact band when it is long
                        // enough to grow away from the seam. Never consume a second tiny trim.
                        bool SupportsBand(int side)
                        {
                            return edgeNodes[side].Length >= 3 ||
                                   (face.HasScallops && face.HasSlottedRim || singleSideBand && edgeLengths[e] < 0.06 * size) &&
                                   edgeNodes[side].Length == 2 &&
                                   edgeLengths[side] > 5 * edgeLengths[e];
                        }
                        if (n < 3 || edgeLengths[e] >= 0.23 * size || edgeNodes[e].Length != 2 ||
                            !SupportsBand(left) || !SupportsBand(right) ||
                            startCorner > 2 || endCorner > 2 || startCorner + endCorner < (face.HasScallops ? 3 : 4) ||
                            !canMove(loop[j]) || !canMove(loop[(j + n - 1) % n]) || !canMove(loop[(j + 1) % n])) continue;
                        if (face.HasScallops && first > 0)
                        {
                            double limit = face.HasSlottedRim ? 0.11 : 0.06;
                            if (face.HasSlottedRim && edgeLengths[e] > limit * size && edgeLengths[e] <= 0.16 * size)
                            {
                                if (!widenGrade) extraBand = true;
                                else limit = 0.16;
                            }
                            if (edgeLengths[e] > limit * size) continue;
                        }
                        if (edgeLengths[e] >= trimLimit * size)
                        {
                            extraBand = true;
                            continue;
                        }
                        int a = edgeNodes[e][0], b = edgeNodes[e][1];
                        int p = edgeNodes[left][edgeNodes[left].Length - 2], r = edgeNodes[right][1];
                        if (startCorner == 2)
                            points[a] = new double[] { (2 * points[a][0] + points[p][0]) / 3,
                                                      (2 * points[a][1] + points[p][1]) / 3 };
                        if (endCorner == 2)
                            points[b] = new double[] { (2 * points[b][0] + points[r][0]) / 3,
                                                      (2 * points[b][1] + points[r][1]) / 3 };
                        seams.Add((left, e, right));
                    }
                    first += n;
                }
            }
            // Several short trims can introduce many transitions at once. If a band needs only
            // one ring, try the original layout before forcing at least two on each trim. Allow the free stations to slide
            // across the short transition, with further band insertion disabled.
            if (seams.Count > 1 && face.HasWindow && !widenGrade && !preferBalanced)
            {
                foreach (var seam in seams)
                {
                    List<double[]> left = edgeXyz[seam.Before], right = edgeXyz[seam.After];
                    double pitch = Math.Sqrt(GetDistance(left[left.Count - 2], left.Last()) * GetDistance(right[0], right[1]));
                    if (pitch > 1.55 * 1.68 * edgeLengths[seam.Edge]) continue;
                    if (Mesh(face, quads, out _, minScaledJacobian, canMove, true, false, true))
                        return true;
                    break;
                }
            }
            // Redistribute free CAD stations to the patch shares before mapping. Leave fixed curves and
            // the two neighbours of each graded trim to their own spacing rules.
            void Align(PatchCountLayout layout, Dictionary<int, int> counts)
            {
                if (!(face.HasNarrowWeb && allowRefinement || alignWebs) || canMove == null || chart == null || skipBands)
                    return;
                if (face.IsLaidAsStrip || !quads) return;
                bool thin = face.HasThinWeb;
                int[] ids = face.LoopEdgeIds.SelectMany(loop => loop).ToArray();
                for (int e = 0; e < numOfEdges; e++)
                {
                    double[] cuts = layout.Splits[e];
                    int[] row = edgeNodes[e];
                    if (cuts.Length < 3 || row.Length < 3 || row[0] == row[row.Length - 1] || !canMove(ids[e]) ||
                        seams.Any(t => t.Before == e || t.Edge == e || t.After == e)) continue;
                    Gmsh.Model.GetParametrization(1, ids[e], edgeXyz[e].SelectMany(v => v).ToArray(), out double[] values);
                    if (values.Length != row.Length) continue;
                    double[] shares = edgeShares[e];
                    double[] pars = new double[row.Length];
                    double[] gaps = Enumerable.Repeat(double.MaxValue, cuts.Length).ToArray();
                    for (int c = 0; c < face.NumberOfCuts; c++)
                    {
                        int r = -1;
                        if (face.CutStartEdges[c] == e) r = layout.GetSplitIndex(e, face.CutStartShares[c]);
                        if (face.CutEndEdges[c] == e) r = layout.GetSplitIndex(e, face.CutEndShares[c]);
                        if (r >= 0) gaps[r] = Math.Min(gaps[r], face.CutLengths[c]);
                    }
                    int k = 1, n = 0;
                    pars[0] = values[0];
                    for (int j = 1; j < cuts.Length; j++)
                    {
                        int count = counts[layout.SegmentIds[e][j - 1]];
                        for (int i = 1; i <= count; i++)
                        {
                            n++;
                            double u = (double)i / count;
                            double delta = cuts[j] - cuts[j - 1];
                            double pitch = delta * edgeLengths[e] / count;
                            double start = Math.Min(1, gaps[j - 1] / pitch);
                            double end = Math.Min(1, gaps[j] / pitch);
                            double t = u + u * (1 - u) * ((start - 1) * (1 - u) + (1 - end) * u);
                            t = cuts[j - 1] + delta * t;
                            if (alignWebs) t = cuts[j - 1] + delta * u;
                            else if (!thin) t = 0.6 * t + 0.4 * shares[n];
                            else if (n == 1) t = Math.Min(t, shares[n] * 1.01);
                            else if (n == row.Length - 2) t = Math.Max(t, 1 - (1 - shares[n]) * 1.01);
                            while (k < row.Length - 1 && shares[k] < t) k++;
                            double a = (t - shares[k - 1]) / (shares[k] - shares[k - 1]);
                            pars[n] = values[k - 1] + a * (values[k] - values[k - 1]);
                        }
                    }
                    if (n + 1 != row.Length) continue;
                    if (!alignWebs && !thin &&
                        (Math.Abs(pars[1] - pars[0]) > 1.025 * Math.Abs(values[1] - values[0]) ||
                         Math.Abs(pars[n] - pars[n - 1]) > 1.025 * Math.Abs(values[n] - values[n - 1]))) continue;
                    bool ordered = true;
                    for (int j = 1; j <= n; j++)
                        if (!((pars[j] - pars[j - 1]) * (values[n] - values[0]) > 0)) ordered = false;
                    if (!ordered) continue;
                    if (alignWebs)
                    {
                        string type = Gmsh.Model.GetType(1, ids[e]);
                        if (type != "Line" && type != "Circle") continue;
                        // Reject a split that would compress or stretch the existing edge spacing excessively.
                        for (int j = 1; j <= n; j++)
                        {
                            double ratio = (pars[j] - pars[j - 1]) / (values[j] - values[j - 1]);
                            if (!(ratio >= 2.0 / 3 && ratio <= 1.5)) ordered = false;
                        }
                        if (!ordered) continue;
                    }
                    Gmsh.Model.GetValue(1, ids[e], pars, out double[] xx);
                    if (xx.Length != 3 * row.Length) continue;
                    for (int j = 1; j < row.Length - 1; j++)
                    {
                        edgeXyz[e][j] = new double[] { xx[3 * j], xx[3 * j + 1], xx[3 * j + 2] };
                        points[row[j]] = toPlane(edgeXyz[e][j]);
                        // Only commit the edge after the complete mesh passes the surface checks.
                        if (alignWebs)
                        {
                            IntPtr tag = edgeTags[e][j];
                            double[] xyz = edgeXyz[e][j];
                            double parameter = pars[j];
                            moveEdges += () => Gmsh.Model.Mesh.SetNode(tag, xyz, new[] { parameter });
                        }
                    }
                }
            }
            // Several graded bands in narrow slotted webs compete for stations on both rims.
            // Try the joint split first. A failed trial must leave the ordinary solve its original
            // boundary points, including when its counts fit but the resulting mesh is rejected.
            if (!preferBalanced && !widenGrade && allowRefinement && quads && seams.Count >= 4 &&
                face.HasSlottedWeb && face.BalancedRim != null && !face.IsLaidAsStrip &&
                Mesh(face, quads, out _, minScaledJacobian, canMove, true, preferBalanced: true)) return true;
            LaidMesh laid;
            try
            {
                laid = face.IsLaidAsStrip ?
                       LayStrip(face, chart, edgeNodes, edgeXyz, points, numOfBoundaryNodes, out reason) :
                       LayPatches(face, chart, cutLengths, size, numOfEdges, getEdgeCount, getCount, edgeNodes,
                                  points, numOfBoundaryNodes, seams.Count > 0, edgeLengths, Align, preferBalanced, out reason);
            }
            catch (Exception ex) when (!(ex is CaeException))
            {
                reason = "its patches could not be laid (" + ex.GetType().Name + ": " + ex.Message + ")";
                return false;
            }
            if (laid == null) return false;
            if (alignWebs && quads && !face.IsLaidAsStrip && laid.InnerXyz != null)
                AlignSurfaceRows(surfaceId, edgeXyz, laid);
            // A curved face takes at every node of its boundary as many elements as the boundary rule gives its angle in
            // space
            if (chart != null)
            {
                reason = GetBoundaryIncidenceReason(face, laid.Quads, edgeNodes, edgeXyz, laid.Points);
                if (reason != null) return false;
            }
            bool canRepair = face.HasScallops && allowRefinement && canMove != null &&
                             !face.IsLaidAsStrip && quads && laid.InnerXyz != null;
            if (laid.NumOfFolded > 0 && !canRepair)
            {
                reason = laid.NumOfFolded + " of the " + laid.Quads.Length + " quads of its patches fold";
                return false;
            }
            if (laid.NumOfRepeatedEdges > 0)
            {
                reason = "its patches do not join along " + laid.NumOfRepeatedEdges + " edges";
                return false;
            }
            bool adjust = (face.HasWindow || face.HasRoundRim) && allowRefinement && canMove != null && !face.IsLaidAsStrip && quads;
            double limitScaledJacobian = skipBands ? BandlessScaledJacobian : GoodScaledJacobian;
            if (!skipBands && !adjust && !(laid.MinScaledJacobian >= limitScaledJacobian))
                limitScaledJacobian = minScaledJacobian.Value;
            if ((!adjust || skipBands) && !(laid.MinScaledJacobian >= limitScaledJacobian))
            {
                reason = "its patches have a quad corner of the scaled Jacobian " +
                         laid.MinScaledJacobian.ToString("0.###") + ", below " + limitScaledJacobian.ToString("0.###");
                return false;
            }
            // The quads of a curved face are no coarser across its curvature than the curvature sizing asks
            double elementsPerTurn = Gmsh.Option.GetNumber("Mesh.MeshSizeFromCurvature");
            if (!canRepair && chart != null && elementsPerTurn > 0 &&
                laid.MaxCellTurnDeg > MaxCellTurnFactor * 360 / elementsPerTurn)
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
            if (seams.Count > 0 || adjust)
            {
                if (GradeTrim(face, seams, boundaryTags, edgeXyz, edgeNodes, laid, outerUv, moveEdges,
                              limitScaledJacobian, adjust ? canMove : null, skipBands, out reason)) return true;
                // When sliding alone cannot span a short trim, insert a graded band before
                // giving up the entire patch layout. The failed trial never touched Gmsh.
                if (adjust && !widenGrade && !preferBalanced && extraBand)
                    return Mesh(face, quads, out reason, minScaledJacobian, canMove, true, true);
                return false;
            }
            if (moveEdges != null || face.HasSmoothOpenings && !face.IsLaidAsStrip)
            {
                // A smoother pitch at the rim is of little use if it pinches the next row.
                // Retry on the original curves while the Gmsh mesh is still untouched.
                double[][] rim = edgeXyz.SelectMany(edge => edge.Take(edge.Count - 1)).ToArray();
                double limit = moveEdges == null ? MaxOpeningEdgeRatio : MaxGradedEdgeRatio;
                // On an extremely short trim two fixed vertices can force a larger ratio even after grading.
                // Keep a stricter bound than the ungraded retry and require sound corners on the surface.
                if (moveEdges != null && edgeLengths.Min() < 0.14 * size && laid.MinScaledJacobian >= 0.69) limit = 4.35;
                if (PatchChart.GetMaxEdgeRatio(rim, laid.InnerXyz, quadArray) > limit)
                {
                    reason = "an element of its joined patches exceeds the edge ratio limit of " + limit;
                    return false;
                }
                if (chart != null && face.HasSmoothOpenings && !face.IsLaidAsStrip)
                {
                    double[][] all = rim.Concat(innerXyz).ToArray();
                    double[][] uv = new double[all.Length][];
                    Array.Copy(innerUv, 0, uv, rim.Length, innerUv.Length);
                    StraightenRows(surfaceId, all, uv, quadArray, rim.Length);
                    innerXyz = all.Skip(rim.Length).ToList();
                    innerUv = uv.Skip(rim.Length).ToArray();
                }
                moveEdges?.Invoke();
            }
            GmshThreeBlockMesher.ReplaceSurfaceMesh(surfaceId, boundaryTags.ToArray(), outerUv, quadArray, innerUv,
                                                    innerXyz.ToArray(), quads);
            return true;
        }
        private static void StraightenRows(int surface, double[][] xyz, double[][] uv, int[][] cells, int first)
        {
            // Optional final adjustment. Only a fully validated trial can replace interior XYZ and UV.
            try
            {
                if (first > 0 && uv[0] == null)
                {
                    double[][] rim = GmshThreeBlockMesher.GetParametricCoordinates(surface, xyz.Take(first).ToList());
                    Array.Copy(rim, uv, first);
                }
                PatchChart.RelaxRecoveredRows(surface, xyz, uv, cells, first, polish: true);
            }
            catch (Exception ex) when (ex is CaeException || ex is GmshException)
            {
                // Keep the accepted mesh if the surface parametrization fails on the trial.
            }
        }
        // A cone can have excellent corner angles even when several rows collect at one end.
        // Follow each regular mesh line between trims and interpolate its transverse parameter.
        // The two families supply the azimuth and the axial (or slant) coordinate independently.
        private static void AlignSurfaceRows(int surface, List<double[]>[] edges, LaidMesh mesh)
        {
            double[][] rim = edges.SelectMany(e => e.Take(e.Count - 1)).ToArray();
            int first = rim.Length, count = first + mesh.InnerXyz.Length;
            if (first == count) return;
            double[][] uv = GmshThreeBlockMesher.GetParametricCoordinates(surface, rim.ToList());
            if (uv.Length != first || uv.Max(p => p[0]) - uv.Min(p => p[0]) >= Math.PI) return;
            List<int>[] around = new List<int>[count];
            for (int i = 0; i < count; i++) around[i] = new List<int>(8);
            foreach (int[] q in mesh.Quads)
            {
                for (int i = 0; i < 4; i++)
                {
                    List<int> fan = around[q[i]];
                    fan.Add(q[(i + 1) % 4]);
                    fan.Add(q[(i + 3) % 4]);
                }
            }
            double[][] trial = new double[count][];
            Array.Copy(uv, trial, first);
            for (int i = first; i < count; i++)
            {
                if (around[i].Count != 8) return;
                trial[i] = new[] { double.NaN, double.NaN };
            }
            List<int> row = new List<int>();
            var lines = new List<(int A, int B, int C, int Axis)>();
            for (int a = 0; a < first; a++)
            {
                List<int> fan = around[a];
                for (int k = 0; k < fan.Count; k++)
                {
                    int next = fan[k], side = fan[k ^ 1];
                    if (next < first || side >= first) continue;
                    int axis;
                    if (Math.Abs(uv[a][0] - uv[side][0]) < 1E-7) axis = 1;
                    else if (Math.Abs(uv[a][1] - uv[side][1]) < 1E-6 * GetDistance(rim[a], rim[side])) axis = 0;
                    else return;
                    if (!double.IsNaN(trial[next][axis])) continue;
                    row.Clear();
                    int previous = a;
                    while (next >= first)
                    {
                        if (row.Count >= count) return;
                        row.Add(next);
                        List<int> pairs = around[next];
                        int left = pairs.IndexOf(previous), right = pairs.LastIndexOf(previous);
                        if (left < 0 || left == right) return;
                        int opposite = -1;
                        foreach (int n in pairs)
                            if (n != previous && n != pairs[left ^ 1] && n != pairs[right ^ 1]) opposite = n;
                        if (opposite < 0) return;
                        previous = next;
                        next = opposite;
                    }
                    for (int j = 0; j < row.Count; j++)
                    {
                        trial[row[j]][axis] = uv[a][axis] + (uv[next][axis] - uv[a][axis]) * (j + 1) / (row.Count + 1);
                        lines.Add((j == 0 ? a : row[j - 1], row[j], j + 1 == row.Count ? next : row[j + 1], 1 - axis));
                    }
                }
            }
            if (trial.Any(p => double.IsNaN(p[0]) || double.IsNaN(p[1]))) return;
            double[][] innerUv = trial.Skip(first).ToArray();
            Gmsh.Model.GetValue(2, surface, innerUv.SelectMany(p => p).ToArray(), out double[] values);
            if (values.Length != innerUv.Length * 3) return;
            double[][] inner = new double[innerUv.Length][];
            for (int i = 0; i < inner.Length; i++) inner[i] = new[] { values[3 * i], values[3 * i + 1], values[3 * i + 2] };
            double quality = PatchChart.GetSurfaceQuality(surface, rim.Concat(inner).ToArray(), trial, mesh.Quads,
                                                          out int folded, out double turn);
            if (folded != 0 || !(quality >= mesh.MinScaledJacobian - 1E-5)) return;
            double ratio = PatchChart.GetMaxEdgeRatio(rim, inner, mesh.Quads);
            if (!(ratio <= PatchChart.GetMaxEdgeRatio(rim, mesh.InnerXyz, mesh.Quads) * 1.01)) return;
            // Staggered windows impose different pitches on the two sides of a
            // junction. Grade along each row, keeping the other coordinate aligned.
            double Step(double[][] xyz)
            {
                double worst = 1;
                foreach (var line in lines)
                {
                    double a = GetDistance(xyz[line.A], xyz[line.B]), b = GetDistance(xyz[line.B], xyz[line.C]);
                    worst = Math.Max(worst, Math.Max(a, b) / Math.Min(a, b));
                }
                return worst;
            }
            double jump = Step(rim.Concat(inner).ToArray());
            if (jump > 1.8)
            {
                double[][] graded = QuadSmoothing.CopyPoints(trial);
                for (int pass = 0; pass < 6; pass++)
                {
                    double[][] updated = QuadSmoothing.CopyPoints(graded);
                    foreach (var line in lines)
                    {
                        int k = line.Axis;
                        double a = graded[line.A][k], b = graded[line.B][k], c = graded[line.C][k];
                        if ((b - a) * (c - b) <= 0) continue;
                        updated[line.B][k] += 0.22 * (a + c - 2 * b);
                    }
                    graded = updated;
                    Gmsh.Model.GetValue(2, surface, graded.Skip(first).SelectMany(p => p).ToArray(), out double[] xyz);
                    if (xyz.Length != inner.Length * 3) break;
                    double[][] test = new double[inner.Length][];
                    for (int i = 0; i < test.Length; i++) test[i] = new[] { xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2] };
                    double[][] all = rim.Concat(test).ToArray();
                    double next = Step(all);
                    double score = PatchChart.GetSurfaceQuality(surface, all, graded, mesh.Quads, out int inverted,
                                                                out double angle);
                    if (inverted != 0 || !(score >= Math.Max(mesh.MinScaledJacobian, Math.Min(0.95, quality))) ||
                        !(next < jump) || !(PatchChart.GetMaxEdgeRatio(rim, test, mesh.Quads) <= ratio)) break;
                    inner = test;
                    innerUv = graded.Skip(first).ToArray();
                    jump = next;
                    turn = angle;
                    quality = score;
                    if (jump < 1.6) break;
                }
            }
            mesh.InnerXyz = inner;
            mesh.InnerUv = innerUv;
            mesh.MaxCellTurnDeg = turn;
            mesh.NumOfFolded = folded;
            mesh.MinScaledJacobian = quality;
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
            for (int l = 0; l < face.LoopEdgeIds.Length; l++)
            {
                int[] loop = face.LoopEdgeIds[l];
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
                    int count = numOfNodeElements[nodes[0]];
                    if (count == expected) continue;
                    // The first chords on a tight radius can cross a count threshold as the edge
                    // sizing changes. Keep two elements only if both sets of tangents agree and
                    // the measured opening still allows a mean angle between 60 and 120 degrees.
                    if (count == 2 && face.IsCharted && n > 1 && angleDeg >= 120 && angleDeg <= 240 &&
                        face.VertexAnglesDeg != null && PatchFace.GetCornerCount(face.VertexAnglesDeg[e]) == 2 &&
                        HasTwoTangentSectors(loop[(k + n - 1) % n], loop[k], face.LoopVertexIds[l][k], angleDeg))
                        continue;
                    return "its patches leave " + numOfNodeElements[nodes[0]] + " elements at the vertex where Edge " +
                           loop[k] + " starts, whose angle of " + angleDeg.ToString("0.#") + " deg asks for " + expected;
                }
                first += n;
            }
            return null;
        }
        private static bool HasTwoTangentSectors(int previous, int next, int vertex, double opening)
        {
            double[] a = SweepWallTopology.GetEdgeTangent(previous, vertex);
            double[] b = SweepWallTopology.GetEdgeTangent(next, vertex);
            double product = (a[0] * a[0] + a[1] * a[1] + a[2] * a[2]) *
                             (b[0] * b[0] + b[1] * b[1] + b[2] * b[2]);
            if (!(product > 0)) return false;
            double cosine = (a[0] * b[0] + a[1] * b[1] + a[2] * b[2]) / Math.Sqrt(product);
            if (double.IsNaN(cosine) || double.IsInfinity(cosine)) return false;
            double angle = Math.Acos(Math.Max(-1, Math.Min(1, cosine))) * 180 / Math.PI;
            return PatchFace.GetCornerCount(opening > 180 ? 360 - angle : angle) == 2;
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
        /// The worst scaled Jacobian the recombined patches of a face must reach to replace its free mesh, the
        /// alternative it gets when they are refused: MinRecombinedScaledJacobian, and FreeMeshShare of the worst corner
        /// of that mesh when it is quads only, both measured on the same boundary nodes against the normals of the surface.
        /// </summary>
        public static double GetRecombinedMinScaledJacobian(int surfaceId)
        {
            double freeMinScaledJacobian = GmshShellGridQuality.GetFreeQuality(surfaceId, true, out _);
            if (double.IsNegativeInfinity(freeMinScaledJacobian)) return MinRecombinedScaledJacobian;
            return Math.Max(MinRecombinedScaledJacobian, FreeMeshShare * freeMinScaledJacobian);
        }
        /// <summary>
        /// The counts of the cuts and of the parts of the edges solved for the edges held, and the patches laid on them;
        /// null with the reason when no counts fit or a patch does not.
        /// </summary>
        private static LaidMesh LayPatches(PatchFace face, PatchChart chart, double[] cutLengths, double size,
                                           int numOfEdges, Func<int, int> getEdgeCount, Func<int, int> getCount,
                                           int[][] edgeNodes, List<double[]> points, int numOfBoundaryNodes,
                                           bool gradeTrim, double[] lengths,
                                           Action<PatchCountLayout, Dictionary<int, int>> align, bool preferBalanced,
                                           out string reason)
        {
            PatchCountLayout layout;
            try
            {
                layout = new PatchCountLayout(face, e => e + 1, getEdgeCount, cutLengths, size, -1, !gradeTrim,
                                              e => lengths[e]);
            }
            catch (ArgumentException ex)
            {
                reason = ex.Message;
                return null;
            }
            // A face split along its mirror line takes the same counts on both sides of it where its edges allow
            IntervalSolution solution = SolveCounts(face, layout, numOfEdges, getCount, layout.MirrorRows.Count > 0,
                                                    useBalancedRim: preferBalanced);
            if (!preferBalanced && layout.MirrorRows.Count > 0 && (!solution.HasCounts || solution.ViolatedRows.Count > 0))
                solution = SolveCounts(face, layout, numOfEdges, getCount, false);
            if (chart == null && face.Annuli.Contains(true) && (!solution.HasCounts || solution.ViolatedRows.Count > 0))
                solution = SolveCounts(face, layout, numOfEdges, getCount, false, true);
            // The local targets use the final edge counts. The proportional lower bounds can
            // therefore exclude the split found in the global solve, or take too long to rediscover it.
            // Reuse only the divisions of the boundary edges whose total is still the same.
            if (!preferBalanced && chart != null && face.BalancedRim != null &&
                (!solution.HasCounts || solution.ViolatedRows.Count > 0))
                solution = SolveCounts(face, layout, numOfEdges, getCount, false, useBalancedRim: true);
            if (!solution.HasCounts || solution.ViolatedRows.Count > 0)
            {
                reason = "no numbers of elements of its cuts fit the numbers of its edges (" + solution.StatusName + ")";
                return null;
            }
            align(layout, solution.EdgeIdNumOfElements);
            LaidMesh mesh = Lay(face, chart, layout, solution.EdgeIdNumOfElements, edgeNodes, getCount, points,
                                numOfBoundaryNodes, size, out reason);
            // A rounded mean gap can put too many rows in the narrow side of an eccentric annulus. Compare
            // the assembled patches on the same cut nodes, with both neighbouring radial counts.
            if (chart != null || mesh == null || !face.Annuli.Contains(true) ||
                mesh.NumOfFolded == 0 && mesh.MinScaledJacobian >= RaisedScaledJacobian) return mesh;
            foreach (int delta in new int[] { -1, 1 })
            {
                LaidMesh trial = Lay(face, chart, layout, solution.EdgeIdNumOfElements, edgeNodes, getCount, points,
                                     numOfBoundaryNodes, size, out _, delta);
                if (trial == null || trial.NumOfRepeatedEdges != 0 || trial.NumOfFolded != 0) continue;
                if (mesh.NumOfFolded > 0 || trial.MinScaledJacobian > mesh.MinScaledJacobian) mesh = trial;
            }
            return mesh;
        }
        /// <summary>
        /// The numbers of elements of the parts of the edges and of the cuts, the edges held; mirrored, with the
        /// mirror rows of the layout as well.
        /// </summary>
        private static IntervalSolution SolveCounts(PatchFace face, PatchCountLayout layout, int numOfEdges,
                                                    Func<int, int> getCount, bool mirrored, bool allowTransition = false,
                                                    bool useBalancedRim = false)
        {
            IntervalProblem problem = new IntervalProblem(id => id > 0 ? getCount(id - 1) : layout.Targets[id]);
            for (int e = 0; e < numOfEdges; e++) problem.FixEdge(e + 1, getCount(e));
            foreach (var id in layout.Targets.Keys)
            {
                problem.AddEdge(id);
                problem.SetMinimum(id, layout.RimSpokes.Contains(id) ? 2 : 1);
            }
            foreach (var entry in layout.StripMinimums) problem.SetMinimum(entry.Key, entry.Value);
            if (face.HasSmoothOpenings)
            {
                int perimeter = face.LoopEdgeIds[0].Length;
                int edgeCount = useBalancedRim ? face.BalancedRim.Length : perimeter;
                for (int e = 0; e < edgeCount; e++)
                {
                    int[] segments = layout.SegmentIds[e];
                    if (segments.Length < 2 || face.HasThinWeb && segments.Any(layout.StripMinimums.ContainsKey))
                        continue;
                    int[] counts = useBalancedRim ? face.BalancedRim[e] : null;
                    if (counts != null && segments.Length == counts.Length && counts.Sum() == getCount(e))
                    {
                        for (int j = 0; j < segments.Length; j++) problem.FixEdge(segments[j], counts[j]);
                    }
                    else if (e < perimeter)
                    {
                        foreach (int id in segments)
                            problem.RaiseMinimum(id, Math.Max(1, (int)Math.Floor(layout.Targets[id] * 0.7)));
                    }
                }
            }
            double elementsPerTurn = Gmsh.Option.GetNumber("Mesh.MeshSizeFromCurvature");
            for (int c = 0; c < layout.CutIds.Length; c++)
                problem.SetMinimum(layout.CutIds[c], face.GetCutMinimum(c, elementsPerTurn));
            for (int r = 0; r < layout.Rows.Count; r++)
            {
                if (allowTransition && layout.IsAnnulus(layout.Rows[r][0])) continue;
                problem.AddEqualSums("Row " + r, IntervalRowTierEnum.Hard, layout.Rows[r][0], layout.Rows[r][1]);
            }
            for (int r = 0; mirrored && r < layout.MirrorRows.Count; r++)
                problem.AddEqualSums("Mirror row " + r, IntervalRowTierEnum.Hard, layout.MirrorRows[r][0],
                                     layout.MirrorRows[r][1]);
            // Large coupled rings can reach the default time limit with only a provisional
            // split. Allow more work as the number of cuts grows, with a bounded retry cost.
            int timeoutSeconds = IntervalTimeoutSeconds;
            if (face.BalancedRim != null && !useBalancedRim)
            {
                // In a ring of coupled sweeps a provisional count can force a junction into
                // a narrow web. Allow the local solve to finish before retrying on fixed splits.
                int perSecond = face.RadialSweeps ? 4 : 10;
                int limit = face.RadialSweeps ? 5 : 3;
                int seconds = (layout.CutIds.Length + perSecond - 1) / perSecond;
                timeoutSeconds = Math.Max(timeoutSeconds, Math.Min(limit * IntervalTimeoutSeconds, seconds));
            }
            return problem.Solve(false, timeoutSeconds);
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
                                    int numOfBoundaryNodes, double size, out string reason, int rowChange = 0)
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
                bool laid = layout.FanIds[p] != null ?
                            PatchFan.Lay(face.PieceDirections[p], pieceNodes, layout.FanIds[p].Select(id => counts[id]).ToArray(),
                                         points, elements, out reason, layout.ReversedFans.Contains(p)) :
                            face.Annuli[p] ? LayAnnulus(face, p, pieceNodes, points, size, rowChange, elements, out reason) :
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
            if (face.HasSmoothOpenings && QuadSmoothing.CountFoldedElements(pointArray, quadArray, 1) > 0)
                PatchFan.Relax(pointArray, neighbours, quadArray, numOfBoundaryNodes, face.HasThinWeb);
            // A strip shorter than a single edge interval may remain folded in the chart.
            // Avoid an unbounded condition-energy step. Recover it on the surface with movable rim stations.
            if (!face.HasScallops || QuadSmoothing.CountFoldedElements(pointArray, quadArray, 1) == 0)
            {
                if (QuadSmoothing.CountFoldedElements(pointArray, quadArray, 1) > 0)
                    QuadSmoothing.Untangle(pointArray, neighbours, quadArray, cornerStart, cornerQuads, cornerIndices,
                                           numOfBoundaryNodes, 1);
                QuadSmoothing.LowerConditionEnergy(pointArray, neighbours, quadArray, cornerStart, cornerQuads,
                                                   cornerIndices, numOfBoundaryNodes, 1);
                int[] innerNodes = Enumerable.Range(numOfBoundaryNodes, numOfNodes - numOfBoundaryNodes).ToArray();
                if (innerNodes.Length > 0)
                    QuadSmoothing.SmoothRegion(pointArray, quadArray, innerNodes, 1, NumOfCornerSweeps, RaisedScaledJacobian);
                if (face.HasSmoothOpenings)
                {
                    List<int>[] incident = new List<int>[numOfNodes];
                    for (int i = 0; i < numOfNodes; i++) incident[i] = new List<int>();
                    for (int q = 0; q < quadArray.Length; q++)
                        foreach (int i in quadArray[q]) incident[i].Add(q);
                    PatchLineSmoothing.Improve(pointArray, quadArray, numOfBoundaryNodes, incident, 1, false, true, true);
                    PatchFan.GradeSeams(pointArray, quadArray, incident, numOfBoundaryNodes);
                }
            }
            LaidMesh mesh = new LaidMesh();
            mesh.Points = pointArray;
            mesh.Quads = quadArray;
            mesh.NumOfFolded = QuadSmoothing.CountFoldedElements(pointArray, quadArray, 1);
            mesh.NumOfRepeatedEdges = CountRepeatedEdges(quadArray);
            mesh.MinScaledJacobian = QuadSmoothing.GetMinScaledJacobian(pointArray, quadArray, 1);
            if (chart != null && (mesh.NumOfFolded == 0 || face.HasScallops))
            {
                int numOfFoldedInSpace;
                double minScaledJacobianInSpace;
                mesh.InnerXyz = chart.MapToSurface(face.FaceId, pointArray, numOfBoundaryNodes, quadArray,
                                                   !face.IsLaidAsStrip && mesh.NumOfFolded == 0, out mesh.InnerUv,
                                                   out numOfFoldedInSpace,
                                                   out minScaledJacobianInSpace, out mesh.MaxCellTurnDeg, out reason,
                                                   face.HasSmoothOpenings, face.HasWindow, face.HasScallops);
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
            // The quads, and the new nodes where the plan puts them
            List<PatchStripNode> newNodes;
            List<int[]> elements = plan.Build(start, end, startSide, endSide, startCorners, points.Count, out newNodes);
            foreach (var node in newNodes)
            {
                double t = (double)node.Line / numOfRows;
                if (node.Kind == PatchStripNode.CollarKind)
                {
                    double u0 = startShares[startCorners[node.Segment]];
                    double u1 = startShares[startCorners[node.Segment + 1]];
                    points.Add(map(u0 + (u1 - u0) * node.Fraction, t));
                }
                else if (node.Kind == PatchStripNode.StartLineKind) points.Add(map(startShares[node.Index], t));
                else if (node.Kind == PatchStripNode.EndLineKind) points.Add(map(endShares[node.Index], t));
                else
                {
                    double w0 = node.TowardFirst ? 2 : 1;
                    double w1 = node.TowardFirst ? 1 : 2;
                    double[] three = points[node.Three];
                    double[] one0 = points[node.One0];
                    double[] one1 = points[node.One1];
                    points.Add(new double[] { (3 * three[0] + w0 * one0[0] + w1 * one1[0]) / 6,
                                              (3 * three[1] + w0 * one0[1] + w1 * one1[1]) / 6 });
                }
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
                                       int rowChange, List<int[]> elements, out string reason)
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
            if (!face.IsCharted && GmshRingTransition.CanTransition(count, hole.Count))
                return LayTransition(outer, hole, points, size, elements, out reason);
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
            int numOfRows = Math.Max(1, (int)Math.Round(area / (0.5 * (outerLength + holeLength)) / size) + rowChange);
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
        // Keep both boundary counts. Each triple on the finer cycle closes into one quad between two interior
        // rows, leaving the neighbouring lattice and the bore intact. Try both phases of the transition pattern
        // and keep the one with the best worst corner. The joined mesh is checked again after smoothing.
        internal static bool LayTransition(List<int> outer, List<int> hole, List<double[]> points, double size,
                                           List<int[]> elements, out string reason)
        {
            reason = null;
            bool fineOutside = outer.Count > hole.Count;
            List<int> fine = fineOutside ? outer : hole;
            List<int> coarse = fineOutside ? hole : outer;
            int n = fine.Count;
            int m = coarse.Count;
            int[] starts = GmshRingTransition.GetGroupStarts(n, m);
            bool[] middle = GmshRingTransition.GetTripleCentres(starts);
            int shift = 0;
            double best = double.MaxValue;
            for (int k = 0; k < n; k++)
            {
                double sum = 0;
                for (int j = 0; j < m && sum < best; j++)
                {
                    int centre = (starts[j] + starts[j + 1] - 1) / 2;
                    double gap = GetDistance(points[fine[(centre + k) % n]], points[coarse[j]]);
                    sum += gap * gap;
                }
                if (sum >= best) continue;
                best = sum;
                shift = k;
            }
            double width = Math.Sqrt(best / m);
            if (!(width >= 2 * size))
            {
                reason = "its annulus has no room for an interior count transition";
                return false;
            }
            int layers = Math.Max(1, (int)Math.Round((width / size - 1) / 2));
            double quality = 0;
            List<double[]> chosen = null;
            List<int[]> chosenCells = null;
            for (int phase = 0; phase < 2; phase++)
            {
                int[] a = Enumerable.Range(0, n).Select(i => fine[(i + shift + phase) % n]).ToArray();
                int[] b = Enumerable.Range(0, m).Select(j => coarse[(j + phase) % m]).ToArray();
                List<double[]> trial = new List<double[]>(points);
                List<int[]> cells = new List<int[]>();
                int[] previousFine = a;
                int[] previousCoarse = b;
                for (int row = 1; row <= layers; row++)
                {
                    int[] nextFine = new int[n];
                    int[] nextCoarse = new int[m];
                    for (int i = 0; i < n; i++)
                    {
                        double share = row == layers ? (layers - 1 + (middle[i] ? 0.12 : 1.35)) / (2 * layers + 1) :
                                                       (double)row / (2 * layers + 1);
                        nextFine[i] = trial.Count;
                        trial.Add(TowardsCycle(points, a[i], b, (double)i * m / n, share));
                    }
                    for (int j = 0; j < m; j++)
                    {
                        double share = (row == layers ? row - 0.46 : row) / (2 * layers + 1);
                        nextCoarse[j] = trial.Count;
                        trial.Add(TowardsCycle(points, b[j], a, (double)j * n / m, share));
                    }
                    GmshRingTransition.JoinRows(previousFine, nextFine, cells);
                    GmshRingTransition.JoinRows(nextCoarse, previousCoarse, cells);
                    previousFine = nextFine;
                    previousCoarse = nextCoarse;
                }
                cells.AddRange(GmshRingTransition.JoinTransition(previousFine, previousCoarse, starts));
                if (!fineOutside)
                    foreach (int[] cell in cells) Array.Reverse(cell);
                double score = QuadSmoothing.GetMinScaledJacobian(trial.ToArray(), cells.ToArray(), 1);
                if (!(score > quality)) continue;
                quality = score;
                chosen = trial;
                chosenCells = cells;
            }
            if (chosen == null)
            {
                reason = "the interior count transition of its annulus folds";
                return false;
            }
            points.AddRange(chosen.Skip(points.Count));
            elements.AddRange(chosenCells);
            return true;
        }
        private static double[] TowardsCycle(List<double[]> points, int node, int[] cycle, double index, double share)
        {
            int k = (int)index;
            double[] a = points[cycle[k]];
            double[] b = points[cycle[(k + 1) % cycle.Length]];
            double[] p = points[node];
            double[] result = new double[2];
            for (int d = 0; d < 2; d++)
                result[d] = p[d] + share * (a[d] + (index - k) * (b[d] - a[d]) - p[d]);
            return result;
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
        // Grade the last two intervals on either side of a smooth CAD join. Keep the vertex
        // fixed, even on a short trim. Commit the new curve positions only after the joined
        // surface has passed its incidence, curvature and quality checks.
        private static Action GradeCurveEnds(PatchFace face, Func<int, bool> canMove,
                                            List<IntPtr>[] tags, List<double[]>[] xyz, bool allowRefinement)
        {
            List<Action> moves = new List<Action>();
            int first = 0;
            foreach (int[] loop in face.LoopEdgeIds)
            {
                for (int i = 0; i < loop.Length; i++)
                {
                    int e = first + i, next = first + (i + 1) % loop.Length;
                    if (e == next || PatchFace.GetCornerCount(face.VertexAnglesDeg[next]) != 2) continue;
                    int last = xyz[e].Count - 1;
                    double a = GetDistance(xyz[e][last - 1], xyz[e][last]);
                    double b = GetDistance(xyz[next][0], xyz[next][1]);
                    if (Math.Max(a, b) <= 2 * Math.Min(a, b) || !(Math.Min(a, b) > 0)) continue;
                    // Share the correction between the two curves, aiming just below a 2:1 change.
                    double pitch = Math.Sqrt(a * b);
                    Grade(e, loop[i], last, -1, a);
                    Grade(next, loop[(i + 1) % loop.Length], 0, 1, b);
                    //
                    void Grade(int edge, int id, int end, int step, double length)
                    {
                        List<double[]> nodes = xyz[edge];
                        if (nodes.Count < 4 || !canMove(id)) return;
                        if (pitch > length && length < 0.28 * Math.Max(a, b)) return;
                        double targetPitch = pitch > length ? pitch / Math.Sqrt(1.7) : pitch * Math.Sqrt(1.7);
                        double fraction = Math.Max(-0.26, Math.Min(0.15, targetPitch / length - 1));
                        // Leave space for the concentric bands at a sub-element trim.
                        if (allowRefinement && Math.Min(a, b) < (face.HasWindow ? 0.16 : 0.005) * Math.Max(a, b)) fraction = 0.25;
                        int depth = nodes.Count >= 6 ? 2 : 1;
                        for (int j = 1; j <= depth; j++)
                        {
                            int k = end + step * j;
                            double[] x = nodes[k], y = nodes[k + (fraction > 0 ? step : -step)];
                            double t = Math.Abs(fraction) / j;
                            if (fraction < 0 && GetDistance(nodes[k], nodes[k + step]) > 1.15 * length) break;
                            double[] target = new double[3];
                            for (int d = 0; d < 3; d++) target[d] = x[d] + t * (y[d] - x[d]);
                            Gmsh.Model.GetClosestPoint(1, id, target, out double[] point, out _);
                            if (point.Length != 3 || !(GetDistance(target, point) < 0.1 * length)) break;
                            Gmsh.Model.GetParametrization(1, id, point, out double[] parameter);
                            if (parameter.Length != 1 || double.IsNaN(parameter[0]) || double.IsInfinity(parameter[0])) break;
                            nodes[k] = point;
                            moves.Add(() => Gmsh.Model.Mesh.SetNode(tags[edge][k], point, parameter));
                        }
                    }
                }
                first += loop.Length;
            }
            if (moves.Count == 0) return null;
            return () =>
            {
                foreach (Action move in moves) move();
            };
        }

        // Replace two rows of three cells around a very short trim by concentric bands.
        // The eight stations of a band run between the two free CAD curves in loop order.
        private static bool GradeCorner(int before, int after, bool reverse, int[] ids, int[][] nodes,
                                        List<double[]> xyz, List<int[]> cells, int original, HashSet<int> corners,
                                        List<int> added, List<(int Edge, int[] Nodes, double[] Parameters)> transfers)
        {
            // Orient the corner from the incoming curve to the short segment and the next curve.
            int prev = reverse ? after : before, next = reverse ? before : after;
            int[] first = nodes[prev].ToArray(), second = nodes[next].ToArray();
            if (reverse)
            {
                Array.Reverse(first);
                Array.Reverse(second);
            }
            if (first.Length < 3 || second.Length < 2) return false;
            int a = first.Last(), b = second[0], p = first[first.Length - 2], u = first[first.Length - 3], s = second[1];
            int[] Take(int start, int end)
            {
                for (int i = 0; i < cells.Count; i++)
                {
                    int[] quad = cells[i];
                    int j = Array.IndexOf(quad, start);
                    if (j < 0 || quad[(j + (reverse ? 3 : 1)) % 4] != end) continue;
                    cells.RemoveAt(i);
                    return new int[] { quad[(j + (reverse ? 1 : 3)) % 4], quad[(j + 2) % 4] };
                }
                return null;
            }
            int[] left = Take(u, p), centre = Take(p, a), right = Take(b, s);
            if (left == null || centre == null || right == null || left[1] != centre[0] || centre[1] != b ||
                centre[0] != right[0]) return false;
            int q = centre[0], v = left[0], r = right[1];
            int[] far = Take(v, q);
            if (far == null || far[1] != r || cells.Any(c => c.Contains(q))) return false;
            if (q < original) return false;
            int[] outer = new int[] { u, v, far[0], r, s };
            if (outer.Distinct().Count() != 5 || v < original || far[0] < original || r < original) return false;
            corners.Add(far[0]);
            double length = GetDistance(xyz[a], xyz[b]);
            double pitch = Math.Sqrt(GetDistance(xyz[u], xyz[a]) * GetDistance(xyz[a], xyz[s]));
            if (!(length > 0) || !(pitch > 2.4 * length)) return false;
            int layers = Math.Max(2, (int)Math.Ceiling(Math.Log(pitch / (2 * length)) / Math.Log(1.63)));
            if (layers > 30) return false;
            int[][] rings = new int[layers + 1][];
            rings[layers] = outer;
            for (int j = 0; j < layers; j++) rings[j] = new int[5];
            double Radius(int j)
            {
                return pitch * Math.Pow(2 * length / pitch, 1 - (double)j / layers);
            }
            for (int side = 0; side < 2; side++)
            {
                int id = ids[side == 0 ? prev : next];
                if (transfers.Any(t => t.Edge == id)) return false;
                int[] row = side == 0 ? first.Reverse().ToArray() : second;
                Gmsh.Model.GetParametrization(1, id, row.SelectMany(i => xyz[i]).ToArray(), out double[] param);
                if (param.Length != row.Length) return false;
                int last = side == 0 ? 2 : 1;
                List<int> order = new List<int>() { row[0] };
                List<double> values = new List<double>() { param[0] };
                double distance = GetDistance(xyz[a], xyz[row[last]]);
                for (int t = side == 0 ? -1 : 0; t < layers; t++)
                {
                    double fraction = t < 0 ? length / distance :
                                      (Radius(t) / pitch * distance - side * length) / (distance - side * length);
                    if (!(fraction > 0 && fraction < 1)) return false;
                    double val = param[0] + fraction * (param[last] - param[0]);
                    Gmsh.Model.GetValue(1, id, new double[] { val }, out double[] point);
                    if (point.Length != 3) return false;
                    if (t < 0)
                    {
                        xyz[p] = point;
                        order.Add(p);
                    }
                    else
                    {
                        order.Add(xyz.Count);
                        rings[t][4 * side] = xyz.Count;
                        added.Add(xyz.Count);
                        xyz.Add(point);
                    }
                    values.Add(val);
                }
                order.AddRange(row.Skip(last));
                values.AddRange(param.Skip(last));
                if (values[0] > values.Last())
                {
                    values.Reverse();
                    order.Reverse();
                }
                for (int j = 1; j < values.Count; j++) if (!(values[j] > values[j - 1])) return false;
                transfers.Add((id, order.ToArray(), values.ToArray()));
            }
            double[] origin = xyz[a];
            xyz[q] = new double[3];
            for (int k = 0; k < 3; k++) xyz[q][k] = xyz[p][k] + xyz[b][k] - origin[k];
            for (int t = 0; t < layers; t++)
            {
                double share = Radius(t) / pitch;
                for (int j = 1; j < 4; j++)
                {
                    double[] point = new double[3];
                    double angle = j * Math.PI / 8;
                    for (int k = 0; k < 3; k++)
                    {
                        double radial = (xyz[p][k] - origin[k]) * Math.Cos(angle) + (xyz[b][k] - origin[k]) * Math.Sin(angle);
                        point[k] = origin[k] + (1 - share) * Radius(t) * radial / length +
                                   share * share * (xyz[outer[j]][k] - origin[k]);
                    }
                    rings[t][j] = xyz.Count;
                    xyz.Add(point);
                }
            }
            void Quad(int i, int j, int k, int l)
            {
                cells.Add(reverse ? new int[] { l, k, j, i } : new int[] { i, j, k, l });
            }
            int[] cap = rings[0];
            Quad(p, a, b, q);
            Quad(q, b, cap[4], cap[3]);
            Quad(cap[0], p, q, cap[1]);
            Quad(cap[1], q, cap[3], cap[2]);
            for (int t = 0; t < layers; t++)
                for (int j = 0; j < 4; j++)
                    Quad(rings[t + 1][j], rings[t][j], rings[t][j + 1], rings[t + 1][j + 1]);
            return true;
        }
        private static bool GradeTrim(PatchFace face, List<(int Before, int Edge, int After)> seams,
                                      List<IntPtr> boundary, List<double[]>[] edgeXyz, int[][] nodes, LaidMesh mesh,
                                      double[][] outerUv, Action moveEdges, double minJ, Func<int, bool> canMove,
                                      bool skipBands, out string reason)
        {
            reason = "a short trim could not be graded";
            int surface = face.FaceId;
            int[] ids = face.LoopEdgeIds.SelectMany(loop => loop).ToArray();
            List<double[]> xyz = edgeXyz.SelectMany(edge => edge.Take(edge.Count - 1)).ToList();
            int original = xyz.Count;
            xyz.AddRange(mesh.InnerXyz);
            int baseCount = xyz.Count;
            HashSet<int> corners = new HashSet<int>();
            List<int> added = new List<int>();
            List<int[]> cells = mesh.Quads.ToList();
            List<(int Edge, int[] Nodes, double[] Parameters)> transfers = new List<(int, int[], double[])>();
            bool fineBand = false;
            HashSet<int> used = new HashSet<int>();
            foreach (var seam in seams)
            {
                int a = nodes[seam.Edge][0], b = nodes[seam.Edge][1];
                int p = nodes[seam.Before][nodes[seam.Before].Length - 2], s = nodes[seam.After][1];
                used.Add(seam.Before);
                used.Add(seam.After);
                bool reverseCorner = PatchFace.GetCornerCount(face.VertexAnglesDeg[seam.After]) == 1;
                if (reverseCorner || PatchFace.GetCornerCount(face.VertexAnglesDeg[seam.Edge]) == 1)
                {
                    if (!GradeCorner(seam.Before, seam.After, reverseCorner, ids, nodes,
                                     xyz, cells, original, corners, added, transfers)) return false;
                    continue;
                }
                // A paired band keeps the short interval on either side of the common vertex.
                int centreNode = b;
                b = nodes[seam.After][0];
                bool pair = centreNode != b;
                int[] left = Take(p, a), middle = Take(a, centreNode), right = Take(b, s);
                int[] second = pair ? Take(centreNode, b) : middle;
                int[] Take(int begin, int end, List<(int Index, int[] Cell)> removed = null)
                {
                    for (int i = 0; i < cells.Count; i++)
                    {
                        int[] q = cells[i];
                        int k = Array.IndexOf(q, begin);
                        if (k < 0 || q[(k + 1) % 4] != end) continue;
                        removed?.Add((i, q));
                        cells.RemoveAt(i);
                        return new int[] { q[(k + 3) % 4], q[(k + 2) % 4] };
                    }
                    return null;
                }
                if (left == null || middle == null || right == null || second == null || left[1] != middle[0] ||
                    second[1] != right[0] || pair && middle[1] != second[0]) return false;
                // Keep two rows wherever possible so the transition stays off the boundary.
                // A short flank, an existing junction or several competing bands in slotted
                // webs can leave room only for the three boundary cells of the compact cap.
                bool compact = pair || face.HasSlottedWeb && !face.RadialSweeps && seams.Count >= 4 ||
                               face.RadialSweeps && face.HasThinWeb ||
                               (!face.HasWindow || face.HasNarrowWeb || face.HasScallops && face.HasSlottedRim) &&
                               (nodes[seam.Before].Length == 2 || nodes[seam.After].Length == 2) ||
                               cells.Count(q => q.Contains(middle[0])) != 2 || cells.Count(q => q.Contains(middle[1])) != 2;
                int[] outer = null;
                if (!compact)
                {
                    // Even a regular first row may be just one cell from the opposite rim.
                    // Keep the remaining cells intact until a complete second row is available.
                    List<(int Index, int[] Cell)> removed = new List<(int, int[])>(3);
                    int[] l2 = Take(left[0], middle[0], removed);
                    int[] m2 = Take(middle[0], middle[1], removed);
                    int[] r2 = Take(middle[1], right[1], removed);
                    if (l2 != null && m2 != null && r2 != null && l2[1] == m2[0] && m2[1] == r2[0] &&
                        !cells.Any(q => q.Contains(middle[0]) || q.Contains(middle[1])))
                        outer = new int[] { p, left[0], l2[0], m2[0], m2[1], r2[1], right[1], s };
                    if (outer == null || outer.Distinct().Count() != 8 ||
                        outer.Skip(1).Take(6).Any(i => i < original || i >= baseCount))
                    {
                        for (int i = removed.Count - 1; i >= 0; i--) cells.Insert(removed[i].Index, removed[i].Cell);
                        compact = true;
                    }
                }
                int span = pair ? 6 : compact ? 5 : 7;
                if (compact)
                {
                    outer = pair ? new int[] { p, left[0], middle[0], middle[1], second[1], right[1], s }
                                 : new int[] { p, left[0], middle[0], middle[1], right[1], s };
                    corners.Add(outer[1]);
                    corners.Add(outer[span - 1]);
                }
                else
                {
                    corners.Add(outer[2]);
                    corners.Add(outer[5]);
                }
                if (outer.Distinct().Count() != span + 1 ||
                    outer.Skip(1).Take(span - 1).Any(i => i < original || i >= baseCount)) return false;
                double length = GetDistance(xyz[a], xyz[b]) * (pair ? 0.5 : 1);
                double prev = GetDistance(xyz[p], xyz[a]), next = GetDistance(xyz[s], xyz[b]);
                double pitch = Math.Sqrt(prev * next);
                if (!(length > 0) || !(pitch > 0)) return false;
                // Grow each successive radius by at most 1.68 and blend into the existing row at the outermost ring.
                int layers = (int)Math.Ceiling(Math.Log(pitch / (1.55 * length)) / Math.Log(1.68));
                if (length < 0.005 * pitch) fineBand = true;
                if (layers < 2 && canMove != null && pitch > 1.55 * length) layers = 2;
                if (layers < 2 || layers > 30) return false;
                double[] centre = new double[3], tangent = new double[3], inward = new double[3];
                double dot = 0;
                for (int k = 0; k < 3; k++)
                {
                    centre[k] = (xyz[a][k] + xyz[b][k]) / 2;
                    tangent[k] = (xyz[b][k] - xyz[a][k]) / length;
                    inward[k] = (xyz[middle[0]][k] + xyz[middle[1]][k]) / 2 - centre[k];
                    dot += inward[k] * tangent[k];
                }
                for (int k = 0; k < 3; k++) inward[k] -= dot * tangent[k];
                double norm = Math.Sqrt(inward.Sum(x => x * x));
                if (!(norm > 0)) return false;
                for (int k = 0; k < 3; k++) inward[k] /= norm;
                //
                int[][] rings = new int[layers + 1][];
                rings[layers] = outer;
                for (int t = 0; t < layers; t++)
                {
                    rings[t] = new int[span + 1];
                    double share = Math.Pow(1.55 * length / pitch, 1 - (double)t / layers);
                    double blend = share * share;
                    for (int j = 1; j < span; j++)
                    {
                        double angle = j * Math.PI / span;
                        double[] point = new double[3];
                        for (int k = 0; k < 3; k++)
                        {
                            double radial = pitch * (Math.Sin(angle) * inward[k] - Math.Cos(angle) * tangent[k]);
                            point[k] = centre[k] + share * ((1 - blend) * radial + blend * (xyz[outer[j]][k] - centre[k]));
                        }
                        rings[t][j] = xyz.Count;
                        xyz.Add(point);
                    }
                }
                // Place the boundary stations on each actual CAD curve.
                for (int side = 0; side < 2; side++)
                {
                    int e = side == 0 ? seam.Before : seam.After;
                    int[] old = nodes[e];
                    Gmsh.Model.GetParametrization(1, ids[e], edgeXyz[e].SelectMany(v => v).ToArray(), out double[] param);
                    if (param.Length != old.Length) return false;
                    int end = side == 0 ? old.Length - 1 : 0;
                    int near = side == 0 ? end - 1 : 1;
                    List<int> order = old.ToList();
                    List<double> values = param.ToList();
                    // A second short trim at the other end of this curve shares the original
                    // stations. Reuse the first band in loop order and transfer the curve once.
                    int previous = transfers.FindIndex(t => t.Edge == ids[e]);
                    if (previous >= 0)
                    {
                        order = transfers[previous].Nodes.ToList();
                        values = transfers[previous].Parameters.ToList();
                        if (order[0] != old[0])
                        {
                            order.Reverse();
                            values.Reverse();
                        }
                        if (order[0] != old[0] || order.Last() != old.Last() ||
                            order[side == 0 ? order.Count - 2 : 1] != old[near]) return false;
                    }
                    for (int t = 0; t < layers; t++)
                    {
                        double share = Math.Pow(1.55 * length / pitch, 1 - (double)t / layers);
                        double fraction = (share * pitch - length * 0.5) / pitch;
                        double u = param[end] + fraction * (param[near] - param[end]);
                        Gmsh.Model.GetValue(1, ids[e], new double[] { u }, out double[] point);
                        if (point.Length != 3) return false;
                        int pos = side == 0 ? order.Count - 1 - t : 1 + t;
                        order.Insert(pos, xyz.Count);
                        values.Insert(pos, u);
                        rings[t][side * span] = xyz.Count;
                        added.Add(xyz.Count);
                        xyz.Add(point);
                    }
                    if (values[0] > values[values.Count - 1])
                    {
                        values.Reverse();
                        order.Reverse();
                    }
                    for (int t = 1; t < values.Count; t++) if (!(values[t] > values[t - 1])) return false;
                    if (previous >= 0) transfers[previous] = (ids[e], order.ToArray(), values.ToArray());
                    else transfers.Add((ids[e], order.ToArray(), values.ToArray()));
                }
                if (compact)
                {
                    int[] firstBand = rings[0];
                    cells.Add(new int[] { firstBand[0], a, firstBand[2], firstBand[1] });
                    cells.Add(new int[] { a, centreNode, firstBand[3], firstBand[2] });
                    if (pair) cells.Add(new int[] { centreNode, b, firstBand[4], firstBand[3] });
                    cells.Add(new int[] { b, firstBand[span], firstBand[span - 1], firstBand[span - 2] });
                }
                else
                {
                    // Reuse the two old interior nodes to keep a regular first row on the CAD boundary.
                    int[] cap = rings[0];
                    for (int j = 0; j < 2; j++)
                    {
                        double[] point = new double[3];
                        for (int k = 0; k < 3; k++) point[k] = centre[k] + length * (inward[k] + (j - 0.5) * tangent[k]);
                        xyz[middle[j]] = point;
                    }
                    cells.Add(new int[] { cap[0], a, middle[0], cap[1] });
                    cells.Add(new int[] { a, b, middle[1], middle[0] });
                    cells.Add(new int[] { b, cap[7], cap[6], middle[1] });
                    cells.Add(new int[] { cap[1], middle[0], cap[3], cap[2] });
                    cells.Add(new int[] { middle[0], middle[1], cap[4], cap[3] });
                    cells.Add(new int[] { middle[1], cap[6], cap[5], cap[4] });
                }
                for (int t = 0; t < layers; t++)
                {
                    int[] row = rings[t], far = rings[t + 1];
                    for (int j = 0; j < span; j++) cells.Add(new int[] { far[j], row[j], row[j + 1], far[j + 1] });
                }
            }
            SplitBandCorners(corners, xyz, cells, added, original);
            // New curve nodes precede all surface nodes in the exported connectivity.
            int[] map = Enumerable.Repeat(-1, xyz.Count).ToArray();
            List<double[]> all = xyz.Take(original).ToList();
            for (int i = 0; i < original; i++) map[i] = i;
            foreach (int i in added)
            {
                map[i] = all.Count;
                all.Add(xyz[i]);
                boundary.Add(IntPtr.Zero);
            }
            int first = boundary.Count;
            for (int i = original; i < xyz.Count; i++)
            {
                if (map[i] >= 0) continue;
                map[i] = all.Count;
                all.Add(xyz[i]);
            }
            foreach (var transfer in transfers)
                for (int i = 0; i < transfer.Nodes.Length; i++) transfer.Nodes[i] = map[transfer.Nodes[i]];
            int[][] quads = cells.Select(q => q.Select(i => map[i]).ToArray()).ToArray();
            Gmsh.Model.GetClosestPoint(2, surface, all.Skip(first).SelectMany(p => p).ToArray(), out double[] points, out _);
            if (points.Length != 3 * (all.Count - first)) return false;
            for (int i = first; i < all.Count; i++)
                for (int k = 0; k < 3; k++) all[i][k] = points[3 * (i - first) + k];
            double[][] uv = GmshThreeBlockMesher.GetParametricCoordinates(surface, all);
            double[][] coords = all.ToArray();
            // Several graded openings can constrain a narrow strip against the outer wall.
            // When one band spans a microscopic trim, let the outside stations share the
            // adjustment. Keep the CAD vertices and all prescribed or shared edges fixed.
            bool gradedWindow = face.HasWindow && !face.HasRoundRim && fineBand && seams.Count > 1;
            bool slideOuter = face.HasRoundRim || gradedWindow;
            bool repair = face.HasRoundRim || gradedWindow;
            // Slide only unshared, unsized open curves. The new concentric bands have
            // their own spacing law and keep all their stations.
            List<(int Edge, int[] Nodes, double[] Parameters)> curves = null;
            bool keepGrade = false;
            if (canMove != null && seams.Count > 0 &&
                face.VertexAnglesDeg.Take(face.LoopEdgeIds[0].Length).All(angle => PatchFace.GetCornerCount(angle) == 2))
            {
                // Try the existing fixed-rim grade first. It often puts every row in place
                // without moving the stations on the other holes.
                double[][] fixedXyz = (double[][])coords.Clone();
                double[][] fixedUv = (double[][])uv.Clone();
                PatchChart.RestoreShape(surface, fixedXyz, fixedUv, quads, first, true, true);
                double score = PatchChart.GetSurfaceQuality(surface, fixedXyz, fixedUv, quads, out int folds, out _);
                double stretch = PatchChart.GetMaxEdgeRatio(fixedXyz.Take(first).ToArray(), fixedXyz.Skip(first).ToArray(), quads);
                if (folds == 0 && score >= Math.Max(minJ, 0.75) && stretch <= MaxGradedEdgeRatio)
                {
                    coords = fixedXyz;
                    uv = fixedUv;
                    keepGrade = true;
                }
            }
            if (canMove != null)
            {
                curves = new List<(int, int[], double[])>();
                for (int i = slideOuter ? 0 : face.LoopEdgeIds[0].Length; i < ids.Length; i++)
                {
                    int[] row = nodes[i];
                    if (row.Length < 3 || used.Contains(i) || row[0] == row[row.Length - 1] || !canMove(ids[i])) continue;
                    Gmsh.Model.GetParametrization(1, ids[i], row.SelectMany(n => coords[n]).ToArray(), out double[] values);
                    if (values.Length != row.Length) continue;
                    bool forward = values[0] < values[values.Length - 1];
                    bool ordered = true;
                    for (int k = 1; k < values.Length; k++)
                        if (!(forward ? values[k] > values[k - 1] : values[k] < values[k - 1])) ordered = false;
                    if (ordered) curves.Add((ids[i], row, values));
                }
                if (curves.Count == 0) curves = null;
            }
            bool canRecover = canMove != null && (curves != null || transfers.Count > 0) && !keepGrade;
            double[][] initialUv = canRecover ? (double[][])uv.Clone() : null;
            if (curves != null || !keepGrade)
                PatchChart.RestoreShape(surface, coords, uv, quads, first, true, face.HasWindow || face.HasRoundRim, curves);
            int existing = curves == null ? 0 : curves.Count;
            if (canRecover)
            {
                double score = PatchChart.GetSurfaceQuality(surface, coords, uv, quads, out int folds, out _);
                double stretch = PatchChart.GetMaxEdgeRatio(coords.Take(first).ToArray(), coords.Skip(first).ToArray(), quads);
                if (folds != 0 || score < Math.Max(minJ, 0.71) || stretch > MaxGradedEdgeRatio)
                {
                    // A graded band can be pinched by the station just outside it. Retry from
                    // the unrelaxed mesh, sliding the adjoining free curves as a unit.
                    double[][] trial = all.ToArray();
                    var sliding = new List<(int Edge, int[] Nodes, double[] Parameters)>();
                    if (curves != null) sliding.AddRange(curves);
                    sliding.AddRange(transfers);
                    PatchChart.RestoreShape(surface, trial, initialUv, quads, first, true, true, sliding, true, repair);
                    // Re-evaluate the rim parameters after sliding. Try a smoother interior on a copy
                    // so a worse projection cannot displace an acceptable recovered mesh.
                    if (slideOuter)
                    {
                        double[][] rim = GmshThreeBlockMesher.GetParametricCoordinates(surface, trial.Take(first).ToList());
                        Array.Copy(rim, initialUv, first);
                    }
                    bool Accept(double[][] pointsToCheck, double[][] parameters)
                    {
                        double qualityAfter = PatchChart.GetSurfaceQuality(surface, pointsToCheck, parameters, quads,
                                                                          out int inverted, out double rotation);
                        double ratioAfter = PatchChart.GetMaxEdgeRatio(pointsToCheck.Take(first).ToArray(),
                                                                       pointsToCheck.Skip(first).ToArray(), quads);
                        if (inverted != 0 || !(qualityAfter >= Math.Max(minJ, 0.65)) || !(ratioAfter <= MaxGradedEdgeRatio) ||
                            folds == 0 && stretch <= MaxGradedEdgeRatio && !(qualityAfter > score && ratioAfter <= stretch * 1.03))
                            return false;
                        if (slideOuter)
                        {
                            double rate = Gmsh.Option.GetNumber("Mesh.MeshSizeFromCurvature");
                            if (rate > 0 && rotation > MaxCellTurnFactor * 360 / rate) return false;
                            double[] inside = parameters.Skip(first).SelectMany(p => p).ToArray();
                            if (!GmshParameterRegion.ContainsAll(surface, inside)) return false;
                        }
                        coords = pointsToCheck;
                        uv = parameters;
                        curves = sliding;
                        return true;
                    }
                    bool improved = false;
                    if (repair)
                    {
                        double[][] test = (double[][])trial.Clone();
                        double[][] paramsCopy = (double[][])initialUv.Clone();
                        var active = new List<(int Edge, int[] Nodes, double[] Parameters)>();
                        foreach (var item in sliding)
                        {
                            Gmsh.Model.GetParametrization(1, item.Edge, item.Nodes.SelectMany(node => trial[node]).ToArray(),
                                                          out double[] values);
                            if (values.Length == item.Nodes.Length) active.Add((item.Edge, item.Nodes, values));
                        }
                        // Reproject to the original curves between solves. The shortest ligaments
                        // need tighter bounds on the worst cell after removing the initial folds.
                        int cycles = face.HasThinWeb || gradedWindow ? 16 : 10;
                        bool valid = active.Count == sliding.Count;
                        for (int cycle = 1; valid && cycle <= cycles; cycle++)
                        {
                            PatchChart.RelaxRecoveredRows(surface, test, paramsCopy, quads, first, active, true, cycle);
                            foreach (var item in active)
                            {
                                double[] locations = item.Nodes.SelectMany(node => test[node]).ToArray();
                                Gmsh.Model.GetParametrization(1, item.Edge, locations, out double[] values);
                                if (values.Length != item.Nodes.Length) valid = false;
                                for (int j = 1; valid && j < values.Length; j++)
                                {
                                    double span = item.Parameters[j] - item.Parameters[j - 1];
                                    if (!((values[j] - values[j - 1]) * span > 0)) valid = false;
                                }
                                if (!valid) break;
                                Array.Copy(values, item.Parameters, values.Length);
                            }
                        }
                        if (valid)
                        {
                            PatchChart.RelaxRecoveredRows(surface, test, paramsCopy, quads, first, active, true);
                            improved = Accept(test, paramsCopy);
                        }
                    }
                    if (!improved && face.HasRoundRim)
                    {
                        double[][] relaxed = (double[][])trial.Clone();
                        double[][] parameters = (double[][])initialUv.Clone();
                        PatchChart.RelaxRecoveredRows(surface, relaxed, parameters, quads, first);
                        improved = Accept(relaxed, parameters);
                    }
                    if (!improved) Accept(trial, initialUv);
                }
            }
            if (curves != null)
            {
                double[][] rim = GmshThreeBlockMesher.GetParametricCoordinates(surface, coords.Take(first).ToList());
                Array.Copy(rim, uv, first);
                if (skipBands && mesh.MinScaledJacobian < 0.78)
                    PatchChart.RelaxRecoveredRows(surface, coords, uv, quads, first);
                foreach (var curve in curves)
                {
                    int[] row = curve.Nodes;
                    Gmsh.Model.GetParametrization(1, curve.Edge, row.SelectMany(i => coords[i]).ToArray(), out double[] values);
                    if (values.Length != row.Length) return false;
                    bool forward = curve.Parameters[0] < curve.Parameters[row.Length - 1];
                    for (int j = 1; j < values.Length; j++)
                        if (!(forward ? values[j] > values[j - 1] : values[j] < values[j - 1])) return false;
                    Array.Copy(values, curve.Parameters, row.Length);
                }
                if (slideOuter)
                {
                    double[][] trial = (double[][])coords.Clone();
                    double[][] parameters = (double[][])uv.Clone();
                    PatchChart.RelaxRecoveredRows(surface, trial, parameters, quads, first, curves, face.HasScallops);
                    double score = PatchChart.GetSurfaceQuality(surface, trial, parameters, quads, out int folds,
                                                               out double turnAfter);
                    double rate = Gmsh.Option.GetNumber("Mesh.MeshSizeFromCurvature");
                    double[] inside = parameters.Skip(first).SelectMany(p => p).ToArray();
                    if (folds == 0 && score >= Math.Max(minJ, 0.65) && (rate <= 0 || turnAfter <= MaxCellTurnFactor * 360 / rate) &&
                        GmshParameterRegion.ContainsAll(surface, inside))
                    {
                        bool valid = true;
                        List<double[]> newValues = new List<double[]>();
                        foreach (var curve in curves)
                        {
                            double[] x = curve.Nodes.SelectMany(i => trial[i]).ToArray();
                            Gmsh.Model.GetParametrization(1, curve.Edge, x, out double[] values);
                            if (values.Length != curve.Nodes.Length) valid = false;
                            for (int j = 1; valid && j < values.Length; j++)
                            {
                                double span = curve.Parameters[j] - curve.Parameters[j - 1];
                                if (!((values[j] - values[j - 1]) * span > 0)) valid = false;
                            }
                            if (!valid) break;
                            newValues.Add(values);
                        }
                        if (valid)
                        {
                            coords = trial;
                            uv = parameters;
                            for (int j = 0; j < curves.Count; j++)
                                Array.Copy(newValues[j], curves[j].Parameters, newValues[j].Length);
                        }
                    }
                }
                double[] interior = uv.Skip(first).SelectMany(p => p).ToArray();
                if (!GmshParameterRegion.ContainsAll(surface, interior)) return false;
            }
            double quality = PatchChart.GetSurfaceQuality(surface, coords, uv, quads, out int folded, out double turn);
            double[][] inner = coords.Skip(first).ToArray();
            double ratio = PatchChart.GetMaxEdgeRatio(coords.Take(first).ToArray(), inner, quads);
            double elementsPerTurn = Gmsh.Option.GetNumber("Mesh.MeshSizeFromCurvature");
            if (folded != 0 || !(quality >= Math.Max(minJ, 0.65)) || !(ratio <= MaxGradedEdgeRatio) ||
                elementsPerTurn > 0 && turn > MaxCellTurnFactor * 360 / elementsPerTurn) return false;
            StraightenRows(surface, coords, uv, quads, first);
            inner = coords.Skip(first).ToArray();
            // Do not touch the live surface or its curves until the complete replacement passes.
            bool reverse = Math.Sign(GetSignedArea(outerUv)) != GmshThreeBlockMesher.GetGmshOrientation(surface);
            moveEdges?.Invoke();
            if (curves != null)
            {
                // New band stations do not have node tags until TransferBoundary runs.
                for (int i = 0; i < existing; i++)
                {
                    var curve = curves[i];
                    for (int j = 1; j + 1 < curve.Nodes.Length; j++)
                    {
                        int node = curve.Nodes[j];
                        Gmsh.Model.Mesh.SetNode(boundary[node], coords[node], new double[] { curve.Parameters[j] });
                    }
                }
            }
            GmshPatchRegions.TransferBoundary(surface, transfers, boundary, coords.ToList());
            GmshThreeBlockMesher.ReplaceSurfaceElements(surface, boundary.ToArray(), quads,
                                                        uv.Skip(first).ToArray(), inner, reverse, true);
            reason = null;
            return true;
        }
        private static void SplitBandCorners(HashSet<int> corners, List<double[]> xyz, List<int[]> cells, List<int> added,
                                             int original)
        {
            // Each band that meets an existing junction adds one spoke. A six-way junction
            // can split 3/3 or 2/4. Where two bands meet a five-way junction, only a 3/4 split
            // keeps both new junctions at valence five or lower.
            List<int>[] use = new List<int>[xyz.Count];
            for (int i = 0; i < use.Length; i++) use[i] = new List<int>();
            HashSet<int> rim = new HashSet<int>(added);
            for (int i = 0; i < original; i++) rim.Add(i);
            HashSet<int> nearRim = new HashSet<int>(rim);
            for (int i = 0; i < cells.Count; i++)
            {
                foreach (int node in cells[i]) use[node].Add(i);
                if (cells[i].Any(rim.Contains)) nearRim.UnionWith(cells[i]);
            }
            foreach (int node in corners)
            {
                int degree = use[node].Count;
                if (degree < 6 || degree > 7 || rim.Contains(node)) continue;
                // At a narrow ligament the junction itself can be in the first row.
                // Keep both split ends off the boundary and try a short 2/4 split first.
                bool onFirstRow = nearRim.Contains(node);
                HashSet<int> blocked = onFirstRow ? rim : nearRim;
                List<int> spokes = new List<int>();
                Dictionary<int, int[]> fan = new Dictionary<int, int[]>();
                foreach (int index in use[node])
                {
                    int[] q = cells[index];
                    int k = Array.IndexOf(q, node);
                    if (k < 0 || fan.ContainsKey(q[(k + 1) % 4])) break;
                    fan.Add(q[(k + 1) % 4], q);
                }
                if (fan.Count != degree) continue;
                int current = fan.Keys.First();
                for (int i = 0; i < degree; i++)
                {
                    if (!fan.TryGetValue(current, out int[] q) || spokes.Contains(current)) break;
                    spokes.Add(current);
                    current = q[(Array.IndexOf(q, node) + 3) % 4];
                }
                if (spokes.Count != degree || current != spokes[0] || spokes.Any(id => id >= use.Length)) continue;
                for (int attempt = 0; attempt < (degree == 7 ? 7 : 9); attempt++)
                {
                    int choice = onFirstRow && degree == 6 ? (attempt + 3) % 9 : attempt;
                    int span = degree == 7 || choice < 3 ? 3 : 2;
                    int i = span == 3 ? choice : choice - 3;
                    int a = spokes[i], b = spokes[(i + span) % degree];
                    if (blocked.Contains(a) || blocked.Contains(b) || use[a].Count != 4 || use[b].Count != 4) continue;
                    int other = xyz.Count;
                    int c = spokes[(i + 1) % degree], e = spokes[(i + span - 1) % degree];
                    int f = spokes[(i + span + 1) % degree], g = spokes[(i + degree - 1) % degree];
                    double[] point = new double[3];
                    for (int k = 0; k < 3; k++)
                    {
                        point[k] = 0.6 * xyz[node][k] + 0.2 * (xyz[c][k] + xyz[e][k]);
                        xyz[node][k] = 0.6 * xyz[node][k] + 0.2 * (xyz[f][k] + xyz[g][k]);
                    }
                    xyz.Add(point);
                    for (int j = i; j < i + span; j++)
                    {
                        int[] q = fan[spokes[j % degree]];
                        q[Array.IndexOf(q, node)] = other;
                    }
                    cells.Add(new int[] { a, other, b, node });
                    rim.Add(a);
                    rim.Add(b);
                    nearRim.Add(a);
                    nearRim.Add(b);
                    break;
                }
            }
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
