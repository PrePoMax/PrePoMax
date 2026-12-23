// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.IO;

namespace FileInOut.Input
{
    // Reads significant INP lines without allocating a string for each mesh record. A span is valid until the next read.
    internal sealed class InpLineReader
    {
        // Variables                                                                                                                
        private readonly StreamReader _reader;
        private readonly string[] _lines;
        private char[] _buffer;
        private int _start;
        private int _end;


        // Properties                                                                                                               
        public int Remaining { get; private set; }


        // Constructors                                                                                                             
        public InpLineReader(string[] lines)
        {
            _lines = lines;
            Remaining = lines.Length - 1;
        }
        public InpLineReader(StreamReader reader)
        {
            _reader = reader;
            _buffer = new char[32768];
        }


        // Methods                                                                                                                  
        public void BeginBlock(int count)
        {
            Remaining = count;
        }
        public ReadOnlySpan<char> ReadRow()
        {
            if (Remaining == 0) throw new IndexOutOfRangeException();
            int remaining = Remaining--;
            if (_lines != null) return _lines[_lines.Length - remaining];
            ReadOnlySpan<char> row = ReadLine();
            if (row.IsEmpty || (row.Length > 1 && row[0] == '*'))
                throw new InvalidDataException("The INP file changed while reading.");
            return row;
        }
        public ReadOnlySpan<char> ReadLine()
        {
            while (true)
            {
                ReadOnlySpan<char> text = _buffer.AsSpan(_start, _end - _start);
                int length = text.IndexOfAny('\r', '\n');
                if (length < 0)
                {
                    // Carry an unfinished row into the next buffer, including a final row without a newline.
                    if (text.Length == _buffer.Length) Array.Resize(ref _buffer, checked(_buffer.Length * 2));
                    text.CopyTo(_buffer);
                    _start = 0;
                    _end = text.Length;
                    int read = _reader.Read(_buffer, _end, _buffer.Length - _end);
                    if (read > 0)
                    {
                        _end += read;
                        continue;
                    }
                    if (_end == 0) return default;
                    text = _buffer.AsSpan(0, _end);
                    _start = _end;
                }
                else
                {
                    _start += length + 1;
                    text = text.Slice(0, length);
                }
                if (!text.IsEmpty && !text.StartsWith("**", StringComparison.Ordinal)) return text;
            }
        }
    }
}
