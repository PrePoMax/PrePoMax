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
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace CaeMesh
{
    /// <summary>
    /// The trial grids of the submapped faces already laid, by the numbers they were laid from: the grids of the last outer
    /// loops, as every choice of the turns of the holes is placed in the same one, and how good the grids of the judged faces
    /// are, as a part is meshed again and again while its mesh is set up.
    /// </summary>
    internal static class SubmapKnownGrids
    {
        // Variables                                                                                                                 
        private const int MaxNumOfGrids = 16;
        private const int MaxNumOfQualities = 4096;
        private static readonly Dictionary<string, SubmapGrid> _grids = new Dictionary<string, SubmapGrid>();
        private static readonly Queue<string> _gridKeys = new Queue<string>();
        private static readonly Dictionary<string, (double Min, double Mean, double SizeRatio)> _qualities =
            new Dictionary<string, (double, double, double)>();


        // Methods                                                                                                                   
        public static SubmapGrid GetGrid(string key, Func<SubmapGrid> lay)
        {
            SubmapGrid grid;
            lock (_grids)
            {
                if (_grids.TryGetValue(key, out grid)) return grid;
            }
            grid = lay();
            lock (_grids)
            {
                if (_grids.TryAdd(key, grid))
                {
                    _gridKeys.Enqueue(key);
                    if (_gridKeys.Count > MaxNumOfGrids) _grids.Remove(_gridKeys.Dequeue());
                }
            }
            return grid;
        }
        public static (double Min, double Mean, double SizeRatio) GetQuality(string key,
                                                                             Func<(double, double, double)> judge)
        {
            (double Min, double Mean, double SizeRatio) quality;
            lock (_qualities)
            {
                if (_qualities.TryGetValue(key, out quality)) return quality;
            }
            quality = judge();
            lock (_qualities)
            {
                if (_qualities.Count >= MaxNumOfQualities) _qualities.Clear();
                _qualities[key] = quality;
            }
            return quality;
        }
        /// <summary>
        /// A hash of the numbers, each group of them after its count.
        /// </summary>
        public static string GetKey(IEnumerable<IEnumerable<double>> groups)
        {
            List<double> values = new List<double>();
            foreach (var group in groups)
            {
                int start = values.Count;
                values.Add(0);
                values.AddRange(group);
                values[start] = values.Count - start;
            }
            return Convert.ToBase64String(SHA256.HashData(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(values))));
        }
        public static IEnumerable<double> ToNumbers(IEnumerable<int> values)
        {
            return values.Select(value => (double)value);
        }
    }
}
