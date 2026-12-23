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
using System.Diagnostics;
using System.Linq;

namespace CaeMesh
{
    /// <summary>
    /// The integer counts of an interval problem by branch and bound over its linear problem, which HiGHS keeps and
    /// solves again from its last basis after the bounds of a count have changed. The linear counts of these problems
    /// are integers but for a few: a problem of 950 edges takes some 150 solves of 2 ms, where the integer solver of
    /// HiGHS spent up to 20 s on the cuts over the prices of the counts. A branch is taken on the count that raises
    /// the price of both its sides the most, tried out first and estimated from the earlier branches on it later. The
    /// search ends after a number of solves and not after a time, so the counts do not depend on the load of the
    /// computer. The few problems that take more, among them some with many even sums, are left to HiGHS, whose cuts
    /// settle them in some 2 s, and so is one so large that the solves take much longer than they do for any known part.
    /// </summary>
    internal class IntervalSearch
    {
        // Variables                                                                                                                
        private const int _maxNumOfSolves = 1500;
        private const int _maxNumOfTrials = 16;
        private const int _numOfWorseTrials = 8;
        private const double _integerTolerance = 1E-6;
        private const double _objectiveTolerance = 1E-6;
        private const double _minGain = 1E-6;
        private readonly IntPtr _highs;
        private readonly double _maxSeconds;
        private readonly Stopwatch _watch;
        private readonly double[] _lengths;
        private readonly double[] _currentLower;
        private readonly double[] _currentUpper;
        private readonly IntervalVariable[] _variables;
        private readonly Dictionary<int, double[]> _changedBounds;
        private readonly int[][] _numOfBranches;
        private readonly double[][] _sumOfGains;
        private int _numOfSolves;
        private bool _failed;
        private double[] _values;


        // Properties                                                                                                               
        public double[] BestValues { get; private set; }
        public double BestObjective { get; private set; }


        // Constructor                                                                                                              
        public IntervalSearch(IntPtr highs, double[] lengths, IntervalVariable[] variables, double maxSeconds)
        {
            _highs = highs;
            _maxSeconds = maxSeconds;
            _watch = Stopwatch.StartNew();
            _lengths = lengths;
            _currentLower = new double[lengths.Length];
            _currentUpper = (double[])lengths.Clone();
            _variables = variables;
            _changedBounds = new Dictionary<int, double[]>();
            _numOfBranches = new int[][] { new int[variables.Length], new int[variables.Length] };
            _sumOfGains = new double[][] { new double[variables.Length], new double[variables.Length] };
            BestObjective = double.PositiveInfinity;
        }


