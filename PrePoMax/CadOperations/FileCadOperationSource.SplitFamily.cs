// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using CadKernel;

namespace PrePoMax
{
    // Work package B: split (all tools) and its preview, split a face by two points, split periodic faces, fuse faces,
    // repair and its preview. A command moves here from the Controller when its operation is switched
    internal partial class FileCadOperationSource
    {
        // Methods                                                                                                                  
        private bool TryRunSplitFamily(CadOperationRequest request, string workDirectory, ref string[] outputFileNames,
                                       ref string error, ref bool cancelled)
        {
            return false;
        }
    }
}
