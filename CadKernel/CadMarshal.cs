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

namespace CadKernel
{
    // Conversions between the managed values of the wrapper and the strings and arrays of the cadNative C API, and the
    // status of every call turned into an exception carrying the last error of the library
    internal static class CadMarshal
    {
        // Variables                                                                                                                
        private static readonly Encoding _encoding = new UTF8Encoding(false, false);


        // Callbacks                                                                                                                
        public delegate int StringGetter(byte[] buffer, int capacity, out int required);
        public delegate int LongStringGetter(byte[] buffer, long capacity, out long required);


        // Methods                                                                                                                  
        // Status
        // An access violation is fatal: the kernel is marked faulted and refuses every later call
        public static void Check(int status)
        {
            if (status == CadNativeMethods.CADN_OK) return;
            CadStatusEnum statusEnum = (CadStatusEnum)status;
            string lastError = GetLastError();
            if (status == CadNativeMethods.CADN_ERROR_ACCESS_VIOLATION)
            {
                CadNativeLibrary.SetFaulted(lastError);
                throw new CadKernelException(statusEnum, CadNativeLibrary.FatalErrorText + " " + lastError);
            }
            throw new CadKernelException(statusEnum, statusEnum + ": " + lastError);
        }
        // Read on the thread of the failed call, right after it, as the library keeps one last error per thread
        public static string GetLastError()
        {
            try
            {
                int required;
                int status = CadNativeMethods.cadn_get_last_error(null, 0, out required);
                if (status != CadNativeMethods.CADN_ERROR_BUFFER_TOO_SMALL && status != CadNativeMethods.CADN_OK)
                    return "The error message of the geometry kernel could not be read.";
                if (required <= 0) return string.Empty;
                byte[] buffer = new byte[required];
                if (CadNativeMethods.cadn_get_last_error(buffer, buffer.Length, out required) != CadNativeMethods.CADN_OK)
                    return "The error message of the geometry kernel could not be read.";
                return FromUtf8(buffer);
            }
            catch (Exception ex)
            {
                return "The error message of the geometry kernel could not be read: " + ex.Message;
            }
        }
        // Strings in
        public static byte[] ToUtf8(string text)
        {
            if (text == null) throw new ArgumentNullException(nameof(text));
            byte[] bytes = new byte[_encoding.GetByteCount(text) + 1];
            _encoding.GetBytes(text, 0, text.Length, bytes, 0);
            return bytes;
        }
        // Strings out. A buffer is asked for twice: for the size with no buffer, then for the text, the zero
        // terminator included in the size
        public static string GetString(StringGetter getter)
        {
            int required;
            int status = getter(null, 0, out required);
            if (status != CadNativeMethods.CADN_ERROR_BUFFER_TOO_SMALL) Check(status);
            if (required <= 0) return string.Empty;
            byte[] buffer = new byte[required];
            Check(getter(buffer, buffer.Length, out required));
            return FromUtf8(buffer);
        }
        public static string GetString(LongStringGetter getter)
        {
            long required;
            int status = getter(null, 0, out required);
            if (status != CadNativeMethods.CADN_ERROR_BUFFER_TOO_SMALL) Check(status);
            if (required <= 0) return string.Empty;
            byte[] buffer = new byte[CheckArrayLength(required, "text")];
            Check(getter(buffer, buffer.Length, out required));
            return FromUtf8(buffer);
        }
        public static string FromUtf8(byte[] buffer)
        {
            int length = Array.IndexOf(buffer, (byte)0);
            if (length < 0) length = buffer.Length;
            return _encoding.GetString(buffer, 0, length);
        }
        public static unsafe string FromUtf8(IntPtr text)
        {
            if (text == IntPtr.Zero) return null;
            byte* bytes = (byte*)text;
            int length = 0;
            while (bytes[length] != 0) length++;
            return _encoding.GetString(bytes, length);
        }
        public static unsafe string FromUtf8(IntPtr text, long length)
        {
            if (text == IntPtr.Zero || length <= 0) return string.Empty;
            return _encoding.GetString((byte*)text, CheckArrayLength(length, "text"));
        }
        // Arrays out
        public static double[] ToDoubleArray(IntPtr values, long count, string name)
        {
            double[] result = new double[CheckArrayLength(count, name)];
            if (result.Length > 0) Marshal.Copy(CheckPointer(values, name), result, 0, result.Length);
            return result;
        }
        public static int[] ToIntArray(IntPtr values, long count, string name)
        {
            int[] result = new int[CheckArrayLength(count, name)];
            if (result.Length > 0) Marshal.Copy(CheckPointer(values, name), result, 0, result.Length);
            return result;
        }
        public static int CheckArrayLength(long count, string name)
        {
            if (count < 0 || count > Array.MaxLength)
                throw new CadKernelException(CadStatusEnum.Internal, "The geometry kernel returned " + count + " " +
                                             name + ", more than an array can hold.");
            return (int)count;
        }
        public static IntPtr CheckPointer(IntPtr values, string name)
        {
            if (values == IntPtr.Zero)
                throw new CadKernelException(CadStatusEnum.Internal, "The geometry kernel returned no " + name + ".");
            return values;
        }
    }
}
