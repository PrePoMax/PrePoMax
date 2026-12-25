// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Runtime.InteropServices;

namespace CaeResults
{
    internal sealed class DisplayExtrema
    {
        // Variables                                                                                                                
        private ResultNodeLookup _lookup;
        private int[] _labels;
        private float[] _values;
        private int _start;
        private int _minId;
        private int _maxId;
        private float _min;
        private float _max;
        private bool _firstNaN;


        // Methods                                                                                                                  
        public bool TryRead(ResultNodeLookup lookup, int[] labels, float[] values, float[] extremes,
                            out int minId, out int maxId, out bool firstNaN)
        {
            minId = _minId;
            maxId = _maxId;
            firstNaN = _firstNaN;
            // Both the labels and component arrays are mutable. A compact lookup stays immutable until expanded.
            if (_lookup != lookup || _values == null || _start > values.Length - _values.Length ||
                !labels.AsSpan().SequenceEqual(_labels) ||
                !MemoryMarshal.AsBytes(values.AsSpan(_start, _values.Length)).SequenceEqual(MemoryMarshal.AsBytes(_values.AsSpan())))
                return false;
            extremes[0] = _min;
            extremes[1] = _max;
            return true;
        }
        public void Store(ResultNodeLookup lookup, int[] labels, float[] values, int start, int end,
                          float[] extremes, int minId, int maxId, bool firstNaN)
        {
            int length = end - start + 1;
            if (start < 0 || end < start || length > labels.Length * 2 || end >= values.Length) return;
            if (_labels == null || _labels.Length != labels.Length) _labels = new int[labels.Length];
            if (_values == null || _values.Length != length) _values = new float[length];
            labels.CopyTo(_labels, 0);
            values.AsSpan(start, length).CopyTo(_values);
            _start = start;
            _lookup = lookup;
            _minId = minId;
            _maxId = maxId;
            _firstNaN = firstNaN;
            _min = extremes[0];
            _max = extremes[1];
        }
    }
}
