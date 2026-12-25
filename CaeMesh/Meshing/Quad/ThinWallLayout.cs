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
    /// The mesh of a plane face that consists of thin walls, laid on the nodes of its boundary: rungs join the nodes that face
    /// each other across the walls, and what the rungs leave at the ends and the joints of the walls are small polygons. A
    /// polygon is filled with the quads and triangles that fall least short of good ones, a triangle counting TriangleCost,
    /// and takes one node inside where that is better.
    /// </summary>
    internal class ThinWallLayout
    {
        // Variables                                                                                                    
        private const int MaxPolygonSize = 8;
        private const int MaxFlatEndSize = 4;
        private const double MaxFlatEndHeight = 0.05;
        private const double TriangleCost = 0.3;
        private const double TargetCorner = 0.8;
        private const double MinCorner = 0.05;
        private const double EvenWeight = 0.01;
        private const int NumOfStarts = 9;
        private const double FirstStep = 0.05;
        private const double LastStep = 0.002;
        //
        private readonly List<double[]> _points;
        private readonly List<int[]> _elements;
        private readonly int _numOfBoundaryNodes;


        // Properties                                                                                                   
        public List<int[]> Elements { get { return _elements; } }
        /// <summary>
        /// The nodes inside the face, numbered after those of its boundary.
        /// </summary>
        public IEnumerable<double[]> InnerPoints { get { return _points.Skip(_numOfBoundaryNodes); } }


        // Constructors                                                                                                 
        private ThinWallLayout(double[][] points)
        {
            _points = points.ToList();
            _elements = new List<int[]>();
            _numOfBoundaryNodes = points.Length;
        }


        // Methods                                                                                                      
        /// <summary>
        /// The mesh on the nodes of the loops, which run with the face on their left; null when the rungs leave a polygon of
        /// more than MaxPolygonSize nodes or one that nothing fills.
        /// </summary>
        public static ThinWallLayout Create(double[][] points, List<List<int>> loops, List<(int First, int Second)> rungs)
        {
            ThinWallLayout layout = new ThinWallLayout(points);
            Dictionary<int, int> nextNode = new Dictionary<int, int>();
            foreach (List<int> loop in loops)
            {
                for (int k = 0; k < loop.Count; k++) nextNode.Add(loop[k], loop[(k + 1) % loop.Count]);
            }
            List<int[]> polygons = layout.GetPolygons(nextNode, rungs);
            return polygons != null && polygons.All(layout.Fill) ? layout : null;
        }
        private List<int[]> GetPolygons(Dictionary<int, int> nextNode, List<(int First, int Second)> rungs)
        {
            Dictionary<int, HashSet<int>> ways = nextNode.ToDictionary(entry => entry.Key,
                                                                       entry => new HashSet<int> { entry.Value });
            foreach (var rung in rungs)
            {
                if (rung.First == rung.Second || IsAlongEnd(rung.First, rung.Second, nextNode) ||
                    IsAlongEnd(rung.Second, rung.First, nextNode)) continue;
                ways[rung.First].Add(rung.Second);
                ways[rung.Second].Add(rung.First);
            }
            List<int[]> polygons = new List<int[]>();
            HashSet<(int, int)> visited = new HashSet<(int, int)>();
            foreach (var start in ways.SelectMany(entry => entry.Value.Select(end => (entry.Key, end))))
            {
                if (visited.Contains(start)) continue;
                List<int> polygon = new List<int>();
                (int From, int To) way = start;
                while (visited.Add(way))
                {
                    if (polygon.Count == MaxPolygonSize) return null;
                    polygon.Add(way.From);
                    way = (way.To, GetNextWay(way.From, way.To, ways[way.To]));
                }
                if (way != start || polygon.Count < 3) return null;
                polygons.Add(polygon.ToArray());
            }
            return polygons;
        }
        /// <summary>
        /// Whether the boundary runs from one node to the other along the line between them, as the end of a wall does.
        /// </summary>
        private bool IsAlongEnd(int first, int last, Dictionary<int, int> nextNode)
        {
            double[] a = _points[first];
            double[] b = _points[last];
            double square = (b[0] - a[0]) * (b[0] - a[0]) + (b[1] - a[1]) * (b[1] - a[1]);
            int node = first;
            for (int k = 0; k < MaxFlatEndSize; k++)
            {
                node = nextNode[node];
                if (node == last) return true;
                double[] p = _points[node];
                double height = ((b[0] - a[0]) * (p[1] - a[1]) - (b[1] - a[1]) * (p[0] - a[0])) / square;
                if (Math.Abs(height) > MaxFlatEndHeight) return false;
            }
            return false;
        }
        /// <summary>
        /// The next node around the polygon on the left of the way that ends at the node: the first one clockwise from the
        /// way back.
        /// </summary>
        private int GetNextWay(int from, int node, HashSet<int> ends)
        {
            double back = GetAngle(node, from);
            int next = from;
            double smallest = double.MaxValue;
            foreach (int end in ends)
            {
                double turn = back - GetAngle(node, end);
                while (turn <= 1E-9) turn += 2 * Math.PI;
                if (turn >= smallest) continue;
                smallest = turn;
                next = end;
            }
            return next;
        }
        private double GetAngle(int from, int to)
        {
            return Math.Atan2(_points[to][1] - _points[from][1], _points[to][0] - _points[from][0]);
        }
        private bool Fill(int[] polygon)
        {
            double[][] points = polygon.Select(node => _points[node]).ToArray();
            double cost = Split(points, out List<int[]> elements);
            if (polygon.Length > 4)
            {
                double innerCost = PlaceInnerNode(points, out double[] inner, out List<int[]> innerElements);
                if (innerCost < cost)
                {
                    cost = innerCost;
                    elements = innerElements;
                    polygon = polygon.Append(_points.Count).ToArray();
                    _points.Add(inner);
                }
            }
            if (cost == double.MaxValue) return false;
            _elements.AddRange(elements.Select(element => element.Select(k => polygon[k]).ToArray()));
            return true;
        }
        /// <summary>
        /// The best split of the polygon along its diagonals, found from the shorter runs of its nodes to the longer ones.
        /// </summary>
        private static double Split(double[][] points, out List<int[]> elements)
        {
            int n = points.Length;
            double[,] costs = new double[n, n];
            int[,][] choices = new int[n, n][];
            for (int span = 2; span < n; span++)
            {
                for (int i = 0; i + span < n; i++)
                {
                    int j = i + span;
                    costs[i, j] = double.MaxValue;
                    for (int k = i + 1; k < j; k++)
                    {
                        Take(new int[] { i, k, j }, costs[i, k], costs[k, j], 0);
                        for (int l = k + 1; l < j; l++) Take(new int[] { i, k, l, j }, costs[i, k], costs[k, l], costs[l, j]);
                    }
                    //
                    void Take(int[] element, double first, double second, double third)
                    {
                        if (first == double.MaxValue || second == double.MaxValue || third == double.MaxValue) return;
                        double cost = GetCost(element.Select(node => points[node]).ToArray());
                        if (cost == double.MaxValue || first + second + third + cost >= costs[i, j]) return;
                        costs[i, j] = first + second + third + cost;
                        choices[i, j] = element;
                    }
                }
            }
            elements = new List<int[]>();
            if (costs[0, n - 1] == double.MaxValue) return double.MaxValue;
            Stack<(int, int)> pending = new Stack<(int, int)>();
            pending.Push((0, n - 1));
            while (pending.Count > 0)
            {
                (int i, int j) = pending.Pop();
                if (j - i < 2) continue;
                elements.Add(choices[i, j]);
                for (int k = 1; k < choices[i, j].Length; k++) pending.Push((choices[i, j][k - 1], choices[i, j][k]));
            }
            return costs[0, n - 1];
        }
        /// <summary>
        /// The place of a node inside the polygon with the best quads and triangles around it, searched from places between
        /// its nodes and the middles of its sides.
        /// </summary>
        private static double PlaceInnerNode(double[][] points, out double[] inner, out List<int[]> elements)
        {
            int n = points.Length;
            double best = double.MaxValue;
            inner = null;
            elements = null;
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    double[] middle = GetPointBetween(points[j], points[(j + 1) % n], 0.5);
                    for (int s = 1; s <= NumOfStarts; s++)
                        Try(GetPointBetween(points[i], middle, s / (NumOfStarts + 1.0)), ref inner, ref elements);
                }
            }
            for (double step = FirstStep; inner != null && step >= LastStep; )
            {
                bool moved = false;
                foreach (double[] point in points)
                {
                    moved |= Try(GetPointBetween(inner, point, step), ref inner, ref elements);
                    moved |= Try(GetPointBetween(inner, point, -step), ref inner, ref elements);
                }
                if (!moved) step /= 2;
            }
            return best;
            //
            bool Try(double[] point, ref double[] place, ref List<int[]> fan)
            {
                double cost = GetFan(points, point, out List<int[]> trial);
                if (cost >= best) return false;
                best = cost;
                place = point;
                fan = trial;
                return true;
            }
        }
        /// <summary>
        /// The best way round the node inside, every element holding it and one or two sides of the polygon.
        /// </summary>
        private static double GetFan(double[][] points, double[] inner, out List<int[]> elements)
        {
            int n = points.Length;
            double best = double.MaxValue;
            elements = null;
            for (int start = 0; start < 2; start++)
            {
                double[] costs = Enumerable.Repeat(double.MaxValue, n + 1).ToArray();
                int[] sides = new int[n + 1];
                costs[0] = 0;
                for (int k = 1; k <= n; k++)
                {
                    for (int size = 1; size <= Math.Min(2, k); size++)
                    {
                        if (costs[k - size] == double.MaxValue) continue;
                        List<double[]> element = new List<double[]> { inner };
                        for (int m = k - size; m <= k; m++) element.Add(points[(start + m) % n]);
                        double cost = GetCost(element.ToArray());
                        if (cost == double.MaxValue || costs[k - size] + cost >= costs[k]) continue;
                        costs[k] = costs[k - size] + cost;
                        sides[k] = size;
                    }
                }
                if (costs[n] >= best) continue;
                best = costs[n];
                elements = new List<int[]>();
                for (int k = n; k > 0; k -= sides[k])
                    elements.Add(new int[] { n }.Concat(Enumerable.Range(k - sides[k], sides[k] + 1)
                                                                  .Select(m => (start + m) % n)).ToArray());
            }
            return best;
        }
        /// <summary>
        /// The square of what the worst corner of a triangle or a quad falls short of TargetCorner, and a little for any corner
        /// that is not square; the largest number for an element that is no use.
        /// </summary>
        private static double GetCost(double[][] element)
        {
            double worst = 1;
            for (int k = 0; k < element.Length; k++)
            {
                double[] a = element[k];
                double[] b = element[(k + 1) % element.Length];
                double[] c = element[(k + element.Length - 1) % element.Length];
                double bx = b[0] - a[0];
                double by = b[1] - a[1];
                double cx = c[0] - a[0];
                double cy = c[1] - a[1];
                double corner = (bx * cy - by * cx) / Math.Sqrt((bx * bx + by * by) * (cx * cx + cy * cy));
                if (!(corner >= MinCorner)) return double.MaxValue;
                worst = Math.Min(worst, element.Length == 3 ? 2 / Math.Sqrt(3) * corner : corner);
            }
            double shortfall = Math.Max(0, 1 - worst / TargetCorner);
            return shortfall * shortfall + EvenWeight * (1 - worst) * (1 - worst) + (element.Length == 3 ? TriangleCost : 0);
        }
        private static double[] GetPointBetween(double[] a, double[] b, double share)
        {
            return new double[] { a[0] + share * (b[0] - a[0]), a[1] + share * (b[1] - a[1]) };
        }
    }
}
