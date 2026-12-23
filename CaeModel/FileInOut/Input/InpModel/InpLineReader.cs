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
using System.Text;
using CaeGlobals;

namespace FileInOut.Input
{
    // Reads significant INP lines without allocating a string for each mesh record. A span is valid until the next read.
    internal sealed class InpLineReader : IDisposable
    {
        // Variables                                                                                                                
        private readonly StreamReader _reader;
        private readonly string[] _lines;
        private readonly string _fileName;
        private readonly List<string> _errors;
        private readonly ReadOnlyMemory<char>[] _batch;
        private readonly InpLineReader _continuation;
        private readonly InpLineReader _parent;
        private InpLineReader _current;
        private int _lineNumber;
        private bool _skipInclude;
        private bool _afterCr;
        private char[] _buffer;
        private int _start;
        private int _end;


        // Properties                                                                                                               
        public int Remaining { get; private set; }


        // Constructors                                                                                                             
        public InpLineReader(ReadOnlyMemory<char>[] batch, int count, InpLineReader continuation)
        {
            _batch = batch;
            _continuation = continuation;
            Remaining = count;
        }
        public InpLineReader(string[] lines)
        {
            _lines = lines;
            Remaining = lines.Length - 1;
        }
        public InpLineReader(StreamReader reader, string fileName, List<string> errors, InpLineReader parent = null)
        {
            _reader = reader;
            _fileName = fileName;
            _errors = errors;
            _parent = parent;
            _current = this;
            _buffer = new char[parent == null ? 32768 : 4096];
        }


        // Methods                                                                                                                  
        public void BeginBlock(int count)
        {
            Remaining = count;
        }
        public ReadOnlySpan<char> ReadRow()
        {
            if (_batch != null)
            {
                if (Remaining == 0) return _continuation.ReadRow();
                Remaining--;
                return _batch[_start++].Span;
            }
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
                if (!_current.TryReadLine(out ReadOnlySpan<char> line))
                {
                    if (_current == this) return default;
                    _current._reader.Dispose();
                    _current = _current._parent;
                    continue;
                }
                // Match the original expansion cursor, which resumed one physical line after the splice.
                if (!_skipInclude && line.StartsWith('*') && line.StartsWith("*INCLUDE", StringComparison.CurrentCultureIgnoreCase)
                    && TryOpenInclude(line))
                {
                    _skipInclude = true;
                    continue;
                }
                _skipInclude = false;
                _lineNumber++;
                if (!line.IsEmpty && !line.StartsWith("**", StringComparison.Ordinal)) return line;
            }
        }
        private bool TryOpenInclude(ReadOnlySpan<char> line)
        {
            string[] record = line.ToString().Split('=', StringSplitOptions.RemoveEmptyEntries);
            if (record.Length != 2)
            {
                _errors?.Add("Line " + _lineNumber + ": Unsupported line formatting for the include keyword");
                return false;
            }
            string path = record[1].Trim();
            if (!File.Exists(path)) path = Path.Combine(Path.GetDirectoryName(_fileName), path);
            if (!File.Exists(path))
            {
                _errors?.Add("Line " + _lineNumber + ": The include file does not exist.");
                return false;
            }
            path = Path.GetFullPath(path);
            for (InpLineReader source = _current; source != null; source = source._parent)
            {
                if (string.Equals(path, source._fileName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Circular INP include: " + path);
            }
            if (!Tools.WaitForFileToUnlock(path, 5000)) throw new IOException("Unable to read " + path);
            FileStream file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            _current = new InpLineReader(new StreamReader(file, Encoding.UTF8, true, 4096), path, null, _current);
            return true;
        }
        public void Dispose()
        {
            // The caller owns the root stream. Close outstanding includes on early exit.
            while (_current != null && _current != this)
            {
                _current._reader.Dispose();
                _current = _current._parent;
            }
        }
        private bool TryReadLine(out ReadOnlySpan<char> line)
        {
            while (true)
            {
                ReadOnlySpan<char> text = _buffer.AsSpan(_start, _end - _start);
                if (_afterCr && !text.IsEmpty)
                {
                    _afterCr = false;
                    if (text[0] == '\n')
                    {
                        _start++;
                        text = text.Slice(1);
                    }
                }
                int length = text.IndexOfAny('\r', '\n');
                if (length >= 0)
                {
                    _afterCr = text[length] == '\r';
                    _start += length + 1;
                    line = text.Slice(0, length);
                    return true;
                }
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
                line = _buffer.AsSpan(0, _end);
                _start = _end;
                return !line.IsEmpty;
            }
        }
    }
}
