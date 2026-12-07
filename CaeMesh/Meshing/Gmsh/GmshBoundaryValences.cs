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
    /// Moves the irregular nodes of a quad mesh of a face away from its boundary by turning edges: two quads sharing an
    /// inner edge are split the other way, along one of the two other diagonals of the six nodes around them, which
    /// takes an element from each end of the shared edge and gives one to each end of the new diagonal. Every node has
    /// an ideal number of elements and a weight; a turn is made when it lowers the sum of the weighted differences from
    /// the ideals, the best one first, and kept only when, after the nodes around it are smoothed on the surface, no
    /// element of them folds and their worst corner does not fall below that before or MinKeptScaledJacobian, whichever
    /// is lower. A node in two elements is never made inside the face, a node of the boundary keeps one element at
    /// least, and a frozen node keeps its elements.
    /// </summary>
    internal static class GmshBoundaryValences
    {
        // Variables
        public const double MinKeptScaledJacobian = 0.45;
        private const int NumOfLocalSmoothingSweeps = 30;
        private const int MaxNumOfTurnsPerNode = 4;


        // Methods
        /// <summary>
        /// Turns edges of the elements - quads and triangles, numbered into xyz and uv, the nodes below numOfFixedNodes
        /// staying where they are - while the cost falls: for each node weights[node] times the difference between its
        /// number of elements and ideals[node]. The elements, coordinates and parameters are changed in place; normals,
        /// the unit normals of the surface at the nodes, follow the moved ones. Returns the number of turns made.
        /// </summary>
        public static int Improve(int surfaceId, int[][] elements, double[][] xyz, double[][] uv, double[][] normals,
                                  double orientation, int numOfFixedNodes, int[] ideals, double[] weights,
                                  ICollection<int> boundaryNodes, ICollection<int> frozenNodes)
        {
            int numOfNodes = xyz.Length;
            List<int>[] nodeElements = GetNodeElements(elements, numOfNodes);
            HashSet<long> refused = new HashSet<long>();
            int numOfTurns = 0;
            int maxNumOfTurns = MaxNumOfTurnsPerNode * Math.Max(1, ideals.Count(ideal => ideal > 0));
            while (numOfTurns < maxNumOfTurns)
            {
                // The turns around the nodes off their ideals, the best one first
                HashSet<int> irregular = new HashSet<int>(Enumerable.Range(0, numOfNodes)
                    .Where(node => weights[node] > 0 && nodeElements[node] != null &&
                                   nodeElements[node].Count != ideals[node]));
                if (irregular.Count == 0) break;
                List<Tuple<double, int, int, int>> turns = new List<Tuple<double, int, int, int>>();
                HashSet<long> seen = new HashSet<long>();
                foreach (var node in irregular)
                {
                    foreach (var e in nodeElements[node])
                    {
                        int[] element = elements[e];
                        for (int k = 0; k < element.Length; k++)
                        {
                            int a = element[k];
                            int b = element[(k + 1) % element.Length];
                            long key = GetEdgeKey(a, b);
                            if (!seen.Add(key)) continue;
                            int first;
                            int second;
                            if (!TryGetQuadPair(a, b, elements, nodeElements, out first, out second)) continue;
                            int[] hexagon = GetHexagon(elements[first], elements[second], a, b);
                            if (hexagon == null) continue;
                            for (int j = 1; j <= 2; j++)
                            {
                                if (refused.Contains(key * 4 + j)) continue;
                                double gain = GetGain(a, b, hexagon[j], hexagon[j + 3], ideals, weights,
                                                      nodeElements, boundaryNodes, frozenNodes, elements);
                                if (gain > 0) turns.Add(Tuple.Create(gain, first, second, j));
                            }
                        }
                    }
                }
                if (turns.Count == 0) break;
                bool turned = false;
                foreach (var turn in turns.OrderByDescending(t => t.Item1))
                {
                    int first = turn.Item2;
                    int second = turn.Item3;
                    int[] shared = elements[first].Intersect(elements[second]).ToArray();
                    long key = GetEdgeKey(shared[0], shared[1]);
                    if (TryTurn(surfaceId, elements, xyz, uv, normals, orientation, numOfFixedNodes, nodeElements,
                                first, second, turn.Item4))
                    {
                        turned = true;
                        numOfTurns++;
                        break;
                    }
                    refused.Add(key * 4 + turn.Item4);
                }
                if (!turned) break;
            }
            return numOfTurns;
        }
        /// <summary>
        /// The fall of the cost when the edge from a to b gives way to the diagonal from c to d, or 0 when the turn is
        /// not allowed.
        /// </summary>
        private static double GetGain(int a, int b, int c, int d, int[] ideals, double[] weights,
                                      List<int>[] nodeElements, ICollection<int> boundaryNodes,
                                      ICollection<int> frozenNodes, int[][] elements)
        {
            if (frozenNodes.Contains(a) || frozenNodes.Contains(b) || frozenNodes.Contains(c) ||
                frozenNodes.Contains(d)) return 0;
            // The diagonal must not be an edge already
            if (nodeElements[c].Any(e => elements[e].Contains(d))) return 0;
            double gain = 0;
            foreach (var change in new Tuple<int, int>[] { Tuple.Create(a, -1), Tuple.Create(b, -1),
                                                            Tuple.Create(c, 1), Tuple.Create(d, 1) })
            {
                int node = change.Item1;
                int count = nodeElements[node].Count;
                int changed = count + change.Item2;
                if (changed < (boundaryNodes.Contains(node) ? 1 : 3)) return 0;
                gain += weights[node] * (Math.Abs(count - ideals[node]) - Math.Abs(changed - ideals[node]));
            }
            return gain;
        }
        /// <summary>
        /// Splits the two quads along the other diagonal j of their hexagon, smooths the free nodes around them and
        /// keeps the turn when it holds. Returns whether it was kept.
        /// </summary>
        private static bool TryTurn(int surfaceId, int[][] elements, double[][] xyz, double[][] uv, double[][] normals,
                                    double orientation, int numOfFixedNodes, List<int>[] nodeElements, int first,
                                    int second, int j)
        {
            int[] shared = elements[first].Intersect(elements[second]).ToArray();
            int[] hexagon = GetHexagon(elements[first], elements[second], shared[0], shared[1]);
            int[] firstQuad = Enumerable.Range(j, 4).Select(k => hexagon[k % 6]).ToArray();
            int[] secondQuad = Enumerable.Range(j + 3, 4).Select(k => hexagon[k % 6]).ToArray();
            // The nodes of the hexagon and those next to them
            HashSet<int> around = new HashSet<int>(hexagon);
            foreach (var node in hexagon)
            {
                foreach (var e in nodeElements[node]) around.UnionWith(elements[e]);
            }
            HashSet<int> judged = new HashSet<int>(around.SelectMany(node => nodeElements[node]));
            double before = judged.Min(e => GetWorstCorner(elements[e], xyz, normals, orientation));
            int[] keptFirst = elements[first];
            int[] keptSecond = elements[second];
            int[] freeNodes = around.Where(node => node >= numOfFixedNodes).ToArray();
            Dictionary<int, double[]> keptXyz = freeNodes.ToDictionary(node => node, node => xyz[node]);
            Dictionary<int, double[]> keptUv = freeNodes.ToDictionary(node => node, node => uv[node]);
            Dictionary<int, double[]> keptNormals = freeNodes.ToDictionary(node => node, node => normals[node]);
            elements[first] = firstQuad;
            elements[second] = secondQuad;
            Relink(nodeElements, first, keptFirst, firstQuad);
            Relink(nodeElements, second, keptSecond, secondQuad);
            int[][] local = judged.Select(e => elements[e]).ToArray();
            if (freeNodes.Length > 0)
            {
                GmshQuadSurface.Smooth(surfaceId, xyz, uv, local, freeNodes, null, NumOfLocalSmoothingSweeps,
                                       SubmapFaceDetector.MinScaledJacobian);
                double[][] movedNormals = GmshQuadMesher.GetNormals(surfaceId, freeNodes.Select(node => uv[node])
                                                                                        .ToArray());
                for (int k = 0; k < freeNodes.Length; k++)
                {
                    if (movedNormals[k] != null) normals[freeNodes[k]] = movedNormals[k];
                }
            }
            double after = local.Min(element => GetWorstCorner(element, xyz, normals, orientation));
            if (after > 0 && after >= Math.Min(before, MinKeptScaledJacobian)) return true;
            // Put back
            Relink(nodeElements, first, firstQuad, keptFirst);
            Relink(nodeElements, second, secondQuad, keptSecond);
            elements[first] = keptFirst;
            elements[second] = keptSecond;
            foreach (var node in freeNodes)
            {
                xyz[node] = keptXyz[node];
                uv[node] = keptUv[node];
                normals[node] = keptNormals[node];
            }
            return false;
        }
        /// <summary>
        /// Moves element e from the lists of the nodes of its old connectivity to those of its new one.
        /// </summary>
        private static void Relink(List<int>[] nodeElements, int e, int[] from, int[] to)
        {
            foreach (var node in from) nodeElements[node].Remove(e);
            foreach (var node in to)
            {
                if (nodeElements[node] == null) nodeElements[node] = new List<int>();
                nodeElements[node].Add(e);
            }
        }
        /// <summary>
        /// The two quads that share the edge from a to b and no other element; false when there are not two.
        /// </summary>
        private static bool TryGetQuadPair(int a, int b, int[][] elements, List<int>[] nodeElements, out int first,
                                           out int second)
        {
            first = -1;
            second = -1;
            List<int> both = nodeElements[a].Where(e => elements[e].Contains(b)).ToList();
            if (both.Count != 2 || both.Any(e => elements[e].Length != 4)) return false;
            first = both[0];
            second = both[1];
            return true;
        }
        /// <summary>
        /// The six nodes around two quads sharing the edge from a to b, in their order around them, starting at a, so
        /// that b is the fourth; null when they do not join that way.
        /// </summary>
        private static int[] GetHexagon(int[] first, int[] second, int a, int b)
        {
            Dictionary<int, int> next = new Dictionary<int, int>();
            foreach (var element in new int[][] { first, second })
            {
                for (int k = 0; k < 4; k++)
                {
                    int from = element[k];
                    int to = element[(k + 1) % 4];
                    if ((from == a && to == b) || (from == b && to == a)) continue;
                    if (next.ContainsKey(from)) return null;
                    next[from] = to;
                }
            }
            List<int> hexagon = new List<int> { a };
            while (hexagon.Count < 6)
            {
                int following;
                if (!next.TryGetValue(hexagon[hexagon.Count - 1], out following) || following == a) return null;
                hexagon.Add(following);
            }
            int last;
            if (!next.TryGetValue(hexagon[5], out last) || last != a || hexagon.Distinct().Count() != 6 ||
                hexagon[3] != b) return null;
            return hexagon.ToArray();
        }
        /// <summary>
        /// The elements of each node.
        /// </summary>
        public static List<int>[] GetNodeElements(int[][] elements, int numOfNodes)
        {
            List<int>[] nodeElements = new List<int>[numOfNodes];
            for (int e = 0; e < elements.Length; e++)
            {
                foreach (var node in elements[e])
                {
                    if (nodeElements[node] == null) nodeElements[node] = new List<int>();
                    nodeElements[node].Add(e);
                }
            }
            return nodeElements;
        }
        private static long GetEdgeKey(int a, int b)
        {
            return a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
        }
        private static double GetWorstCorner(int[] element, double[][] xyz, double[][] normals, double orientation)
        {
            double worst = 1;
            for (int c = 0; c < element.Length; c++)
                worst = Math.Min(worst, GmshQuadMesher.GetSpaceScaledJacobian(element, c, xyz, normals, orientation));
            return worst;
        }
    }
}
