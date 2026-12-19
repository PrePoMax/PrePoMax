// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace CadKernel
{
    // Loads cadNative.dll on first use from Meshers\Netgen beside the executable, where it sits with the OpenCASCADE
    // libraries it depends on. It is loaded by its full path with the search path altered to its own folder, so those
    // libraries are found there and not in the lib folder or on the PATH, and the DllImport declarations of this
    // assembly are resolved to that module. Nothing is loaded before the first call
    public static class CadNativeLibrary
    {
        // Variables                                                                                                                
        private const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;
        private static readonly object _loadLock = new object();
        private static volatile bool _loaded;
        private static IntPtr _module;
        private static string _libraryDirectory;
        private static CadKernelException _loadException;
        private static int _numOfThreads;
        private static CadNativeMethods.LogCallback _logCallback;
        private static volatile string _faultMessage;
        private static volatile string _versionKey;
        //
        public const string FatalErrorText = "The geometry kernel met a fatal error and cannot be used for the rest of " +
                                             "this session. Save the model and restart PrePoMax.";


        // Events
        // Raised on the thread of the library call that logs, with no lock of the library held, so calls on several
        // threads raise it at the same time: a handler must be thread-safe, must not call the library and should not
        // throw (a throwing handler is skipped, the others still get the text). It may wait for another thread, the
        // user interface thread included, since the library holds nothing while it runs
        public static event Action<CadLogLevelEnum, string> LogMessage;
        // Raised once, on the thread of the call that met the access violation, with the message of the library
        public static event Action<string> Faulted;


        // Properties
        public static bool IsLoaded { get { return _loaded; } }
        // A call met an access violation. OpenCASCADE translated it and the process works on, but the state of the
        // library is unknown, so every later call is refused until the process ends
        public static bool IsFaulted { get { return _faultMessage != null; } }
        public static string FaultMessage { get { return _faultMessage; } }
        public static string LibraryDirectory
        {
            get
            {
                if (_libraryDirectory != null) return _libraryDirectory;
                return Path.Combine(Path.GetDirectoryName(Environment.ProcessPath), "Meshers", "Netgen");
            }
            set
            {
                lock (_loadLock)
                {
                    if (_module != IntPtr.Zero)
                        throw new InvalidOperationException("The folder of cadNative.dll cannot change once it is loaded.");
                    _libraryDirectory = value;
                    _loadException = null;
                }
            }
        }
        public static string LibraryPath { get { return Path.Combine(LibraryDirectory, CadNativeMethods.LibraryName); } }
        // The size of the thread pool of OpenCASCADE, a setting of the whole process taken when the library is loaded;
        // 0 uses every logical processor
        public static int NumOfThreads
        {
            get { return _numOfThreads; }
            set
            {
                lock (_loadLock)
                {
                    if (_module != IntPtr.Zero)
                        throw new InvalidOperationException("The number of threads cannot change once cadNative.dll is " +
                                                            "loaded.");
                    _numOfThreads = Math.Max(value, 0);
                }
            }
        }


        // Constructors                                                                                                             
        static CadNativeLibrary()
        {
            NativeLibrary.SetDllImportResolver(typeof(CadNativeLibrary).Assembly, Resolve);
        }


        // Methods                                                                                                                  
        public static void EnsureLoaded()
        {
            CheckNotFaulted();
            if (_loaded) return;
            lock (_loadLock)
            {
                if (_loaded) return;
                if (_loadException != null) throw _loadException;
                //
                try
                {
                    CadNativeMethods.CheckStructureLayouts();
                    // The version is read through the export, before any declaration binds to the module, so a library
                    // of another version is freed again and a library in another folder can still be loaded
                    IntPtr module = Load();
                    try
                    {
                        CheckApiVersion(module);
                    }
                    catch
                    {
                        FreeLibrary(module);
                        throw;
                    }
                    _module = module;
                    //
                    CadNativeMethods.cadn_init_options options = new CadNativeMethods.cadn_init_options();
                    options.struct_size = Marshal.SizeOf<CadNativeMethods.cadn_init_options>();
                    options.num_of_threads = _numOfThreads;
                    options.reserved = 0;
                    CadMarshal.Check(CadNativeMethods.cadn_init(ref options));
                    //
                    _logCallback = OnLog;
                    CadMarshal.Check(CadNativeMethods.cadn_set_log_callback(_logCallback, IntPtr.Zero));
                    _loaded = true;
                }
                catch (EntryPointNotFoundException ex)
                {
                    _loadException = new CadKernelException(CadStatusEnum.LibraryNotLoaded,
                                                            "The geometry kernel library lacks a function: " +
                                                            LibraryPath + " - " + ex.Message, ex);
                    throw _loadException;
                }
                catch (CadKernelException ex)
                {
                    _loadException = ex;
                    throw;
                }
            }
        }
        // Loads the library if it can: false, without an exception, when it is missing, of another version or fails
        public static bool TryLoad()
        {
            try
            {
                EnsureLoaded();
                return true;
            }
            catch (CadKernelException)
            {
                return false;
            }
        }
        // The number of fatal faults the library counted in this process (cad_native.h), -1 for a library that does not
        // count them. For diagnostics only: the policy rests on the status of each call. It answers after a fault too
        public static long GetFaultCount()
        {
            if (!_loaded) EnsureLoaded();
            IntPtr address;
            if (!NativeLibrary.TryGetExport(_module, "cadn_get_fault_count", out address)) return -1;
            long count;
            if (CadNativeMethods.cadn_get_fault_count(out count) != CadNativeMethods.CADN_OK) return -1;
            return count;
        }
        public static string GetOcctVersion()
        {
            EnsureLoaded();
            return CadMarshal.GetString(CadNativeMethods.cadn_get_occt_version);
        }
        // The API version and the OpenCASCADE version, which name the reader that qualified a text
        public static string GetVersionKey()
        {
            string versionKey = _versionKey;
            if (versionKey == null)
            {
                versionKey = "api " + CadNativeMethods.ApiVersion + ", OCCT " + GetOcctVersion();
                _versionKey = versionKey;
            }
            return versionKey;
        }
        // Whether the library has a function, for a function a later build adds; false when it cannot be loaded
        public static bool HasExport(string functionName)
        {
            try
            {
                EnsureLoaded();
                IntPtr address;
                return NativeLibrary.TryGetExport(_module, functionName, out address);
            }
            catch (CadKernelException)
            {
                return false;
            }
        }
        public static void CheckNotFaulted()
        {
            string faultMessage = _faultMessage;
            if (faultMessage != null)
                throw new CadKernelException(CadStatusEnum.Faulted, FatalErrorText + " The first fatal error: " +
                                             faultMessage);
        }
        internal static void SetFaulted(string message)
        {
            lock (_loadLock)
            {
                if (_faultMessage != null) return;
                _faultMessage = string.IsNullOrEmpty(message) ? "access violation" : message;
            }
            try
            {
                Faulted?.Invoke(_faultMessage);
            }
            catch
            {
            }
        }
        private static unsafe void CheckApiVersion(IntPtr module)
        {
            IntPtr address;
            if (!NativeLibrary.TryGetExport(module, "cadn_get_api_version", out address))
                throw new CadKernelException(CadStatusEnum.LibraryNotLoaded,
                                             "The geometry kernel library lacks cadn_get_api_version: " + LibraryPath);
            int apiVersion = ((delegate* unmanaged[Cdecl]<int>)address)();
            if (apiVersion != CadNativeMethods.ApiVersion)
                throw new CadKernelException(CadStatusEnum.LibraryNotLoaded,
                                             "The geometry kernel library has API version " + apiVersion +
                                             ", PrePoMax needs version " + CadNativeMethods.ApiVersion + ": " + LibraryPath);
        }
        private static IntPtr Load()
        {
            string path = LibraryPath;
            if (!File.Exists(path))
                throw new CadKernelException(CadStatusEnum.LibraryNotLoaded,
                                             "The geometry kernel library is missing: " + path);
            IntPtr module = LoadLibraryEx(path, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH);
            if (module == IntPtr.Zero)
            {
                string reason = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                throw new CadKernelException(CadStatusEnum.LibraryNotLoaded,
                                             "The geometry kernel library could not be loaded: " + path + " - " + reason);
            }
            return module;
        }
        // Every DllImport of cadNative.dll binds to the module loaded by its full path, never to one found by name
        private static IntPtr Resolve(string libraryName, Assembly assembly, DllImportSearchPath? searchPath)
        {
            if (libraryName != CadNativeMethods.LibraryName) return IntPtr.Zero;
            if (_module == IntPtr.Zero)
                throw new CadKernelException(CadStatusEnum.LibraryNotLoaded,
                                             "The geometry kernel library was called before it was loaded.");
            return _module;
        }
        // The handlers are read once, so a handler added or removed on another thread meanwhile neither breaks the call
        // nor is called half; the message is valid only during the call and is copied first
        private static void OnLog(IntPtr userData, int level, IntPtr message)
        {
            Action<CadLogLevelEnum, string> handlers = Volatile.Read(ref LogMessage);
            if (handlers == null) return;
            string text;
            try
            {
                text = CadMarshal.FromUtf8(message);
            }
            catch
            {
                return;
            }
            foreach (Action<CadLogLevelEnum, string> handler in handlers.GetInvocationList())
            {
                try
                {
                    handler((CadLogLevelEnum)level, text);
                }
                catch
                {
                }
            }
        }
        //
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FreeLibrary(IntPtr module);
    }
}
