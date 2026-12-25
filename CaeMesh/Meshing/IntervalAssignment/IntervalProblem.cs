// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using CaeGlobals;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace CaeMesh
{
    /// <summary>
    /// The element counts of a set of edges, settled in one solve: every edge has the count the mesh size asks for, its
    /// target, and the rows tie the counts together. HiGHS finds the integer counts that keep every hard row and come
    /// closest to the targets. A count below its target is priced by how many times larger its elements are than asked
    /// for, a count above it by how many times more elements it has, times the logarithm of that number and _upWeight:
    /// a count above its target costs more than one below, for the coarser mesh. Every further element off the target
    /// costs more than the one before, so a side lowered or raised far is lowered or raised on all its edges: with one
    /// price for all the elements those of the longest edge were the cheapest to take, and a chain of edges lowered to
    /// one element on its longest edge while its short ones kept theirs. An edge is not lowered below the count that
    /// keeps its elements within the maximum element size, unless the counts that are fixed leave no other way: every
    /// element short of it costs more than giving up a structured row. A structured or a preferred row may be given up
    /// at a price; with the hard rows relaxed as well, at a far higher price, the counts that come back name the rows
    /// that cannot be kept. The edges fall into sets no row ties to one another, and every set is solved on its own:
    /// the price of the counts is the sum of the prices of the sets, so the counts are the same. With the hard rows
    /// relaxed only the sets that have no counts otherwise are solved so. Relaxed as one problem, a part of 1500 edges
    /// in which one set of 48 had no counts took HiGHS 13 s, and its sets take 2 s. A set is first solved with the
    /// prices of the _nearSegments segments next to each target only, which takes fewer columns and less time: beyond
    /// them the price of an element stays, which is less than it costs, so counts that all stay within them are the
    /// counts of the full prices. The edges whose counts leave them are priced in full and the set is solved again. A
    /// set is searched by IntervalSearch, and by the integer solver of HiGHS only when that gives up.
    /// </summary>
    public class IntervalProblem
    {
        // Variables
        private const double _upWeight = 1.5;
        private const double _downWeight = 1.0;
        private const int _maxUpRatio = 64;
        private const int _priceResolution = 8;
        private const double _searchTimeFactor = 4;
        private const double _orderStep = 0.01;
        private const double _hardPenalty = 1E4;
        private const double _maxSizePenalty = 1E3;
        private const double _structuredPenalty = 1E2;
        private const double _preferredPenalty = 5;
        private const int _minSetEdges = 64;
        private const double _leastTimeShare = 0.1;
        private const int _nearSegments = 4;
        private readonly Func<int, int> _getTarget;
        private readonly Dictionary<int, int> _edgeIdTarget;
        private readonly Dictionary<int, int> _edgeIdFixedCount;
        private readonly Dictionary<int, double> _edgeIdWeight;
        private readonly Dictionary<int, double> _edgeIdDownWeight;
        private readonly Dictionary<int, int> _edgeIdMinimum;
        private readonly Dictionary<int, int> _edgeIdMaximum;
        private readonly Dictionary<int, int> _edgeIdMaxSizeCount;
        private readonly List<IntervalRow> _rows;
        private IntervalSolution[] _hardSetSolutions;


        // Properties
        public IEnumerable<int> EdgeIds { get { return _edgeIdTarget.Keys; } }
        public List<IntervalRow> Rows { get { return _rows; } }
        public Dictionary<int, int> EdgeIdTarget { get { return _edgeIdTarget; } }
        public Dictionary<int, int> EdgeIdFixedCount { get { return _edgeIdFixedCount; } }


        // Constructors
        public IntervalProblem(Func<int, int> getTarget)
        {
            _getTarget = getTarget;
            _edgeIdTarget = new Dictionary<int, int>();
            _edgeIdFixedCount = new Dictionary<int, int>();
            _edgeIdWeight = new Dictionary<int, double>();
            _edgeIdDownWeight = new Dictionary<int, double>();
            _edgeIdMinimum = new Dictionary<int, int>();
            _edgeIdMaximum = new Dictionary<int, int>();
            _edgeIdMaxSizeCount = new Dictionary<int, int>();
            _rows = new List<IntervalRow>();
        }


        // Methods
        public void AddEdge(int edgeId)
        {
            if (_edgeIdTarget.ContainsKey(edgeId)) return;
            _edgeIdTarget.Add(edgeId, Math.Max(1, _getTarget(edgeId)));
            _hardSetSolutions = null;
        }
        public void FixEdge(int edgeId, int numOfElements)
        {
            AddEdge(edgeId);
            _edgeIdFixedCount[edgeId] = Math.Max(1, numOfElements);
            _hardSetSolutions = null;
        }
        /// <summary>
        /// How much more a deviation from the target of the edge costs than that of another edge.
        /// </summary>
        public void SetWeight(int edgeId, double weight)
        {
            AddEdge(edgeId);
            _edgeIdWeight[edgeId] = weight;
            _hardSetSolutions = null;
        }
        /// <summary>
        /// How much more a count below the target of the edge costs than one below the target of another edge, on top
        /// of its weight.
        /// </summary>
        public void SetDownWeight(int edgeId, double weight)
        {
            AddEdge(edgeId);
            _edgeIdDownWeight[edgeId] = weight;
            _hardSetSolutions = null;
        }
        /// <summary>
        /// The fewest elements the edge may carry, unless its count is fixed.
        /// </summary>
        public void SetMinimum(int edgeId, int minimum)
        {
            AddEdge(edgeId);
            _edgeIdMinimum[edgeId] = Math.Max(1, minimum);
            _hardSetSolutions = null;
        }
        /// <summary>
        /// Raises the fewest elements the edge may carry to the given number, keeping a larger one set before.
        /// </summary>
        public void RaiseMinimum(int edgeId, int minimum)
        {
            int current;
            if (_edgeIdMinimum.TryGetValue(edgeId, out current) && current >= minimum) return;
            SetMinimum(edgeId, minimum);
        }
        /// <summary>
        /// The most elements the edge may carry, unless its count is fixed.
        /// </summary>
        public void SetMaximum(int edgeId, int maximum)
        {
            AddEdge(edgeId);
            _edgeIdMaximum[edgeId] = Math.Max(1, maximum);
            _hardSetSolutions = null;
        }
        /// <summary>
        /// The fewest elements that keep the elements of the edge within the maximum element size, which the edge is
        /// given fewer of only when the counts that are fixed leave no other way.
        /// </summary>
        public void SetMaxSizeCount(int edgeId, int numOfElements)
        {
            AddEdge(edgeId);
            _edgeIdMaxSizeCount[edgeId] = Math.Max(1, numOfElements);
            _hardSetSolutions = null;
        }
        private double GetWeight(int edgeId)
        {
            double weight;
            return _edgeIdWeight.TryGetValue(edgeId, out weight) ? weight : 1;
        }
        private double GetDownWeight(int edgeId)
        {
            double weight;
            return _edgeIdDownWeight.TryGetValue(edgeId, out weight) ? weight : 1;
        }
        /// <summary>
        /// The first side carries as many elements as the second, or the given difference more. A miss costs the given
        /// weight times that of another row of the tier.
        /// </summary>
        public void AddEqualSums(string name, IntervalRowTierEnum tier, int[] sideA, int[] sideB, int surfaceId = 0,
                                 int difference = 0, double weight = 1)
        {
            AddRow(new IntervalRow(name, tier, IntervalRowKindEnum.EqualSums, new int[][] { sideA, sideB }, surfaceId,
                                   difference, 2, weight));
        }
        /// <summary>
        /// The side carries a total that is a multiple of the given number, an even one unless set.
        /// </summary>
        public void AddEvenSum(string name, IntervalRowTierEnum tier, int[] side, int multiple = 2)
        {
            AddRow(new IntervalRow(name, tier, IntervalRowKindEnum.EvenSum, new int[][] { side }, 0, 0, multiple));
        }
        public void AddAtLeastSum(string name, IntervalRowTierEnum tier, int[] side, int bound, int surfaceId = 0)
        {
            AddRow(new IntervalRow(name, tier, IntervalRowKindEnum.AtLeastSum, new int[][] { side }, surfaceId, bound));
        }
        public void AddAtLeastDifference(string name, IntervalRowTierEnum tier, int[] sideA, int[] sideB, int bound,
                                         int surfaceId = 0)
        {
            AddRow(new IntervalRow(name, tier, IntervalRowKindEnum.AtLeastDifference, new int[][] { sideA, sideB },
                                   surfaceId, bound));
        }
        public void AddThreeSided(string name, IntervalRowTierEnum tier, int[][] sides, int surfaceId = 0)
        {
            AddRow(new IntervalRow(name, tier, IntervalRowKindEnum.ThreeSided, sides, surfaceId));
        }
        private void AddRow(IntervalRow row)
        {
            foreach (var side in row.Sides)
            {
                foreach (var edgeId in side) AddEdge(edgeId);
            }
            _rows.Add(row);
            _hardSetSolutions = null;
        }
        public List<IntervalRow> GetViolatedRows(Func<int, int> getCount)
        {
            return _rows.Where(row => !row.IsSatisfied(getCount)).ToList();
        }
        /// <summary>
        /// The deviation of the counts from the targets the solve minimizes, without the price of the rows given up.
        /// </summary>
        public double GetDeviation(Func<int, int> getCount)
        {
            double deviation = 0;
            Dictionary<int, double> edgeIdOrderFactor = GetOrderFactors();
            foreach (var entry in _edgeIdTarget)
            {
                int difference = getCount(entry.Key) - entry.Value;
                double rest = Math.Abs(difference);
                foreach (var segment in GetSegments(entry.Key, entry.Value, difference > 0,
                                                    edgeIdOrderFactor[entry.Key]))
                {
                    if (rest <= 0) break;
                    double inSegment = Math.Min(rest, segment.Item1);
                    deviation += inSegment * segment.Item2;
                    rest -= inSegment;
                }
            }
            return deviation;
        }
        /// <summary>
        /// The price of a count of the edge. Below the target it is the number of times the elements are larger than
        /// asked for, less one. Above it, it is the number of times more elements the edge has, times its logarithm.
        /// Both start from nothing at the target with a price for the first element, and every further element costs
        /// more than the one before.
        /// </summary>
        private double GetPrice(int edgeId, int target, int count)
        {
            double ratio = (double)count / target;
            if (count < target) return GetWeight(edgeId) * GetDownWeight(edgeId) * _downWeight * (1 / ratio - 1);
            else return GetWeight(edgeId) * _upWeight * ratio * Math.Log(ratio);
        }
        /// <summary>
        /// The price of the counts from the target up or down as the solver gets it, in segments: the number of
        /// elements each segment holds and the price of one of them. A segment holds one element, and more only far
        /// from the target and from a single element, where it holds one _priceResolution-th of the distance to the
        /// nearer of them, so the edges of a side that are priced the same share its deviation to within that part.
        /// Above _maxUpRatio times the target the price of an element stays. Every price is multiplied by the order
        /// factor of the edge.
        /// </summary>
        private List<Tuple<double, double>> GetSegments(int edgeId, int target, bool above, double orderFactor)
        {
            List<Tuple<double, double>> segments = new List<Tuple<double, double>>();
            int count = target;
            int last = above ? target * _maxUpRatio : 1;
            double price = 0;
            while (count != last)
            {
                int distance = Math.Abs(count - target);
                int width = Math.Max(1, (above ? distance : Math.Min(distance, count - 1)) / _priceResolution);
                int next = above ? Math.Min(last, count + width) : Math.Max(last, count - width);
                price = (GetPrice(edgeId, target, next) - GetPrice(edgeId, target, count)) / Math.Abs(next - count);
                segments.Add(new Tuple<double, double>(Math.Abs(next - count), price * orderFactor));
                count = next;
            }
            if (above) segments.Add(new Tuple<double, double>(Highs.Infinity, price * orderFactor));
            return segments;
        }
        /// <summary>
        /// The first numOfSegments segments of GetSegments, the last of them without an end, and how far from the
        /// target they price the counts as all the segments do; any distance when none is left out.
        /// </summary>
        private List<Tuple<double, double>> GetNearSegments(int edgeId, int target, bool above, double orderFactor,
                                                            int numOfSegments, out double reach)
        {
            List<Tuple<double, double>> segments = GetSegments(edgeId, target, above, orderFactor);
            reach = double.PositiveInfinity;
            if (segments.Count <= numOfSegments) return segments;
            reach = 0;
            for (int i = 0; i < numOfSegments; i++) reach += segments[i].Item1;
            double price = segments[numOfSegments - 1].Item2;
            segments.RemoveRange(numOfSegments - 1, segments.Count - numOfSegments + 1);
            segments.Add(new Tuple<double, double>(Highs.Infinity, price));
            return segments;
        }
        /// <summary>
        /// The price of a count from its minimum up, as the numbers of elements of its pieces and the prices of one element
        /// of each, below the target the price it saves. A count below maxSizeCount costs _maxSizePenalty more for every
        /// element short of it.
        /// </summary>
        private static List<Tuple<double, double>> GetPieces(int target, int minimum, double maximum,
                                                             List<Tuple<double, double>> down, List<Tuple<double, double>> up,
                                                             int maxSizeCount, out double lowestPrice)
        {
            List<Tuple<double, double>> pieces = new List<Tuple<double, double>>();
            lowestPrice = Math.Max(0, maxSizeCount - minimum) * _maxSizePenalty;
            double price = 0;
            Action<double, double, double> addPiece = (from, to, elementPrice) =>
            {
                if (from < minimum) price += elementPrice * (Math.Min(to, minimum) - from);
                from = Math.Max(from, minimum);
                to = Math.Min(to, maximum);
                if (from < maxSizeCount && from < to)
                {
                    double end = Math.Min(to, maxSizeCount);
                    pieces.Add(new Tuple<double, double>(end - from, elementPrice - _maxSizePenalty));
                    from = end;
                }
                if (from < to) pieces.Add(new Tuple<double, double>(double.IsInfinity(to) ? Highs.Infinity : to - from,
                                                                    elementPrice));
            };
            List<Tuple<double, double, double>> downPieces = new List<Tuple<double, double, double>>();
            double count = target;
            foreach (var segment in down)
            {
                if (count <= minimum) break;
                double next = Math.Max(minimum, count - segment.Item1);
                downPieces.Add(new Tuple<double, double, double>(next, count, segment.Item2));
                price += (count - next) * segment.Item2;
                count = next;
            }
            downPieces.Reverse();
            foreach (var piece in downPieces) addPiece(piece.Item1, piece.Item2, -piece.Item3);
            count = target;
            foreach (var segment in up)
            {
                addPiece(count, count + segment.Item1, segment.Item2);
                count += segment.Item1;
            }
            lowestPrice += price;
            return pieces;
        }
        /// <summary>
        /// The factors that settle which of the edges priced the same gives way first: every edge costs up to
        /// _orderStep more by the place the rows name it at, which follows the faces and their loops and not the
        /// numbers of the edges. The place gives the square root of a prime of its own, less its whole part: no sum of
        /// such roots equals another one, so no two sets of counts cost the same and the counts do not depend on which
        /// of them the solver meets first.
        /// </summary>
        private Dictionary<int, double> GetOrderFactors()
        {
            List<int> edgeIds = new List<int>();
            HashSet<int> namedEdgeIds = new HashSet<int>();
            foreach (var row in _rows)
            {
                foreach (var side in row.Sides)
                {
                    foreach (var edgeId in side)
                    {
                        if (namedEdgeIds.Add(edgeId)) edgeIds.Add(edgeId);
                    }
                }
            }
            foreach (var edgeId in _edgeIdTarget.Keys)
            {
                if (namedEdgeIds.Add(edgeId)) edgeIds.Add(edgeId);
            }
            Dictionary<int, double> edgeIdOrderFactor = new Dictionary<int, double>();
            for (int number = 2; edgeIdOrderFactor.Count < edgeIds.Count; number++)
            {
                bool isPrime = true;
                for (int divisor = 2; isPrime && divisor * divisor <= number; divisor++) isPrime = number % divisor != 0;
                if (isPrime)
                {
                    edgeIdOrderFactor.Add(edgeIds[edgeIdOrderFactor.Count], 1 + _orderStep * (Math.Sqrt(number) % 1));
                }
            }
            return edgeIdOrderFactor;
        }
        public IntervalSolution Solve(bool relaxHardRows, int timeoutSeconds, string lpFileName = null)
        {
            Stopwatch watch = Stopwatch.StartNew();
            Dictionary<int, double> edgeIdOrderFactor = GetOrderFactors();
            if (lpFileName != null)
                SolveSet(_edgeIdTarget.Keys.ToArray(), Enumerable.Range(0, _rows.Count).ToArray(), edgeIdOrderFactor,
                         relaxHardRows, timeoutSeconds, null, null, lpFileName);
            List<int[]> setEdgeIds;
            List<int[]> setRowIds;
            GetIndependentSets(out setEdgeIds, out setRowIds);
            if (_hardSetSolutions == null || _hardSetSolutions.Length != setEdgeIds.Count)
                _hardSetSolutions = new IntervalSolution[setEdgeIds.Count];
            int status = Highs.Optimal;
            int failedStatus = Highs.Optimal;
            double objective = 0;
            Dictionary<int, int> counts = new Dictionary<int, int>();
            for (int i = 0; i < setEdgeIds.Count; i++)
            {
                IntervalSolution solution = _hardSetSolutions[i];
                if (solution == null)
                {
                    solution = SolveSet(setEdgeIds[i], setRowIds[i], edgeIdOrderFactor, false, watch, timeoutSeconds);
                    if (solution.HasCounts || solution.Status == Highs.Infeasible) _hardSetSolutions[i] = solution;
                }
                if (!solution.HasCounts && solution.Status == Highs.Infeasible && relaxHardRows)
                    solution = SolveSet(setEdgeIds[i], setRowIds[i], edgeIdOrderFactor, true, watch, timeoutSeconds);
                if (!solution.HasCounts)
                {
                    // The sets after one that has no counts are still solved, for the solve with the hard rows relaxed
                    if (failedStatus == Highs.Optimal) failedStatus = solution.Status;
                    if (solution.Status != Highs.Infeasible) break;
                    continue;
                }
                if (solution.Status != Highs.Optimal) status = solution.Status;
                objective += solution.Objective;
                foreach (var entry in solution.EdgeIdNumOfElements) counts.Add(entry.Key, entry.Value);
            }
            if (failedStatus != Highs.Optimal)
                return new IntervalSolution(failedStatus, null, null, 0, watch.Elapsed.TotalSeconds);
            return new IntervalSolution(status, counts, GetViolatedRows(edgeId => counts[edgeId]), objective,
                                        watch.Elapsed.TotalSeconds);
        }
        private static double GetTimeLeft(Stopwatch watch, int timeoutSeconds)
        {
            return Math.Max(timeoutSeconds - watch.Elapsed.TotalSeconds, _leastTimeShare * timeoutSeconds);
        }
        /// <summary>
        /// The edges in sets no row ties to one another, with the rows of each, in the order of the edges and of the
        /// rows. A set with fewer than _minSetEdges edges is gathered with the next ones, and the edges no row names
        /// with them, since a solve of a few edges is mostly the starting of HiGHS.
        /// </summary>
        private void GetIndependentSets(out List<int[]> setEdgeIds, out List<int[]> setRowIds)
        {
            Dictionary<int, int> parent = new Dictionary<int, int>();
            foreach (var edgeId in _edgeIdTarget.Keys) parent.Add(edgeId, edgeId);
            // Any integer may be an edge id, the virtual variables of the patches counting down from -1, so whether a row
            // names an edge is kept apart from its first edge
            int[] rowEdgeIds = new int[_rows.Count];
            bool[] rowNamesEdge = new bool[_rows.Count];
            for (int r = 0; r < _rows.Count; r++)
            {
                foreach (var side in _rows[r].Sides)
                {
                    foreach (var edgeId in side)
                    {
                        if (!rowNamesEdge[r])
                        {
                            rowEdgeIds[r] = edgeId;
                            rowNamesEdge[r] = true;
                        }
                        else parent[GetRoot(parent, edgeId)] = GetRoot(parent, rowEdgeIds[r]);
                    }
                }
            }
            Dictionary<int, int> rootSize = new Dictionary<int, int>();
            int size;
            foreach (var edgeId in _edgeIdTarget.Keys)
            {
                int root = GetRoot(parent, edgeId);
                rootSize.TryGetValue(root, out size);
                rootSize[root] = size + 1;
            }
            // The small sets are gathered until they hold _minSetEdges edges
            Dictionary<int, int> rootSet = new Dictionary<int, int>();
            List<List<int>> edgeIds = new List<List<int>>();
            int gatheredSet = -1;
            int setIndex;
            foreach (var edgeId in _edgeIdTarget.Keys)
            {
                int root = GetRoot(parent, edgeId);
                if (!rootSet.TryGetValue(root, out setIndex))
                {
                    if (rootSize[root] >= _minSetEdges) setIndex = edgeIds.Count;
                    else
                    {
                        if (gatheredSet == -1 || edgeIds[gatheredSet].Count >= _minSetEdges) gatheredSet = edgeIds.Count;
                        setIndex = gatheredSet;
                    }
                    if (setIndex == edgeIds.Count) edgeIds.Add(new List<int>());
                    rootSet.Add(root, setIndex);
                }
                edgeIds[setIndex].Add(edgeId);
            }
            List<List<int>> rowIds = new List<List<int>>();
            for (int i = 0; i < Math.Max(1, edgeIds.Count); i++) rowIds.Add(new List<int>());
            if (edgeIds.Count == 0) edgeIds.Add(new List<int>());
            // A row that names no edge is kept or not whatever the counts are
            for (int r = 0; r < _rows.Count; r++)
                rowIds[rowNamesEdge[r] ? rootSet[GetRoot(parent, rowEdgeIds[r])] : 0].Add(r);
            setEdgeIds = edgeIds.Select(ids => ids.ToArray()).ToList();
            setRowIds = rowIds.Select(ids => ids.ToArray()).ToList();
        }
        private static int GetRoot(Dictionary<int, int> parent, int edgeId)
        {
            while (parent[edgeId] != edgeId)
            {
                parent[edgeId] = parent[parent[edgeId]];
                edgeId = parent[edgeId];
            }
            return edgeId;
        }
        /// <summary>
        /// The solve of a set with the near prices first, then with the edges whose counts left them priced in full,
        /// and with all the edges priced in full should counts leave them again.
        /// </summary>
        private IntervalSolution SolveSet(int[] edgeIds, int[] rowIds, Dictionary<int, double> edgeIdOrderFactor,
                                          bool relaxHardRows, Stopwatch watch, int timeoutSeconds)
        {
            HashSet<int> fullEdgeIds = new HashSet<int>();
            List<int> farEdgeIds = new List<int>();
            IntervalSolution solution = SolveSet(edgeIds, rowIds, edgeIdOrderFactor, relaxHardRows,
                                                 GetTimeLeft(watch, timeoutSeconds), fullEdgeIds, farEdgeIds, null);
            if (farEdgeIds.Count > 0)
            {
                fullEdgeIds.UnionWith(farEdgeIds);
                solution = SolveSet(edgeIds, rowIds, edgeIdOrderFactor, relaxHardRows,
                                    GetTimeLeft(watch, timeoutSeconds), fullEdgeIds, farEdgeIds, null);
            }
            if (farEdgeIds.Count > 0)
                solution = SolveSet(edgeIds, rowIds, edgeIdOrderFactor, relaxHardRows,
                                    GetTimeLeft(watch, timeoutSeconds), null, null, null);
            return solution;
        }
        /// <summary>
        /// The solve of the given edges and rows, which no row ties to the other edges. The edges of fullEdgeIds, all
        /// of them without it, and the edges with a fixed count are priced by all their segments and the others by
        /// the near ones; farEdgeIds gets the edges whose counts are farther from their targets than those reach, for
        /// which the counts are not yet the ones of the full prices. With a file name the model is written and not
        /// solved.
        /// </summary>
        private IntervalSolution SolveSet(int[] edgeIds, int[] rowIds, Dictionary<int, double> edgeIdOrderFactor,
                                          bool relaxHardRows, double timeoutSeconds, HashSet<int> fullEdgeIds,
                                          List<int> farEdgeIds, string lpFileName)
        {
            if (farEdgeIds != null) farEdgeIds.Clear();
            // Every integer is its lower bound and the sum of its columns, the elements it has above it. The columns of a
            // count are the pieces of its price, and as every piece costs more than the one before they fill up in order.
            // The other columns are the slacks of the rows
            List<double> length = new List<double>();
            List<double> cost = new List<double>();
            List<string> columnNames = new List<string>();
            Func<string, double, double, int> addColumn = (name, up, price) =>
            {
                columnNames.Add(name);
                length.Add(up);
                cost.Add(price);
                return length.Count - 1;
            };
            List<IntervalVariable> variables = new List<IntervalVariable>();
            Func<string, double, double, List<Tuple<double, double>>, int> addVariable = (name, low, up, pieces) =>
            {
                int[] columns = pieces.Select((piece, i) => addColumn(name + "_" + i, piece.Item1, piece.Item2)).ToArray();
                variables.Add(new IntervalVariable(low, up, columns));
                return variables.Count - 1;
            };
            Func<string, double, int> addFreeVariable = (name, low) =>
                addVariable(name, low, Highs.Infinity,
                            new List<Tuple<double, double>>() { new Tuple<double, double>(Highs.Infinity, 0) });
            List<Tuple<Dictionary<int, double>, Dictionary<int, double>, double, double>> lpRows =
                new List<Tuple<Dictionary<int, double>, Dictionary<int, double>, double, double>>();
            List<string> rowNames = new List<string>();
            //
            double fixedPrice = 0;
            int fixedCount;
            double reachUp;
            double reachDown;
            Dictionary<int, int> edgeIdVariable = new Dictionary<int, int>();
            Dictionary<int, double[]> edgeIdReach = new Dictionary<int, double[]>();
            foreach (var edgeId in edgeIds)
            {
                int target = _edgeIdTarget[edgeId];
                bool isFixed = _edgeIdFixedCount.TryGetValue(edgeId, out fixedCount);
                int minimum;
                if (!_edgeIdMinimum.TryGetValue(edgeId, out minimum)) minimum = 1;
                int maximum;
                double upperBound = _edgeIdMaximum.TryGetValue(edgeId, out maximum) ? Math.Max(minimum, maximum) : Highs.Infinity;
                if (isFixed)
                {
                    minimum = fixedCount;
                    upperBound = fixedCount;
                }
                int numOfSegments = isFixed || fullEdgeIds == null || fullEdgeIds.Contains(edgeId) ? int.MaxValue :
                                                                                                    _nearSegments;
                List<Tuple<double, double>> down = GetNearSegments(edgeId, target, false, edgeIdOrderFactor[edgeId],
                                                                   numOfSegments, out reachDown);
                List<Tuple<double, double>> up = GetNearSegments(edgeId, target, true, edgeIdOrderFactor[edgeId],
                                                                 numOfSegments, out reachUp);
                int maxSizeCount;
                if (isFixed || !_edgeIdMaxSizeCount.TryGetValue(edgeId, out maxSizeCount)) maxSizeCount = 0;
                double lowestPrice;
                List<Tuple<double, double>> pieces = GetPieces(target, minimum, upperBound, down, up, maxSizeCount,
                                                               out lowestPrice);
                fixedPrice += lowestPrice;
                if (!double.IsInfinity(reachUp) || !double.IsInfinity(reachDown))
                    edgeIdReach.Add(edgeId, new double[] { reachDown, reachUp });
                edgeIdVariable.Add(edgeId, addVariable("n" + edgeId, minimum, upperBound, pieces));
            }
            //
            Action<Dictionary<int, double>, int[], double> addSide = (coefficients, side, sign) =>
            {
                foreach (var edgeId in side)
                {
                    int variable = edgeIdVariable[edgeId];
                    coefficients.TryGetValue(variable, out double value);
                    coefficients[variable] = value + sign;
                }
            };
            foreach (var r in rowIds)
            {
                IntervalRow row = _rows[r];
                double penalty;
                if (row.Tier == IntervalRowTierEnum.Hard) penalty = relaxHardRows ? _hardPenalty : -1;
                else if (row.Tier == IntervalRowTierEnum.Structured) penalty = _structuredPenalty;
                else penalty = _preferredPenalty;
                if (penalty > 0) penalty *= row.Weight;
                //
                List<Dictionary<int, double>> rowCoefficients = new List<Dictionary<int, double>>();
                bool atLeast = false;
                if (row.Kind == IntervalRowKindEnum.AtLeastSum)
                {
                    Dictionary<int, double> coefficients = new Dictionary<int, double>();
                    addSide(coefficients, row.Sides[0], 1);
                    rowCoefficients.Add(coefficients);
                    atLeast = true;
                }
                else if (row.Kind == IntervalRowKindEnum.AtLeastDifference)
                {
                    Dictionary<int, double> coefficients = new Dictionary<int, double>();
                    addSide(coefficients, row.Sides[0], 1);
                    addSide(coefficients, row.Sides[1], -1);
                    rowCoefficients.Add(coefficients);
                    atLeast = true;
                }
                else if (row.Kind == IntervalRowKindEnum.EqualSums)
                {
                    Dictionary<int, double> coefficients = new Dictionary<int, double>();
                    addSide(coefficients, row.Sides[0], 1);
                    addSide(coefficients, row.Sides[1], -1);
                    rowCoefficients.Add(coefficients);
                }
                else if (row.Kind == IntervalRowKindEnum.EvenSum)
                {
                    Dictionary<int, double> coefficients = new Dictionary<int, double>();
                    addSide(coefficients, row.Sides[0], 1);
                    coefficients.Add(addFreeVariable("k" + r, 0), -row.Multiple);
                    rowCoefficients.Add(coefficients);
                }
                else
                {
                    // Side i carries the inner lines i - 1 and i + 1: a = q + r, b = r + p, c = p + q for three sides
                    int numOfSides = row.Sides.Length;
                    int[] blockVariables = Enumerable.Range(0, numOfSides).Select(i => addFreeVariable("b" + r + "_" + i, 1))
                                                     .ToArray();
                    for (int i = 0; i < numOfSides; i++)
                    {
                        Dictionary<int, double> coefficients = new Dictionary<int, double>();
                        addSide(coefficients, row.Sides[i], 1);
                        coefficients.Add(blockVariables[(i + 1) % numOfSides], -1);
                        coefficients.Add(blockVariables[(i + numOfSides - 1) % numOfSides], -1);
                        rowCoefficients.Add(coefficients);
                    }
                }
                for (int i = 0; i < rowCoefficients.Count; i++)
                {
                    Dictionary<int, double> slacks = new Dictionary<int, double>();
                    if (penalty > 0)
                    {
                        slacks.Add(addColumn("plus" + r + "_" + i, Highs.Infinity, penalty), 1);
                        slacks.Add(addColumn("minus" + r + "_" + i, Highs.Infinity, penalty), -1);
                    }
                    lpRows.Add(new Tuple<Dictionary<int, double>, Dictionary<int, double>, double, double>(
                        rowCoefficients[i], slacks, row.Kind == IntervalRowKindEnum.EvenSum ? 0 : row.Bound,
                        atLeast ? Highs.Infinity : row.Kind == IntervalRowKindEnum.EvenSum ? 0 : row.Bound));
                    rowNames.Add("row" + r + (rowCoefficients.Count > 1 ? "_" + i : ""));
                }
            }
            //
            // The linear problem is searched far beyond the limit in time if need be. The integer solver of HiGHS keeps to
            // it, for the problems the search gives up
            IntPtr highs = Highs.Create(double.PositiveInfinity);
            try
            {
                Highs.Check(Highs.Highs_addVars(highs, length.Count, new double[length.Count], length.ToArray()));
                Highs.Check(Highs.Highs_changeColsCostByRange(highs, 0, cost.Count - 1, cost.ToArray()));
                Action setIntegrality = () =>
                {
                    int[] integrality = new int[length.Count];
                    Array.Fill(integrality, Highs.Continuous);
                    foreach (int column in variables.SelectMany(variable => variable.Columns))
                        integrality[column] = Highs.Integer;
                    Highs.Check(Highs.Highs_changeColsIntegralityByRange(highs, 0, integrality.Length - 1, integrality));
                };
                Highs.Check(Highs.Highs_changeObjectiveSense(highs, Highs.Minimize));
                foreach (var lpRow in lpRows)
                {
                    List<int> columns = new List<int>();
                    List<double> values = new List<double>();
                    double constant = 0;
                    foreach (var entry in lpRow.Item1)
                    {
                        if (entry.Value == 0) continue;
                        constant += entry.Value * variables[entry.Key].Lower;
                        foreach (var column in variables[entry.Key].Columns)
                        {
                            columns.Add(column);
                            values.Add(entry.Value);
                        }
                    }
                    columns.AddRange(lpRow.Item2.Keys);
                    values.AddRange(lpRow.Item2.Values);
                    Highs.Check(Highs.Highs_addRow(highs, lpRow.Item3 - constant, lpRow.Item4 - constant, columns.Count,
                                                   columns.ToArray(), values.ToArray()));
                }
                if (lpFileName != null)
                {
                    for (int i = 0; i < rowNames.Count; i++) Highs.Highs_passRowName(highs, i, rowNames[i]);
                    for (int i = 0; i < columnNames.Count; i++) Highs.Highs_passColName(highs, i, columnNames[i]);
                    setIntegrality();
                    Highs.Highs_writeModel(highs, lpFileName);
                    File.WriteAllLines(lpFileName + ".rows.txt", _rows.Select((row, index) => "row" + index + ": " +
                                                                                             row.Describe(id => _edgeIdTarget[id])));
                    return null;
                }
                //
                IntervalSearch search = new IntervalSearch(highs, length.ToArray(), variables.ToArray(),
                                                           _searchTimeFactor * timeoutSeconds);
                int status;
                double[] solution;
                double objective;
                if (length.Count > 0)
                {
                    status = search.Run();
                    solution = search.BestValues;
                    objective = search.BestObjective;
                }
                else
                {
                    // With every count held there is nothing to solve, and HiGHS takes no problem without columns
                    solution = variables.Select(variable => variable.Lower).ToArray();
                    objective = 0;
                    status = Highs.Optimal;
                    if (lpRows.Any(lpRow =>
                    {
                        double sum = lpRow.Item1.Sum(entry => entry.Value * solution[entry.Key]);
                        return sum < lpRow.Item3 || sum > lpRow.Item4;
                    }))
                    {
                        status = Highs.Infeasible;
                        solution = null;
                    }
                }
                if (status == Highs.TimeLimit)
                {
                    setIntegrality();
                    Highs.Check(Highs.Highs_zeroAllClocks(highs));
                    Highs.Check(Highs.Highs_setDoubleOptionValue(highs, "time_limit", timeoutSeconds));
                    Highs.Highs_run(highs);
                    status = Highs.Highs_getModelStatus(highs);
                    if ((status == Highs.Optimal || Highs.HasFeasibleSolution(highs)) &&
                        Highs.Highs_getObjectiveValue(highs) < objective)
                    {
                        solution = search.GetVariableValues(Highs.GetColumnValues(highs, length.Count));
                        objective = Highs.Highs_getObjectiveValue(highs);
                    }
                }
                // Only columns of a finite length have a negative price, so the problem is never unbounded
                if (status == Highs.UnboundedOrInfeasible) status = Highs.Infeasible;
                if (solution == null) return new IntervalSolution(status, null, null, 0, 0);
                // The counts found before a solve stopped for any reason are as good as those found in its time
                if (status != Highs.Optimal) status = Highs.TimeLimit;
                //
                Dictionary<int, int> counts = edgeIds.ToDictionary(
                    edgeId => edgeId, edgeId => (int)Math.Round(solution[edgeIdVariable[edgeId]]));
                if (status == Highs.Optimal && farEdgeIds != null)
                {
                    foreach (var entry in edgeIdReach)
                    {
                        int difference = counts[entry.Key] - _edgeIdTarget[entry.Key];
                        if (-difference > entry.Value[0] || difference > entry.Value[1]) farEdgeIds.Add(entry.Key);
                    }
                }
                return new IntervalSolution(status, counts, null, fixedPrice + objective, 0);
            }
            finally
            {
                Highs.Highs_destroy(highs);
            }
        }
    }
}