        // Methods                                                                                                                  
        /// <summary>
        /// Highs.Optimal with the best counts, Highs.Infeasible when there are none, or Highs.TimeLimit when the solves
        /// ran out or one of them failed. The bounds of the model are the given ones again at the end.
        /// </summary>
        public int Run()
        {
            PriorityQueue<Dictionary<int, double[]>, (double, int)> nodes =
                new PriorityQueue<Dictionary<int, double[]>, (double, int)>();
            int numOfNodes = 0;
            nodes.Enqueue(new Dictionary<int, double[]>(), (double.NegativeInfinity, 0));
            while (!_failed && nodes.TryDequeue(out Dictionary<int, double[]> bounds, out (double Objective, int) node))
            {
                if (node.Objective >= BestObjective - _objectiveTolerance) break;
                SetBounds(bounds);
                double objective = Solve();
                while (!_failed && objective < BestObjective - _objectiveTolerance)
                {
                    int variable = GetBranchVariable(bounds, objective);
                    if (variable < 0)
                    {
                        BestObjective = objective;
                        BestValues = _values;
                        break;
                    }
                    if (_failed) break;
                    double value = _values[variable];
                    Dictionary<int, double[]> below = GetBranch(bounds, variable, value, 0);
                    Dictionary<int, double[]> above = GetBranch(bounds, variable, value, 1);
                    double belowObjective = SolveBranch(below, variable, value, 0, objective);
                    double aboveObjective = SolveBranch(above, variable, value, 1, objective);
                    if (_failed) break;
                    bool belowFirst = belowObjective <= aboveObjective;
                    double other = belowFirst ? aboveObjective : belowObjective;
                    if (other < BestObjective - _objectiveTolerance)
                        nodes.Enqueue(belowFirst ? above : below, (other, ++numOfNodes));
                    bounds = belowFirst ? below : above;
                    if (!((belowFirst ? belowObjective : aboveObjective) < BestObjective - _objectiveTolerance)) break;
                    if (belowFirst)
                    {
                        SetBounds(bounds);
                        objective = Solve();
                    }
                    else objective = aboveObjective;
                }
            }
            SetBounds(new Dictionary<int, double[]>());
            if (_failed) return Highs.TimeLimit;
            return BestValues != null ? Highs.Optimal : Highs.Infeasible;
        }
        private double Solve()
        {
            if (++_numOfSolves > _maxNumOfSolves || _watch.Elapsed.TotalSeconds > _maxSeconds) _failed = true;
            if (_failed) return double.PositiveInfinity;
            Highs.Highs_run(_highs);
            int status = Highs.Highs_getModelStatus(_highs);
            if (status == Highs.Optimal)
            {
                _values = GetVariableValues(Highs.GetColumnValues(_highs, _lengths.Length));
                return Highs.Highs_getObjectiveValue(_highs);
            }
            if (status != Highs.Infeasible && status != Highs.UnboundedOrInfeasible) _failed = true;
            return double.PositiveInfinity;
        }
        private double SolveBranch(Dictionary<int, double[]> bounds, int variable, double value, int side, double objective)
        {
            SetBounds(bounds);
            double branchObjective = Solve();
            AddGain(variable, value, side, branchObjective - objective);
            return branchObjective;
        }
        public double[] GetVariableValues(double[] columnValues)
        {
            double[] values = new double[_variables.Length];
            for (int i = 0; i < values.Length; i++)
            {
                values[i] = _variables[i].Lower;
                foreach (var column in _variables[i].Columns) values[i] += columnValues[column];
            }
            return values;
        }
        private void SetBounds(Dictionary<int, double[]> bounds)
        {
            foreach (var index in _changedBounds.Keys.ToArray())
            {
                if (bounds.ContainsKey(index)) continue;
                SetBounds(_variables[index], _variables[index].Lower, _variables[index].Upper);
                _changedBounds.Remove(index);
            }
            foreach (var entry in bounds)
            {
                SetBounds(_variables[entry.Key], entry.Value[0], entry.Value[1]);
                _changedBounds[entry.Key] = entry.Value;
            }
        }
        // The columns fill up in order, so those below the lower bound are full and those above the upper one empty
        private void SetBounds(IntervalVariable variable, double lower, double upper)
        {
            double start = variable.Lower;
            foreach (var column in variable.Columns)
            {
                double from = Math.Max(0, Math.Min(_lengths[column], lower - start));
                double to = Math.Max(0, Math.Min(_lengths[column], upper - start));
                start += _lengths[column];
                if (from == _currentLower[column] && to == _currentUpper[column]) continue;
                Highs.Check(Highs.Highs_changeColBounds(_highs, column, from, to));
                _currentLower[column] = from;
                _currentUpper[column] = to;
            }
        }
        private Dictionary<int, double[]> GetBranch(Dictionary<int, double[]> bounds, int variable, double value, int side)
        {
            if (!bounds.TryGetValue(variable, out double[] current))
                current = new double[] { _variables[variable].Lower, _variables[variable].Upper };
            Dictionary<int, double[]> branch = new Dictionary<int, double[]>(bounds);
            branch[variable] = side == 0 ? new double[] { current[0], Math.Floor(value) } :
                                         new double[] { Math.Floor(value) + 1, current[1] };
            return branch;
        }
        private void AddGain(int variable, double value, int side, double gain)
        {
            if (double.IsInfinity(gain)) return;
            double distance = side == 0 ? value - Math.Floor(value) : Math.Floor(value) + 1 - value;
            _numOfBranches[side][variable]++;
            _sumOfGains[side][variable] += gain / Math.Max(distance, _integerTolerance);
        }
        private double GetEstimate(int variable, double value, double meanGain)
        {
            double estimate = 1;
            for (int side = 0; side < 2; side++)
            {
                double distance = side == 0 ? value - Math.Floor(value) : Math.Floor(value) + 1 - value;
                double gain = _numOfBranches[side][variable] > 0 ?
                              _sumOfGains[side][variable] / _numOfBranches[side][variable] : meanGain;
                estimate *= Math.Max(_minGain, gain * distance);
            }
            return estimate;
        }
        /// <summary>
        /// The count to branch on, -1 when all are integers. The counts are looked at by their estimates, and those no
        /// branch was taken on yet are tried out. The values are those of the bounds again afterwards.
        /// </summary>
        private int GetBranchVariable(Dictionary<int, double[]> bounds, double objective)
        {
            double[] values = _values;
            int[] indices = Enumerable.Range(0, values.Length)
                                      .Where(variable => Math.Abs(values[variable] - Math.Round(values[variable])) >
                                                         _integerTolerance).ToArray();
            if (indices.Length == 0) return -1;
            int numOfBranches = 0;
            double sumOfGains = 0;
            for (int variable = 0; variable < values.Length; variable++)
            {
                for (int side = 0; side < 2; side++)
                {
                    numOfBranches += _numOfBranches[side][variable];
                    sumOfGains += _sumOfGains[side][variable];
                }
            }
            double meanGain = numOfBranches > 0 ? sumOfGains / numOfBranches : 1;
            double[] estimates = indices.Select(variable => GetEstimate(variable, values[variable], meanGain)).ToArray();
            int[] order = Enumerable.Range(0, indices.Length).OrderByDescending(i => estimates[i]).ToArray();
            int best = -1;
            double bestScore = -1;
            int numOfTrials = 0;
            int numOfWorse = 0;
            foreach (var i in order)
            {
                int variable = indices[i];
                double score;
                if (numOfTrials >= _maxNumOfTrials ||
                    _numOfBranches[0][variable] > 0 && _numOfBranches[1][variable] > 0) score = estimates[i];
                else
                {
                    numOfTrials++;
                    score = 1;
                    for (int side = 0; side < 2; side++)
                    {
                        double trial = SolveBranch(GetBranch(bounds, variable, values[variable], side), variable,
                                                   values[variable], side, objective);
                        if (_failed) return variable;
                        if (trial >= BestObjective - _objectiveTolerance) score = double.PositiveInfinity;
                        else score *= Math.Max(_minGain, trial - objective);
                    }
                }
                if (score > bestScore)
                {
                    bestScore = score;
                    best = variable;
                    numOfWorse = 0;
                }
                else numOfWorse++;
                if (double.IsInfinity(score) || numOfWorse >= _numOfWorseTrials) break;
            }
            _values = values;
            return best;
        }
    }
}
