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
    /// The region cleanup: neighbouring irregular nodes of opposite valences, which the single operations of the cleanup
    /// cannot bring together, are taken out by meshing a region around them again. A region is grown until it is a disc of
    /// quads whose rim asks for one or two quads inside at every node, so that every node of the rim ends regular, and is
    /// filled with one of the patterns of QuadRegionPattern. The rim stays, and with it the nodes on the edges of the face.
    /// An irregular node in a quad at an edge of the face, and a node of an edge in a wrong number of quads, cost
    /// QuadRegionPattern.EdgeCost times an irregular node further inside, so that the regions also move the irregular nodes
    /// off the edges. A region is meshed again only when that lowers its cost and keeps its corners, its shapes and
    /// about its number of elements. No region reaches across a line the face is its own mirror image across while one
    /// half of the mesh and its image close along it.
    /// </summary>
    public partial class QuadCleanup
    {
        // Variables                                                                                                                
        private const int MaxNumOfRegionPasses = 8;
        private const int MaxNumOfRegionElements = 160;
        private const int MaxNumOfNearNodes = 5;
        private const int MaxNumOfNodeRings = 4;
        private const int MaxNumOfWidenedRegions = 3;
        private const int MaxNumOfPatternTrials = 6;
        private const int NumOfRegionSweeps = 4;
        private const double RegionCornerShare = 0.9;
        private const double MaxRegionMeanDrop = 0.02;
        private const double MaxElementGrowth = 1.3;
        private const double MinElementShare = 0.75;
        private const double MaxNumOfAddedElements = 4;
        private const double MaxNumOfTakenElements = 6;
        private const double RegionShapeFloor = 0.45;
        private const double SureCornerMargin = 0.1;
        private const double MirrorLineShare = 0.25;
        private readonly HashSet<long> _failedRegions = new HashSet<long>();
        private int _numOfCleanedRegions;
        // The elements of the mesh before the regions every element stands for
        private readonly Dictionary<int, double> _elementShares = new Dictionary<int, double>();
        private int[] _regionStamps = new int[0];
        private int _regionStamp;
        private List<int> _laidNodes;
        private int[] _nextNodes = new int[0];
        // The lines across which the face is its own mirror image
        private List<double[]> _mirrorLines = new List<double[]>();


        // Methods                                                                                                                  
        private void CleanRegions()
        {
            _mirrorLines = _mirrorLines.Where(HasMirroredCrossing).ToList();
            for (int pass = 0; pass < MaxNumOfRegionPasses; pass++)
            {
                List<int> nodes = new List<int>();
                for (int node = 0; node < _numOfUsedNodes; node++)
                {
                    if (GetNodeCost(node) > 0) nodes.Add(node);
                }
                bool changed = false;
                foreach (var node in nodes.OrderByDescending(node => GetNodeCost(node)).ToArray())
                {
                    if (GetNodeCost(node) > 0 && TryCleanRegions(node)) changed = true;
                }
                if (!changed) break;
            }
        }
        private int GetNodeCost(int node)
        {
            if (_nodeElements[node].Count == 0 || GetIrregularity(node, GetValence(node)) == 0) return 0;
            if (_boundary[node]) return _hasSureCorner[node] ? QuadRegionPattern.EdgeCost : 1;
            foreach (var id in _nodeElements[node])
            {
                foreach (var other in _elements[id])
                {
                    if (_boundary[other]) return QuadRegionPattern.EdgeCost;
                }
            }
            return 1;
        }
        private bool TryCleanRegions(int node)
        {
            foreach (var region in GetRegions(node))
            {
                if (!_failedRegions.Add(GetRegionKey(region))) continue;
                int numOfElements = region.Count;
                List<int> rim;
                int[] turns;
                if (!GrowRegion(region, out rim, out turns)) continue;
                if (region.Count > numOfElements && _failedRegions.Contains(GetRegionKey(region))) continue;
                if (!_mirrorLines.Any(line => IsAcross(line, region)) && TryMeshRegion(region, rim, turns)) return true;
                _failedRegions.Add(GetRegionKey(region));
            }
            return false;
        }
        /// <summary>
        /// Whether one half of the mesh and its mirror image close along the line, as every element across it has as many
        /// nodes on one of its sides as on the other (GmshBoundaryRows.MakeSymmetric).
        /// </summary>
        private bool HasMirroredCrossing(double[] line)
        {
            bool[] closed = { true, true };
            for (int id = 0; id < _elements.Count; id++)
            {
                if (_elements[id] == null || !IsAcross(line, new List<int> { id })) continue;
                int[] sides = _elements[id].Select(node => GetMirrorSide(line, node)).ToArray();
                for (int s = 0; s < 2; s++)
                {
                    int side = 2 * s - 1;
                    int numOfRuns = Enumerable.Range(0, sides.Length)
                                              .Count(c => sides[c] != -side && sides[(c + 1) % sides.Length] == -side);
                    if (numOfRuns != 1 || sides.Sum(other => other == side ? 2 : other == 0 ? 1 : 0) != sides.Length)
                        closed[s] = false;
                }
            }
            return closed[0] || closed[1];
        }
        private bool IsAcross(double[] line, List<int> region)
        {
            bool left = false;
            bool right = false;
            foreach (var id in region)
            {
                foreach (var node in _elements[id])
                {
                    int side = GetMirrorSide(line, node);
                    left |= side < 0;
                    right |= side > 0;
                }
                if (left && right) return true;
            }
            return false;
        }
        private int GetMirrorSide(double[] line, int node)
        {
            double distance = line[0] * _points[node][0] + line[1] * _points[node][1] + line[2];
            foreach (var id in _nodeElements[node])
            {
                int[] nodes = _elements[id];
                int c = IndexOf(nodes, node);
                if (Math.Abs(distance) < MirrorLineShare * GetDistance(node, nodes[(c + 1) % nodes.Length]) &&
                    Math.Abs(distance) < MirrorLineShare * GetDistance(node, nodes[(c + nodes.Length - 1) % nodes.Length])) continue;
                return Math.Sign(distance);
            }
            return 0;
        }
        private double GetDistance(int a, int b)
        {
            double dx = _points[b][0] - _points[a][0];
            double dy = _points[b][1] - _points[a][1];
            return Math.Sqrt(dx * dx + dy * dy);
        }
        private static long GetRegionKey(List<int> region)
        {
            long key = region.Count;
            foreach (var id in region) key += Mix(id);
            return key;
        }
        private static long Mix(long value)
        {
            ulong mixed = (ulong)(value + 1) * 0x9E3779B97F4A7C15;
            mixed = (mixed ^ (mixed >> 30)) * 0xBF58476D1CE4E5B9;
            mixed = (mixed ^ (mixed >> 27)) * 0x94D049BB133111EB;
            return (long)(mixed ^ (mixed >> 31));
        }
        /// <summary>
        /// The regions tried around an irregular node: its elements; those along the ways to the nearest other irregular
        /// nodes, one more of them at a time, and the same with one more ring; and around a node that costs more than one
        /// inside the rings around it, as it only has to move inwards.
        /// </summary>
        private IEnumerable<List<int>> GetRegions(int node)
        {
            List<int> region = new List<int>(_nodeElements[node]);
            List<int> rings = region;
            yield return new List<int>(region);
            bool movesInwards = GetNodeCost(node) > 1;
            int step = 0;
            foreach (var way in GetWaysToIrregularNodes(node))
            {
                if (movesInwards && step < MaxNumOfNodeRings && rings.Count <= MaxNumOfRegionElements)
                {
                    rings = AddRing(rings);
                    if (rings.Count <= MaxNumOfRegionElements) yield return new List<int>(rings);
                }
                region = AddElements(region, way);
                if (region.Count > MaxNumOfRegionElements) yield break;
                yield return new List<int>(region);
                if (step < MaxNumOfWidenedRegions) yield return AddRing(region);
                step++;
            }
        }
        private List<int> AddElements(List<int> region, IEnumerable<int> nodes)
        {
            List<int> wider = new List<int>(region);
            int stamp = MarkRegion(region);
            foreach (var node in nodes)
            {
                foreach (var id in _nodeElements[node])
                {
                    if (_regionStamps[id] == stamp) continue;
                    _regionStamps[id] = stamp;
                    wider.Add(id);
                }
            }
            return wider;
        }
        private List<int> AddRing(List<int> region)
        {
            return AddElements(region, region.SelectMany(id => _elements[id]));
        }
        private int MarkRegion(List<int> region)
        {
            if (_regionStamps.Length < _elements.Count) Array.Resize(ref _regionStamps, 2 * _elements.Count);
            _regionStamp++;
            foreach (var id in region) _regionStamps[id] = _regionStamp;
            return _regionStamp;
        }
        /// <summary>
        /// The shortest ways along the edges from the node to the other irregular nodes, the nearest ones first.
        /// </summary>
        private List<List<int>> GetWaysToIrregularNodes(int start)
        {
            List<List<int>> ways = new List<List<int>>();
            Dictionary<int, int> parents = new Dictionary<int, int> { { start, -1 } };
            Queue<int> queue = new Queue<int>();
            queue.Enqueue(start);
            while (queue.Count > 0 && ways.Count < MaxNumOfNearNodes)
            {
                int node = queue.Dequeue();
                if (node != start && GetNodeCost(node) > 0)
                {
                    List<int> way = new List<int>();
                    for (int other = node; other >= 0; other = parents[other]) way.Add(other);
                    ways.Add(way);
                }
                foreach (var id in _nodeElements[node])
                {
                    int[] nodes = _elements[id];
                    int c = IndexOf(nodes, node);
                    int next = nodes[(c + 1) % nodes.Length];
                    int previous = nodes[(c + nodes.Length - 1) % nodes.Length];
                    if (parents.TryAdd(next, node)) queue.Enqueue(next);
                    if (parents.TryAdd(previous, node)) queue.Enqueue(previous);
                }
            }
            return ways;
        }
        /// <summary>
        /// Grows the region until it is a disc of quads and every node of its rim asks for one or two of them, or for three
        /// at a corner of the face that turns inwards; false when it cannot. The rim runs the way the elements turn.
        /// </summary>
        private bool GrowRegion(List<int> region, out List<int> rim, out int[] turns)
        {
            rim = null;
            turns = null;
            if (_nextNodes.Length < _points.Length) Array.Resize(ref _nextNodes, _points.Length);
            List<int> rimNodes = new List<int>();
            List<(int Node, int Next)> pinches = new List<(int, int)>();
            List<int> added = new List<int>();
            int stamp = MarkRegion(region);
            int numOfJoined = 0;
            bool isDisc = false;
            while (region.Count <= MaxNumOfRegionElements)
            {
                for (; numOfJoined < region.Count; numOfJoined++)
                {
                    int[] nodes = _elements[region[numOfJoined]];
                    if (nodes.Length != 4) break;
                    for (int c = 0; c < 4; c++) JoinRimEdge(nodes[c], nodes[(c + 1) % 4], rimNodes, pinches);
                }
                if (numOfJoined < region.Count) break;
                added.Clear();
                if (pinches.Count > 0)
                {
                    if (AddOutside(stamp, pinches.Min(pinch => pinch.Node), added) == 0) break;
                }
                else
                {
                    rimNodes = rimNodes.Where(node => _nextNodes[node] > 0).Distinct().ToList();
                    if (rimNodes.Count == 0) break;
                    rim = GetLongestRim(rimNodes);
                    if (rim.Count < rimNodes.Count)
                    {
                        // The elements a rim inside the region encloses, as long as none of it is an edge of the face
                        HashSet<int> outer = new HashSet<int>(rim);
                        if (rimNodes.Any(node => !outer.Contains(node) && AddOutside(stamp, node, added) == 0)) break;
                    }
                    else if (!SetTurns(stamp, rim, added, out turns)) break;
                    else if (added.Count == 0)
                    {
                        isDisc = !HasFixedInnerNode(region, rim);
                        break;
                    }
                }
                foreach (var id in added)
                {
                    if (_regionStamps[id] == stamp) continue;
                    _regionStamps[id] = stamp;
                    region.Add(id);
                }
            }
            foreach (var node in rimNodes) _nextNodes[node] = 0;
            return isDisc;
        }
        /// <summary>
        /// Adds an edge of an element that joins the region to its rim, or takes the edge out of the rim that the element
        /// closes. The next node along the rim is kept plus one, 0 for none, and a second one of a node among the pinches.
        /// </summary>
        private void JoinRimEdge(int a, int b, List<int> rimNodes, List<(int Node, int Next)> pinches)
        {
            if (_nextNodes[b] == a + 1)
            {
                int pinch = pinches.FindIndex(other => other.Node == b);
                _nextNodes[b] = pinch < 0 ? 0 : pinches[pinch].Next + 1;
                if (pinch >= 0) pinches.RemoveAt(pinch);
            }
            else if (pinches.Count > 0 && pinches.Remove((b, a))) return;
            else if (_nextNodes[a] > 0) pinches.Add((a, b));
            else
            {
                _nextNodes[a] = b + 1;
                rimNodes.Add(a);
            }
        }
        /// <summary>
        /// The numbers of quads the nodes of the rim ask for inside; the elements outside at the nodes that ask for none or
        /// for too many are added. False when there are none to add.
        /// </summary>
        private bool SetTurns(int stamp, List<int> rim, List<int> added, out int[] turns)
        {
            turns = new int[rim.Count];
            for (int i = 0; i < turns.Length; i++)
            {
                int node = rim[i];
                int numOfAdded = added.Count;
                int numOfOutside = AddOutside(stamp, node, added);
                int target = _idealValence[node] < 0 ? _nodeElements[node].Count :
                             _boundary[node] ? _idealValence[node] - 1 : 4;
                turns[i] = target - numOfOutside;
                if (turns[i] == 1 || turns[i] == 2) added.RemoveRange(numOfAdded, added.Count - numOfAdded);
                else if (numOfOutside == 0 && turns[i] != 3) return false;
            }
            return true;
        }
        private int AddOutside(int stamp, int node, List<int> added)
        {
            int count = 0;
            foreach (var id in _nodeElements[node])
            {
                if (_regionStamps[id] == stamp) continue;
                added.Add(id);
                count++;
            }
            return count;
        }
        private List<int> GetLongestRim(List<int> rimNodes)
        {
            List<int> longest = new List<int>();
            int numOfVisited = 0;
            HashSet<int> visited = null;
            int start = rimNodes.Min();
            while (true)
            {
                List<int> rim = new List<int> { start };
                for (int node = _nextNodes[start] - 1; node != start; node = _nextNodes[node] - 1) rim.Add(node);
                if (rim.Count > longest.Count) longest = rim;
                numOfVisited += rim.Count;
                if (numOfVisited == rimNodes.Count) return longest;
                if (visited == null) visited = new HashSet<int>();
                visited.UnionWith(rim);
                start = rimNodes.Where(node => !visited.Contains(node)).Min();
            }
        }
        private bool HasFixedInnerNode(List<int> region, List<int> rim)
        {
            HashSet<int> rimNodes = null;
            foreach (var id in region)
            {
                foreach (var node in _elements[id])
                {
                    if (!_fixed[node]) continue;
                    if (rimNodes == null) rimNodes = new HashSet<int>(rim);
                    if (!rimNodes.Contains(node)) return true;
                }
            }
            return false;
        }
        private bool TryMeshRegion(List<int> region, List<int> rim, int[] turns)
        {
            int[] ids = region.OrderBy(id => id).ToArray();
            int cost = ids.SelectMany(id => _elements[id]).Distinct().Sum(node => GetNodeCost(node));
            double[][] points = new double[rim.Count][];
            bool[] onEdge = new bool[rim.Count];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = _points[rim[i]];
                onEdge[i] = _boundary[rim[i]];
            }
            List<QuadRegionPattern> patterns = QuadRegionPattern.GetPatterns(points, turns, onEdge, cost);
            if (patterns.Count == 0) return false;
            // The elements beside the region move with the nodes of its rim
            List<int> outsideIds = new List<int>();
            int stamp = MarkRegion(region);
            foreach (var node in rim) AddOutside(stamp, node, outsideIds);
            outsideIds = outsideIds.Distinct().ToList();
            var before = Measure(ids, outsideIds);
            double cornerFloor = Math.Min(before.MinCorner, Math.Max(_acceptance, RegionCornerShare * before.MinCorner));
            double numOfElements = ids.Sum(id => _elementShares.TryGetValue(id, out double share) ? share : 1);
            QuadRegionPattern best = null;
            double bestMean = 0;
            int numOfTrials = 0;
            foreach (var pattern in patterns)
            {
                if (pattern.Quads.Count > MaxElementGrowth * numOfElements + MaxNumOfAddedElements ||
                    pattern.Quads.Count < MinElementShare * numOfElements - MaxNumOfTakenElements) continue;
                if (best != null && pattern.Cost > best.Cost || numOfTrials++ == MaxNumOfPatternTrials) break;
                pattern.Even();
                int[] newIds = LayPattern(pattern, ids, rim);
                var after = Measure(newIds, outsideIds);
                if (after.MinCorner > 0 && after.MinCorner >= cornerFloor && after.Weakness <= before.Weakness &&
                    after.MeanCorner >= before.MeanCorner - MaxRegionMeanDrop &&
                    after.MinShape >= Math.Min(RegionShapeFloor, before.MinShape) && after.MeanCorner > bestMean)
                {
                    best = pattern;
                    bestMean = after.MeanCorner;
                }
                Rollback();
            }
            if (best == null) return false;
            foreach (var id in LayPattern(best, ids, rim)) _elementShares[id] = numOfElements / best.Quads.Count;
            Commit(_laidNodes);
            _numOfCleanedRegions++;
            return true;
        }
        /// <summary>
        /// Puts the quads of the pattern in the place of the elements and smooths their nodes, as an operation begun.
        /// </summary>
        private int[] LayPattern(QuadRegionPattern pattern, int[] ids, List<int> rim)
        {
            Begin();
            foreach (var id in ids) RemoveElement(id);
            _laidNodes = new List<int>(rim);
            for (int n = rim.Count; n < pattern.Points.Count; n++) _laidNodes.Add(AddNode(pattern.Points[n]));
            int[] newIds = new int[pattern.Quads.Count];
            for (int q = 0; q < newIds.Length; q++)
                newIds[q] = AddElement(pattern.Quads[q].Select(node => _laidNodes[node]).ToArray());
            SmoothNodes(_laidNodes, NumOfRegionSweeps);
            return newIds;
        }
        /// <summary>
        /// The worst corner of the elements of the region and those outside it at its rim, how far their corners fall below
        /// QuadCornerRaiser.WeakLimit in all, and the mean corner and the worst shape of the elements of the region.
        /// </summary>
        private (double MinCorner, double MeanCorner, double MinShape, double Weakness) Measure(int[] ids, List<int> outsideIds)
        {
            double minCorner = 1;
            double meanCorner = 0;
            double minShape = 1;
            double weakness = 0;
            foreach (var id in ids)
            {
                double corner = GetMinCorner(_elements[id]);
                minCorner = Math.Min(minCorner, corner);
                meanCorner += corner / ids.Length;
                minShape = Math.Min(minShape, GetMinShape(_elements[id]));
                weakness += Math.Max(0, QuadCornerRaiser.WeakLimit - corner);
            }
            foreach (var id in outsideIds)
            {
                double corner = GetMinCorner(_elements[id]);
                minCorner = Math.Min(minCorner, corner);
                weakness += Math.Max(0, QuadCornerRaiser.WeakLimit - corner);
            }
            return (minCorner, meanCorner, minShape, weakness);
        }
    }
}
