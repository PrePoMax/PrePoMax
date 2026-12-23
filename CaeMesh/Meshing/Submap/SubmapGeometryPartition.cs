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

namespace CaeMesh
{
    /// <summary>
    /// Plans straight virtual interfaces on a planar submap from its boundary geometry. The integer coordinates
    /// let the patches on the two sides share one set of nodes. No interior point coordinates enter the search.
    /// </summary>
    internal static class SubmapGeometryPartition
    {
        // Variables                                                                                                                
        private const double MinAlignment = 0.99;
        private const double IntersectionTolerance = 1E-8;
        private const int MaxInterfaces = 48;


        // Static methods                                                                                                           
        internal static int[][] GetInterfaces(double[][] points, List<int[]> boundaryEdges, int[] boundaryI,
                                              int[] boundaryJ, int[] nextNodeIds, bool[] freeNodes, int[] nodeIds,
                                              bool[] cellsInside, int rowLength, int height)
        {
            int numOfBoundaryNodes = nextNodeIds.Length;
            int[] previous = new int[numOfBoundaryNodes];
            int[] loop = new int[numOfBoundaryNodes];
            int loopId = 0;
            for (int n = 0; n < numOfBoundaryNodes; n++)
            {
                previous[nextNodeIds[n]] = n;
                loop[n] = loopId;
                if (nextNodeIds[n] <= n) loopId++;
            }
            int numOfOuterNodes = Array.IndexOf(loop, 1);
            if (numOfOuterNodes < 0) numOfOuterNodes = numOfBoundaryNodes;
            //
            int width = rowLength - 1;
            int[] feature = new int[numOfBoundaryNodes];
            int[] tangent = new int[numOfBoundaryNodes];
            double[] edgeLength = new double[numOfBoundaryNodes];
            double[] distanceToVertex = new double[numOfBoundaryNodes];
            bool[] curved = new bool[numOfBoundaryNodes];
            for (int n = 0; n < tangent.Length; n++) tangent[n] = -1;
            FindFeatures(points, boundaryEdges, previous, nextNodeIds, freeNodes, numOfOuterNodes, feature, tangent,
                         edgeLength, distanceToVertex, curved);
            //
            Dictionary<int, (int Min, int Max)> cutsAlongJ = GetHoleGaps(boundaryI, boundaryJ, nextNodeIds, numOfOuterNodes);
            Dictionary<int, (int Min, int Max)> cutsAlongI = GetHoleGaps(boundaryJ, boundaryI, nextNodeIds, numOfOuterNodes);
            List<(int[] Nodes, double Score)> candidates = new List<(int[], double)>();
            HashSet<(int Start, int End)> tested = new HashSet<(int, int)>();
            for (int start = 0; start < feature.Length; start++)
            {
                if (freeNodes != null && freeNodes[start]) continue;
                bool alongI = cutsAlongI.TryGetValue(boundaryJ[start], out var spanI);
                bool alongJ = cutsAlongJ.TryGetValue(boundaryI[start], out var spanJ);
                if (feature[start] == 0 && !curved[start] && !alongI && !alongJ) continue;
                for (int direction = 0; direction < 4; direction++)
                {
                    int di = direction == 0 ? 1 : direction == 2 ? -1 : 0;
                    int dj = direction == 1 ? 1 : direction == 3 ? -1 : 0;
                    int i = boundaryI[start];
                    int j = boundaryJ[start];
                    if (feature[start] == 0 && !curved[start] && !(di != 0 ? alongI : alongJ)) continue;
                    List<int> nodes = new List<int>() { start };
                    while (HasCellsOnBothSides(i, j, di, dj, width, height, cellsInside))
                    {
                        i += di;
                        j += dj;
                        int n = nodeIds[j * rowLength + i];
                        if (n < 0) break;
                        nodes.Add(n);
                        if (n >= numOfBoundaryNodes) continue;
                        if (nodes.Count < 3 || (freeNodes != null && freeNodes[n])) break;
                        var span = di != 0 ? spanI : spanJ;
                        int startAlong = di != 0 ? boundaryI[start] : boundaryJ[start];
                        int endAlong = di != 0 ? i : j;
                        bool separatesHoles = loop[start] == 0 && loop[n] == 0 && (di != 0 ? alongI : alongJ) &&
                                              Math.Min(startAlong, endAlong) <= span.Min &&
                                              Math.Max(startAlong, endAlong) >= span.Max;
                        double length = GetDistance(points[start], points[n]);
                        if (!(length > 0)) break;
                        bool needsNeck = !separatesHoles && feature[start] == 0 && feature[n] == 0;
                        // Straight segments attain their minimum gap at an endpoint or have constant width.
                        // For a curved side, examine every sampled station, including off-centre minima.
                        if (needsNeck)
                        {
                            if (2 * length > Math.Min(edgeLength[start], edgeLength[n])) break;
                            double near = GetDistance(points[previous[start]], points[nextNodeIds[n]]);
                            double far = GetDistance(points[nextNodeIds[start]], points[previous[n]]);
                            if (Math.Min(near, far) < (1 - IntersectionTolerance) * length) break;
                        }
                        if (!tested.Add((Math.Min(start, n), Math.Max(start, n)))) break;
                        //
                        double step = length / (nodes.Count - 1);
                        double sizeAtStart = (GetDistance(points[start], points[previous[start]]) +
                                              GetDistance(points[start], points[nextNodeIds[start]])) / 2;
                        double sizeAtEnd = (GetDistance(points[n], points[previous[n]]) +
                                            GetDistance(points[n], points[nextNodeIds[n]])) / 2;
                        double sizeRatio = step / Math.Sqrt(sizeAtStart * sizeAtEnd);
                        // Snap at either end by keeping the row through the actual vertex. Reject a near
                        // miss if that row cannot connect the two sides without changing their edge counts.
                        if (sizeRatio < 0.4 || sizeRatio > 2.5 ||
                            NeedsSnap(start, length, sizeAtStart, edgeLength, distanceToVertex) ||
                            NeedsSnap(n, length, sizeAtEnd, edgeLength, distanceToVertex)) break;
                        //
                        double alignment = Math.Min(GetAlignment(start, n, di != 0, points, boundaryI, previous,
                                                                 nextNodeIds, tangent),
                                                    GetAlignment(n, start, di != 0, points, boundaryI, previous,
                                                                 nextNodeIds, tangent));
                        if (alignment < MinAlignment || !IsInside(points, start, n, nextNodeIds) ||
                            LeavesSliver(points, start, n, nextNodeIds, length, step) ||
                            (needsNeck && !IsNarrowNeck(points, start, n, nextNodeIds, length, step))) break;
                        int vertices = (distanceToVertex[start] == 0 ? 1 : 0) + (distanceToVertex[n] == 0 ? 1 : 0);
                        int priority = Math.Max(feature[start], feature[n]);
                        double score = 2 * alignment + 0.4 * vertices + 0.15 * priority -
                                       Math.Log(length) - 0.15 * Math.Abs(Math.Log(sizeRatio));
                        candidates.Add((nodes.ToArray(), Math.Round(score, 9)));
                        break;
                    }
                }
            }
            //
            candidates.Sort((a, b) =>
            {
                int order = b.Score.CompareTo(a.Score);
                if (order != 0) return order;
                order = a.Nodes[0].CompareTo(b.Nodes[0]);
                return order != 0 ? order : a.Nodes[a.Nodes.Length - 1].CompareTo(b.Nodes[b.Nodes.Length - 1]);
            });
            List<int[]> selected = new List<int[]>();
            HashSet<int> occupied = new HashSet<int>();
            foreach (var candidate in candidates)
            {
                int[] nodes = candidate.Nodes;
                int start = nodes[0];
                int end = nodes[nodes.Length - 1];
                bool overlaps = false;
                for (int n = 1; n + 1 < nodes.Length && !overlaps; n++) overlaps = occupied.Contains(nodes[n]);
                foreach (int[] other in selected)
                {
                    if (overlaps) break;
                    double[] a = points[start], b = points[end];
                    double[] c = points[other[0]], d = points[other[other.Length - 1]];
                    overlaps = IntersectsInterior(a, b, c, d) || IsParallelNeighbour(a, b, c, d, nodes.Length, other.Length);
                }
                if (overlaps) continue;
                //
                selected.Add(nodes);
                for (int n = 1; n + 1 < nodes.Length; n++) occupied.Add(nodes[n]);
                if (selected.Count == MaxInterfaces) break;
            }
            return selected.ToArray();
        }
        internal static void SetInterfacePoints(double[][] points, int[][] interfaces)
        {
            foreach (int[] nodes in interfaces)
            {
                double[] start = points[nodes[0]];
                double[] end = points[nodes[nodes.Length - 1]];
                for (int n = 1; n + 1 < nodes.Length; n++)
                {
                    double t = (double)n / (nodes.Length - 1);
                    points[nodes[n]] = new double[] { (1 - t) * start[0] + t * end[0], (1 - t) * start[1] + t * end[1] };
                }
            }
        }
        // Use the middle row or column of each open strip between hole envelopes. Its chord must reach
        // across the near sides of the two openings, so an unrelated limb at the same coordinate cannot use it.
        private static Dictionary<int, (int Min, int Max)> GetHoleGaps(int[] cross, int[] along, int[] next, int outerCount)
        {
            List<(int First, int Last, int Min, int Max)> spans = new List<(int, int, int, int)>();
            for (int first = outerCount; first < next.Length;)
            {
                int minCross = cross[first];
                int maxCross = minCross;
                int minAlong = along[first];
                int maxAlong = minAlong;
                int n = first;
                do
                {
                    minCross = Math.Min(minCross, cross[n]);
                    maxCross = Math.Max(maxCross, cross[n]);
                    minAlong = Math.Min(minAlong, along[n]);
                    maxAlong = Math.Max(maxAlong, along[n]);
                    n++;
                } while (next[n - 1] != first);
                spans.Add((minCross, maxCross, minAlong, maxAlong));
                first = n;
            }
            Dictionary<int, (int Min, int Max)> gaps = new Dictionary<int, (int, int)>();
            if (spans.Count < 2) return gaps;
            spans.Sort((a, b) => a.First.CompareTo(b.First));
            var previous = spans[0];
            for (int i = 1; i < spans.Count; i++)
            {
                var current = spans[i];
                if (current.First - previous.Last >= 2)
                {
                    int mid = previous.Last + (current.First - previous.Last) / 2;
                    int a = Math.Max(current.Min, previous.Min);
                    int b = Math.Min(current.Max, previous.Max);
                    gaps.Add(mid, (Math.Min(a, b), Math.Max(a, b)));
                }
                if (current.Last > previous.Last) previous = current;
            }
            return gaps;
        }
        private static void FindFeatures(double[][] points, List<int[]> boundaryEdges, int[] previous, int[] next,
                                         bool[] freeNodes, int outerCount, int[] feature, int[] tangent,
                                         double[] edgeLength, double[] distanceToVertex, bool[] curved)
        {
            // The curve samples also give the distance to the nearest actual edge endpoint.
            foreach (int[] edge in boundaryEdges)
            {
                if (freeNodes != null && freeNodes[edge[0]]) continue;
                double[] a = points[edge[0]];
                double[] b = points[edge[edge.Length - 1]];
                double dx = b[0] - a[0];
                double dy = b[1] - a[1];
                double chordSquared = dx * dx + dy * dy;
                bool bends = false;
                double[] length = new double[edge.Length];
                for (int k = 1; k < edge.Length; k++)
                {
                    double[] p = points[edge[k]];
                    length[k] = length[k - 1] + GetDistance(points[edge[k - 1]], p);
                    bends = bends || Math.Abs(Cross(dx, dy, p[0] - a[0], p[1] - a[1])) > 0.001 * chordSquared;
                }
                double total = length[length.Length - 1];
                for (int k = 0; k + 1 < edge.Length; k++)
                {
                    curved[edge[k]] = bends;
                    edgeLength[edge[k]] = total;
                    distanceToVertex[edge[k]] = Math.Min(length[k], total - length[k]);
                }
            }
            double orientation = ThreeBlockMapping.GetSignedArea(points, outerCount) < 0 ? -1 : 1;
            foreach (int[] edge in boundaryEdges)
            {
                int n = edge[0];
                if (freeNodes != null && freeNodes[n]) continue;
                int p = previous[n];
                int q = next[n];
                double dx = points[n][0] - points[p][0];
                double dy = points[n][1] - points[p][1];
                double ex = points[q][0] - points[n][0];
                double ey = points[q][1] - points[n][1];
                double lengths = Math.Sqrt((dx * dx + dy * dy) * (ex * ex + ey * ey));
                if (orientation * Cross(dx, dy, ex, ey) < -0.3 * lengths) feature[n] = 3;
                else if (curved[p] != curved[n] && dx * ex + dy * ey >= 0.94 * lengths)
                {
                    feature[n] = 2;
                    tangent[n] = curved[p] ? q : p;
                }
            }
        }
        private static bool NeedsSnap(int node, double chordLength, double pitch, double[] edgeLength, double[] distance)
        {
            double limit = Math.Min(0.15 * edgeLength[node], Math.Max(1.05 * pitch, 0.08 * chordLength));
            return distance[node] > 0 && distance[node] < limit;
        }
        private static bool LeavesSliver(double[][] points, int start, int end, int[] next, double length, double step)
        {
            double[] a = points[start];
            double[] b = points[end];
            double nx = (a[1] - b[1]) / length;
            double ny = (b[0] - a[0]) / length;
            double width = Math.Max(0.18 * length, 1.2 * step);
            double epsilon = IntersectionTolerance * length;
            int thinLeft = 0;
            int thinRight = 0;
            for (int k = 1; k <= 3; k++)
            {
                double share = k / 4.0;
                double x = a[0] + share * (b[0] - a[0]);
                double y = a[1] + share * (b[1] - a[1]);
                bool left = false, right = false;
                for (int n = 0; n < next.Length && !(left && right); n++)
                {
                    double[] c = points[n];
                    double[] d = points[next[n]];
                    double dx = d[0] - c[0], dy = d[1] - c[1];
                    double det = Cross(nx, ny, dx, dy);
                    if (Math.Abs(det) <= epsilon) continue;
                    double where = Cross(c[0] - x, c[1] - y, nx, ny) / det;
                    if (where < -IntersectionTolerance || where > 1 + IntersectionTolerance) continue;
                    double gap = Cross(c[0] - x, c[1] - y, dx, dy) / det;
                    if (gap > epsilon && gap < width) left = true;
                    if (gap < -epsilon && gap > -width) right = true;
                }
                if (left) thinLeft++;
                if (right) thinRight++;
            }
            return thinLeft >= 2 || thinRight >= 2;
        }
        // A neck cut is useful where the material opens up on both sides of the crossing.
        // Constant-width strips are already bounded by their end cuts.
        private static bool IsNarrowNeck(double[][] points, int start, int end, int[] next, double length, double step)
        {
            double[] a = points[start], b = points[end];
            double ux = (b[0] - a[0]) / length, uy = (b[1] - a[1]) / length;
            double offset = Math.Max(1.5 * step, 0.25 * length);
            for (int side = -1; side <= 1; side += 2)
            {
                double x = 0.5 * (a[0] + b[0]) - side * offset * uy;
                double y = 0.5 * (a[1] + b[1]) + side * offset * ux;
                double forward = double.PositiveInfinity;
                double backward = double.PositiveInfinity;
                bool inside = false;
                for (int n = 0; n < next.Length; n++)
                {
                    double[] c = points[n], d = points[next[n]];
                    if ((c[1] > y) != (d[1] > y) &&
                        c[0] + (d[0] - c[0]) * (y - c[1]) / (d[1] - c[1]) > x) inside = !inside;
                    double dx = d[0] - c[0], dy = d[1] - c[1];
                    double det = Cross(ux, uy, dx, dy);
                    if (Math.Abs(det) <= IntersectionTolerance * length) continue;
                    double along = Cross(c[0] - x, c[1] - y, ux, uy) / det;
                    if (along < -IntersectionTolerance || along > 1 + IntersectionTolerance) continue;
                    double gap = Cross(c[0] - x, c[1] - y, dx, dy) / det;
                    if (gap > 0) forward = Math.Min(forward, gap);
                    else backward = Math.Min(backward, -gap);
                }
                if (!inside || double.IsInfinity(forward + backward) || forward + backward < 1.01 * length) return false;
            }
            return true;
        }
        private static bool IsParallelNeighbour(double[] a, double[] b, double[] c, double[] d, int countA, int countB)
        {
            double lengthA = GetDistance(a, b), lengthB = GetDistance(c, d);
            double dx = (b[0] - a[0]) / lengthA, dy = (b[1] - a[1]) / lengthA;
            if (Math.Abs(Cross(dx, dy, d[0] - c[0], d[1] - c[1])) > 0.17 * lengthB) return false;
            double cAlong = dx * (c[0] - a[0]) + dy * (c[1] - a[1]);
            double dAlong = dx * (d[0] - a[0]) + dy * (d[1] - a[1]);
            double minLength = Math.Min(lengthA, lengthB);
            double overlap = Math.Min(lengthA, Math.Max(cAlong, dAlong)) - Math.Max(0, Math.Min(cAlong, dAlong));
            if (overlap < 0.5 * minLength) return false;
            double gap = Math.Abs(Cross(dx, dy, 0.5 * (c[0] + d[0]) - a[0], 0.5 * (c[1] + d[1]) - a[1]));
            double pitch = Math.Min(lengthA / (countA - 1), lengthB / (countB - 1));
            return gap < Math.Max(0.2 * minLength, 2 * pitch);
        }
        private static bool HasCellsOnBothSides(int i, int j, int di, int dj, int width, int height, bool[] cellsInside)
        {
            if (di != 0)
            {
                i = Math.Min(i, i + di);
                return i >= 0 && i < width && j > 0 && j < height &&
                       cellsInside[(j - 1) * width + i] && cellsInside[j * width + i];
            }
            j = Math.Min(j, j + dj);
            return j >= 0 && j < height && i > 0 && i < width &&
                   cellsInside[j * width + i - 1] && cellsInside[j * width + i];
        }
        private static double GetAlignment(int start, int end, bool alongI, double[][] points, int[] boundaryI,
                                           int[] previous, int[] next, int[] tangent)
        {
            double[] a = points[start];
            double[] b = points[end];
            if (tangent[start] >= 0) return GetAlignment(a, b, points[tangent[start]], false);
            bool previousAlongI = boundaryI[previous[start]] != boundaryI[start];
            bool nextAlongI = boundaryI[next[start]] != boundaryI[start];
            double fromPrevious = GetAlignment(a, b, points[previous[start]], alongI == previousAlongI);
            double fromNext = GetAlignment(a, b, points[next[start]], alongI == nextAlongI);
            return Math.Min(fromPrevious, fromNext);
        }
        private static double GetAlignment(double[] a, double[] b, double[] c, bool parallel)
        {
            double dx = b[0] - a[0];
            double dy = b[1] - a[1];
            double ex = c[0] - a[0];
            double ey = c[1] - a[1];
            double lengths = Math.Sqrt((dx * dx + dy * dy) * (ex * ex + ey * ey));
            if (lengths == 0) return 0;
            return Math.Abs(parallel ? dx * ex + dy * ey : Cross(dx, dy, ex, ey)) / lengths;
        }
        private static bool IsInside(double[][] points, int start, int end, int[] next)
        {
            double[] a = points[start];
            double[] b = points[end];
            double midX = (a[0] + b[0]) / 2;
            double midY = (a[1] + b[1]) / 2;
            bool inside = false;
            for (int n = 0; n < next.Length; n++)
            {
                double[] c = points[n];
                double[] d = points[next[n]];
                if (IntersectsInterior(a, b, c, d)) return false;
                if ((c[1] > midY) != (d[1] > midY) &&
                    c[0] + (d[0] - c[0]) * (midY - c[1]) / (d[1] - c[1]) > midX) inside = !inside;
            }
            return inside;
        }
        // Collinear overlap or a touch in the interior is just as inadmissible as a crossing.
        private static bool IntersectsInterior(double[] a, double[] b, double[] c, double[] d)
        {
            double dx = b[0] - a[0];
            double dy = b[1] - a[1];
            double ex = d[0] - c[0];
            double ey = d[1] - c[1];
            double rx = c[0] - a[0];
            double ry = c[1] - a[1];
            double det = Cross(dx, dy, ex, ey);
            double lengthSquared = dx * dx + dy * dy;
            double e2 = ex * ex + ey * ey;
            double eps = IntersectionTolerance;
            if (lengthSquared <= 0) return true;
            if (Math.Abs(det) > eps * Math.Sqrt(lengthSquared * e2))
            {
                double t = Cross(rx, ry, ex, ey) / det;
                double s = Cross(rx, ry, dx, dy) / det;
                return t > eps && t < 1 - eps && s >= -eps && s <= 1 + eps;
            }
            if (Math.Abs(Cross(dx, dy, rx, ry)) > eps * lengthSquared) return false;
            double tc = (dx * rx + dy * ry) / lengthSquared;
            double td = tc + (dx * ex + dy * ey) / lengthSquared;
            return Math.Min(tc, td) < 1 - eps && Math.Max(tc, td) > eps;
        }
        private static double GetDistance(double[] a, double[] b)
        {
            double dx = b[0] - a[0];
            double dy = b[1] - a[1];
            return Math.Sqrt(dx * dx + dy * dy);
        }
        private static double Cross(double a, double b, double c, double d)
        {
            return a * d - b * c;
        }
    }
}
