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
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CaeGlobals
{
    public static class ReadWrite
    {
        // Int[]
        public static void WriteToBinaryStream(int[] data, BinaryWriter bw)
        {
            if (data == null)
            {
                bw.Write(-1);
            }
            else
            {
                bw.Write(data.Length);
                for (int i = 0; i < data.Length; i++) bw.Write(data[i]);
            }
        }
        public static void ReadFromBinaryStream(out int[] data, BinaryReader br)
        {
            int numOfEntries = br.ReadInt32();
            if (numOfEntries <= -1) data = null;
            else
            {
                CheckRemainingBytes(br, 4L * numOfEntries);
                data = new int[numOfEntries];
                if (!TryCopyFromMemoryStream(br, data, 4L * numOfEntries))
                {
                    for (int i = 0; i < data.Length; i++) data[i] = br.ReadInt32();
                }
            }
        }
        // Double[]
        public static void WriteToBinaryStream(double[] data, BinaryWriter bw)
        {
            if (data == null)
            {
                bw.Write(-1);
            }
            else
            {
                bw.Write(data.Length);
                for (int i = 0; i < data.Length; i++) bw.Write(data[i]);
            }
        }
        public static void ReadFromBinaryStream(out double[] data, BinaryReader br)
        {
            int numOfEntries = br.ReadInt32();
            if (numOfEntries <= -1) data = null;
            else
            {
                CheckRemainingBytes(br, 8L * numOfEntries);
                data = new double[numOfEntries];
                if (!TryCopyFromMemoryStream(br, data, 8L * numOfEntries))
                {
                    for (int i = 0; i < data.Length; i++) data[i] = br.ReadDouble();
                }
            }
        }
        // Int[][]
        public static void WriteToBinaryStream(this int[][] data, BinaryWriter bw)
        {
            if (data == null)
            {
                bw.Write(-1);
            }
            else
            {
                bw.Write(data.Length);
                for (int i = 0; i < data.Length; i++) WriteToBinaryStream(data[i], bw);
            }
        }
        public static void ReadFromBinaryStream(out int[][] data, BinaryReader br)
        {
            int numOfEntries = br.ReadInt32();
            if (numOfEntries <= -1) data = null;
            else
            {
                CheckRemainingBytes(br, 4L * numOfEntries);
                data = new int[numOfEntries][];
                if (!TryCopyFromMemoryStream(br, data))
                {
                    for (int i = 0; i < data.Length; i++) ReadFromBinaryStream(out data[i], br);
                }
            }
        }
        private static bool TryCopyFromMemoryStream(BinaryReader br, int[][] data)
        {
            MemoryStream stream = br.BaseStream as MemoryStream;
            ArraySegment<byte> buffer;
            if (!BitConverter.IsLittleEndian || stream == null || !stream.TryGetBuffer(out buffer)) return false;
            //
            byte[] bytes = buffer.Array;
            int end = buffer.Offset + buffer.Count;
            int position = buffer.Offset + (int)stream.Position;
            int numOfEntries;
            for (int i = 0; i < data.Length; i++)
            {
                if (position + 4 > end) throw new EndOfStreamException();
                numOfEntries = BitConverter.ToInt32(bytes, position);
                position += 4;
                if (numOfEntries <= -1) continue;
                //
                if (position + 4L * numOfEntries > end) throw new EndOfStreamException();
                data[i] = new int[numOfEntries];
                Buffer.BlockCopy(bytes, position, data[i], 0, 4 * numOfEntries);
                position += 4 * numOfEntries;
            }
            stream.Position = position - buffer.Offset;
            return true;
        }
        // A count read from a damaged file fails as reading past its end would, before anything is allocated for it
        public static void CheckRemainingBytes(BinaryReader br, long numOfBytes)
        {
            Stream stream = br.BaseStream;
            if (numOfBytes < 0 || (stream.CanSeek && numOfBytes > stream.Length - stream.Position))
                throw new EndOfStreamException();
        }
        // An array read from memory is copied as a block of bytes rather than value by value, which the values written
        // in the byte order of the machine allow
        public static bool TryCopyFromMemoryStream(BinaryReader br, Array data, long numOfBytes)
        {
            MemoryStream stream = br.BaseStream as MemoryStream;
            ArraySegment<byte> buffer;
            if (!BitConverter.IsLittleEndian || stream == null || !stream.TryGetBuffer(out buffer)) return false;
            //
            long position = stream.Position;
            if (position + numOfBytes > buffer.Count) throw new EndOfStreamException();
            Buffer.BlockCopy(buffer.Array, buffer.Offset + (int)position, data, 0, (int)numOfBytes);
            stream.Position = position + numOfBytes;
            return true;
        }
    }
}
