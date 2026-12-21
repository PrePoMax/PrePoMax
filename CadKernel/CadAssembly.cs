// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace CadKernel
{
    // The result of importing a STEP, IGES or BREP assembly in one pass: per part what the split and visualization
    // processes would have written into files. The visualizations of the parts belong to the assembly. GetPartInfo
    // gives what is light about a part and GetPart copies its texts and its visualization, so a caller holds the heavy
    // data of one part at a time. An assembly read from a package reads a part from the file when it is asked for, so
    // the file stays in place until the assembly is released. The imports run in the worker process, so in PrePoMax
    // only ReadPackage is public
    public sealed class CadAssembly : IDisposable
    {
        // Variables                                                                                                                
        private readonly CadAssemblyHandle _handle;
        private readonly object _lock = new object();
        private byte[][] _visTopologyKeys;
        private long[] _visNumOfTriangles;


        // Constructor                                                                                                              
        private CadAssembly(CadAssemblyHandle handle)
        {
            _handle = handle;
        }


        // Static methods                                                                                                           
        internal static CadAssembly Import(string fileName, CadImportOptions options,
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
        internal static CadAssembly ImportCompoundText(string brepText, CadImportOptions options,
                                                     Func<CadStageEnum, long, long, bool> progress)
        {
            if (brepText == null) throw new ArgumentNullException(nameof(brepText));
            byte[] text = CadMarshal.ToUtf8(brepText);
            return Run(options, progress, (ref CadNativeMethods.cadn_import_options nativeOptions,
                                           CadNativeMethods.ProgressCallback callback, out CadAssemblyHandle handle) =>
                CadNativeMethods.cadn_assembly_import_compound_text(text, text.Length - 1, ref nativeOptions, callback,
                                                                    IntPtr.Zero, out handle));
        }
        internal static CadAssembly ImportCompoundFile(string fileName, CadImportOptions options,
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
        internal static CadAssembly ImportPartFile(string fileName, bool readCompanion, CadImportOptions options,
                                                 Func<CadStageEnum, long, long, bool> progress)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            return Run(options, progress, (ref CadNativeMethods.cadn_import_options nativeOptions,
                                           CadNativeMethods.ProgressCallback callback, out CadAssemblyHandle handle) =>
                CadNativeMethods.cadn_assembly_import_part_file(nativeFileName, readCompanion ? 1 : 0,
                                                                ref nativeOptions, callback, IntPtr.Zero, out handle));
        }
        // The parts of an output of an operation result, which the result owns: the assembly is valid while the result
        // is and is never released by this object
        internal static CadAssembly FromResultParts(IntPtr parts)
        {
            if (parts == IntPtr.Zero) throw new ArgumentNullException(nameof(parts));
            return new CadAssembly(new CadAssemblyHandle(parts, false));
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
        internal void WritePackage(string fileName)
        {
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_assembly_write_package(_handle, nativeFileName)));
        }
        public int GetPartCount()
        {
            int count = 0;
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_assembly_get_part_count(_handle, out count)));
            return count;
        }
        // The light data of a part, read without loading the part
        public CadPartInfo GetPartInfo(int index)
        {
            CadPartInfo info = null;
            Use(() =>
            {
                CadNativeMethods.cadn_part_summary summary;
                CadMarshal.Check(CadNativeMethods.cadn_assembly_get_part_summary(_handle, index, out summary));
                info = new CadPartInfo(index, (CadPartKindEnum)summary.kind, summary.number,
                                       CadMarshal.FromUtf8(summary.legacy_name), summary.parent,
                                       (CadStatusEnum)summary.status, summary.has_vis != 0,
                                       CadMarshal.FromUtf8(summary.error));
            });
            return info;
        }
        public CadPartInfo[] GetPartInfos()
        {
            CadPartInfo[] infos = new CadPartInfo[GetPartCount()];
            for (int i = 0; i < infos.Length; i++) infos[i] = GetPartInfo(i);
            return infos;
        }
        // Copies the texts and the visualization of a part, loading it from the package when it is not loaded; a
        // part block that is damaged on disk fails here. Different parts may be copied on different threads at once
        public CadPartData GetPart(int index)
        {
            CadPartData data = null;
            Use(() =>
            {
                CadNativeMethods.cadn_part_info part;
                CadMarshal.Check(CadNativeMethods.cadn_assembly_get_part(_handle, index, out part));
                CadVisData visData = part.vis != IntPtr.Zero ? CadVis.ReadVisData(part.vis) : null;
                data = new CadPartData((CadPartKindEnum)part.kind, part.number, CadMarshal.FromUtf8(part.legacy_name),
                                       part.parent, (CadStatusEnum)part.status,
                                       CadMarshal.FromUtf8(part.brep_text, part.brep_text_length),
                                       CadMarshal.FromUtf8(part.companion_text, part.companion_text_length), visData,
                                       CadMarshal.FromUtf8(part.error));
            });
            return data;
        }
        // Frees the heavy data of a part; a part of a package is loaded again by GetPart
        public void UnloadPart(int index)
        {
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_assembly_unload_part(_handle, index)));
        }
        public CadPartData GetPartAndUnload(int index)
        {
            try
            {
                return GetPart(index);
            }
            finally
            {
                UnloadPart(index);
            }
        }
        public CadPartData[] GetParts()
        {
            CadPartData[] parts = new CadPartData[GetPartCount()];
            for (int i = 0; i < parts.Length; i++) parts[i] = GetPart(i);
            return parts;
        }
        // Loads and unloads every part, which reads and checks the block of every part of a package: null when all
        // of them are sound, else why the first one that is not failed. The topology key of every visualization is
        // taken meanwhile. The parts are loaded on several threads, and what failed is answered in the order of the
        // parts, as if they were loaded one after the other
        public string VerifyParts()
        {
            int count = GetPartCount();
            byte[][] visTopologyKeys = new byte[count][];
            long[] visNumOfTriangles = new long[count];
            Exception[] exceptions = new Exception[count];
            ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) };
            Parallel.For(0, count, options, i =>
            {
                try
                {
                    Use(() =>
                    {
                        CadMarshal.Check(CadNativeMethods.cadn_assembly_load_part(_handle, i));
                        CadNativeMethods.cadn_part_info part;
                        CadMarshal.Check(CadNativeMethods.cadn_assembly_get_part(_handle, i, out part));
                        if (part.vis != IntPtr.Zero)
                        {
                            visTopologyKeys[i] = CadVis.ComputeTopologyKey(part.vis);
                            visNumOfTriangles[i] = CadVis.GetNumOfTriangles(part.vis);
                        }
                    });
                    UnloadPart(i);
                }
                catch (Exception ex)
                {
                    exceptions[i] = ex;
                }
            });
            for (int i = 0; i < count; i++)
            {
                if (exceptions[i] == null) continue;
                CadKernelException kernelException = exceptions[i] as CadKernelException;
                if (kernelException == null || kernelException.Status == CadStatusEnum.Faulted ||
                    kernelException.Status == CadStatusEnum.AccessViolation)
                    ExceptionDispatchInfo.Capture(exceptions[i]).Throw();
                return "part " + (i + 1) + " of " + count + ": " + kernelException.Message;
            }
            _visTopologyKeys = visTopologyKeys;
            _visNumOfTriangles = visNumOfTriangles;
            return null;
        }
        // The topology key of the visualization of a part when VerifyParts found all parts sound, else null: parts
        // with equal keys are placements of the same visualization, which may differ only in their coordinates and
        // in their geometry texts
        public byte[] GetVisTopologyKey(int index)
        {
            return _visTopologyKeys != null ? _visTopologyKeys[index] : null;
        }
        // The number of triangles of the visualization of a part when VerifyParts found all parts sound, else -1
        public long GetVisNumOfTriangles(int index)
        {
            return _visNumOfTriangles != null ? _visNumOfTriangles[index] : -1;
        }
        public void Dispose()
        {
            lock (_lock)
            {
                _handle.Dispose();
            }
        }
        // The handle is held for the call, so the assembly is not released under it; calls on different parts run at
        // the same time, as the library allows
        private void Use(Action action)
        {
            CadNativeLibrary.CheckNotFaulted();
            bool added = false;
            try
            {
                lock (_lock)
                {
                    if (_handle.IsClosed) throw new ObjectDisposedException(nameof(CadAssembly));
                    _handle.DangerousAddRef(ref added);
                }
                action();
            }
            finally
            {
                if (added) _handle.DangerousRelease();
            }
        }
    }
}
