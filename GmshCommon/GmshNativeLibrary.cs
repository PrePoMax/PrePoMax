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
using System.Runtime.InteropServices;

namespace GmshCommon
{
    // Loads the Gmsh library from the folder of this assembly by its full path, so the DllImport declarations bind to
    // the module already loaded wherever the executable sits
    internal static class GmshNativeLibrary
    {
        // Variables                                                                                                                
        private const uint LOAD_WITH_ALTERED_SEARCH_PATH = 0x00000008;
        private static readonly object _loadLock = new object();
        private static volatile bool _loaded;


        // Properties                                                                                                               
        public static string LibraryPath
        {
            get
            {
                string directory = Path.GetDirectoryName(typeof(GmshNativeLibrary).Assembly.Location);
                return Path.Combine(directory, GmshNativeMethods.LibraryName);
            }
        }


        // Methods                                                                                                                  
        public static void EnsureLoaded()
        {
            if (_loaded) return;
            lock (_loadLock)
            {
                if (_loaded) return;
                //
                string path = LibraryPath;
                if (!File.Exists(path)) throw new GmshException("The Gmsh library is missing: " + path);
                IntPtr module = LoadLibraryEx(path, IntPtr.Zero, LOAD_WITH_ALTERED_SEARCH_PATH);
                if (module == IntPtr.Zero)
                {
                    string reason = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    throw new GmshException("The Gmsh library could not be loaded: " + path + " - " + reason);
                }
                _loaded = true;
            }
        }
        //
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibraryEx(string fileName, IntPtr file, uint flags);
    }
}
