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
    /// <summary>
    /// Raises the weak elements of a finished mesh of quads and triangles on a surface in space by moving its free nodes in
    /// their tangent planes. An element is measured by its worst corner and by its proportions together: the scaled
    /// Jacobian of the corner, lowered in proportion where its longest side is more than MaxSideRatio times its shortest
    /// one. A search by the corners alone squeezes the elements beside a weak one into slivers. A node moves only where the
    /// weakest element around it gets no weaker and the shortfalls of all of them from Target, to the fourth power, sum up
    /// to less: a square trades more good elements for the weakest one's gain, or holds the weakest one back. No side grows
    /// longer than the longest one of the face, so that the mesh keeps to the element size it was made with.
    /// </summary>
    public static class QuadCornerRaiser
    {
        // Variables                                                                                                                
        /// <summary>
        /// The measure below which an element is weak. A corner is never lowered below it, or below where it was.
        /// </summary>
        public const double WeakLimit = 0.7;
        /// <summary>
        /// The measure above which the weakest element around a node counts as good, and the mean of them is raised.
        /// </summary>
        private const double Target = 0.8;
        private const double MaxSideRatio = 3;
        private const double SideTolerance = 1E-9;
        private const double FirstStepFactor = 0.25;
        private const double MinMoveFactor = 0.01;
        private const double MinGain = 1E-4;
        private const double MinCostGain = 1E-5;
        private const int MaxNumOfSweeps = 30;
        private const int NumOfStepTrials = 6;
        private const int NumOfDirections = 8;


        // Methods                                                                                                                  
        /// <summary>
        /// Whether the element is weak: by its worst corner, and by its proportions as well unless the sides are kept.
        /// </summary>
        public static bool IsWeak(double[][] xyz, double[][] normals, int[] element, double orientation, bool keepSides)
        {
            double corner = GetCorner(xyz, normals, element, orientation);
            return GetMeasure(corner, GetSideRatio(xyz, element), keepSides ? double.MaxValue : MaxSideRatio) < WeakLimit;
        }
        /// <summary>
        /// How far the element falls short of a good one: 0 at Target and above, 1 where it has no area.
        /// </summary>
        public static double GetShortfall(double[][] xyz, double[][] normals, int[] element, double orientation)
        {
            double corner = GetCorner(xyz, normals, element, orientation);
            return Math.Max(0, 1 - GetMeasure(corner, GetSideRatio(xyz, element), MaxSideRatio) / Target);
        }
        public static double GetLongestSide(double[][] xyz, int[][] elements)
        {
            return elements.Select(element => GetSides(xyz, element).Longest).DefaultIfEmpty(0).Max();
        }
        private static double GetCost(double measure)
        {
            double shortfall = Math.Max(0, 1 - measure / Target);
            return shortfall * shortfall * shortfall * shortfall;
        }
        /// <summary>
        /// Moves the free nodes of the elements, which have to hold every element of each. A node goes where the weakest
        /// element around it is better, up to Target, and with that kept where their sum is; no corner around it may fall
        /// below WeakLimit or, where it is lower, below what it was. With the sides kept, as on a structured grid, the
        /// proportions an element has are no fault of it, but none is stretched past them or past MaxSideRatio. A mesh that is
        /// its own mirror image across the planes stays so: the images of a free node, given by their places among the free
        /// nodes for each plane, move with it, and a node on a plane moves in it. Returns whether a node was moved.
        /// </summary>
        public static bool Raise(double[][] xyz, double[][] normals, int[][] elements, int[] freeNodes, double orientation,
                                 bool keepSides, double longestSide, GmshMirrorPlane[] planes, int[][] images)
        {
            List<GmshMirrorPlane>[] ownPlanes = new List<GmshMirrorPlane>[freeNodes.Length];
            List<(int Node, GmshMirrorPlane[] Planes)>[] followers = new List<(int, GmshMirrorPlane[])>[freeNodes.Length];
            for (int k = 0; k < freeNodes.Length; k++)
            {
                ownPlanes[k] = planes.Where((_, p) => images[p][k] == k).ToList();
                followers[k] = GetFollowers(k, freeNodes, planes, images);
            }
            Dictionary<int, List<int>> nodeElements = freeNodes.ToDictionary(node => node, node => new List<int>());
            for (int e = 0; e < elements.Length; e++)
            {
                foreach (int node in elements[e])
                {
                    if (nodeElements.TryGetValue(node, out List<int> around)) around.Add(e);
                }
            }
            double[] sideRatios = elements.Select(element => keepSides ? Math.Max(MaxSideRatio, GetSideRatio(xyz, element)) :
                                                                         MaxSideRatio).ToArray();
            HashSet<int> changed = new HashSet<int>(freeNodes);
            bool moved = false;
            for (int sweep = 0; sweep < MaxNumOfSweeps && changed.Count > 0; sweep++)
            {
                HashSet<int> next = new HashSet<int>();
                for (int k = 0; k < freeNodes.Length; k++)
                {
                    int node = freeNodes[k];
                    if (!changed.Contains(node)) continue;
                    double share = Move(xyz, normals, elements, node, nodeElements[node], orientation, sideRatios, keepSides,
                                        longestSide, ownPlanes[k], followers[k]);
                    if (share > 0) moved = true;
                    if (share < MinMoveFactor) continue;
                    foreach (int e in followers[k].Select(follower => follower.Node).Append(node)
                                                  .SelectMany(other => nodeElements[other]))
                        next.UnionWith(elements[e].Where(nodeElements.ContainsKey));
                }
                changed = next;
            }
            return moved;
        }
        private static List<(int Node, GmshMirrorPlane[] Planes)> GetFollowers(int place, int[] freeNodes,
                                                                              GmshMirrorPlane[] planes, int[][] images)
        {
            List<int> places = new List<int>() { place };
            List<GmshMirrorPlane[]> paths = new List<GmshMirrorPlane[]>() { new GmshMirrorPlane[0] };
            for (int i = 0; i < places.Count; i++)
            {
                for (int p = 0; p < planes.Length; p++)
                {
                    int image = images[p][places[i]];
                    if (places.Contains(image)) continue;
                    places.Add(image);
                    paths.Add(paths[i].Append(planes[p]).ToArray());
                }
            }
            return places.Select((k, i) => (freeNodes[k], paths[i])).Skip(1).ToList();
        }
        private static void Place(double[][] xyz, int node, double[] point,
                                  List<(int Node, GmshMirrorPlane[] Planes)> followers)
        {
            xyz[node] = point;
            foreach ((int follower, GmshMirrorPlane[] planes) in followers)
                xyz[follower] = planes.Aggregate(point, (image, plane) => plane.Mirror(image));
        }
        /// <summary>
        /// Moves the node by a pattern search in its tangent plane, its mirror images with it. Returns the distance it went
        /// in shares of its mean distance to the nodes around it.
        /// </summary>
        private static double Move(double[][] xyz, double[][] normals, int[][] elements, int node, List<int> around,
                                   double orientation, double[] sideRatios, bool keepSides, double longestSide,
                                   List<GmshMirrorPlane> ownPlanes, List<(int Node, GmshMirrorPlane[] Planes)> followers)
        {
            double[] first;
            double[] second;
            if (around.Count == 0 || !TryGetTangents(normals[node], out first, out second)) return 0;
            double size = 0;
            int count = 0;
            double held = WeakLimit;
            double weakest = double.MaxValue;
            double cost = 0;
            double sum = 0;
            foreach (int e in around)
            {
                foreach (int other in elements[e])
                {
                    if (other == node) continue;
                    size += GetDistance(xyz[node], xyz[other]);
                    count++;
                }
                double corner = GetCorner(xyz, normals, elements[e], orientation);
                double measure = GetMeasure(corner, GetSideRatio(xyz, elements[e]), sideRatios[e]);
                held = Math.Min(held, corner);
                weakest = Math.Min(weakest, measure);
                cost += GetCost(measure);
                sum += measure;
            }
            size /= count;
            double step = FirstStepFactor * size;
            double[] point = xyz[node];
            double[] start = point;
            for (int trial = 0; trial < NumOfStepTrials; trial++)
            {
                double[] best = null;
                for (int d = 0; d < NumOfDirections; d++)
                {
                    double angle = 2 * Math.PI * d / NumOfDirections;
                    double a = step * Math.Cos(angle);
                    double b = step * Math.Sin(angle);
                    double[] trialPoint = new double[] { point[0] + a * first[0] + b * second[0],
                                                         point[1] + a * first[1] + b * second[1],
                                                         point[2] + a * first[2] + b * second[2] };
                    foreach (GmshMirrorPlane plane in ownPlanes) trialPoint = plane.Project(trialPoint);
                    Place(xyz, node, trialPoint, followers);
                    double worstCorner = double.MaxValue;
                    double worstMeasure = double.MaxValue;
                    double costs = 0;
                    double measures = 0;
                    bool stretched = false;
                    foreach (int e in around)
                    {
                        double corner = GetCorner(xyz, normals, elements[e], orientation);
                        worstCorner = Math.Min(worstCorner, corner);
                        if (worstCorner < held) break;
                        (double shortest, double longest) = GetSides(xyz, elements[e]);
                        stretched = longest > (1 + SideTolerance) * longestSide ||
                                    keepSides && longest > (1 + SideTolerance) * sideRatios[e] * shortest;
                        if (stretched) break;
                        double measure = GetMeasure(corner, longest / shortest, sideRatios[e]);
                        worstMeasure = Math.Min(worstMeasure, measure);
                        costs += GetCost(measure);
                        measures += measure;
                    }
                    if (worstCorner < held || stretched || Math.Min(worstMeasure, Target) < Math.Min(weakest, Target)) continue;
                    if (costs < cost - MinCostGain || costs <= cost && measures > sum + MinGain)
                    {
                        weakest = worstMeasure;
                        cost = costs;
                        sum = measures;
                        best = xyz[node];
                    }
                }
                if (best != null) point = best;
                else step *= 0.5;
                Place(xyz, node, point, followers);
            }
            return GetDistance(start, point) / size;
        }
        private static bool TryGetTangents(double[] normal, out double[] first, out double[] second)
        {
            first = null;
            second = null;
            if (normal == null) return false;
            int axis = Math.Abs(normal[0]) <= Math.Abs(normal[1]) && Math.Abs(normal[0]) <= Math.Abs(normal[2]) ? 0 :
                       Math.Abs(normal[1]) <= Math.Abs(normal[2]) ? 1 : 2;
            double[] a = new double[3];
            a[axis] = 1;
            double[] u = Cross(normal, a);
            double length = Math.Sqrt(u[0] * u[0] + u[1] * u[1] + u[2] * u[2]);
            if (!(length > 0)) return false;
            first = new double[] { u[0] / length, u[1] / length, u[2] / length };
            second = Cross(normal, first);
            return true;
        }
        public static double GetCorner(double[][] xyz, double[][] normals, int[] element, double orientation)
        {
            double worst = 1;
            for (int c = 0; c < element.Length; c++)
                worst = Math.Min(worst, QuadSmoothing.GetSpaceCornerQuality(xyz, normals, element, c, orientation, out _));
            return worst;
        }
        private static double GetMeasure(double corner, double sideRatio, double maxSideRatio)
        {
            return corner > 0 ? corner * Math.Min(1, maxSideRatio / sideRatio) : corner;
        }
        private static double GetSideRatio(double[][] xyz, int[] element)
        {
            (double shortest, double longest) = GetSides(xyz, element);
            return longest / shortest;
        }
        private static (double Shortest, double Longest) GetSides(double[][] xyz, int[] element)
        {
            double shortest = double.MaxValue;
            double longest = 0;
            for (int k = 0; k < element.Length; k++)
            {
                double length = GetDistance(xyz[element[k]], xyz[element[(k + 1) % element.Length]]);
                shortest = Math.Min(shortest, length);
                longest = Math.Max(longest, length);
            }
            return (shortest, longest);
        }
        private static double GetDistance(double[] a, double[] b)
        {
            double x = a[0] - b[0];
            double y = a[1] - b[1];
            double z = a[2] - b[2];
            return Math.Sqrt(x * x + y * y + z * z);
        }
        private static double[] Cross(double[] a, double[] b)
        {
            return new double[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        }
    }
}
