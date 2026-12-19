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

namespace CadKernel
{
    // A shape of the library, read from the text of a .brep. The library lets one thread at a time use a shape, so
    // the calls on one shape are serialized here; different shapes may be used at once
    public sealed class CadShape : IDisposable
    {
        // Variables                                                                                                                
        private readonly CadShapeHandle _handle;
        private readonly object _lock = new object();


        // Constructor                                                                                                              
        private CadShape(CadShapeHandle handle)
        {
            _handle = handle;
        }


        // Static methods                                                                                                           
        public static CadShape FromBrepText(string brepText)
        {
            if (brepText == null) throw new ArgumentNullException(nameof(brepText));
            CadNativeLibrary.EnsureLoaded();
            //
            byte[] text = CadMarshal.ToUtf8(brepText);
            CadShapeHandle handle;
            int status = CadNativeMethods.cadn_shape_read_brep_text(text, text.Length - 1, out handle);
            return Create(status, handle);
        }
        public static CadShape FromBrepFile(string fileName, bool readCompanion)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            CadNativeLibrary.EnsureLoaded();
            //
            CadShapeHandle handle;
            int status = CadNativeMethods.cadn_shape_read_brep_file(CadMarshal.ToUtf8(fileName), readCompanion ? 1 : 0,
                                                                     out handle);
            return Create(status, handle);
        }
        private static CadShape Create(int status, CadShapeHandle handle)
        {
            if (status != CadNativeMethods.CADN_OK)
            {
                handle.Dispose();
                CadMarshal.Check(status);
            }
            return new CadShape(handle);
        }


        // Methods                                                                                                                  
        public void SetCompanionText(string companionText)
        {
            if (companionText == null) throw new ArgumentNullException(nameof(companionText));
            byte[] text = CadMarshal.ToUtf8(companionText);
            lock (_lock)
            {
                CheckNotDisposed();
                CadMarshal.Check(CadNativeMethods.cadn_shape_set_companion_text(_handle, text, text.Length - 1));
            }
        }
        public string WriteBrepText()
        {
            lock (_lock)
            {
                CheckNotDisposed();
                return CadMarshal.GetString((byte[] buffer, long capacity, out long required) =>
                    CadNativeMethods.cadn_shape_write_brep_text(_handle, buffer, capacity, out required));
            }
        }
        public CadEntityCounts GetEntityCounts()
        {
            lock (_lock)
            {
                CheckNotDisposed();
                CadNativeMethods.cadn_entity_counts counts;
                CadMarshal.Check(CadNativeMethods.cadn_shape_get_entity_counts(_handle, out counts));
                return new CadEntityCounts(counts.solids, counts.shells, counts.faces, counts.wires, counts.edges,
                                           counts.vertices);
            }
        }
        // Triangulates the shape, which keeps the triangulation, and builds the metadata and the face blocks of the
        // .vis; progress returns true to cancel
        public CadVis BuildVis(CadVisParameters parameters, Func<CadStageEnum, long, long, bool> progress)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            CadNativeMethods.cadn_vis_parameters nativeParameters = ToNative(parameters);
            CadProgress nativeProgress = new CadProgress(progress);
            lock (_lock)
            {
                CheckNotDisposed();
                CadVisHandle handle;
                int status = CadNativeMethods.cadn_vis_build(_handle, ref nativeParameters, nativeProgress.Callback,
                                                             IntPtr.Zero, out handle);
                if (status != CadNativeMethods.CADN_OK) handle.Dispose();
                nativeProgress.Check(status);
                return new CadVis(handle);
            }
        }
        public CadVisData BuildVisData(CadVisParameters parameters, Func<CadStageEnum, long, long, bool> progress)
        {
            using (CadVis vis = BuildVis(parameters, progress)) return vis.GetVisData();
        }
        public void Dispose()
        {
            lock (_lock)
            {
                _handle.Dispose();
            }
        }
        private void CheckNotDisposed()
        {
            if (_handle.IsClosed) throw new ObjectDisposedException(nameof(CadShape));
        }
        internal static CadNativeMethods.cadn_vis_parameters ToNative(CadVisParameters parameters)
        {
            CadNativeMethods.cadn_vis_parameters nativeParameters = new CadNativeMethods.cadn_vis_parameters();
            nativeParameters.struct_size = Marshal.SizeOf<CadNativeMethods.cadn_vis_parameters>();
            nativeParameters.linear_deflection = parameters.LinearDeflection;
            nativeParameters.relative = parameters.Relative ? 1 : 0;
            nativeParameters.angular_deflection = parameters.AngularDeflection;
            return nativeParameters;
        }
    }
}
