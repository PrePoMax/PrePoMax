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
    public static partial class GmshBoundaryRows
    {
        // Variables                                                                                                    
        private const double MinLayoutCorner = 0.5;
        private const double LayoutCornerShare = 0.9;
        private const double PartialCornerShare = 0.85;
        internal const double MaxLayoutRatio = 5;
        private const double MaxLongElementRatio = 8;
        private const double LongElementShare = 0.02;
        private const double MaxMeanCornerLoss = 0.01;
        // A layout that leaves hardly any irregular node on the edges, or on the elements at them, is worth a lower mean corner
        private const double MaxCleanedMeanCornerLoss = 0.025;
        private const double CleanedEdgeShare = 0.1;
        private const int MaxNumOfGridViolations = 20;
        // Two rows turn a node of an arc in a wrong number of elements into this many irregular ones inside
        private const int IrregularNodesPerBrokenNode = 3;


        // Methods                                                                                                      
        /// <summary>
        /// Whether the elements, their weak ones raised, are a better mesh of the plane face than the one it has, raised as
        /// well: fewer irregular nodes inside, no more of them in the first row, no more boundary nodes in another number of
        /// elements than their angle asks for, no more triangles, no more elements with a corner below MinLayoutCorner, a
        /// worst corner that is not much lower and a mean one that is hardly lower. The nodes the elements take off the edges
        /// and the first row may stay inside, and the mean corner may be lower where hardly any is left on the edges or in the
        /// first row.
        /// </summary>
        internal static bool IsBetterLayout(int surfaceId, double[][] uv, int[][] elements)
        {
            return TryGetLayout(surfaceId, out var before) && IsBetterLayout(surfaceId, before, uv, elements);
        }
        /// <summary>
        /// Whether the mesh of the plane face is better than the one it had (IsBetterLayout).
        /// </summary>
        internal static bool HasBetterLayout(int surfaceId, (double[][] Uv, int[][] Elements) before)
        {
            return TryGetLayout(surfaceId, out var layout) && IsBetterLayout(surfaceId, before, layout.Uv, layout.Elements);
        }
        /// <summary>
        /// The mesh of the plane face in its plane, its weak elements raised.
        /// </summary>
        internal static bool TryGetLayout(int surfaceId, out (double[][] Uv, int[][] Elements) layout)
        {
            layout = default;
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return false;
            RaiseInPlane(face.Uv, face.Elements, face.NumOfFixedNodes, GetOrientation(face));
            layout = (face.Uv, face.Elements);
            return true;
        }
        /// <summary>
        /// The number of the irregular nodes a mesh of the face has on its edges and in its first row.
        /// </summary>
        internal static int GetIrregularEdgeCount((double[][] Uv, int[][] Elements) layout)
        {
            GetLayoutCounts(layout.Uv, layout.Elements, out int broken, out int firstRow, out _, out _);
            return broken + firstRow;
        }
        private static bool IsBetterLayout(int surfaceId, (double[][] Uv, int[][] Elements) face, double[][] uv, int[][] elements)
        {
            GetLayoutCounts(face.Uv, face.Elements, out int brokenBefore, out int firstRowBefore, out int irregularBefore,
                            out double cornerBefore);
            double[] ratiosBefore = face.Elements.Select(element => GmshPatchRegions.EdgeRatio(face.Uv, element)).ToArray();
            GetLayoutCounts(uv, elements, out int broken, out int firstRow, out int irregular, out double corner);
            // A few elements where a narrow neck opens may be longer than those of the free mesh
            double[] ratios = elements.Select(element => GmshPatchRegions.EdgeRatio(uv, element)).ToArray();
            if (ratios.Max() > Math.Max(MaxLongElementRatio, 1.05 * ratiosBefore.Max()) ||
                ratios.Count(ratio => ratio > MaxLayoutRatio) > Math.Max(LongElementShare * elements.Length,
                                                                         ratiosBefore.Count(ratio => ratio > MaxLayoutRatio)))
                return false;
            double[] cornersBefore = GetElementCorners(face.Uv, face.Elements);
            double[] corners = GetElementCorners(uv, elements);
            double maxLoss = CleansEdges(brokenBefore, broken) || CleansEdges(brokenBefore + firstRowBefore, broken + firstRow) ?
                             MaxCleanedMeanCornerLoss : MaxMeanCornerLoss;
            if (corners.Count(value => value < MinLayoutCorner) > cornersBefore.Count(value => value < MinLayoutCorner) ||
                corners.Average() < cornersBefore.Average() - maxLoss) return false;
            // The irregular nodes a layout takes off the edges of the face may stay inside it
            int numOfMoved = brokenBefore - broken + firstRowBefore - firstRow;
            return broken <= brokenBefore && firstRow <= firstRowBefore &&
                   irregular < irregularBefore + numOfMoved &&
                   elements.Count(element => element.Length == 3) <= face.Elements.Count(element => element.Length == 3) &&
                   corner >= GetPartialLayoutFloor(cornerBefore);
        }
        private static bool CleansEdges(int before, int after)
        {
            return after < before && after <= CleanedEdgeShare * before;
        }
        /// <summary>
        /// Whether some nodes at the edges of a structured face break the rule, and so few that rows may set them right:
        /// one with many of them is no grid that turns at a few nodes, and its rows cost much and are not kept.
        /// </summary>
        internal static bool HasFewViolations(int surfaceId)
        {
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.Irregular, out RowFace face, out _)) return false;
            int numOfViolations = GetViolationCount(face);
            return numOfViolations > 0 && numOfViolations <= MaxNumOfGridViolations;
        }
        /// <summary>
        /// Lays the face once more by the given mesher and puts its mesh back unless the new one has fewer irregular nodes
        /// on the elements at its edges, no more triangles and a worst corner that is not much lower. A grid gives way only
        /// to a mesh that adds no more irregular inner nodes than the ones it puts right at the edges are worth:
        /// IrregularNodesPerBrokenNode for a node of an edge, one for a node beside it. A whole face, unlike a region of a
        /// split one, must also keep the rule at all its edges then.
        /// Returns whether the face has its mesh back.
        /// </summary>
        internal static bool KeepBetterLayout(int surfaceId, bool quads, Func<bool> mesh, bool isGrid = false,
                                              bool isWhole = false)
        {
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return true;
            bool other = false;
            try
            {
                other = mesh() && HasCleanerEdges(surfaceId, face, isGrid) && (!isWhole || KeepsRule(surfaceId));
            }
            finally
            {
                if (!other) Write(face, face.Elements, face.Xyz, face.Uv, quads);
            }
            return !other;
        }
        private static bool HasCleanerEdges(int surfaceId, RowFace before, bool isGrid)
        {
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return false;
            GetLayoutCounts(before.Uv, before.Elements, out int brokenBefore, out int firstRowBefore, out int irregularBefore,
                            out double cornerBefore);
            GetLayoutCounts(face.Uv, face.Elements, out int broken, out int firstRow, out int irregular, out double corner);
            int numOfAllowed = IrregularNodesPerBrokenNode * (brokenBefore - broken) + firstRowBefore - firstRow;
            if (isGrid && irregular - irregularBefore > numOfAllowed) return false;
            return broken + firstRow < brokenBefore + firstRowBefore &&
                   face.Elements.Count(element => element.Length == 3) <= before.Elements.Count(element => element.Length == 3) &&
                   corner >= GetLayoutFloor(cornerBefore);
        }
        /// <summary>
        /// The lowest worst corner a partial layout of the face may have beside its mesh, the given one or the one it has.
        /// </summary>
        internal static double GetLayoutFloor(int surfaceId, (double[][] Uv, int[][] Elements)? finished)
        {
            if (finished == null)
            {
                if (!TryGetLayout(surfaceId, out var layout)) return 1;
                finished = layout;
            }
            GetLayoutCounts(finished.Value.Uv, finished.Value.Elements, out _, out _, out _, out double corner);
            return GetPartialLayoutFloor(corner);
        }
        /// <summary>
        /// The lowest worst corner a partial layout may have where the mesh without it has the given one.
        /// </summary>
        internal static double GetPartialLayoutFloor(double corner)
        {
            return GetLayoutFloor(corner, PartialCornerShare);
        }
        private static double GetLayoutFloor(double corner, double share = LayoutCornerShare)
        {
            return Math.Min(corner, Math.Max(MinLayoutCorner, share * corner)) - 1E-8;
        }
        /// <summary>
        /// Turns edges of the elements of a mesh of the plane face, counterclockwise in uv, so that the irregular nodes
        /// of its first row move a row in (PushIrregularNodesInward). The first nodes are those on the edges of the face.
        /// </summary>
        internal static void PushIrregularNodesInward(int surfaceId, double[][] uv, int[][] elements, int numOfFixedNodes)
        {
            GetValences(uv, elements, out int[] valences, out double[] angles, out _, out _);
            int[] ideals = Enumerable.Repeat(RegularValence, uv.Length).ToArray();
            double[] weights = Enumerable.Repeat(1.0, uv.Length).ToArray();
            for (int node = 0; node < numOfFixedNodes; node++)
            {
                ideals[node] = GetIdealCount(angles[node], valences[node]);
                weights[node] = BoundaryWeight;
            }
            foreach (int[] element in elements.Where(element => element.Any(node => node < numOfFixedNodes)))
                foreach (int node in element)
                    if (node >= numOfFixedNodes) weights[node] = FirstRowWeight;
            int numOfBroken = Enumerable.Range(0, uv.Length).Count(node => weights[node] > 1 && valences[node] != ideals[node]);
            if (numOfBroken == 0) return;
            Gmsh.Model.GetValue(2, surfaceId, uv.SelectMany(point => point).ToArray(), out double[] coor);
            double[][] xyz = Enumerable.Range(0, uv.Length).Select(i => new[] { coor[3 * i], coor[3 * i + 1], coor[3 * i + 2] }).ToArray();
            double[][] normals = GmshQuadMesher.GetNormals(surfaceId, uv);
            double orientation = GmshQuadMesher.GetSpaceOrientation(surfaceId, elements, xyz, uv);
            SetBudget(numOfBroken);
            try
            {
                GmshBoundaryValences.Improve(surfaceId, elements, xyz, uv, normals, orientation, numOfFixedNodes, ideals, weights,
                                             new HashSet<int>(Enumerable.Range(0, numOfFixedNodes)), new HashSet<int>());
            }
            finally
            {
                GmshBoundaryValences.ClearBudget();
            }
        }
        internal static void GetLayoutCounts(double[][] uv, int[][] elements, out int broken, out int firstRow,
                                            out int irregular, out double corner)
        {
            GetValences(uv, elements, out int[] valences, out double[] angles, out HashSet<int> rim, out corner);
            broken = rim.Count(node => valences[node] != GetIdealCount(angles[node], valences[node]));
            HashSet<int> row = new HashSet<int>(elements.Where(element => element.Any(rim.Contains))
                                                        .SelectMany(element => element).Where(node => !rim.Contains(node)));
            firstRow = row.Count(node => valences[node] != 4);
            irregular = Enumerable.Range(0, uv.Length).Count(node => valences[node] > 0 && valences[node] != 4 && !rim.Contains(node));
        }
        private static void GetValences(double[][] uv, int[][] elements, out int[] valences, out double[] angles,
                                        out HashSet<int> rim, out double corner)
        {
            Dictionary<(int, int), int> uses = new Dictionary<(int, int), int>();
            valences = new int[uv.Length];
            angles = new double[uv.Length];
            double orientation = elements.Sum(element => GetSignedArea(uv, element)) < 0 ? -1 : 1;
            corner = 1;
            foreach (int[] element in elements)
            {
                int n = element.Length;
                for (int k = 0; k < n; k++)
                {
                    int a = element[k];
                    int b = element[(k + 1) % n];
                    int c = element[(k + n - 1) % n];
                    valences[a]++;
                    (int, int) key = (Math.Min(a, b), Math.Max(a, b));
                    uses.TryGetValue(key, out int count);
                    uses[key] = count + 1;
                    double[] u = PatchPiece.GetDirection(uv[a], uv[b]);
                    double[] v = PatchPiece.GetDirection(uv[a], uv[c]);
                    double sine = orientation * (u[0] * v[1] - u[1] * v[0]);
                    angles[a] += (Math.Atan2(sine, u[0] * v[0] + u[1] * v[1]) * 180 / Math.PI + 360) % 360;
                    corner = Math.Min(corner, sine);
                }
            }
            rim = new HashSet<int>(uses.Where(use => use.Value == 1).SelectMany(use => new[] { use.Key.Item1, use.Key.Item2 }));
        }
        /// <summary>
        /// The worst corner of every element, the scaled Jacobian of its quads.
        /// </summary>
        private static double[] GetElementCorners(double[][] uv, int[][] elements)
        {
            double orientation = elements.Sum(element => GetSignedArea(uv, element)) < 0 ? -1 : 1;
            return elements.Select(element => Enumerable.Range(0, element.Length).Min(k =>
            {
                int n = element.Length;
                double[] u = PatchPiece.GetDirection(uv[element[k]], uv[element[(k + 1) % n]]);
                double[] v = PatchPiece.GetDirection(uv[element[k]], uv[element[(k + n - 1) % n]]);
                return orientation * (u[0] * v[1] - u[1] * v[0]);
            })).ToArray();
        }
        private static double GetSignedArea(double[][] uv, int[] element)
        {
            double area = 0;
            for (int k = 0; k < element.Length; k++)
            {
                double[] a = uv[element[k]];
                double[] b = uv[element[(k + 1) % element.Length]];
                area += a[0] * b[1] - a[1] * b[0];
            }
            return area / 2;
        }
    }
}
