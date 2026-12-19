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
using CadKernel;

namespace PrePoMax
{
    // The parts of an imported CAD file in the order they are added in: the order Directory.GetFiles listed the
    // files the split processes wrote, which on NTFS is the order of the file names compared without regard to case.
    // The files of one split share their stem, so the legacy names with the extension give the same order
    internal class CadPartTree
    {
        // Variables                                                                                                                
        private readonly CadPartInfo[] _parts;
        private readonly int[] _topLevelPartIndices;
        private readonly Dictionary<int, int[]> _subPartIndices;


        // Properties                                                                                                               
        public CadPartInfo[] Parts { get { return _parts; } }


        // Constructor                                                                                                              
        public CadPartTree(ICadPartList partList)
        {
            if (partList == null) throw new ArgumentNullException(nameof(partList));
            //
            CadPartInfo[] parts = new CadPartInfo[partList.Count];
            for (int i = 0; i < parts.Length; i++) parts[i] = partList.GetInfo(i);
            _parts = parts;
            List<int> topLevelPartIndices = new List<int>();
            Dictionary<int, List<int>> subPartIndices = new Dictionary<int, List<int>>();
            List<int> indices;
            for (int i = 0; i < parts.Length; i++)
            {
                int parentIndex = parts[i].ParentIndex;
                if (parentIndex < 0) topLevelPartIndices.Add(i);
                else
                {
                    if (parentIndex >= parts.Length || parentIndex == i)
                        throw new ArgumentException("The part " + parts[i].LegacyName + " has an invalid parent.");
                    if (!subPartIndices.TryGetValue(parentIndex, out indices))
                    {
                        indices = new List<int>();
                        subPartIndices.Add(parentIndex, indices);
                    }
                    indices.Add(i);
                }
            }
            //
            _topLevelPartIndices = SortByLegacyFileName(topLevelPartIndices);
            _subPartIndices = new Dictionary<int, int[]>();
            foreach (var entry in subPartIndices) _subPartIndices.Add(entry.Key, SortByLegacyFileName(entry.Value));
        }


        // Methods                                                                                                                  
        public int[] GetTopLevelPartIndices()
        {
            return (int[])_topLevelPartIndices.Clone();
        }
        public int[] GetSubPartIndices(int partIndex)
        {
            int[] indices;
            if (_subPartIndices.TryGetValue(partIndex, out indices)) return (int[])indices.Clone();
            return new int[0];
        }
        // The parts that carry a visualization in the order they are added: a compound is replaced by its sub parts
        public int[] GetAddingOrder(int[] partIndices)
        {
            List<int> order = new List<int>();
            foreach (int partIndex in partIndices)
            {
                if (_parts[partIndex].Kind == CadPartKindEnum.Compound) order.AddRange(GetAddingOrder(GetSubPartIndices(partIndex)));
                else order.Add(partIndex);
            }
            return order.ToArray();
        }
        private int[] SortByLegacyFileName(List<int> indices)
        {
            string[] keys = new string[indices.Count];
            for (int i = 0; i < keys.Length; i++) keys[i] = _parts[indices[i]].LegacyName + ".brep";
            // A stable sort, so parts of the same name keep the order they came in
            int[] positions = new int[keys.Length];
            for (int i = 0; i < positions.Length; i++) positions[i] = i;
            Array.Sort(positions, (a, b) =>
            {
                int comparison = StringComparer.OrdinalIgnoreCase.Compare(keys[a], keys[b]);
                return comparison != 0 ? comparison : a.CompareTo(b);
            });
            int[] sortedIndices = new int[positions.Length];
            for (int i = 0; i < positions.Length; i++) sortedIndices[i] = indices[positions[i]];
            return sortedIndices;
        }
    }
}
