// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace PrePoMax
{
    // How a CAD file is imported, chosen for the process by the environment variable PREPOMAX_CAD_IMPORT and stored
    // nowhere: files (the parts are added from the files the processes write, the default), data-from-files (the
    // same processes, but the parts are added from their data, as the geometry kernel will give it) or kernel (the
    // geometry kernel)
    internal static class CadImportMode
    {
        // Variables                                                                                                                
        public const string EnvironmentVariableName = "PREPOMAX_CAD_IMPORT";
        private static readonly Lazy<CadImportModeEnum> _current =
            new Lazy<CadImportModeEnum>(() => Parse(Environment.GetEnvironmentVariable(EnvironmentVariableName)));


        // Properties                                                                                                               
        public static CadImportModeEnum Current { get { return _current.Value; } }


        // Static methods                                                                                                           
        public static CadImportModeEnum Parse(string value)
        {
            if (value == null) return CadImportModeEnum.Files;
            //
            value = value.Trim().ToLowerInvariant();
            if (value == "data-from-files") return CadImportModeEnum.DataFromFiles;
            else if (value == "kernel") return CadImportModeEnum.Kernel;
            else return CadImportModeEnum.Files;
        }
    }
}
