// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Threading.Tasks;

namespace CaeGlobals
{
    // The CRC-32 of zlib and PNG (polynomial 0xEDB88320, reflected), which detects a damaged chunk or journal frame.
    // Computed eight bytes at a time with eight tables, since the result chunks are tens of megabytes.
    public static class PmxCrc32
    {
        // Variables                                                                                                                
        private static readonly uint[] _tables = CreateTables();
        private const int _parallelPartLength = 4 << 20;


        // Methods                                                                                                                  
        private static uint[] CreateTables()
        {
            uint[] tables = new uint[8 * 256];
            for (uint i = 0; i < 256; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++) value = (value & 1) != 0 ? 0xEDB88320u ^ (value >> 1) : value >> 1;
                tables[i] = value;
            }
            for (int t = 1; t < 8; t++)
            {
                for (int i = 0; i < 256; i++)
                {
                    uint previous = tables[(t - 1) * 256 + i];
                    tables[t * 256 + i] = tables[previous & 0xFF] ^ (previous >> 8);
                }
            }
            return tables;
        }
        public static uint Compute(byte[] bytes)
        {
            return Compute(bytes, 0, bytes.Length);
        }
        // A large block is split between threads and the CRCs of its parts are combined as zlib's crc32_combine does
        public static uint Compute(byte[] bytes, int offset, int count)
        {
            int numOfParts = Math.Min(Environment.ProcessorCount, count / _parallelPartLength);
            if (numOfParts < 2) return ComputeSequentially(bytes, offset, count);
            //
            int partLength = count / numOfParts;
            uint[] crcs = new uint[numOfParts];
            Parallel.For(0, numOfParts, i =>
            {
                int length = i == numOfParts - 1 ? count - i * partLength : partLength;
                crcs[i] = ComputeSequentially(bytes, offset + i * partLength, length);
            });
            uint crc = crcs[0];
            for (int i = 1; i < numOfParts; i++)
                crc = Combine(crc, crcs[i], i == numOfParts - 1 ? count - i * partLength : partLength);
            return crc;
        }
        private static uint ComputeSequentially(byte[] bytes, int offset, int count)
        {
            uint[] t = _tables;
            uint crc = 0xFFFFFFFFu;
            int i = offset;
            int end = offset + count;
            for (; i + 8 <= end; i += 8)
            {
                uint low = crc ^ (uint)(bytes[i] | bytes[i + 1] << 8 | bytes[i + 2] << 16 | bytes[i + 3] << 24);
                uint high = (uint)(bytes[i + 4] | bytes[i + 5] << 8 | bytes[i + 6] << 16 | bytes[i + 7] << 24);
                crc = t[7 * 256 + (low & 0xFF)] ^ t[6 * 256 + ((low >> 8) & 0xFF)] ^
                      t[5 * 256 + ((low >> 16) & 0xFF)] ^ t[4 * 256 + (low >> 24)] ^
                      t[3 * 256 + (high & 0xFF)] ^ t[2 * 256 + ((high >> 8) & 0xFF)] ^
                      t[256 + ((high >> 16) & 0xFF)] ^ t[high >> 24];
            }
            for (; i < end; i++) crc = t[(crc ^ bytes[i]) & 0xFF] ^ (crc >> 8);
            return ~crc;
        }
        // The CRC of two blocks one after the other from the CRCs of the blocks and the length of the second one
        private static uint Combine(uint crc1, uint crc2, long length2)
        {
            if (length2 <= 0) return crc1;
            //
            uint[] even = new uint[32];
            uint[] odd = new uint[32];
            odd[0] = 0xEDB88320u;
            uint row = 1;
            for (int n = 1; n < 32; n++)
            {
                odd[n] = row;
                row <<= 1;
            }
            MatrixSquare(even, odd);
            MatrixSquare(odd, even);
            do
            {
                MatrixSquare(even, odd);
                if ((length2 & 1) != 0) crc1 = MatrixTimes(even, crc1);
                length2 >>= 1;
                if (length2 == 0) break;
                //
                MatrixSquare(odd, even);
                if ((length2 & 1) != 0) crc1 = MatrixTimes(odd, crc1);
                length2 >>= 1;
            }
            while (length2 != 0);
            return crc1 ^ crc2;
        }
        private static uint MatrixTimes(uint[] matrix, uint vector)
        {
            uint sum = 0;
            for (int i = 0; vector != 0; i++, vector >>= 1)
            {
                if ((vector & 1) != 0) sum ^= matrix[i];
            }
            return sum;
        }
        private static void MatrixSquare(uint[] square, uint[] matrix)
        {
            for (int n = 0; n < 32; n++) square[n] = MatrixTimes(matrix, matrix[n]);
        }
    }
}
