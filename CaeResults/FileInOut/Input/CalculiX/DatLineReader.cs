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

namespace CaeResults
{
    internal sealed class DatLineReader
    {
        // Variables                                                                                                                
        private readonly StreamReader _reader;
        private readonly List<char[]> _buffers;
        private int _index;
        private int _position;
        private int _length;


        // Constructor                                                                                                              
        public DatLineReader(StreamReader reader)
        {
            _reader = reader;
            _buffers = new List<char[]> { new char[32768] };
        }


        // Methods                                                                                                                  
        public string ReadTrimmedLine()
        {
            ReleaseRows();
            return TryReadRow(out ReadOnlyMemory<char> row) ? row.Span.TrimStart().ToString() : null;
        }
        // Row slices remain valid until the caller finishes parsing the block.
        private void ReleaseRows()
        {
            if (_index == 0) return;
            (_buffers[0], _buffers[_index]) = (_buffers[_index], _buffers[0]);
            _index = 0;
        }
        public bool TryReadRow(out ReadOnlyMemory<char> row)
        {
            if (_position == _length)
            {
                if (_length != 0)
                {
                    _index++;
                    if (_index == _buffers.Count) _buffers.Add(new char[_buffers[0].Length]);
                }
                _position = 0;
                _length = _reader.Read(_buffers[_index]);
                if (_length == 0)
                {
                    row = default;
                    return false;
                }
            }
            char[] buffer = _buffers[_index];
            int count = buffer.AsSpan(_position, _length - _position).IndexOfAny('\r', '\n');
            if (count < 0)
            {
                // Let StreamReader finish a line crossing the buffer boundary, even if it spans many buffers.
                row = string.Concat(buffer.AsSpan(_position, _length - _position), _reader.ReadLine().AsSpan()).AsMemory();
                _position = _length;
                return true;
            }
            row = buffer.AsMemory(_position, count);
            _position += count;
            if (buffer[_position++] == '\r')
            {
                if (_position < _length)
                {
                    if (buffer[_position] == '\n') _position++;
                }
                else if (_reader.Peek() == '\n') _reader.Read();
            }
            return true;
        }
    }
}
