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

namespace CaeResults
{
    internal class FrdDataSet
    {
        // Variables
        private string[] _lines;
        private List<ReadOnlyMemory<byte>> _records;
        private int _binaryFormat;
        private FrdStreamReader _binaryReader;


        // Properties
        public string[] Lines { get { return _lines; } }
        public IReadOnlyList<ReadOnlyMemory<byte>> Records { get { return _records; } }
        public bool IsBinary { get { return _binaryReader != null; } }
        public int BinaryFormat { get { return _binaryFormat; } }
        public FrdStreamReader BinaryReader { get { return _binaryReader; } }


        // Constructors
        public FrdDataSet(string[] lines, List<ReadOnlyMemory<byte>> records)
            : this(lines, 0, null)
        {
            _records = records;
        }
        public FrdDataSet(string[] lines, int binaryFormat, FrdStreamReader binaryReader)
        {
            _lines = lines;
            _binaryFormat = binaryFormat;
            _binaryReader = binaryReader;
        }
    }
}
