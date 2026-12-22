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

namespace CaeResults
{
    internal class FrdStreamReader
    {
        // Variables
        private const int BufferSize = 1 << 20;
        private readonly Stream _stream;
        private byte[] _buffer;
        private int _position;
        private int _length;
        private bool _endOfStream;
        private bool _bufferHasRecords;
        private readonly List<byte[]> _buffers = new List<byte[]>();
        private int _bufferIndex;


        // Constructors
        public FrdStreamReader(Stream stream)
        {
            _stream = stream;
            _buffer = new byte[BufferSize];
            _buffers.Add(_buffer);
            _position = 0;
            _length = 0;
            _endOfStream = false;
        }


        // Methods
        // Numerical lines refer to the read buffers until the caller finishes processing this data set.
        public string ReadHeaderLine(List<ReadOnlyMemory<byte>> records)
        {
            while (TryReadLine(out ReadOnlyMemory<byte> line))
            {
                ReadOnlySpan<byte> row = line.Span.TrimStart((byte)' ');
                if (!row.StartsWith("-1"u8) && !row.StartsWith("-2"u8))
                    return Encoding.UTF8.GetString(line.Span);
                records.Add(line);
                _bufferHasRecords = true;
            }
            return null;
        }
        public string ReadLine()
        {
            if (TryReadLine(out ReadOnlyMemory<byte> line)) return Encoding.UTF8.GetString(line.Span);
            return null;
        }
        public void ReleaseRecords(List<ReadOnlyMemory<byte>> records)
        {
            records.Clear();
            _bufferHasRecords = false;
            // Keep the current buffer, including any unread bytes, at the front for the next block.
            _buffers[_bufferIndex] = _buffers[0];
            _buffers[0] = _buffer;
            _bufferIndex = 0;
        }
        private bool TryReadLine(out ReadOnlyMemory<byte> line)
        {
            int lineEnd;
            int searchStart = _position;
            while (true)
            {
                lineEnd = Array.IndexOf(_buffer, (byte)'\n', searchStart, _length - searchStart);
                if (lineEnd >= 0) break;
                //
                searchStart = _length - _position;
                if (!FillBuffer())
                {
                    if (_position == _length)
                    {
                        line = default;
                        return false;
                    }
                    lineEnd = _length;
                    break;
                }
                searchStart += _position;
            }
            int end = lineEnd;
            if (end > _position && _buffer[end - 1] == '\r') end--;
            line = _buffer.AsMemory(_position, end - _position);
            _position = lineEnd < _length ? lineEnd + 1 : lineEnd;
            return true;
        }
        public int ReadBytes(byte[] destination, int offset, int count)
        {
            int read = 0;
            int available;
            while (read < count)
            {
                available = _length - _position;
                if (available == 0)
                {
                    if (!FillBuffer()) break;
                    available = _length - _position;
                }
                available = Math.Min(available, count - read);
                Buffer.BlockCopy(_buffer, _position, destination, offset + read, available);
                _position += available;
                read += available;
            }
            return read;
        }
        public byte[] ReadBytes(int count)
        {
            // Null when the stream ends first
            byte[] bytes = new byte[count];
            if (ReadBytes(bytes, 0, count) < count) return null;
            return bytes;
        }
        private bool FillBuffer()
        {
            if (_endOfStream) return false;
            // Keep the unread bytes
            int unread = _length - _position;
            byte[] previous = _buffer;
            if (_bufferHasRecords)
            {
                // Earlier rows may still be needed by the parallel field parser.
                _bufferIndex++;
                if (_bufferIndex == _buffers.Count) _buffers.Add(new byte[BufferSize]);
                _buffer = _buffers[_bufferIndex];
                _bufferHasRecords = false;
            }
            if (unread >= _buffer.Length)
            {
                _buffer = new byte[checked(unread * 2)];
                _buffers[_bufferIndex] = _buffer;
            }
            if (unread > 0) Buffer.BlockCopy(previous, _position, _buffer, 0, unread);
            _position = 0;
            _length = unread;
            //
            int read = _stream.Read(_buffer, _length, _buffer.Length - _length);
            if (read <= 0)
            {
                _endOfStream = true;
                return false;
            }
            _length += read;
            return true;
        }
    }
}
