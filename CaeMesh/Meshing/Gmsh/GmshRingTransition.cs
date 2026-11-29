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
    /// An interior band absorbs two excess intervals at each transition. Regular rows along both CAD rims keep
    /// every original boundary node and give it two incident quads.
    /// </summary>
    internal static class GmshRingTransition
    {
        // Methods                                                                                                                  
        internal static bool TryGetCentre(RingFace face, int outerCount, int innerCount, out Vec3D centre)
        {
            centre = null;
            int difference = Math.Abs(outerCount - innerCount);
            int smaller = Math.Min(outerCount, innerCount);
            if (difference == 0 || difference % 2 != 0 || smaller < 6 || difference > smaller / 2 ||
                face.OuterEdgeIds.Length != 1 || face.InnerEdgeIds.Length != 1 || Gmsh.Model.GetType(2, face.FaceId) != "Plane")
                return false;
            int outer = face.OuterEdgeIds[0];
            int inner = face.InnerEdgeIds[0];
            if (Gmsh.Model.GetType(1, outer) != "Circle" || Gmsh.Model.GetType(1, inner) != "Circle") return false;
            centre = GetCircleCentre(outer, out double radius);
            return (centre - GetCircleCentre(inner, out _)).Len <= 1E-8 * radius;
        }
        private static Vec3D GetCircleCentre(int edge, out double radius)
        {
            // A closed circle's seam and its half-period point are opposite ends of a diameter.
            Gmsh.Model.GetParametrizationBounds(1, edge, out double[] min, out double[] max);
            Gmsh.Model.GetValue(1, edge, new double[] { min[0], (min[0] + max[0]) / 2 }, out double[] xyz);
            Vec3D a = new Vec3D(xyz[0], xyz[1], xyz[2]);
            Vec3D b = new Vec3D(xyz[3], xyz[4], xyz[5]);
            radius = 0.5 * (b - a).Len;
            return a + 0.5 * (b - a);
        }
        internal static bool Mesh(int faceId, Vec3D centre, List<IntPtr> outerTags, List<IntPtr> innerTags,
                                  List<double[]> outerXyz, List<double[]> innerXyz, double[][] outerUv, double[][] innerUv,
                                  bool quads, out string reason)
        {
            bool fineOutside = outerTags.Count > innerTags.Count;
            List<double[]> fine = fineOutside ? outerXyz : innerXyz;
            List<double[]> coarse = fineOutside ? innerXyz : outerXyz;
            int n = fine.Count;
            int m = coarse.Count;
            int events = (n - m) / 2;
            int[] first = new int[m + 1];
            for (int j = 0; j <= m; j++)
                first[j] = j + 2 * (int)Math.Floor((double)j * events / m + 0.5);
            // Locate the fine node facing the first coarse node, then align the group centres across both seams.
            int nearest = 0;
            for (int i = 1; i < n; i++)
                if (Vec3D.GetDirVec(fine[i], coarse[0]).Len2 < Vec3D.GetDirVec(fine[nearest], coarse[0]).Len2) nearest = i;
            int shift = nearest;
            double best = double.PositiveInfinity;
            for (int offset = -2; offset <= 2; offset++)
            {
                int trial = (nearest + offset + n) % n;
                double score = 0;
                for (int j = 0; j < m; j++)
                    score += Vec3D.GetDirVec(fine[(trial + (first[j] + first[j + 1] - 1) / 2) % n], coarse[j]).Len2;
                if (score < best) { best = score; shift = trial; }
            }
            //
            double fineRadius = (new Vec3D(fine[0]) - centre).Len;
            double coarseRadius = (new Vec3D(coarse[0]) - centre).Len;
            double width = coarseRadius - fineRadius;
            double pitch = Math.PI * (fineRadius / n + coarseRadius / m);
            // Reserve about three circumferential pitches across the transition. A wider annulus adds regular
            // concentric rows on either side. Inside the band the 0.45 and 0.82 rows straddle the closing quads;
            // moving the centre of each triple back to 0.12 opens its otherwise nearly straight corner.
            int extraRows = Math.Max(0, (int)Math.Round((Math.Abs(width) / pitch - 3) / 2));
            double band = 3.0 / (3 + 2 * extraRows);
            double start = (1 - band) / 2;
            List<double[]> interior = new List<double[]>();
            List<int[]> cells = new List<int[]>();
            int[] fineRow = new int[n];
            int[] coarseRow = new int[m];
            bool[] middle = new bool[n];
            for (int j = 0; j < m; j++)
                if (first[j + 1] - first[j] == 3) middle[first[j] + 1] = true;
            for (int i = 0; i < n; i++) fineRow[i] = (fineOutside ? 0 : m) + (i + shift) % n;
            for (int j = 0; j < m; j++) coarseRow[j] = (fineOutside ? n : 0) + j;
            for (int layer = 1; layer <= extraRows + 1; layer++)
            {
                bool transition = layer > extraRows;
                int[] nextFine = new int[n];
                int[] nextCoarse = new int[m];
                for (int i = 0; i < n; i++)
                {
                    // Bow the middle of each triple toward the fine rim to give the closing quad four convex corners.
                    double t = transition ? start + band * (middle[i] ? 0.12 : 0.45) : (double)layer / (2 * extraRows + 3);
                    nextFine[i] = n + m + interior.Count;
                    interior.Add((centre + (1 + t * width / fineRadius) * (new Vec3D(fine[(i + shift) % n]) - centre)).Coor);
                }
                for (int j = 0; j < m; j++)
                {
                    double t = transition ? band * 0.18 + start : (double)layer / (2 * extraRows + 3);
                    nextCoarse[j] = n + m + interior.Count;
                    interior.Add((centre + (1 - t * width / coarseRadius) * (new Vec3D(coarse[j]) - centre)).Coor);
                }
                JoinRows(fineRow, nextFine, cells);
                JoinRows(nextCoarse, coarseRow, cells);
                fineRow = nextFine;
                coarseRow = nextCoarse;
            }
            for (int j = 0; j < m; j++)
            {
                int k = first[j];
                int last = first[j + 1] - 1;
                if (last != k) cells.Add(new int[] { fineRow[k], fineRow[k + 1], fineRow[last], coarseRow[j] });
                cells.Add(new int[] { fineRow[last], fineRow[(last + 1) % n], coarseRow[(j + 1) % m], coarseRow[j] });
            }
            if (!fineOutside)
                foreach (var cell in cells) Array.Reverse(cell);
            int[][] elements = cells.ToArray();
            double[][] uv = GmshThreeBlockMesher.GetParametricCoordinates(faceId, interior);
            double quality = GmshQuadSurface.Judge(faceId, outerXyz.Concat(innerXyz).Concat(interior).ToArray(),
                                                   outerUv.Concat(innerUv).Concat(uv).ToArray(), elements, null, out int folds);
            if (folds != 0 || !(quality >= SubmapFaceDetector.MinScaledJacobian))
            {
                reason = "its ring transition has " + folds + " folded quads and a minimum scaled Jacobian of " +
                         Math.Round(quality, 3);
                return false;
            }
            GmshThreeBlockMesher.ReplaceSurfaceMesh(faceId, outerTags.Concat(innerTags).ToArray(), outerUv, elements,
                                                    uv, interior.ToArray(), quads);
            reason = null;
            return true;
        }
        private static void JoinRows(int[] a, int[] b, List<int[]> cells)
        {
            for (int i = 0; i < a.Length; i++)
            {
                int next = (i + 1) % a.Length;
                cells.Add(new int[] { a[i], a[next], b[next], b[i] });
            }
        }
    }
}
