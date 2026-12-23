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
using GmshCommon;

namespace CaeMesh
{
    public static partial class GmshBoundaryRows
    {
        // Variables                                                                                                    
        private const double MaxMirrorMissShare = 0.5;
        private const double MaxPlaneMissShare = 0.25;


        // Methods                                                                                                      
        /// <summary>
        /// The mesh of the face to order it by among those that are mirror images of each other, the best one first:
        /// its triangles, the irregular nodes on the elements at its edges, those inside and its worst corner. Null when
        /// it cannot be read.
        /// </summary>
        internal static double[] GetLayoutRank(int surfaceId)
        {
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return null;
            GetLayoutCounts(face.Uv, face.Elements, out int broken, out int firstRow, out int irregular, out double corner);
            return new double[] { face.Elements.Count(element => element.Length == 3), broken + firstRow, irregular,
                                  -Math.Round(corner, 6) };
        }
        /// <summary>
        /// Gives the target the mirror image of the mesh of the source across the plane, on the nodes its edges have.
        /// False, with the mesh of the target as it is, when a node at the edges of one has no image at those of the other or one
        /// that lies farther from its mirror image than MaxMirrorMissShare of the shortest element side there.
        /// </summary>
        internal static bool CopyMirrored(GmshMirrorPlane plane, int sourceId, int targetId,
                                          Dictionary<long, long> nodeImage, bool quads)
        {
            if (!TryReadFace(sourceId, GmshBoundaryLayerEnum.All, out RowFace source, out _) ||
                !TryReadFace(targetId, GmshBoundaryLayerEnum.All, out RowFace target, out _) ||
                source.NumOfFixedNodes != target.NumOfFixedNodes) return false;
            int numOfFixed = target.NumOfFixedNodes;
            Dictionary<long, int> tagNode = new Dictionary<long, int>();
            for (int i = 0; i < numOfFixed; i++) tagNode[target.NodeTags[i].ToInt64()] = i;
            int[] image = Enumerable.Range(0, source.Xyz.Length).ToArray();
            for (int i = 0; i < numOfFixed; i++)
            {
                if (!nodeImage.TryGetValue(source.NodeTags[i].ToInt64(), out long imageTag) ||
                    !tagNode.TryGetValue(imageTag, out image[i])) return false;
            }
            if (image.Distinct().Count() != image.Length) return false;
            double[] shortest = GetShortestSides(source);
            if (!AreImages(plane, source, target, image, shortest)) return false;
            double[][] inner = source.Xyz.Skip(numOfFixed).Select(plane.Mirror).ToArray();
            double[] parameters = new double[0];
            if (inner.Length > 0)
                Gmsh.Model.GetParametrization(2, targetId, inner.SelectMany(point => point).ToArray(), out parameters);
            if (parameters.Length != 2 * inner.Length) return false;
            double[][] xyz = target.Xyz.Take(numOfFixed).Concat(inner).ToArray();
            double[][] uv = target.Uv.Take(numOfFixed)
                                  .Concat(inner.Select((_, i) => new[] { parameters[2 * i], parameters[2 * i + 1] })).ToArray();
            int[][] elements = source.Elements.Select(element => element.Select(node => image[node]).ToArray()).ToArray();
            if (elements.Sum(element => GetSignedArea(uv, element)) *
                target.Elements.Sum(element => GetSignedArea(target.Uv, element)) < 0)
                elements = elements.Select(element => element.Reverse().ToArray()).ToArray();
            Write(target, elements, xyz, uv, quads);
            return true;
        }
        /// <summary>
        /// Makes the mesh of a face that is its own image across the plane the mirror image of itself: the better of its
        /// two halves is laid on both sides. The elements across the plane keep their nodes on one side and get the images
        /// of these on the other. False, with the mesh as it is, when the nodes at the edges are not mirrored, when neither half closes the face or
        /// when both are worse.
        /// </summary>
        internal static bool MakeSymmetric(GmshMirrorPlane plane, int surfaceId, Dictionary<long, long> nodeImage, bool quads)
        {
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return false;
            int numOfFixed = face.NumOfFixedNodes;
            Dictionary<long, int> tagNode = new Dictionary<long, int>();
            for (int i = 0; i < numOfFixed; i++) tagNode[face.NodeTags[i].ToInt64()] = i;
            int[] image = new int[numOfFixed];
            for (int i = 0; i < numOfFixed; i++)
            {
                if (!nodeImage.TryGetValue(face.NodeTags[i].ToInt64(), out long imageTag) ||
                    !tagNode.TryGetValue(imageTag, out image[i])) return false;
            }
            double[] shortest = GetShortestSides(face);
            if (!AreImages(plane, face, face, image, shortest)) return false;
            int[] sides = face.Xyz.Select((point, i) =>
            {
                double distance = plane.GetDistance(point);
                if (i < numOfFixed ? image[i] == i : Math.Abs(distance) < MaxPlaneMissShare * shortest[i]) return 0;
                return Math.Sign(distance);
            }).ToArray();
            GetLayoutCounts(face.Uv, face.Elements, out int brokenBefore, out int firstRowBefore, out _, out double cornerBefore);
            HashSet<(int, int)> rimBefore = GetRimSides(face.Elements);
            if (rimBefore == null) return false;
            double[] best = null;
            int[][] bestElements = null;
            double[][] bestXyz = null;
            double[][] bestUv = null;
            foreach (int side in new[] { 1, -1 })
            {
                if (!TryMirrorHalf(plane, face, image, sides, side, out int[][] elements, out double[][] xyz)) continue;
                HashSet<(int, int)> rim = GetRimSides(elements);
                if (rim == null || !rim.SetEquals(rimBefore)) continue;
                double[][] inner = xyz.Skip(numOfFixed).ToArray();
                double[] parameters = new double[0];
                if (inner.Length > 0)
                    Gmsh.Model.GetParametrization(2, surfaceId, inner.SelectMany(point => point).ToArray(), out parameters);
                if (parameters.Length != 2 * inner.Length) continue;
                double[][] uv = face.Uv.Take(numOfFixed)
                                    .Concat(inner.Select((_, i) => new[] { parameters[2 * i], parameters[2 * i + 1] })).ToArray();
                GetLayoutCounts(uv, elements, out int broken, out int firstRow, out int irregular, out double corner);
                if (broken + firstRow > brokenBefore + firstRowBefore || corner < GetLayoutFloor(cornerBefore) ||
                    elements.Count(element => element.Length == 3) > face.Elements.Count(element => element.Length == 3)) continue;
                double[] rank = { broken + firstRow, irregular, -corner };
                if (best != null && !IsLower(rank, best)) continue;
                best = rank;
                bestElements = elements;
                bestXyz = xyz;
                bestUv = uv;
            }
            if (best == null) return false;
            Write(face, bestElements, bestXyz, bestUv, quads);
            return true;
        }
        private static bool AreImages(GmshMirrorPlane plane, RowFace source, RowFace target, int[] image, double[] shortest)
        {
            return Enumerable.Range(0, source.NumOfFixedNodes).All(i =>
                GetDistance(plane.Mirror(source.Xyz[i]), target.Xyz[image[i]]) <= MaxMirrorMissShare * shortest[i]);
        }
        private static bool TryMirrorHalf(GmshMirrorPlane plane, RowFace face, int[] image, int[] sides, int side,
                                          out int[][] elements, out double[][] xyz)
        {
            elements = null;
            List<double[]> points = face.Xyz.Take(face.NumOfFixedNodes).ToList();
            xyz = null;
            Dictionary<int, int> kept = new Dictionary<int, int>();
            Dictionary<int, int> mirrored = new Dictionary<int, int>();
            for (int i = 0; i < face.Xyz.Length; i++)
            {
                if (sides[i] == -side) continue;
                if (i < face.NumOfFixedNodes)
                {
                    kept.Add(i, i);
                    mirrored.Add(i, image[i]);
                    continue;
                }
                kept.Add(i, points.Count);
                points.Add(sides[i] == 0 ? plane.Project(face.Xyz[i]) : face.Xyz[i]);
                mirrored.Add(i, sides[i] == 0 ? kept[i] : points.Count);
                if (sides[i] != 0) points.Add(plane.Mirror(face.Xyz[i]));
            }
            List<int[]> laid = new List<int[]>();
            foreach (int[] element in face.Elements)
            {
                int n = element.Length;
                if (element.All(node => sides[node] != -side))
                {
                    if (element.All(node => sides[node] == 0)) return false;
                    laid.Add(element.Select(node => kept[node]).ToArray());
                    laid.Add(element.Reverse().Select(node => mirrored[node]).ToArray());
                    continue;
                }
                if (element.All(node => sides[node] != side)) continue;
                int first = Enumerable.Range(0, n).First(k => sides[element[k]] != -side && sides[element[(k + n - 1) % n]] == -side);
                int[] half = Enumerable.Range(0, n).Select(k => element[(first + k) % n])
                                       .TakeWhile(node => sides[node] != -side).ToArray();
                int[] across = half.Select(node => kept[node])
                                   .Concat(half.Reverse().Where(node => sides[node] != 0).Select(node => mirrored[node])).ToArray();
                if (half.Length + element.Count(node => sides[node] == -side) != n || across.Length != n) return false;
                laid.Add(across);
            }
            elements = laid.ToArray();
            xyz = points.ToArray();
            return true;
        }
        /// <summary>
        /// The sides that belong to one element. Null when one belongs to more than two or two elements run along it the same
        /// way.
        /// </summary>
        private static HashSet<(int, int)> GetRimSides(int[][] elements)
        {
            HashSet<(int, int)> directed = new HashSet<(int, int)>();
            foreach (int[] element in elements)
            {
                for (int k = 0; k < element.Length; k++)
                {
                    if (!directed.Add((element[k], element[(k + 1) % element.Length]))) return null;
                }
            }
            return new HashSet<(int, int)>(directed.Where(side => !directed.Contains((side.Item2, side.Item1))));
        }
        private static double[] GetShortestSides(RowFace face)
        {
            double[] shortest = Enumerable.Repeat(double.MaxValue, face.Xyz.Length).ToArray();
            foreach (int[] element in face.Elements)
            {
                for (int k = 0; k < element.Length; k++)
                {
                    int a = element[k];
                    int b = element[(k + 1) % element.Length];
                    double length = GetDistance(face.Xyz[a], face.Xyz[b]);
                    shortest[a] = Math.Min(shortest[a], length);
                    shortest[b] = Math.Min(shortest[b], length);
                }
            }
            return shortest;
        }
        private static bool IsLower(double[] a, double[] b)
        {
            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return a[i] < b[i];
            }
            return false;
        }
    }
}
