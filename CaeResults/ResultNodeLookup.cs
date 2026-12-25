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
using System.IO;
using System.Runtime.InteropServices;

namespace CaeResults
{
    internal sealed class ResultNodeLookup
    {
        // Variables                                                                                                                
        private Dictionary<int, int> _sparse;
        private int _first;
        private int _linearCount;
        private int[] _indices;
        private int[] _labels;


        // Properties                                                                                                               
        internal bool IsCompact { get { return _sparse == null; } }
        public int Count { get { return _sparse?.Count ?? _labels?.Length ?? _indices?.Length ?? _linearCount; } }


        // Constructor                                                                                                              
        private ResultNodeLookup(int first, int[] indices)
        {
            _first = first;
            _indices = indices;
            CompactLinearIndices();
        }
        public ResultNodeLookup(Dictionary<int, int> indices, bool compact)
        {
            _sparse = indices;
            if (!compact || indices.Count == 0) return;
            //
            int min = int.MaxValue;
            int max = int.MinValue;
            foreach (int id in indices.Keys)
            {
                min = Math.Min(min, id);
                max = Math.Max(max, id);
            }
            long range = (long)max - min + 1;
            if (range > 2L * indices.Count || range > Array.MaxLength) return;
            //
            _first = min;
            _indices = new int[(int)range];
            Array.Fill(_indices, -1);
            int position = 0;
            bool consecutive = true;
            foreach (var entry in indices)
            {
                int offset = entry.Key - min;
                _indices[offset] = entry.Value;
                if (offset != position++) consecutive = false;
            }
            // Preserve file order, including geometry nodes with a negative result index.
            if (!consecutive)
            {
                _labels = new int[indices.Count];
                indices.Keys.CopyTo(_labels, 0);
            }
            _sparse = null;
            if (consecutive) CompactLinearIndices();
        }


        // Methods                                                                                                                  
        private void CompactLinearIndices()
        {
            // Ordered result files commonly map each consecutive label to its zero-based row.
            for (int i = 0; i < _indices.Length; i++)
                if (_indices[i] != i) return;
            _linearCount = _indices.Length;
            _indices = null;
        }
        public static ResultNodeLookup Read(BinaryReader reader)
        {
            int count = reader.ReadInt32();
            CaeGlobals.ReadWrite.CheckRemainingBytes(reader, 8L * count);
            // Inspect the labels in place before allocating. Unordered and sparse data keep the dictionary path.
            if (count > 0 && BitConverter.IsLittleEndian && reader.BaseStream is MemoryStream stream &&
                stream.TryGetBuffer(out ArraySegment<byte> buffer))
            {
                ReadOnlySpan<int> pairs = MemoryMarshal.Cast<byte, int>(buffer.AsSpan((int)stream.Position, checked(count * 8)));
                int first = pairs[0];
                int i = 1;
                while (i < count && pairs[2 * i] == (long)first + i) i++;
                if (i == count)
                {
                    int[] indices = new int[count];
                    for (int j = 0; j < count; j++) indices[j] = pairs[2 * j + 1];
                    stream.Position += count * 8;
                    return new ResultNodeLookup(first, indices);
                }
            }
            Dictionary<int, int> sparse = new Dictionary<int, int>(count);
            for (int i = 0; i < count; i++) sparse.Add(reader.ReadInt32(), reader.ReadInt32());
            return new ResultNodeLookup(sparse, true);
        }
        public bool TryGetResultNodeId(int id, out int index)
        {
            if (_sparse != null) return _sparse.TryGetValue(id, out index) && index >= 0;
            int offset = unchecked(id - _first);
            if (_indices == null) index = (uint)offset < (uint)_linearCount ? offset : -1;
            else index = (uint)offset < (uint)_indices.Length ? _indices[offset] : -1;
            return index >= 0;
        }
        public IEnumerator<KeyValuePair<int, int>> GetEnumerator()
        {
            if (_sparse != null)
            {
                foreach (var entry in _sparse) yield return entry;
            }
            else
            {
                int count = Count;
                for (int i = 0; i < count; i++)
                {
                    int id = _labels == null ? _first + i : _labels[i];
                    yield return new KeyValuePair<int, int>(id, _indices == null ? i : _indices[id - _first]);
                }
            }
        }
        public Dictionary<int, int> GetDictionary()
        {
            if (_sparse == null)
            {
                Dictionary<int, int> indices = new Dictionary<int, int>(Count);
                foreach (var entry in this) indices.Add(entry.Key, entry.Value);
                _sparse = indices;
                _indices = null;
                _labels = null;
            }
            return _sparse;
        }
    }
}
