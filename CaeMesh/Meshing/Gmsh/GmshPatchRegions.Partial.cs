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
using CaeMesh.Sweep;
using GmshCommon;

namespace CaeMesh
{
    internal partial class GmshPatchRegions
    {
        // Variables                                                                                                    
        private const int NumOfLengthSamples = 400;
        private Dictionary<int, int[]> _splitStations = new Dictionary<int, int[]>();


        // Properties                                                                                                   
        public IEnumerable<int> OwnEdgeIds
        {
            get { return _cuts.Values.Concat(_splitEdges.Values.SelectMany(split => split.Pieces)); }
        }
        /// <summary>
        /// The split edges another face shares, whose nodes the pieces take over.
        /// </summary>
        public IEnumerable<int> SharedEdgeIds { get { return _sharedEdges; } }
        public IEnumerable<SubmapFace> MappedRegions { get { return _children.Where(child => child.EdgeDirections != null); } }
        public IEnumerable<SubmapFace> FreeRegions { get { return _children.Where(child => child.EdgeDirections == null); } }


        // Methods                                                                                                      
        /// <summary>
        /// The numbers of elements for the cuts and the pieces of the split edges at the pitch of the edges around the face.
        /// </summary>
        public Dictionary<int, int> GetPartialTargets(int[] rim, Dictionary<int, int> counts, Func<int, double> length)
        {
            Dictionary<int, int> targets = new Dictionary<int, int>();
            foreach (var split in _splitEdges)
            {
                double total = split.Value.Pieces.Sum(length);
                foreach (int id in split.Value.Pieces)
                    targets[id] = Math.Max(1, (int)Math.Round(counts[split.Key] * length(id) / total));
            }
            double pitch = rim.Sum(length) / rim.Sum(id => counts[id]);
            foreach (int id in _cuts.Values) targets[id] = Math.Max(1, (int)Math.Round(length(id) / pitch));
            return targets;
        }
        /// <summary>
        /// Moves the stations inside the shared edges to the nodes the counts put there, so that the pieces divide the
        /// edge as the other face does.
        /// </summary>
        public bool MoveStations(SubmapFace[] regions, Dictionary<int, int> counts)
        {
            Dictionary<int, double[]> moved = new Dictionary<int, double[]>();
            foreach (int edge in _sharedEdges)
            {
                int[] pieces = _splitEdges[edge].Pieces;
                double total = pieces.Sum(id => counts[id]);
                int sum = 0;
                for (int i = 0; i < pieces.Length - 1; i++)
                {
                    sum += counts[pieces[i]];
                    moved[_splitStations[edge][i]] = GetPointAt(edge, sum / total);
                }
            }
            foreach (SubmapFace region in regions)
                region.Stations = region.Stations.ToDictionary(station => station.Key, station =>
                    moved.TryGetValue(station.Key, out double[] point) ? point : station.Value);
            return moved.Count > 0;
        }
        private static double[] GetPointAt(int edge, double share)
        {
            Gmsh.Model.GetParametrizationBounds(1, edge, out double[] min, out double[] max);
            double[] parameters = Enumerable.Range(0, NumOfLengthSamples + 1)
                                            .Select(k => min[0] + (max[0] - min[0]) * k / NumOfLengthSamples).ToArray();
            Gmsh.Model.GetValue(1, edge, parameters, out double[] xyz);
            double[] lengths = new double[parameters.Length];
            for (int k = 1; k < lengths.Length; k++)
                lengths[k] = lengths[k - 1] + Math.Sqrt(Enumerable.Range(0, 3).Sum(j => Math.Pow(xyz[3 * k + j] - xyz[3 * k + j - 3], 2)));
            double target = share * lengths[NumOfLengthSamples];
            int i = 1;
            while (i < NumOfLengthSamples && lengths[i] < target) i++;
            double t = (target - lengths[i - 1]) / (lengths[i] - lengths[i - 1]);
            Gmsh.Model.GetValue(1, edge, new[] { parameters[i - 1] + t * (parameters[i] - parameters[i - 1]) }, out double[] point);
            return point;
        }
    }
}
