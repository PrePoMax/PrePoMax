// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace CadKernel
{
    // The result of an operation: the shapes it made, each taken out once and then owned by the caller, and the side
    // data the command writes into side files. Disposing releases the shapes not taken
    public sealed class CadResult : IDisposable
    {
        // Variables                                                                                                                
        private readonly CadResultHandle _handle;
        private readonly object _lock = new object();


        // Constructor                                                                                                              
        private CadResult(CadResultHandle handle)
        {
            _handle = handle;
        }


        // Static methods                                                                                                           
        internal static CadResult Create(int status, CadResultHandle handle)
        {
            if (status != CadNativeMethods.CADN_OK)
            {
                handle.Dispose();
                CadMarshal.Check(status);
            }
            return new CadResult(handle);
        }


        // Methods                                                                                                                  
        public int GetShapeCount()
        {
            int count = 0;
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_result_get_shape_count(_handle, out count)));
            return count;
        }
        public CadShape TakeShape(int index)
        {
            CadShape shape = null;
            Use(() =>
            {
                CadShapeHandle handle;
                int status = CadNativeMethods.cadn_result_take_shape(_handle, index, out handle);
                shape = CadShape.Create(status, handle);
            });
            return shape;
        }
        public CadShape[] TakeShapes()
        {
            CadShape[] shapes = new CadShape[GetShapeCount()];
            try
            {
                for (int i = 0; i < shapes.Length; i++) shapes[i] = TakeShape(i);
            }
            catch
            {
                foreach (CadShape shape in shapes) shape?.Dispose();
                throw;
            }
            return shapes;
        }
        // An array the operation does not give is empty
        public int[] GetArray(CadResultArrayEnum array)
        {
            int[] values = null;
            Use(() =>
            {
                IntPtr nativeValues;
                long count;
                CadMarshal.Check(CadNativeMethods.cadn_result_get_array(_handle, (int)array, out nativeValues,
                                                                        out count));
                values = count == 0 ? new int[0] : CadMarshal.ToIntArray(nativeValues, count, array.ToString());
            });
            return values;
        }
        public void Dispose()
        {
            lock (_lock)
            {
                _handle.Dispose();
            }
        }
        private void Use(Action action)
        {
            CadNativeLibrary.CheckNotFaulted();
            lock (_lock)
            {
                if (_handle.IsClosed) throw new ObjectDisposedException(nameof(CadResult));
                action();
            }
        }
    }
}
