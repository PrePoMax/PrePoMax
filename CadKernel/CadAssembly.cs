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
    // The result of importing a STEP, IGES or BREP assembly in one pass: per part what the split and visualization
    // processes would have written into files. The visualizations of the parts belong to the assembly. GetPartInfo
    // gives what is light about a part and GetPart copies its texts and its visualization, so a caller holds the heavy
    // data of one part at a time; an assembly read part by part from its package changes only this class
    public sealed class CadAssembly : IDisposable
    {
        // Variables                                                                                                                
        private readonly CadAssemblyHandle _handle;
        private readonly object _lock = new object();


        // Constructor                                                                                                              
        private CadAssembly(CadAssemblyHandle handle)
        {
            _handle = handle;
        }


        // Static methods                                                                                                           
        public static CadAssembly Import(string fileName, CadImportOptions options,
                                         Func<CadStageEnum, long, long, bool> progress)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            return Run(options, progress, (ref CadNativeMethods.cadn_import_options nativeOptions,
                                           CadNativeMethods.ProgressCallback callback, out CadAssemblyHandle handle) =>
                CadNativeMethods.cadn_assembly_import(nativeFileName, ref nativeOptions, callback, IntPtr.Zero,
                                                      out handle));
        }
        // One brep as one compound part: part 0 is the compound, its solids and shells follow
        public static CadAssembly ImportCompoundText(string brepText, CadImportOptions options,
                                                     Func<CadStageEnum, long, long, bool> progress)
        {
            if (brepText == null) throw new ArgumentNullException(nameof(brepText));
            byte[] text = CadMarshal.ToUtf8(brepText);
            return Run(options, progress, (ref CadNativeMethods.cadn_import_options nativeOptions,
                                           CadNativeMethods.ProgressCallback callback, out CadAssemblyHandle handle) =>
                CadNativeMethods.cadn_assembly_import_compound_text(text, text.Length - 1, ref nativeOptions, callback,
                                                                    IntPtr.Zero, out handle));
        }
        public static CadAssembly ImportCompoundFile(string fileName, CadImportOptions options,
                                                     Func<CadStageEnum, long, long, bool> progress)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            return Run(options, progress, (ref CadNativeMethods.cadn_import_options nativeOptions,
                                           CadNativeMethods.ProgressCallback callback, out CadAssemblyHandle handle) =>
                CadNativeMethods.cadn_assembly_import_compound_file(nativeFileName, ref nativeOptions, callback,
                                                                    IntPtr.Zero, out handle));
        }
        // One brep as one part named "part", with the .colors file beside it when readCompanion
        public static CadAssembly ImportPartFile(string fileName, bool readCompanion, CadImportOptions options,
                                                 Func<CadStageEnum, long, long, bool> progress)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            return Run(options, progress, (ref CadNativeMethods.cadn_import_options nativeOptions,
                                           CadNativeMethods.ProgressCallback callback, out CadAssemblyHandle handle) =>
                CadNativeMethods.cadn_assembly_import_part_file(nativeFileName, readCompanion ? 1 : 0,
                                                                ref nativeOptions, callback, IntPtr.Zero, out handle));
        }
        public static CadAssembly ReadPackage(string fileName)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            CadNativeLibrary.EnsureLoaded();
            //
            CadAssemblyHandle handle;
            int status = CadNativeMethods.cadn_assembly_read_package(CadMarshal.ToUtf8(fileName), out handle);
            if (status != CadNativeMethods.CADN_OK) handle.Dispose();
            CadMarshal.Check(status);
            return new CadAssembly(handle);
        }
        private delegate int ImportFunction(ref CadNativeMethods.cadn_import_options options,
                                            CadNativeMethods.ProgressCallback callback, out CadAssemblyHandle handle);
        private static CadAssembly Run(CadImportOptions options, Func<CadStageEnum, long, long, bool> progress,
                                       ImportFunction function)
        {
            if (options == null) throw new ArgumentNullException(nameof(options));
            CadNativeLibrary.EnsureLoaded();
            //
            CadNativeMethods.cadn_import_options nativeOptions = new CadNativeMethods.cadn_import_options();
            nativeOptions.struct_size = Marshal.SizeOf<CadNativeMethods.cadn_import_options>();
            nativeOptions.file_kind = (int)options.FileKind;
            nativeOptions.num_of_split_faces = options.NumOfSplitFaces;
            nativeOptions.close_shells = options.CloseShells ? 1 : 0;
            nativeOptions.build_visualization = options.BuildVisualization ? 1 : 0;
            if (options.VisParameters != null) nativeOptions.vis = CadShape.ToNative(options.VisParameters);
            else nativeOptions.vis.struct_size = Marshal.SizeOf<CadNativeMethods.cadn_vis_parameters>();
            //
            CadProgress nativeProgress = new CadProgress(progress);
            CadAssemblyHandle handle;
            int status = function(ref nativeOptions, nativeProgress.Callback, out handle);
            if (status != CadNativeMethods.CADN_OK) handle.Dispose();
            nativeProgress.Check(status);
            return new CadAssembly(handle);
        }


        // Methods                                                                                                                  
        public void WritePackage(string fileName)
        {
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            lock (_lock)
            {
                CheckNotDisposed();
                CadMarshal.Check(CadNativeMethods.cadn_assembly_write_package(_handle, nativeFileName));
            }
        }
        public int GetPartCount()
        {
            lock (_lock)
            {
                CheckNotDisposed();
                int count;
                CadMarshal.Check(CadNativeMethods.cadn_assembly_get_part_count(_handle, out count));
                return count;
            }
        }
        public CadPartInfo GetPartInfo(int index)
        {
            lock (_lock)
            {
                CheckNotDisposed();
                CadNativeMethods.cadn_part_info part;
                CadMarshal.Check(CadNativeMethods.cadn_assembly_get_part(_handle, index, out part));
                return new CadPartInfo(index, (CadPartKindEnum)part.kind, part.number,
                                       CadMarshal.FromUtf8(part.legacy_name), part.parent, (CadStatusEnum)part.status,
                                       part.vis != IntPtr.Zero, CadMarshal.FromUtf8(part.error));
            }
        }
        public CadPartInfo[] GetPartInfos()
        {
            CadPartInfo[] infos = new CadPartInfo[GetPartCount()];
            for (int i = 0; i < infos.Length; i++) infos[i] = GetPartInfo(i);
            return infos;
        }
        public CadPartData GetPart(int index)
        {
            lock (_lock)
            {
                CheckNotDisposed();
                CadNativeMethods.cadn_part_info part;
                CadMarshal.Check(CadNativeMethods.cadn_assembly_get_part(_handle, index, out part));
                //
                CadVisData visData = null;
                if (part.vis != IntPtr.Zero)
                {
                    bool added = false;
                    try
                    {
                        _handle.DangerousAddRef(ref added);
                        visData = CadVis.ReadVisData(part.vis);
                    }
                    finally
                    {
                        if (added) _handle.DangerousRelease();
                    }
                }
                return new CadPartData((CadPartKindEnum)part.kind, part.number, CadMarshal.FromUtf8(part.legacy_name),
                                       part.parent, (CadStatusEnum)part.status,
                                       CadMarshal.FromUtf8(part.brep_text, part.brep_text_length),
                                       CadMarshal.FromUtf8(part.companion_text, part.companion_text_length), visData,
                                       CadMarshal.FromUtf8(part.error));
            }
        }
        public CadPartData[] GetParts()
        {
            CadPartData[] parts = new CadPartData[GetPartCount()];
            for (int i = 0; i < parts.Length; i++) parts[i] = GetPart(i);
            return parts;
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
            CadNativeLibrary.CheckNotFaulted();
            if (_handle.IsClosed) throw new ObjectDisposedException(nameof(CadAssembly));
        }
    }
}
