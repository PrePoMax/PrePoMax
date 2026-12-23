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
    public partial class PatchPartition
    {
        // Variables                                                                                                    
        private const int MaxSymmetricDepth = 2;
        private const double SideShare = 1E-4;


        // Methods                                                                                                      
        /// <summary>
        /// The cuts of a face that is its own mirror image with none along its mirror line: cuts across the line square to
        /// it, and pairs of a cut and its image. Taken before the given cuts of the search that does not look at the line when
        /// their lattices are about as good and turn no more often along the edges. Null for no such cuts.
        /// </summary>
        private List<PatchCut> GetCutsAcross(PatchGraph graph, PatchRegion region, double[][] line, PatchSolution other)
        {
            _evaluationsAtStart = _evaluations.Count;
            PatchSolution solution = SolveAcross(graph, region, line, MaxSymmetricDepth);
            if (solution == null || other != null && (solution.NumOfEdgeTurns > other.NumOfEdgeTurns ||
                                                      solution.MinQuality < other.MinQuality - MinQualityTolerance)) return null;
            PatchGraph check = graph.Clone();
            if (solution.Cuts.Any(cut => !check.AddCut(cut))) return null;
            return check.GetRegions().All(part => Evaluate(part) != null) ? solution.Cuts : null;
        }
        private PatchSolution SolveAcross(PatchGraph graph, PatchRegion region, double[][] line, int numOfLevels)
        {
            List<PatchSolution> candidates = new List<PatchSolution>();
            PatchEvaluation direct = graph.Cuts.Count == 0 ? null : Evaluate(region);
            if (direct != null)
                candidates.Add(new PatchSolution(new List<PatchCut>(), direct.MinQuality, direct.MeanQuality, region.Area,
                                                 GetNumOfEdgeTurns(region, direct)) { FlowCost = direct.FlowCost });
            if (numOfLevels > 0 && !(direct != null && direct.MinQuality >= GoodPatchQuality))
            {
                HashSet<string> otherKeys = new HashSet<string>(graph.GetRegions().Select(part => part.Key));
                otherKeys.Remove(region.Key);
                foreach (var move in GetMovesAcross(graph, region, line))
                {
                    if (IsOverBudget) break;
                    PatchGraph next = graph.Clone();
                    if (move.Any(cut => !next.AddCut(cut))) continue;
                    List<PatchRegion> parts = next.GetRegions().Where(part => !otherKeys.Contains(part.Key)).ToList();
                    double area = parts.Sum(part => part.Area);
                    if (parts.Count < 2 || Math.Abs(area - region.Area) > 1E-6 * Math.Abs(region.Area)) continue;
                    PatchSolution solution = JoinParts(graph, next, move, parts, line, numOfLevels - 1, area);
                    if (solution != null) candidates.Add(solution);
                }
            }
            return GetBest(graph, candidates);
        }
        private PatchSolution JoinParts(PatchGraph graph, PatchGraph next, List<PatchCut> move, List<PatchRegion> parts,
                                        double[][] line, int numOfLevels, double area)
        {
            List<PatchCut> cuts = new List<PatchCut>(move);
            double minQuality = 1;
            double meanQuality = 0;
            double flowCost = 0;
            int numOfEdgeTurns = 0;
            foreach (var part in parts)
            {
                bool across = IsAcross(part, line);
                if (!across && !IsOnFirstSide(part, line)) continue;
                PatchSolution solution = across ? SolveAcross(next, part, line, numOfLevels) : Solve(next, part, numOfLevels);
                if (solution == null) return null;
                cuts.AddRange(solution.Cuts);
                if (!across)
                {
                    foreach (var cut in solution.Cuts)
                    {
                        PatchCut image = PatchSymmetry.Mirror(graph, _loops, line, cut);
                        if (image == null) return null;
                        cuts.Add(image);
                        if (_vertexCuts.Contains(cut)) _vertexCuts.Add(image);
                    }
                }
                int count = across ? 1 : 2;
                minQuality = Math.Min(minQuality, solution.MinQuality);
                meanQuality += count * solution.MeanQuality * part.Area / area;
                flowCost += count * solution.FlowCost * part.Area / area;
                numOfEdgeTurns += count * solution.NumOfEdgeTurns;
            }
            return new PatchSolution(cuts, minQuality, meanQuality, area, numOfEdgeTurns) { FlowCost = flowCost };
        }
        private List<List<PatchCut>> GetMovesAcross(PatchGraph graph, PatchRegion region, double[][] line)
        {
            List<List<PatchCut>> moves = new List<List<PatchCut>>();
            HashSet<string> keys = new HashSet<string>();
            foreach (var move in GetMoves(graph, region))
            {
                foreach (bool fromStart in new[] { true, false })
                {
                    Dictionary<string, PatchCut> cuts = new Dictionary<string, PatchCut>();
                    foreach (var cut in move)
                    {
                        PatchCut image = PatchSymmetry.Mirror(graph, _loops, line, cut);
                        if (image == null)
                        {
                            cuts.Clear();
                            break;
                        }
                        bool square = GetSide(graph.GetPoint(cut.Start), line) * GetSide(graph.GetPoint(cut.End), line) < 0;
                        foreach (var laid in square ? new[] { fromStart ? new PatchCut(cut.Start, image.Start) :
                                                                          new PatchCut(cut.End, image.End) } : new[] { cut, image })
                        {
                            cuts[GetCutKey(graph, laid)] = laid;
                            if (_vertexCuts.Contains(cut)) _vertexCuts.Add(laid);
                        }
                    }
                    if (cuts.Count > 0 && keys.Add(string.Join("|", cuts.Keys.OrderBy(key => key)))) moves.Add(cuts.Values.ToList());
                }
            }
            return moves;
        }
        private static string GetCutKey(PatchGraph graph, PatchCut cut)
        {
            double size = graph.CadLengths.Sum();
            return string.Join("-", new[] { cut.Start, cut.End }.Select(graph.GetPoint)
                                    .Select(point => Math.Round(point[0] / size, ChoiceDigits) + "," +
                                                     Math.Round(point[1] / size, ChoiceDigits)).OrderBy(key => key));
        }
        private int GetSide(double[] point, double[][] line)
        {
            double distance = line[1][0] * (point[1] - line[0][1]) - line[1][1] * (point[0] - line[0][0]);
            double tolerance = SideShare * _loops[0].Sum(PatchPiece.GetLength);
            return Math.Abs(distance) <= tolerance ? 0 : Math.Sign(distance);
        }
        private bool IsAcross(PatchRegion region, double[][] line)
        {
            int[] sides = GetClosedPolyline(region.Outer).Select(point => GetSide(point, line)).ToArray();
            return sides.Min() < 0 && sides.Max() > 0;
        }
    }
}
