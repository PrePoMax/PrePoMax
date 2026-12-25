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
    /// A way to fill a loop of nodes with quads only, every node of the loop in as many quads as its turn asks for, 1 at a
    /// corner and 2 where the loop runs on. The numbers of segments between the corners decide what fits: a grid between
    /// four sides of equal opposite numbers; one node of valence 3 or 5 between three or five sides; a node of valence 3 and
    /// one of valence 5 between four other sides, at any of several places; or two of these on both sides of a line across
    /// the loop, which also takes a turn of 3 and more corners. The cost of a pattern counts its irregular nodes, one in a
    /// quad at an edge of the face EdgeCost times, so that a pattern that keeps them off the edges is the cheaper one.
    /// The nodes of the loop come first and stay; the quads turn the way the loop runs. The new nodes are placed by
    /// interpolation between the sides and evened out, in the plane or in space.
    /// </summary>
    internal class QuadRegionPattern
    {
        // Variables                                                                                                                
        public const int EdgeCost = 4;
        private const int MaxNumOfLines = 8;
        private const int MaxNumOfFirstLines = 5;
        private const int NumOfEvenSweeps = 8;
        private static readonly double[] PairShares = new double[] { 0.2, 0.4, 0.6, 0.8 };
        private readonly int _numOfLoopNodes;
        private readonly List<double[]> _points;
        private readonly List<int[]> _quads;
        private int _cost;


        // Properties                                                                                                               
        public int NumberOfLoopNodes { get { return _numOfLoopNodes; } }
        public List<double[]> Points { get { return _points; } }
        public List<int[]> Quads { get { return _quads; } }
        public int Cost { get { return _cost; } }


        // Constructors                                                                                                             
        private QuadRegionPattern(double[][] loop)
        {
            _numOfLoopNodes = loop.Length;
            _points = new List<double[]>(loop);
            _quads = new List<int[]>();
        }


        // Methods                                                                                                                  
        /// <summary>
        /// The patterns of a cost below the given one for a loop of the given points and turns, the cheapest first;
        /// onEdge tells the nodes of the loop on an edge of the face.
        /// </summary>
        public static List<QuadRegionPattern> GetPatterns(double[][] loop, int[] turns, bool[] onEdge, int maxCost)
        {
            List<QuadRegionPattern> patterns = new List<QuadRegionPattern>();
            if (Math.Abs(4 - turns.Sum(turn => 2 - turn)) >= maxCost) return patterns;
            int[] all = Enumerable.Range(0, loop.Length).ToArray();
            int[] lengths = GetSideLengths(turns);
            int count = lengths == null ? -1 : CountIrregularNodes(lengths);
            if (count >= 0 && count < maxCost)
            {
                List<int[]> sides = GetSides(all, turns);
                if (count < 2) Add(patterns, loop, onEdge, maxCost, pattern => pattern.Fill(sides, 0.5, 0.5));
                else
                {
                    HashSet<(int, int, int)> places = new HashSet<(int, int, int)>();
                    foreach (var first in PairShares)
                    {
                        foreach (var second in PairShares)
                        {
                            if (places.Add(GetPairPlace(lengths, first, second)))
                                Add(patterns, loop, onEdge, maxCost, pattern => pattern.Fill(sides, first, second));
                        }
                    }
                }
            }
            // Only a line across the loop can keep the irregular nodes off the edges better or take the turns at all
            if (patterns.Count == 0 || patterns.Min(pattern => pattern.Cost) > Math.Max(1, count))
            {
                int limit = patterns.Count == 0 ? maxCost : patterns.Min(pattern => pattern.Cost);
                foreach (var (line, _) in GetLines(loop, turns, limit, true))
                    Add(patterns, loop, onEdge, limit, pattern => pattern.FillBeside(all, turns, line));
                if (patterns.Count == 0)
                {
                    foreach (var (line, first) in GetLines(loop, turns, limit, false))
                        Add(patterns, loop, onEdge, limit, pattern => pattern.FillBesideTwo(all, turns, line, first, limit));
                }
            }
            return patterns.OrderBy(pattern => pattern.Cost).ToList();
        }
        private static void Add(List<QuadRegionPattern> patterns, double[][] loop, bool[] onEdge, int maxCost,
                                Action<QuadRegionPattern> fill)
        {
            QuadRegionPattern pattern = new QuadRegionPattern(loop);
            fill(pattern);
            if (pattern._quads.Count == 0) return;
            pattern.SetCost(onEdge);
            if (pattern._cost < maxCost) patterns.Add(pattern);
        }
        private void SetCost(bool[] onEdge)
        {
            int[] valences = new int[_points.Count];
            bool[] besideEdge = new bool[_points.Count];
            foreach (var quad in _quads)
            {
                bool touches = false;
                foreach (var node in quad)
                {
                    valences[node]++;
                    if (node < _numOfLoopNodes && onEdge[node]) touches = true;
                }
                if (!touches) continue;
                foreach (var node in quad) besideEdge[node] = true;
            }
            for (int n = _numOfLoopNodes; n < valences.Length; n++)
            {
                if (valences[n] != 4) _cost += besideEdge[n] ? EdgeCost : 1;
            }
        }
        /// <summary>
        /// The numbers of segments between the corners of a loop, from its first corner on; null when the loop has not
        /// three to five of them or turns by more than 2 anywhere.
        /// </summary>
        private static int[] GetSideLengths(int[] turns)
        {
            int numOfCorners = 0;
            foreach (var turn in turns)
            {
                if (turn < 1 || turn > 2) return null;
                if (turn == 1) numOfCorners++;
            }
            if (numOfCorners < 3 || numOfCorners > 5) return null;
            int[] lengths = new int[numOfCorners];
            int first = Array.IndexOf(turns, 1);
            int side = 0;
            for (int i = 1; i <= turns.Length; i++)
            {
                lengths[side]++;
                if (turns[(first + i) % turns.Length] == 1) side++;
            }
            return lengths;
        }
        private static List<int[]> GetSides(int[] nodes, int[] turns)
        {
            int n = nodes.Length;
            int first = Array.IndexOf(turns, 1);
            List<int[]> sides = new List<int[]>();
            List<int> side = new List<int> { nodes[first] };
            for (int i = 1; i <= n; i++)
            {
                int position = (first + i) % n;
                side.Add(nodes[position]);
                if (turns[position] != 1) continue;
                sides.Add(side.ToArray());
                side = new List<int> { nodes[position] };
            }
            return sides;
        }
        /// <summary>
        /// The number of irregular nodes the sides leave, 0, 1 or 2; -1 when they fit none of the patterns.
        /// </summary>
        private static int CountIrregularNodes(ReadOnlySpan<int> lengths)
        {
            int sum = 0;
            foreach (var length in lengths) sum += length;
            if (sum % 2 == 1) return -1;
            if (lengths.Length != 4) return HasSpokes(lengths) ? 1 : -1;
            if (lengths[0] == lengths[2] && lengths[1] == lengths[3]) return 0;
            for (int r = 0; r < 4; r++)
            {
                int c = lengths[(r + 2) % 4];
                int d = lengths[(r + 3) % 4];
                int p = lengths[r] - c;
                int q = lengths[(r + 1) % 4] - d;
                if (IsPairPlace(p, q, c, d, c - 1, d - 1)) return 2;
            }
            return -1;
        }
        private static bool HasSpokes(ReadOnlySpan<int> lengths)
        {
            for (int i = 0; i < lengths.Length; i++)
            {
                if (GetTwiceSpoke(lengths, i) < 2) return false;
            }
            return true;
        }
        /// <summary>
        /// Twice the segments of the line from the one irregular node to one of the three or five sides.
        /// </summary>
        private static int GetTwiceSpoke(ReadOnlySpan<int> lengths, int i)
        {
            if (lengths.Length == 3) return lengths[(i + 1) % 3] + lengths[(i + 2) % 3] - lengths[i];
            return lengths[i] + lengths[(i + 1) % 5] + lengths[(i + 4) % 5] - lengths[(i + 2) % 5] - lengths[(i + 3) % 5];
        }
        private static bool IsPairPlace(int p, int q, int c, int d, int t, int s)
        {
            return p >= 0 && q >= 0 && p + q > 0 && t >= 1 && t < c && s >= 1 && s < d &&
                   2 * t + p - q >= 2 && 2 * s + q - p >= 2;
        }
        /// <summary>
        /// The place of a pair of irregular nodes between four sides nearest to the given shares of the shorter sides: the
        /// side the pattern begins with and the two distances of the node of valence 5 from the longer ones.
        /// </summary>
        private static (int, int, int) GetPairPlace(int[] lengths, double firstShare, double secondShare)
        {
            (int, int, int) best = (-1, 0, 0);
            double bestOffset = double.MaxValue;
            for (int r = 0; r < 4; r++)
            {
                int c = lengths[(r + 2) % 4];
                int d = lengths[(r + 3) % 4];
                int p = lengths[r] - c;
                int q = lengths[(r + 1) % 4] - d;
                if (p < 0 || q < 0 || p + q == 0) continue;
                for (int t = 1; t < c; t++)
                {
                    for (int s = 1; s < d; s++)
                    {
                        if (!IsPairPlace(p, q, c, d, t, s)) continue;
                        double offset = Math.Abs((double)t / c - firstShare) + Math.Abs((double)s / d - secondShare);
                        if (offset >= bestOffset) continue;
                        bestOffset = offset;
                        best = (r, t, s);
                    }
                }
            }
            return best;
        }
        /// <summary>
        /// The lines across the loop with a pattern on both sides, or on one side only with a loop on the other one that
        /// needs one more line; the ones that leave the fewest irregular nodes, or can, and of segments nearest to the mean
        /// one of the loop come first. A line is its two ends, its number of segments and the turns the first part gets at
        /// the ends; First tells the side that has the pattern.
        /// </summary>
        private static IEnumerable<((int I, int J, int K, int X, int Y) Line, bool First)> GetLines(
            double[][] loop, int[] turns, int maxCost, bool both)
        {
            int n = loop.Length;
            int[] corners = Enumerable.Range(0, n).Where(i => turns[i] == 1).ToArray();
            int[] numOfCorners = new int[n + 1];
            int[] numOfReflexes = new int[n + 1];
            double size = 0;
            for (int i = 0; i < n; i++)
            {
                numOfCorners[i + 1] = numOfCorners[i] + (turns[i] == 1 ? 1 : 0);
                numOfReflexes[i + 1] = numOfReflexes[i] + (turns[i] > 2 ? 1 : 0);
                size += GetDistance(loop[i], loop[(i + 1) % n]) / n;
            }
            Span<int> lengths = stackalloc int[5];
            var lines = new List<(int Count, double Offset, (int, int, int, int, int) Line, bool First)>();
            for (int i = 0; i < n; i++)
            {
                if (turns[i] < 2) continue;
                for (int j = i + 2; j < n; j++)
                {
                    if (turns[j] < 2 || n - j + i < 2) continue;
                    double distance = GetDistance(loop[i], loop[j]);
                    int k = Math.Max(1, (int)(distance / size));
                    if ((j - i + k) % 2 == 1) k++;
                    double offset = Math.Abs(Math.Log(distance / (k * size))) + (both ? 0.1 * Math.Abs(2 * (j - i) - n) / n : 0);
                    int inside = numOfReflexes[j] - numOfReflexes[i + 1];
                    int outside = numOfReflexes[n] - numOfReflexes[j + 1] + numOfReflexes[i];
                    int cornersInside = numOfCorners[j] - numOfCorners[i + 1];
                    int cornersOutside = corners.Length - cornersInside;
                    for (int x = 1; x < turns[i]; x++)
                    {
                        for (int y = 1; y < turns[j]; y++)
                        {
                            int restX = turns[i] - x;
                            int restY = turns[j] - y;
                            int first = -1;
                            int second = -1;
                            int numOfSides = cornersInside + (x == 1 ? 1 : 0) + (y == 1 ? 1 : 0);
                            int numOfRestSides = cornersOutside + (restX == 1 ? 1 : 0) + (restY == 1 ? 1 : 0);
                            if (inside == 0 && numOfSides >= 3 && numOfSides <= 5)
                                first = CountIrregularNodes(GetPartLengths(corners, numOfCorners[i + 1], cornersInside, i, j - i,
                                                                           k, x, y, n, lengths));
                            if (both && first < 0) continue;
                            if (outside == 0 && numOfRestSides >= 3 && numOfRestSides <= 5)
                                second = CountIrregularNodes(GetPartLengths(corners, numOfCorners[j + 1], cornersOutside, j,
                                                                            n - j + i, k, restY, restX, n, lengths));
                            var line = (i, j, k, x, y);
                            if (both)
                            {
                                if (second >= 0 && first + second < maxCost) lines.Add((first + second, offset, line, true));
                                continue;
                            }
                            int firstLeast = Math.Abs(4 - numOfSides + inside);
                            int secondLeast = Math.Abs(4 - numOfRestSides + outside);
                            if (first >= 0 && first + secondLeast < maxCost)
                                lines.Add((first + secondLeast, offset, line, true));
                            if (second >= 0 && second + firstLeast < maxCost)
                                lines.Add((second + firstLeast, offset, line, false));
                        }
                    }
                }
            }
            return lines.OrderBy(line => line.Count).ThenBy(line => line.Offset).Take(both ? MaxNumOfLines : MaxNumOfFirstLines)
                        .Select(line => (line.Line, line.First));
        }
        /// <summary>
        /// The numbers of segments between the corners of the part of the loop from a node on, over the given number of
        /// segments and back along the line, whose turns are given at both ends; the corners between are the given number
        /// of corners of the loop from the first one on.
        /// </summary>
        private static ReadOnlySpan<int> GetPartLengths(int[] corners, int firstCorner, int numOfCorners, int start, int length,
                                                        int lineLength, int startTurn, int endTurn, int n, Span<int> lengths)
        {
            int count = 0;
            int firstPlace = -1;
            int lastPlace = 0;
            for (int c = -1; c <= numOfCorners; c++)
            {
                int place;
                if (c < 0)
                {
                    if (startTurn != 1) continue;
                    place = 0;
                }
                else if (c == numOfCorners)
                {
                    if (endTurn != 1) continue;
                    place = length;
                }
                else place = (corners[(firstCorner + c) % corners.Length] - start + n) % n;
                if (firstPlace < 0) firstPlace = place;
                else lengths[count++] = place - lastPlace;
                lastPlace = place;
            }
            lengths[count++] = firstPlace + length + lineLength - lastPlace;
            return lengths.Slice(0, count);
        }
        /// <summary>
        /// The turns of one part of the loop beside the line: from its first end to its second one and back along the line,
        /// or from the second to the first and back.
        /// </summary>
        private static int[] GetPartTurns(int[] turns, (int I, int J, int K, int X, int Y) line, bool first)
        {
            int n = turns.Length;
            int start = first ? line.I : line.J;
            int length = first ? line.J - line.I : n - line.J + line.I;
            int[] part = new int[length + line.K];
            for (int i = 0; i < part.Length; i++) part[i] = i <= length ? turns[(start + i) % n] : 2;
            part[0] = first ? line.X : turns[line.J] - line.Y;
            part[length] = first ? line.Y : turns[line.I] - line.X;
            return part;
        }
        private static double GetDistance(double[] a, double[] b)
        {
            double sum = 0;
            for (int d = 0; d < a.Length; d++) sum += (a[d] - b[d]) * (a[d] - b[d]);
            return Math.Sqrt(sum);
        }
        private void FillBeside(int[] nodes, int[] turns, (int I, int J, int K, int X, int Y) line)
        {
            int[][] parts = GetParts(nodes, line);
            Fill(GetSides(parts[0], GetPartTurns(turns, line, true)), 0.5, 0.5);
            Fill(GetSides(parts[1], GetPartTurns(turns, line, false)), 0.5, 0.5);
        }
        /// <summary>
        /// Fills the first part beside the line, or the second one, and the other part beside the best line across it; the
        /// pattern stays without quads when that has none.
        /// </summary>
        private void FillBesideTwo(int[] nodes, int[] turns, (int I, int J, int K, int X, int Y) line, bool first, int maxCost)
        {
            int[][] parts = GetParts(nodes, line);
            int[] rest = parts[first ? 1 : 0];
            int[] restTurns = GetPartTurns(turns, line, !first);
            double[][] restLoop = rest.Select(node => _points[node]).ToArray();
            foreach (var (restLine, _) in GetLines(restLoop, restTurns, maxCost, true).Take(1))
            {
                Fill(GetSides(parts[first ? 0 : 1], GetPartTurns(turns, line, first)), 0.5, 0.5);
                FillBeside(rest, restTurns, restLine);
            }
        }
        private int[][] GetParts(int[] nodes, (int I, int J, int K, int X, int Y) line)
        {
            int n = nodes.Length;
            int[] back = AddLine(nodes[line.J], nodes[line.I], line.K);
            IEnumerable<int> first = Enumerable.Range(line.I, line.J - line.I + 1).Select(i => nodes[i]);
            IEnumerable<int> second = Enumerable.Range(line.J, n - line.J + line.I + 1).Select(i => nodes[i % n]);
            int[] between = back.Skip(1).Take(line.K - 1).ToArray();
            return new int[][] { first.Concat(between).ToArray(), second.Concat(between.Reverse()).ToArray() };
        }
        private void Fill(List<int[]> sides, double firstShare, double secondShare)
        {
            if (sides.Count != 4)
            {
                AddStar(sides);
                return;
            }
            int[] lengths = sides.Select(side => side.Length - 1).ToArray();
            if (lengths[0] == lengths[2] && lengths[1] == lengths[3])
            {
                AddGrid(sides[0], sides[1], Reverse(sides[2]), Reverse(sides[3]));
                return;
            }
            var (r, t, s) = GetPairPlace(lengths, firstShare, secondShare);
            AddPair(sides[r], sides[(r + 1) % 4], Reverse(sides[(r + 2) % 4]), Reverse(sides[(r + 3) % 4]), t, s);
        }
        /// <summary>
        /// A grid between four sides, the first and third running the same way and the second and fourth from the first to
        /// the third.
        /// </summary>
        private void AddGrid(int[] bottom, int[] right, int[] top, int[] left)
        {
            int nu = bottom.Length - 1;
            int nv = right.Length - 1;
            int dimension = _points[0].Length;
            int[] below = bottom;
            for (int j = 1; j <= nv; j++)
            {
                int[] row = top;
                if (j < nv)
                {
                    row = new int[nu + 1];
                    row[0] = left[j];
                    row[nu] = right[j];
                    double v = (double)j / nv;
                    for (int i = 1; i < nu; i++)
                    {
                        double u = (double)i / nu;
                        double[] point = new double[dimension];
                        for (int d = 0; d < dimension; d++)
                            point[d] = (1 - v) * _points[bottom[i]][d] + v * _points[top[i]][d] +
                                       (1 - u) * _points[left[j]][d] + u * _points[right[j]][d] -
                                       (1 - v) * ((1 - u) * _points[bottom[0]][d] + u * _points[bottom[nu]][d]) -
                                       v * ((1 - u) * _points[top[0]][d] + u * _points[top[nu]][d]);
                        row[i] = AddPoint(point);
                    }
                }
                for (int i = 0; i < nu; i++) _quads.Add(new int[] { below[i], below[i + 1], row[i + 1], row[i] });
                below = row;
            }
        }
        /// <summary>
        /// One node joined to every side by a line, between three sides or five, and a grid at every corner.
        /// </summary>
        private void AddStar(List<int[]> sides)
        {
            int n = sides.Count;
            int[] sideLengths = sides.Select(side => side.Length - 1).ToArray();
            int[] lengths = Enumerable.Range(0, n).Select(i => GetTwiceSpoke(sideLengths, i) / 2).ToArray();
            int[] feet = new int[n];
            for (int i = 0; i < n; i++) feet[i] = sides[i][lengths[(i + n - 1) % n]];
            int centre = AddPoint(GetMean(feet));
            int[][] spokes = new int[n][];
            for (int i = 0; i < n; i++) spokes[i] = AddLine(centre, feet[i], lengths[i]);
            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                int[] bottom = GetRange(sides[i], lengths[(i + n - 1) % n], sides[i].Length - 1);
                AddGrid(bottom, GetRange(sides[next], 0, lengths[i]), spokes[next], Reverse(spokes[i]));
            }
        }
        /// <summary>
        /// A node of valence 5 and one of valence 3 beside the corner between the first two sides, the longer ones: a grid
        /// at each of the three other corners and three quads' worth of sides around the node of valence 3.
        /// </summary>
        private void AddPair(int[] bottom, int[] right, int[] top, int[] left, int t, int s)
        {
            int b = right.Length - 1;
            int c = top.Length - 1;
            int d = left.Length - 1;
            int bottomFoot = bottom[c - t];
            int rightFoot = right[b - d + s];
            int topFoot = top[c - t];
            int leftFoot = left[s];
            int node = AddPoint(GetMean(new int[] { bottomFoot, rightFoot, topFoot, leftFoot }));
            int[] toLeft = AddLine(leftFoot, node, c - t);
            int[] toTop = AddLine(node, topFoot, d - s);
            int[] toBottom = AddLine(bottomFoot, node, s);
            int[] toRight = AddLine(node, rightFoot, t);
            AddGrid(toLeft, toTop, GetRange(top, 0, c - t), GetRange(left, s, d));
            AddGrid(GetRange(bottom, 0, c - t), toBottom, toLeft, GetRange(left, 0, s));
            AddGrid(toRight, GetRange(right, b - d + s, b), GetRange(top, c - t, c), toTop);
            AddStar(new List<int[]> { GetRange(bottom, c - t, bottom.Length - 1), GetRange(right, 0, b - d + s),
                                      Reverse(toRight).Concat(Reverse(toBottom).Skip(1)).ToArray() });
        }
        private int AddPoint(double[] point)
        {
            _points.Add(point);
            return _points.Count - 1;
        }
        private int[] AddLine(int a, int b, int numOfSegments)
        {
            int[] line = new int[numOfSegments + 1];
            line[0] = a;
            line[numOfSegments] = b;
            for (int i = 1; i < numOfSegments; i++)
            {
                double share = (double)i / numOfSegments;
                line[i] = AddPoint(_points[a].Zip(_points[b], (first, second) => first + share * (second - first)).ToArray());
            }
            return line;
        }
        private double[] GetMean(int[] nodes)
        {
            double[] mean = new double[_points[0].Length];
            foreach (var node in nodes)
            {
                for (int d = 0; d < mean.Length; d++) mean[d] += _points[node][d] / nodes.Length;
            }
            return mean;
        }
        private static int[] GetRange(int[] nodes, int first, int last)
        {
            int[] range = new int[last - first + 1];
            Array.Copy(nodes, first, range, 0, range.Length);
            return range;
        }
        private static int[] Reverse(int[] nodes)
        {
            int[] reversed = (int[])nodes.Clone();
            Array.Reverse(reversed);
            return reversed;
        }
        /// <summary>
        /// Moves every new node, in turn and sweep after sweep, between the mean of its neighbours and the mean of the
        /// corners that would make each of its quads a parallelogram.
        /// </summary>
        public void Even()
        {
            int dimension = _points[0].Length;
            int numOfNew = _points.Count - _numOfLoopNodes;
            List<int[]>[] nodeCorners = new List<int[]>[numOfNew];
            for (int i = 0; i < numOfNew; i++) nodeCorners[i] = new List<int[]>();
            foreach (var quad in _quads)
            {
                for (int c = 0; c < 4; c++)
                {
                    if (quad[c] >= _numOfLoopNodes)
                        nodeCorners[quad[c] - _numOfLoopNodes].Add(new int[] { quad[(c + 1) % 4], quad[(c + 2) % 4],
                                                                               quad[(c + 3) % 4] });
                }
            }
            for (int sweep = 0; sweep < NumOfEvenSweeps; sweep++)
            {
                for (int i = 0; i < numOfNew; i++)
                {
                    double[] point = _points[_numOfLoopNodes + i];
                    for (int d = 0; d < dimension; d++)
                    {
                        double sum = 0;
                        foreach (var corner in nodeCorners[i])
                            sum += 0.65 * (_points[corner[0]][d] + _points[corner[2]][d]) - 0.3 * _points[corner[1]][d];
                        point[d] = sum / nodeCorners[i].Count;
                    }
                }
            }
        }
    }
}
