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
using System.Text;

namespace GmshCommon
{
    // Conversions between the managed arguments of the wrapper and the arrays and strings of the Gmsh C API. Every
    // array the C API returns was allocated by gmshMalloc and is released with gmshFree by the caller
    internal static class GmshMarshal
    {
        // Variables                                                                                                                
        private static readonly Encoding _encoding = Encoding.UTF8;


        // Methods                                                                                                                  
        public static void Check(int ierr)
        {
            if (ierr != 0) throw new GmshException(GetLastErrorMessage());
        }
        public static string GetLastErrorMessage()
        {
            IntPtr error;
            int ierr;
            GmshNativeMethods.gmshLoggerGetLastError(out error, out ierr);
            try
            {
                if (ierr != 0) return "Could not get last error";
                return ToManaged(error);
            }
            finally
            {
                Free(error);
            }
        }
        // Strings
        public static byte[] ToNative(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            byte[] bytes = new byte[_encoding.GetByteCount(text) + 1];
            _encoding.GetBytes(text, 0, text.Length, bytes, 0);
            return bytes;
        }
        public static string ToManaged(IntPtr text)
        {
            if (text == IntPtr.Zero) return string.Empty;
            int length = 0;
            while (Marshal.ReadByte(text, length) != 0) length++;
            byte[] bytes = new byte[length];
            Marshal.Copy(text, bytes, 0, length);
            return _encoding.GetString(bytes);
        }
        public static string[] ToStringArray(IntPtr texts, IntPtr count)
        {
            string[] result = new string[(int)count];
            for (int i = 0; i < result.Length; i++) result[i] = ToManaged(Marshal.ReadIntPtr(texts, i * IntPtr.Size));
            return result;
        }
        // Dim tags
        public static int[] ToNative(Tuple<int, int>[] dimTags)
        {
            int[] result = new int[dimTags.Length * 2];
            for (int i = 0; i < dimTags.Length; i++)
            {
                result[2 * i] = dimTags[i].Item1;
                result[2 * i + 1] = dimTags[i].Item2;
            }
            return result;
        }
        public static Tuple<int, int>[] ToDimTags(IntPtr dimTags, IntPtr count)
        {
            int[] values = ToIntArray(dimTags, count);
            Tuple<int, int>[] result = new Tuple<int, int>[values.Length / 2];
            for (int i = 0; i < result.Length; i++) result[i] = new Tuple<int, int>(values[2 * i], values[2 * i + 1]);
            return result;
        }
        public static Tuple<int, int>[][] ToDimTagsArrays(IntPtr arrays, IntPtr counts, IntPtr count)
        {
            Tuple<int, int>[][] result = new Tuple<int, int>[(int)count][];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = ToDimTags(Marshal.ReadIntPtr(arrays, i * IntPtr.Size),
                                      Marshal.ReadIntPtr(counts, i * IntPtr.Size));
            }
            return result;
        }
        // Arrays out
        public static int[] ToIntArray(IntPtr values, IntPtr count)
        {
            int[] result = new int[(int)count];
            if (result.Length > 0) Marshal.Copy(values, result, 0, result.Length);
            return result;
        }
        public static double[] ToDoubleArray(IntPtr values, IntPtr count)
        {
            double[] result = new double[(int)count];
            if (result.Length > 0) Marshal.Copy(values, result, 0, result.Length);
            return result;
        }
        public static IntPtr[] ToIntPtrArray(IntPtr values, IntPtr count)
        {
            IntPtr[] result = new IntPtr[(int)count];
            if (result.Length > 0) Marshal.Copy(values, result, 0, result.Length);
            return result;
        }
        public static IntPtr[][] ToIntPtrArrays(IntPtr arrays, IntPtr counts, IntPtr count)
        {
            IntPtr[][] result = new IntPtr[(int)count][];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = ToIntPtrArray(Marshal.ReadIntPtr(arrays, i * IntPtr.Size),
                                          Marshal.ReadIntPtr(counts, i * IntPtr.Size));
            }
            return result;
        }
        // Arrays of arrays in
        public static GCHandle[] Pin(IntPtr[][] arrays, out IntPtr[] pointers, out IntPtr[] counts)
        {
            counts = new IntPtr[arrays.Length];
            for (int i = 0; i < arrays.Length; i++) counts[i] = (IntPtr)arrays[i].Length;
            pointers = new IntPtr[arrays.Length];
            GCHandle[] handles = new GCHandle[arrays.Length];
            try
            {
                for (int i = 0; i < arrays.Length; i++)
                {
                    handles[i] = GCHandle.Alloc(arrays[i], GCHandleType.Pinned);
                    pointers[i] = handles[i].AddrOfPinnedObject();
                }
            }
            catch
            {
                Unpin(handles);
                throw;
            }
            return handles;
        }
        public static void Unpin(GCHandle[] handles)
        {
            if (handles == null) return;
            foreach (GCHandle handle in handles) if (handle.IsAllocated) handle.Free();
        }
        // Release
        public static void Free(IntPtr pointer)
        {
            if (pointer != IntPtr.Zero) GmshNativeMethods.gmshFree(pointer);
        }
        public static void Free(IntPtr arrays, IntPtr count)
        {
            if (arrays == IntPtr.Zero) return;
            for (int i = 0; i < (int)count; i++) Free(Marshal.ReadIntPtr(arrays, i * IntPtr.Size));
            GmshNativeMethods.gmshFree(arrays);
        }
    }
}
