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
    // One entry per visible cell, including repeated element IDs on the boundary of a solid.
    internal sealed class VisualizationCellIndex
    {
        // Variables                                                                                                                
        private readonly int[] _ids;
        private readonly int[] _first;
        private readonly int[] _next;


        // Constructor                                                                                                              
        public VisualizationCellIndex(int[] ids)
        {
            _ids = (int[])ids.Clone();
            _first = new int[ids.Length / 2 + 1];
            _next = new int[ids.Length];
            Array.Fill(_first, -1);
            for (int i = 0; i < ids.Length; i++)
            {
                int bucket = (int)((uint)ids[i] % (uint)_first.Length);
                _next[i] = _first[bucket];
                _first[bucket] = i;
            }
        }


        // Methods                                                                                                                  
        public bool Matches(int[] ids)
        {
            // CellIds is publicly mutable, including during renumbering.
            return ids.AsSpan().SequenceEqual(_ids);
        }
        public void Find(HashSet<int> elementIds, List<int> indices)
        {
            indices.Clear();
            foreach (int id in elementIds)
            {
                int bucket = (int)((uint)id % (uint)_first.Length);
                for (int i = _first[bucket]; i >= 0; i = _next[i])
                {
                    if (_ids[i] == id) indices.Add(i);
                }
            }
            // Preserve the original traversal order even for unordered selections.
            indices.Sort();
        }
    }
}
