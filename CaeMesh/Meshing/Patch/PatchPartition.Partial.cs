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
        /// <summary>
        /// The least share of the area of a face its patches cover when the rest of it is meshed freely.
        /// </summary>
        public const double MinPartialShare = 0.5;
        // The share of the area of the face another cut must bring
        private const double PartialCutCost = 0.03;
        private const int MaxPartialDepth = 3;
        private const int MaxNumOfPartialEvaluations = 60;
        // The regions looked at, also those with holes, which are not evaluated
        private const int MaxNumOfPartialRegions = 500;
        private int _partialEvaluationsAtStart;
        private int _numOfPartialRegions;
        private readonly Dictionary<string, PartialSolution> _partialSolutions = new Dictionary<string, PartialSolution>();


        // Properties                                                                                                   
        private bool IsPartialSearchOver
        {
            get
            {
                return _evaluations.Count - _partialEvaluationsAtStart >= MaxNumOfPartialEvaluations ||
                       _numOfPartialRegions >= MaxNumOfPartialRegions;
            }
        }


        // Methods                                                                                                      
        /// <summary>
        /// The cuts that leave the largest share of a face to patches, the regions with an evaluation, and the rest of it,
        /// the regions without one, to the free mesh; null when that share is less than MinPartialShare. A face that is its
        /// own mirror image is split along its mirror line first, and the cuts of one half are mirrored onto the other.
        /// </summary>
        public static PatchPlan PartitionPartly(double[][][][] loops)
        {
            if (loops.Length == 0 || loops.Sum(loop => loop.Length) > MaxNumOfLoopEdges) return null;
            if (loops.Any(loop => loop.Any(line => line.Length < 2 || !(PatchPiece.GetLength(line) > Epsilon)))) return null;
            if (DoLoopsTouch(loops)) return null;
            string key = GetLoopsKey(loops);
            return GetPlan('P' + key, () => new PatchPartition(key, loops).RunPartly());
        }
        private PatchPlan RunPartly()
        {
            PatchGraph graph = new PatchGraph(_loops);
            List<PatchRegion> regions = graph.GetRegions();
            if (regions.Count != 1 || regions[0].Holes.Count != _loops.Length - 1) return null;
            double area = regions[0].Area;
            foreach (double[][] line in PatchSymmetry.FindLines(_loops).Take(2))
            {
                PatchPlan plan = GetPartialPlan(graph.Clone(), GetSymmetricCutsPartly(graph, line, area), area, line);
                if (plan != null) return plan;
            }
            PartialSolution best = SolvePartlyByLevels(graph, regions[0], area);
            return best.Mapped >= MinPartialShare * area ? GetPartialPlan(graph, best.Cuts, area, null) : null;
        }
        private List<PatchCut> GetSymmetricCutsPartly(PatchGraph graph, double[][] line, double area)
        {
            List<PatchCut> cuts = PatchSymmetry.GetCuts(graph, _loops, line);
            PatchGraph halves = graph.Clone();
            if (cuts.Count == 0 || cuts.Any(cut => !halves.AddCut(cut))) return null;
            foreach (PatchRegion region in halves.GetRegions().Where(region => IsOnFirstSide(region, line)))
            {
                foreach (PatchCut cut in SolvePartlyByLevels(halves, region, area).Cuts)
                {
                    PatchCut image = PatchSymmetry.Mirror(graph, _loops, line, cut);
                    if (image == null) return null;
                    cuts.Add(cut);
                    cuts.Add(image);
                }
            }
            return cuts;
        }
        private PartialSolution SolvePartlyByLevels(PatchGraph graph, PatchRegion region, double area)
        {
            PartialSolution best = null;
            _partialEvaluationsAtStart = _evaluations.Count;
            _numOfPartialRegions = 0;
            for (int numOfLevels = 1; numOfLevels <= MaxPartialDepth && !IsPartialSearchOver; numOfLevels++)
            {
                PartialSolution solution = SolvePartly(graph, region, numOfLevels, area);
                if (best != null && !(solution.GetGain(area) > best.GetGain(area))) break;
                best = solution;
                // Another cut would not pay even if the patches covered the whole face
                if (best.GetGain(area) >= 1 - PartialCutCost * (numOfLevels + 1)) break;
            }
            return best;
        }
        private PatchPlan GetPartialPlan(PatchGraph graph, List<PatchCut> cuts, double area, double[][] mirrorLine)
        {
            if (cuts == null || cuts.Any(cut => !graph.AddCut(cut))) return null;
            PatchRegion[] finalRegions = graph.GetRegions().ToArray();
            // A cut that a region has on both sides bounds no face of its own
            if (finalRegions.Any(region => region.HasSlit)) return null;
            PatchEvaluation[] evaluations = finalRegions.Select(region => region.Holes.Count > 0 ? null : Evaluate(region))
                                                        .ToArray();
            PatchEvaluation[] mapped = evaluations.Where(evaluation => evaluation != null).ToArray();
            double mappedArea = Enumerable.Range(0, finalRegions.Length).Where(i => evaluations[i] != null)
                                          .Sum(i => finalRegions[i].Area);
            if (mapped.Length == 0 || !(mappedArea >= MinPartialShare * area)) return null;
            return new PatchPlan(graph, finalRegions, evaluations, mapped.Min(evaluation => evaluation.MinQuality),
                                 mapped.Average(evaluation => evaluation.MeanQuality), mirrorLine);
        }
        private PartialSolution SolvePartly(PatchGraph graph, PatchRegion region, int numOfLevels, double faceArea)
        {
            string key = numOfLevels + " " + region.Key;
            PartialSolution best;
            if (_partialSolutions.TryGetValue(key, out best)) return best;
            _numOfPartialRegions++;
            best = new PartialSolution(new List<PatchCut>(), 0);
            if (graph.Cuts.Count > 0 && region.Holes.Count == 0 && Evaluate(region) != null)
                best = new PartialSolution(new List<PatchCut>(), region.Area);
            else if (numOfLevels > 0)
            {
                HashSet<string> otherKeys = new HashSet<string>(graph.GetRegions().Select(other => other.Key));
                otherKeys.Remove(region.Key);
                foreach (var move in GetMoves(graph, region))
                {
                    if (IsPartialSearchOver) break;
                    PatchGraph next = graph.Clone();
                    if (move.Any(cut => !next.AddCut(cut))) continue;
                    List<PatchRegion> parts = next.GetRegions().Where(part => !otherKeys.Contains(part.Key)).ToList();
                    if (Math.Abs(parts.Sum(part => part.Area) - region.Area) > 1E-6 * region.Area) continue;
                    List<PatchCut> cuts = new List<PatchCut>(move);
                    double mapped = 0;
                    double left = region.Area;
                    foreach (var part in parts.OrderByDescending(part => part.Area))
                    {
                        // No part of the rest makes the cuts better than the best ones
                        if (!(new PartialSolution(cuts, mapped + left).GetGain(faceArea) > best.GetGain(faceArea) + 1E-9)) break;
                        left -= part.Area;
                        PartialSolution solution = SolvePartly(next, part, numOfLevels - 1, faceArea);
                        cuts.AddRange(solution.Cuts);
                        mapped += solution.Mapped;
                    }
                    PartialSolution candidate = new PartialSolution(cuts, mapped);
                    if (candidate.GetGain(faceArea) > best.GetGain(faceArea) + 1E-9) best = candidate;
                }
            }
            if (!IsPartialSearchOver) _partialSolutions[key] = best;
            return best;
        }

        private class PartialSolution
        {
            // Properties                                                                                                   
            public List<PatchCut> Cuts { get; }
            public double Mapped { get; }


            // Constructors                                                                                                 
            public PartialSolution(List<PatchCut> cuts, double mapped)
            {
                Cuts = cuts;
                Mapped = mapped;
            }


            // Methods
            public double GetGain(double faceArea)
            {
                return Mapped / faceArea - PartialCutCost * Cuts.Count;
            }
        }
    }
}
