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
    // One contiguous range of incident element ids per node, in mesh traversal order.
    internal sealed class NodeElementConnectivity
    {
        // Variables                                                                                                                
        private readonly int _firstNodeId;
        private readonly Dictionary<int, int> _nodeRows;
        private readonly int[] _offsets;
        private readonly int[] _elementIds;


        // Properties                                                                                                               
        internal int RowCount { get { return _offsets.Length - 1; } }
        public ReadOnlySpan<int> this[int nodeId]
        {
            get
            {
                ReadOnlySpan<int> ids = GetElementIds(nodeId);
                if (ids.IsEmpty)
                    throw new KeyNotFoundException("The given key '" + nodeId + "' was not present in the dictionary.");
                return ids;
            }
        }


        // Constructor                                                                                                              
        public NodeElementConnectivity(Dictionary<int, FeElement> elements, int nodeCount, bool unassignedOnly)
        {
            int minId = int.MaxValue;
            int maxId = int.MinValue;
            int count = 0;
            foreach (FeElement element in elements.Values)
            {
                if (unassignedOnly && element.PartId != -1) continue;
                count = checked(count + element.NodeIds.Length);
                foreach (int nodeId in element.NodeIds)
                {
                    if (nodeId < minId) minId = nodeId;
                    if (nodeId > maxId) maxId = nodeId;
                }
            }
            // Index a compact range directly, even if its first label is large. Map widely spaced labels to rows.
            _firstNodeId = minId;
            long range = count == 0 ? 0 : (long)maxId - minId + 1;
            int rowCount;
            if (range <= 4L * Math.Min(nodeCount, count) + 1024 && range < Array.MaxLength) rowCount = (int)range;
            else
            {
                _nodeRows = new Dictionary<int, int>(Math.Min(nodeCount, count));
                foreach (FeElement element in elements.Values)
                {
                    if (unassignedOnly && element.PartId != -1) continue;
                    foreach (int nodeId in element.NodeIds) _nodeRows.TryAdd(nodeId, _nodeRows.Count);
                }
                rowCount = _nodeRows.Count;
            }
            // Count incidences and convert the counts to the first write position of each row.
            _offsets = new int[rowCount + 1];
            foreach (FeElement element in elements.Values)
            {
                if (unassignedOnly && element.PartId != -1) continue;
                foreach (int nodeId in element.NodeIds) _offsets[GetRow(nodeId) + 1]++;
            }
            for (int i = 1; i < rowCount; i++) _offsets[i] += _offsets[i - 1];
            //
            _elementIds = new int[count];
            foreach (var entry in elements)
            {
                FeElement element = entry.Value;
                if (unassignedOnly && element.PartId != -1) continue;
                int id = unassignedOnly ? entry.Key : element.Id;
                foreach (int nodeId in element.NodeIds) _elementIds[_offsets[GetRow(nodeId)]++] = id;
            }
            // The write positions now point just past each row. Shift them to restore the starting offsets.
            Array.Copy(_offsets, 0, _offsets, 1, rowCount);
            _offsets[0] = 0;
        }


        // Methods                                                                                                                  
        internal int GetRow(int nodeId)
        {
            if (_nodeRows == null) return nodeId - _firstNodeId;
            return _nodeRows.TryGetValue(nodeId, out int row) ? row : -1;
        }
        public ReadOnlySpan<int> GetElementIds(int nodeId)
        {
            int row = GetRow(nodeId);
            if ((uint)row >= (uint)(_offsets.Length - 1)) return ReadOnlySpan<int>.Empty;
            return _elementIds.AsSpan(_offsets[row], _offsets[row + 1] - _offsets[row]);
        }
    }
}
