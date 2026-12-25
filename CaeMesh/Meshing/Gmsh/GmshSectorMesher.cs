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
    /// <summary>
    /// Meshes a plane surface that repeats itself (GmshFaceSymmetry) by its parts: the surface is cut into equal parts, one of
    /// them is meshed, by blocks around its hole or freely in a gmsh model of its own, and the others get copies of its mesh. The
    /// parts turned about the centre are cut between a node of the outer edges and one of the hole at the centre, where the
    /// straight line between the two stays farthest from the other edges; the cuts along mirror lines run between the nodes the
    /// edges have on these lines. The nodes on the edges stay, so they have to repeat as the surface does.
    /// </summary>
    internal class GmshSectorMesher
    {
        // Variables                                                                                                    
        private const double MaxNodeMissShare = 0.25;
        private const double MinCutClearance = 0.6;
        private const double WantedCutClearance = 2;
        private const double CutLengthWeight = 0.3;
        private const double SamePointShare = 1E-6;
        private const int NumOfSmoothingPasses = 3;
        private const int NumOfSmoothingSweeps = 10;
        private const double TargetCorner = 0.8;
        private const double MaxCornerAngle = 2 * Math.PI / 3;
        private const double MinKeptCorner = 0.6;
        private const int BreakWeight = 2;
        private static readonly int[] _addedCutElements = { 0, 1, 2, 3 };
        private readonly GmshFaceSymmetry _symmetry;
        private readonly double[][] _points;
        private readonly List<int[]> _loops;
        private readonly double[] _spacings;
        private readonly double _size;
        private int[][] _images;
        private List<double[]> _partPoints;
        private List<int> _partNodes;
        private Dictionary<int, int> _nodePartNode;
        private Dictionary<int, List<int>> _neighbours;
        private List<(int First, int Second)> _cuts;
        private (int Outer, int Inner) _turnedCut = (-1, -1);


        // Constructors                                                                                                 
        private GmshSectorMesher(GmshFaceSymmetry symmetry, double[][] points, List<int[]> loops)
        {
            _symmetry = symmetry;
            _points = points;
            _loops = loops.Select(loop => GetSignedArea(loop.Select(node => points[node]).ToArray()) < 0 ?
                                          loop.Reverse().ToArray() : loop).ToList();
            _spacings = new double[points.Length];
            foreach (int[] loop in _loops)
            {
                for (int k = 0; k < loop.Length; k++)
                    _spacings[loop[k]] = 0.5 * (GetDistance(points[loop[k]], points[loop[(k + 1) % loop.Length]]) +
                                                GetDistance(points[loop[k]], points[loop[(k + loop.Length - 1) % loop.Length]]));
            }
            _size = points.Max(point => Math.Sqrt(point[0] * point[0] + point[1] * point[1]));
        }


        // Methods                                                                                                      
        /// <summary>
        /// Lays the mesh of copies of one part on the surface when it is better than the one the surface has: when it has fewer
        /// irregular nodes, those on the elements at its edges counted twice more, no more triangles and a worst corner not below
        /// MinKeptCorner or the one before. A part with four sides and one hole gets a mesh of blocks around the hole. Any other
        /// part is meshed freely, with a few numbers of elements on its cuts, which decide much; not when onlyBlocks is set.
        /// setSizes gives the current gmsh model the element sizes and meshPart cleans the mesh gmsh lays on a surface.
        /// </summary>
        public static bool Mesh(GmshFaceSymmetry symmetry, Action setSizes, Action<int> meshPart, bool onlyBlocks)
        {
            int surfaceId = symmetry.SurfaceId;
            if (!GmshDetachedMesher.TryGetLoops(surfaceId, out IntPtr[] tags, out double[][] xyz, out List<int[]> loops))
                return false;
            double[] layoutRank = GmshBoundaryRows.GetLayoutRank(surfaceId);
            if (layoutRank == null) return false;
            double[] rank = { layoutRank[0], BreakWeight * layoutRank[1] + layoutRank[2], layoutRank[3] };
            GmshSectorMesher mesher = new GmshSectorMesher(symmetry, xyz.Select(symmetry.GetFramePoint).ToArray(), loops);
            int numOfNeeded = mesher.GetNumOfNeededIrregular();
            if (rank[0] == 0 && rank[1] <= numOfNeeded) return false;
            if (!mesher.FindImages()) return false;
            (double[][] Points, int[][] Elements)? best = mesher.GetBlockMesh();
            if (best != null) best = GetBetter(null, best, ref rank);
            if (best == null && !onlyBlocks)
            {
                foreach (int numOfAdded in _addedCutElements)
                {
                    best = GetBetter(best, mesher.GetFreeMesh(numOfAdded, setSizes, meshPart), ref rank);
                    if (rank[0] == 0 && rank[1] <= numOfNeeded) break;
                }
            }
            if (best == null) return false;
            double[][] points = best.Value.Points.Select((point, i) => i < xyz.Length ? xyz[i] : symmetry.GetSpacePoint(point))
                                                 .ToArray();
            GmshDetachedMesher.SetMesh(surfaceId, tags, points, best.Value.Elements);
            return true;
        }
        /// <summary>
        /// The second mesh, and its rank, when it is better than one of the given rank, otherwise the first one.
        /// </summary>
        private static (double[][] Points, int[][] Elements)? GetBetter((double[][] Points, int[][] Elements)? first,
                                                                        (double[][] Points, int[][] Elements)? second,
                                                                        ref double[] rank)
        {
            if (second == null) return first;
            int[][] elements = second.Value.Elements;
            GmshBoundaryRows.GetLayoutCounts(second.Value.Points, elements, out int broken, out int firstRow, out int irregular,
                                             out double corner);
            double[] other = { elements.Count(element => element.Length == 3), BreakWeight * (broken + firstRow) + irregular,
                               -Math.Round(corner, 6) };
            if (other[2] > Math.Max(rank[2], -MinKeptCorner) || other[0] > rank[0]) return first;
            if (other[0] == rank[0] && (other[1] > rank[1] || other[1] == rank[1] && other[2] >= rank[2])) return first;
            rank = other;
            return second;
        }
        /// <summary>
        /// The least number of irregular nodes a mesh of quads can have on the surface when every node of its edges lies in as many
        /// quads as its angle asks for: four a hole, and four less the corners for the outline.
        /// </summary>
        private int GetNumOfNeededIrregular()
        {
            int numOfNeeded = 4 * (2 - _loops.Count);
            int[] outline = _loops.OrderByDescending(loop => GetSignedArea(GetPoints(loop))).First();
            foreach (int[] loop in _loops)
            {
                for (int k = 0; k < loop.Length; k++)
                {
                    double[] node = _points[loop[k]];
                    double angle = GetPositive(GetAngle(node, _points[loop[(k + loop.Length - 1) % loop.Length]]) -
                                               GetAngle(node, _points[loop[(k + 1) % loop.Length]]));
                    if (loop != outline) angle = 2 * Math.PI - angle;
                    numOfNeeded -= 2 - Math.Max(1, (int)Math.Round(angle / (0.5 * Math.PI)));
                }
            }
            return Math.Abs(numOfNeeded);
        }
        /// <summary>
        /// The mesh of the parts, their regions meshed freely by gmsh; null when the part cannot be cut out.
        /// </summary>
        private (double[][] Points, int[][] Elements)? GetFreeMesh(int numOfAdded, Action setSizes, Action<int> meshPart)
        {
            if (!CutPart(numOfAdded, null) || !TryGetPartRegions(out List<List<int[]>> regions)) return null;
            List<int[]> partElements = new List<int[]>();
            foreach (List<int[]> region in regions)
            {
                // The nodes of a region first, in the order its loops meet them
                int[] nodes = region.SelectMany(loop => loop).ToArray();
                Dictionary<int, int> place = Enumerable.Range(0, nodes.Length).ToDictionary(i => nodes[i], i => i);
                double[][] rim = nodes.Select(node => _partPoints[node]).ToArray();
                List<int[]> rimLoops = region.Select(loop => loop.Select(node => place[node]).ToArray()).ToList();
                if (GmshDetachedMesher.HasCrossings(rim.SelectMany(point => point).ToArray(), rimLoops)) return null;
                GmshDetachedMesher.Generate(rim.Select(_symmetry.GetSpacePoint).ToArray(), rimLoops, setSizes, meshPart,
                                            out double[][] coor, out int[][] elements);
                // The inner nodes of the region follow those of the part
                int firstInner = _partPoints.Count;
                _partPoints.AddRange(coor.Skip(nodes.Length).Select(_symmetry.GetFramePoint));
                partElements.AddRange(elements.Select(element => element.Select(node =>
                    node < nodes.Length ? nodes[node] : firstInner + node - nodes.Length).ToArray()));
            }
            return CopyPart(partElements.ToArray());
        }
        /// <summary>
        /// Cuts out one part, the cuts divided into the given numbers of elements, or into those the elements at their ends ask
        /// for and as many more as numOfAdded says. False when the nodes of the edges leave no such cuts.
        /// </summary>
        private bool CutPart(int numOfAdded, int[] cutCounts)
        {
            _partPoints = new List<double[]>();
            _partNodes = new List<int>();
            _nodePartNode = new Dictionary<int, int>();
            _neighbours = new Dictionary<int, List<int>>();
            _cuts = new List<(int, int)>();
            return _symmetry.IsTurned ? CutTurnedPart(numOfAdded, cutCounts) : CutMirroredPart(numOfAdded, cutCounts);
        }
        /// <summary>
        /// The mesh of blocks around the hole of the part (QuadHoleFrame) when the part has one hole and four sides, two of them
        /// cuts across from each other, whose numbers of elements are then those of the best layout. Null otherwise.
        /// </summary>
        private (double[][] Points, int[][] Elements)? GetBlockMesh()
        {
            if (!CutPart(0, null) || !TryGetFrameSides(out int[][] sides, out int[] hole, out int[] sideCuts)) return null;
            QuadHoleFrame best = null;
            QuadHoleFrameLayout bestLayout = default;
            foreach (QuadHoleFrameLayout layout in QuadHoleFrame.GetLayouts(sides[0].Length - 1, sides[2].Length - 1, hole.Length,
                                                                            _symmetry.IsTurned)) TryLayout(layout);
            if (best == null) return null;
            // More rows where they make better elements
            bool improved = true;
            while (improved)
            {
                improved = false;
                QuadHoleFrameLayout last = bestLayout;
                improved |= TryLayout(last.WithRows(last.Above + 1, last.Below, last.Rows));
                improved |= TryLayout(last.WithRows(last.Above, last.Below + 1, last.Rows));
                improved |= TryLayout(last.WithRows(last.Above, last.Below, last.Rows + 1));
            }
            SetCuts(bestLayout);
            int[] nodes = sides.SelectMany(side => side.Take(side.Length - 1)).Concat(hole).ToArray();
            int firstInner = _partPoints.Count;
            _partPoints.AddRange(best.Points.Skip(nodes.Length));
            return CopyPart(best.Elements.Select(element => element.Select(node =>
                node < nodes.Length ? nodes[node] : firstInner + node - nodes.Length).ToArray()).ToArray());
            //
            bool SetCuts(QuadHoleFrameLayout layout)
            {
                int[] cutCounts = new int[2];
                cutCounts[sideCuts[1]] = layout.NumOfSecondSide;
                cutCounts[sideCuts[3]] = layout.NumOfFourthSide;
                return CutPart(0, cutCounts) && TryGetFrameSides(out sides, out hole, out sideCuts);
            }
            bool TryLayout(QuadHoleFrameLayout layout)
            {
                if (!SetCuts(layout)) return false;
                double[][][] sidePoints = sides.Select(side => side.Select(node => _partPoints[node]).ToArray()).ToArray();
                QuadHoleFrame frame = new QuadHoleFrame(sidePoints, hole.Select(node => _partPoints[node]).ToArray());
                frame.Lay(layout);
                if (frame.Score == double.MaxValue || best != null && !(frame.Score < best.Score)) return false;
                best = frame;
                bestLayout = layout;
                return true;
            }
        }
        /// <summary>
        /// The four sides of the part from corner to corner, the second and the fourth of them cuts, and its hole, all run
        /// counter-clockwise. False when the part has another shape.
        /// </summary>
        private bool TryGetFrameSides(out int[][] sides, out int[] hole, out int[] sideCuts)
        {
            sides = null;
            hole = null;
            sideCuts = null;
            if (_cuts.Count != 2 || !TryGetPartRegions(out List<List<int[]>> regions) || regions.Count != 1 ||
                regions[0].Count != 2) return false;
            int[][] loops = regions[0].Select(loop => GetSignedArea(loop.Select(node => _partPoints[node]).ToArray()) < 0 ?
                                                      loop.Reverse().ToArray() : loop).ToArray();
            int[] outline = loops[0];
            int count = outline.Length;
            double[] angles = Enumerable.Range(0, count).Select(k =>
            {
                double[] node = _partPoints[outline[k]];
                return GetPositive(GetAngle(node, _partPoints[outline[(k + count - 1) % count]]) -
                                   GetAngle(node, _partPoints[outline[(k + 1) % count]]));
            }).ToArray();
            List<int> corners = Enumerable.Range(0, count).Where(k => angles[k] < MaxCornerAngle).ToList();
            if (corners.Count != 4 || angles.Any(angle => angle > 2 * Math.PI - MaxCornerAngle)) return false;
            int[][] parts = Enumerable.Range(0, 4).Select(s =>
            {
                int length = s < 3 ? corners[s + 1] - corners[s] : count - corners[3] + corners[0];
                return Enumerable.Range(0, length + 1).Select(i => outline[(corners[s] + i) % count]).ToArray();
            }).ToArray();
            int[] cuts = parts.Select(part => _cuts.FindIndex(cut => part[0] == cut.First && part[part.Length - 1] == cut.Second ||
                                                                     part[0] == cut.Second && part[part.Length - 1] == cut.First))
                              .ToArray();
            int start = cuts[0] < 0 ? 0 : 1;
            sides = Enumerable.Range(0, 4).Select(s => parts[(s + start) % 4]).ToArray();
            sideCuts = Enumerable.Range(0, 4).Select(s => cuts[(s + start) % 4]).ToArray();
            hole = loops[1];
            return sideCuts[0] < 0 && sideCuts[1] >= 0 && sideCuts[2] < 0 && sideCuts[3] >= 0;
        }
        /// <summary>
        /// The image of every node for every repeat: the node nearest to where the repeat puts it, no farther than
        /// MaxNodeMissShare of the distance to the next nodes, with neighbours as the images of its neighbours.
        /// </summary>
        private bool FindImages()
        {
            HashSet<(int, int)> sides = new HashSet<(int, int)>();
            foreach (int[] loop in _loops)
            {
                for (int k = 0; k < loop.Length; k++)
                {
                    sides.Add((loop[k], loop[(k + 1) % loop.Length]));
                    sides.Add((loop[(k + 1) % loop.Length], loop[k]));
                }
            }
            _images = new int[_symmetry.NumberOfParts][];
            for (int r = 0; r < _images.Length; r++)
            {
                _images[r] = new int[_points.Length];
                for (int i = 0; i < _points.Length; i++)
                {
                    double[] point = _symmetry.Repeats[r].Apply(_points[i]);
                    int nearest = 0;
                    double least = double.MaxValue;
                    for (int j = 0; j < _points.Length; j++)
                    {
                        double distance = GetDistance(point, _points[j]);
                        if (distance >= least) continue;
                        least = distance;
                        nearest = j;
                    }
                    if (least > MaxNodeMissShare * Math.Min(_spacings[i], _spacings[nearest])) return false;
                    _images[r][i] = nearest;
                }
                if (_images[r].Distinct().Count() != _points.Length ||
                    sides.Any(side => !sides.Contains((_images[r][side.Item1], _images[r][side.Item2]))))
                    return false;
            }
            return true;
        }
        private int AddPartNode(int node)
        {
            if (_nodePartNode.TryGetValue(node, out int partNode)) return partNode;
            _nodePartNode.Add(node, _partPoints.Count);
            _partPoints.Add(_points[node]);
            _partNodes.Add(node);
            return _partPoints.Count - 1;
        }
        private void AddPartSide(int first, int second)
        {
            if (!_neighbours.ContainsKey(first)) _neighbours.Add(first, new List<int>());
            if (!_neighbours.ContainsKey(second)) _neighbours.Add(second, new List<int>());
            _neighbours[first].Add(second);
            _neighbours[second].Add(first);
        }
        /// <summary>
        /// Adds a straight line of elements between two nodes of the part, whose lengths go from the one at the first node to
        /// the one at the second.
        /// </summary>
        private void AddCut(int first, int second, double firstSpacing, double secondSpacing, int numOfElements,
                            Func<double[], double[]> place)
        {
            int previous = first;
            double ratio = numOfElements > 1 ? Math.Pow(secondSpacing / firstSpacing, 1.0 / (numOfElements - 1)) : 1;
            double[] shares = new double[numOfElements + 1];
            for (int i = 1; i <= numOfElements; i++) shares[i] = shares[i - 1] + Math.Pow(ratio, i - 1);
            for (int i = 1; i <= numOfElements; i++)
            {
                int node = second;
                if (i < numOfElements)
                {
                    double share = shares[i] / shares[numOfElements];
                    node = _partPoints.Count;
                    _partPoints.Add(place(Enumerable.Range(0, 2).Select(c => _partPoints[first][c] + share *
                                          (_partPoints[second][c] - _partPoints[first][c])).ToArray()));
                    _partNodes.Add(-1);
                }
                AddPartSide(previous, node);
                previous = node;
            }
        }
        private static double GetCutCount(double length, double firstSpacing, double secondSpacing)
        {
            return length / Math.Sqrt(firstSpacing * secondSpacing);
        }
        /// <summary>
        /// The part between a cut from the outer edges to the hole at the centre and the same cut turned by one part.
        /// </summary>
        private bool CutTurnedPart(int numOfAdded, int[] cutCounts)
        {
            int numOfParts = _symmetry.NumberOfParts;
            int outer = Enumerable.Range(0, _loops.Count).OrderByDescending(l => GetSignedArea(GetPoints(_loops[l]))).First();
            int inner = Enumerable.Range(0, _loops.Count)
                                  .FirstOrDefault(l => l != outer && IsInside(GetPoints(_loops[l]), new double[2]), -1);
            if (inner < 0 || _loops[outer].Length % numOfParts != 0 || _loops[inner].Length % numOfParts != 0) return false;
            int numOfOuter = _loops[outer].Length / numOfParts;
            int numOfInner = _loops[inner].Length / numOfParts;
            if (Enumerable.Range(0, numOfOuter).Any(k => _images[1][_loops[outer][k]] != _loops[outer][k + numOfOuter]) ||
                Enumerable.Range(0, _loops[inner].Length).Any(k => _images[1][_loops[inner][k]] !=
                                                                   _loops[inner][(k + numOfInner) % _loops[inner].Length]))
                return false;
            // The best place of the cut
            double shortest = _loops[outer].Take(numOfOuter).Min(a => _loops[inner].Min(b => GetDistance(_points[a], _points[b])));
            double best = 0;
            (int bestOuter, int bestInner) = _turnedCut;
            for (int i = 0; i < numOfOuter && _turnedCut.Outer < 0; i++)
            {
                for (int j = 0; j < _loops[inner].Length; j++)
                {
                    double value = GetCutValue(outer, i, inner, j, shortest);
                    if (!(value > best + 1E-9)) continue;
                    best = value;
                    bestOuter = i;
                    bestInner = j;
                }
            }
            if (bestOuter < 0) return false;
            _turnedCut = (bestOuter, bestInner);
            for (int k = 0; k < numOfOuter; k++)
                AddPartSide(AddPartNode(_loops[outer][(bestOuter + k) % _loops[outer].Length]),
                            AddPartNode(_loops[outer][(bestOuter + k + 1) % _loops[outer].Length]));
            for (int k = 0; k < numOfInner; k++)
                AddPartSide(AddPartNode(_loops[inner][(bestInner + k) % _loops[inner].Length]),
                            AddPartNode(_loops[inner][(bestInner + k + 1) % _loops[inner].Length]));
            int start = _loops[outer][bestOuter];
            int end = _loops[inner][bestInner];
            int numOfElements = Math.Max(1, (int)Math.Round(GetCutCount(GetDistance(_points[start], _points[end]),
                                                                        _spacings[start], _spacings[end])));
            numOfElements = cutCounts != null ? cutCounts[0] : Math.Max(1, numOfElements + numOfAdded);
            int firstOfCut = _partPoints.Count;
            AddCut(_nodePartNode[start], _nodePartNode[end], _spacings[start], _spacings[end], numOfElements, point => point);
            int firstOfImage = _partPoints.Count;
            for (int i = firstOfCut; i < firstOfImage; i++)
            {
                _partPoints.Add(_symmetry.Repeats[1].Apply(_partPoints[i]));
                _partNodes.Add(-1);
            }
            int imageStart = _nodePartNode[_images[1][start]];
            int imageEnd = _nodePartNode[_images[1][end]];
            int previous = imageStart;
            for (int i = firstOfImage; i < _partPoints.Count; i++)
            {
                AddPartSide(previous, i);
                previous = i;
            }
            AddPartSide(previous, imageEnd);
            _cuts.Add((_nodePartNode[start], _nodePartNode[end]));
            _cuts.Add((imageStart, imageEnd));
            // The holes of the part
            double[][] rim = GetRim(_nodePartNode[start]).Select(node => _partPoints[node]).ToArray();
            int numOfHoles = 0;
            for (int l = 0; l < _loops.Count; l++)
            {
                if (l == outer || l == inner || !IsInside(rim, GetMean(GetPoints(_loops[l])))) continue;
                numOfHoles++;
                AddLoop(_loops[l]);
            }
            return numOfHoles * numOfParts == _loops.Count - 2;
        }
        private void AddLoop(int[] loop)
        {
            for (int k = 0; k < loop.Length; k++)
                AddPartSide(AddPartNode(loop[k]), AddPartNode(loop[(k + 1) % loop.Length]));
        }
        private int[] GetRim(int start)
        {
            List<int> rim = new List<int> { start };
            HashSet<int> visited = new HashSet<int> { start };
            int next = _neighbours[start][0];
            while (visited.Add(next))
            {
                rim.Add(next);
                next = _neighbours[next].FirstOrDefault(node => !visited.Contains(node), start);
            }
            return rim.ToArray();
        }
        /// <summary>
        /// How good a cut is: its distance from the other edges, in elements, and the angles it makes with the edges at its ends;
        /// less for a cut longer than the shortest one. 0 when it does not fit.
        /// </summary>
        private double GetCutValue(int outer, int i, int inner, int j, double shortest)
        {
            int a = _loops[outer][i];
            int b = _loops[inner][j];
            double length = GetDistance(_points[a], _points[b]);
            if (length > 3 * shortest) return 0;
            double value = Math.Min(GetEndAngleShare(_loops[outer], i, _points[b], false),
                                    GetEndAngleShare(_loops[inner], j, _points[a], true));
            if (!(value > 0.4)) return 0;
            foreach (int[] loop in _loops)
            {
                for (int k = 0; k < loop.Length; k++)
                {
                    int c = loop[k];
                    if (c == a || c == b) continue;
                    double clearance = GetSegmentDistance(_points[c], _points[a], _points[b]) / _spacings[c];
                    bool isNextToEnd = loop == _loops[outer] && GetGap(k, i, loop.Length) <= 2 ||
                                       loop == _loops[inner] && GetGap(k, j, loop.Length) <= 2;
                    if (isNextToEnd) continue;
                    if (clearance < MinCutClearance) return 0;
                    value = Math.Min(value, clearance / WantedCutClearance);
                    if (value <= 0) return 0;
                }
            }
            if (Crosses(a, b)) return 0;
            return value / (1 + CutLengthWeight * (length / shortest - 1));
        }
        private static int GetGap(int a, int b, int length)
        {
            int gap = Math.Abs(a - b);
            return Math.Min(gap, length - gap);
        }
        private bool Crosses(int a, int b)
        {
            foreach (int[] loop in _loops)
            {
                for (int k = 0; k < loop.Length; k++)
                {
                    int c = loop[k];
                    int d = loop[(k + 1) % loop.Length];
                    if (c == a || c == b || d == a || d == b) continue;
                    if (GetTurn(_points[a], _points[b], _points[c]) * GetTurn(_points[a], _points[b], _points[d]) <= 0 &&
                        GetTurn(_points[c], _points[d], _points[a]) * GetTurn(_points[c], _points[d], _points[b]) <= 0) return true;
                }
            }
            return false;
        }
        /// <summary>
        /// The smaller of the two angles a cut to the point makes with the sides at the node of the loop, inside the surface, as
        /// a share of a right angle and 1 at most; 0 when the cut leaves the surface.
        /// </summary>
        private double GetEndAngleShare(int[] loop, int k, double[] point, bool isHole)
        {
            double[] node = _points[loop[k]];
            double[] next = _points[loop[(k + 1) % loop.Length]];
            double[] previous = _points[loop[(k + loop.Length - 1) % loop.Length]];
            double start = GetAngle(node, isHole ? previous : next);
            double whole = GetPositive(GetAngle(node, isHole ? next : previous) - start);
            double cut = GetPositive(GetAngle(node, point) - start);
            if (cut >= whole) return 0;
            return Math.Min(1, Math.Min(cut, whole - cut) / (0.5 * Math.PI));
        }
        /// <summary>
        /// The part between the two mirror lines, cut along them between the nodes on them.
        /// </summary>
        private bool CutMirroredPart(int numOfAdded, int[] cutCounts)
        {
            GmshFaceRepeat[] mirrors = _symmetry.Repeats.Where(repeat => repeat.IsMirrored).ToArray();
            int[] mirrorPlaces = Enumerable.Range(0, _symmetry.NumberOfParts).Where(r => _symmetry.Repeats[r].IsMirrored).ToArray();
            // Along the lines, the second one a quarter turn on from the first; the part lies on the positive side of both
            double[][] directions = mirrors.Select(mirror => new[] { Math.Cos(0.5 * mirror.Angle), Math.Sin(0.5 * mirror.Angle) })
                                           .ToArray();
            int GetSide(int node)
            {
                int side = 1;
                for (int m = 0; m < mirrors.Length; m++)
                {
                    if (_images[mirrorPlaces[m]][node] == node)
                    {
                        side = Math.Min(side, 0);
                        continue;
                    }
                    double across = directions[m][0] * _points[node][1] - directions[m][1] * _points[node][0];
                    if (m == 0 ? across < 0 : across > 0) return -1;
                }
                return side;
            }
            int[] sides = Enumerable.Range(0, _points.Length).Select(GetSide).ToArray();
            foreach (int[] loop in _loops)
            {
                for (int k = 0; k < loop.Length; k++)
                {
                    int a = loop[k];
                    int b = loop[(k + 1) % loop.Length];
                    if (sides[a] * sides[b] < 0 || sides[a] == 0 && sides[b] == 0) return false;
                    if (sides[a] + sides[b] > 0) AddPartSide(AddPartNode(a), AddPartNode(b));
                }
            }
            // The cuts between the nodes on the lines, from the centre on when it lies inside
            bool isCentreInside = _loops.Count(loop => IsInside(GetPoints(loop), new double[2])) % 2 == 1;
            int centre = -1;
            List<(int First, int Second, double[] Direction)> cuts = new List<(int, int, double[])>();
            for (int m = 0; m < mirrors.Length; m++)
            {
                List<(int Node, double Place)> places = new List<(int, double)>();
                foreach (int node in Enumerable.Range(0, _points.Length).Where(node => sides[node] == 0 &&
                                                                                      _images[mirrorPlaces[m]][node] == node))
                    places.Add((AddPartNode(node), directions[m][0] * _points[node][0] + directions[m][1] * _points[node][1]));
                if (isCentreInside)
                {
                    if (centre < 0)
                    {
                        centre = _partPoints.Count;
                        _partPoints.Add(new double[2]);
                        _partNodes.Add(-1);
                    }
                    places.Add((centre, 0));
                }
                places = places.OrderBy(place => place.Place).ToList();
                for (int k = 0; k + 1 < places.Count; k++)
                {
                    double middle = 0.5 * (places[k].Place + places[k + 1].Place);
                    double[] point = { middle * directions[m][0], middle * directions[m][1] };
                    if (_loops.Count(loop => IsInside(GetPoints(loop), point)) % 2 == 1)
                        cuts.Add((places[k].Node, places[k + 1].Node, directions[m]));
                }
            }
            double meanSpacing = _spacings.Average();
            double GetSpacing(int partNode)
            {
                return _partNodes[partNode] >= 0 ? _spacings[_partNodes[partNode]] : meanSpacing;
            }
            double[] wantedCounts = cuts.Select(cut => GetCutCount(GetDistance(_partPoints[cut.First], _partPoints[cut.Second]),
                                                                GetSpacing(cut.First), GetSpacing(cut.Second))).ToArray();
            int[] counts = wantedCounts.Select(count => Math.Max(1, (int)Math.Round(count) + numOfAdded)).ToArray();
            // Every region of the part has an even number of elements around it, which its longest cut evens out
            Dictionary<int, int> partRoot = GetRoots(cuts.Select(cut => (cut.First, cut.Second)));
            foreach (var group in Enumerable.Range(0, cuts.Count).GroupBy(i => partRoot[cuts[i].First]))
            {
                int numOfSides = _neighbours.Where(entry => partRoot[entry.Key] == group.Key).Sum(entry => entry.Value.Count) / 2;
                if ((numOfSides + group.Sum(i => counts[i])) % 2 == 0) continue;
                int longest = group.OrderByDescending(i => wantedCounts[i]).First();
                counts[longest] += wantedCounts[longest] >= counts[longest] || counts[longest] == 1 ? 1 : -1;
            }
            if (cutCounts != null) counts = cutCounts;
            for (int i = 0; i < cuts.Count; i++)
            {
                _cuts.Add((cuts[i].First, cuts[i].Second));
                double[] direction = cuts[i].Direction;
                AddCut(cuts[i].First, cuts[i].Second, GetSpacing(cuts[i].First), GetSpacing(cuts[i].Second), counts[i], point =>
                {
                    double along = point[0] * direction[0] + point[1] * direction[1];
                    return new[] { along * direction[0], along * direction[1] };
                });
            }
            return true;
        }
        /// <summary>
        /// One node for all the nodes the sides of the part and the given lines join, holes joined with the outline around them.
        /// </summary>
        private Dictionary<int, int> GetRoots(IEnumerable<(int First, int Second)> lines)
        {
            Dictionary<int, List<int>> links = _neighbours.ToDictionary(entry => entry.Key, entry => entry.Value.ToList());
            foreach (var line in lines)
            {
                foreach ((int a, int b) in new[] { line, (line.Second, line.First) })
                {
                    if (!links.ContainsKey(a)) links.Add(a, new List<int>());
                    links[a].Add(b);
                }
            }
            Dictionary<int, int> roots = new Dictionary<int, int>();
            foreach (int start in links.Keys)
            {
                if (roots.ContainsKey(start)) continue;
                Queue<int> queue = new Queue<int>(new[] { start });
                roots.Add(start, start);
                while (queue.Count > 0)
                {
                    foreach (int next in links[queue.Dequeue()].Where(next => !roots.ContainsKey(next)))
                    {
                        roots.Add(next, start);
                        queue.Enqueue(next);
                    }
                }
            }
            return roots;
        }
        /// <summary>
        /// The outlines of the part, each with the holes in it.
        /// </summary>
        private bool TryGetPartRegions(out List<List<int[]>> regions)
        {
            regions = null;
            if (_neighbours.Count == 0 || _neighbours.Values.Any(nodes => nodes.Count != 2)) return false;
            List<int[]> loops = new List<int[]>();
            HashSet<int> visited = new HashSet<int>();
            foreach (int start in _neighbours.Keys)
            {
                if (visited.Contains(start)) continue;
                loops.Add(GetRim(start));
                visited.UnionWith(loops[loops.Count - 1]);
            }
            double[][][] outlines = loops.Select(loop => loop.Select(node => _partPoints[node]).ToArray()).ToArray();
            int[] depths = outlines.Select((outline, l) =>
                outlines.Where((other, o) => o != l && IsInside(other, outline[0])).Count()).ToArray();
            List<List<int[]>> found = new List<List<int[]>>();
            for (int l = 0; l < loops.Count; l++)
            {
                if (depths[l] % 2 != 0) continue;
                found.Add(new List<int[]> { loops[l] });
                for (int h = 0; h < loops.Count; h++)
                    if (depths[h] == depths[l] + 1 && IsInside(outlines[l], outlines[h][0])) found[found.Count - 1].Add(loops[h]);
                if (found[found.Count - 1].Sum(loop => loop.Length) % 2 != 0) return false;
            }
            regions = found;
            return true;
        }
        /// <summary>
        /// The mesh of all the parts: the elements of the first one and their images. The nodes on the cuts are found again by their
        /// places, those on the edges by their images.
        /// </summary>
        private (double[][] Points, int[][] Elements)? CopyPart(int[][] partElements)
        {
            List<double[]> points = _points.Select(point => (double[])point.Clone()).ToList();
            int[][] partNodes = new int[_symmetry.NumberOfParts][];
            List<int[]> elements = new List<int[]>();
            HashSet<int> cutNodes = new HashSet<int>(_neighbours.Keys.Where(node => _partNodes[node] < 0));
            List<(double[] Point, int Node)> placedCutNodes = new List<(double[], int)>();
            for (int r = 0; r < _symmetry.NumberOfParts; r++)
            {
                GmshFaceRepeat repeat = _symmetry.Repeats[r];
                int[] nodes = new int[_partPoints.Count];
                for (int i = 0; i < nodes.Length; i++)
                {
                    if (i < _partNodes.Count && _partNodes[i] >= 0)
                    {
                        nodes[i] = _images[r][_partNodes[i]];
                        continue;
                    }
                    double[] point = repeat.Apply(_partPoints[i]);
                    int known = -1;
                    if (cutNodes.Contains(i))
                    {
                        known = placedCutNodes.FindIndex(entry => GetDistance(entry.Point, point) < SamePointShare * _size);
                        if (known >= 0) nodes[i] = placedCutNodes[known].Node;
                        else placedCutNodes.Add((point, points.Count));
                    }
                    if (known >= 0) continue;
                    nodes[i] = points.Count;
                    points.Add(point);
                }
                partNodes[r] = nodes;
                foreach (int[] element in partElements)
                    elements.Add((repeat.IsMirrored ? element.Reverse() : element).Select(node => nodes[node]).ToArray());
            }
            double[][] finished = points.ToArray();
            int[][] finishedElements = elements.ToArray();
            SmoothParts(finished, finishedElements, partNodes);
            return (finished, finishedElements);
        }
        /// <summary>
        /// Smooths the joined parts with the nodes on their cuts free, and puts every inner node to the mean of the places its
        /// images have in their parts, so that the parts stay equal. A pass that lowers the worst corner is taken back.
        /// </summary>
        private void SmoothParts(double[][] points, int[][] elements, int[][] partNodes)
        {
            int[] freeNodes = Enumerable.Range(_points.Length, points.Length - _points.Length).ToArray();
            double worst = QuadSmoothing.GetMinScaledJacobian(points, elements, 1);
            for (int pass = 0; pass < NumOfSmoothingPasses; pass++)
            {
                double[][] smoothed = points.Select(point => (double[])point.Clone()).ToArray();
                QuadSmoothing.SmoothRegion(smoothed, elements, freeNodes, 1, NumOfSmoothingSweeps, TargetCorner);
                double[][] means = Enumerable.Range(0, _partPoints.Count).Select(i =>
                {
                    double[] mean = new double[2];
                    for (int r = 0; r < partNodes.Length; r++)
                    {
                        double[] point = _symmetry.Repeats[r].ApplyInverse(smoothed[partNodes[r][i]]);
                        for (int c = 0; c < 2; c++) mean[c] += point[c] / partNodes.Length;
                    }
                    return mean;
                }).ToArray();
                for (int r = 0; r < partNodes.Length; r++)
                    for (int i = 0; i < means.Length; i++)
                        if (partNodes[r][i] >= _points.Length) smoothed[partNodes[r][i]] = _symmetry.Repeats[r].Apply(means[i]);
                double corner = QuadSmoothing.GetMinScaledJacobian(smoothed, elements, 1);
                if (corner < worst) return;
                worst = corner;
                for (int i = _points.Length; i < points.Length; i++) points[i] = smoothed[i];
            }
        }
        private double[][] GetPoints(int[] loop)
        {
            return loop.Select(node => _points[node]).ToArray();
        }
        private static double[] GetMean(double[][] points)
        {
            return new[] { points.Average(point => point[0]), points.Average(point => point[1]) };
        }
        private static double GetSignedArea(double[][] points)
        {
            double area = 0;
            for (int i = 0; i < points.Length; i++)
            {
                double[] next = points[(i + 1) % points.Length];
                area += 0.5 * (points[i][0] * next[1] - next[0] * points[i][1]);
            }
            return area;
        }
        private static bool IsInside(double[][] polygon, double[] point)
        {
            bool inside = false;
            for (int i = 0; i < polygon.Length; i++)
            {
                double[] a = polygon[i];
                double[] b = polygon[(i + 1) % polygon.Length];
                if (a[1] > point[1] != b[1] > point[1] &&
                    point[0] < a[0] + (point[1] - a[1]) / (b[1] - a[1]) * (b[0] - a[0])) inside = !inside;
            }
            return inside;
        }
        private static double GetTurn(double[] a, double[] b, double[] c)
        {
            return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
        }
        private static double GetAngle(double[] from, double[] to)
        {
            return Math.Atan2(to[1] - from[1], to[0] - from[0]);
        }
        private static double GetPositive(double angle)
        {
            return angle < 0 ? angle + 2 * Math.PI : angle;
        }
        private static double GetSegmentDistance(double[] point, double[] a, double[] b)
        {
            double x = b[0] - a[0];
            double y = b[1] - a[1];
            double share = Math.Max(0, Math.Min(1, ((point[0] - a[0]) * x + (point[1] - a[1]) * y) / (x * x + y * y)));
            return GetDistance(point, new[] { a[0] + share * x, a[1] + share * y });
        }
        private static double GetDistance(double[] a, double[] b)
        {
            return Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
        }
    }
}
