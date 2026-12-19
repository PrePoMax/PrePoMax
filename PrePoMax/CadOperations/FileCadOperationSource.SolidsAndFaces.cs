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
    // Work package C: defeature, delete faces of a part and of a compound, remove and merge solids, offset faces. A
    // command moves here from the Controller when its operation is switched
    internal partial class FileCadOperationSource
    {
        // Methods                                                                                                                  
        private bool TryRunSolidsAndFaces(CadOperationRequest request, string workDirectory, ref string[] outputFileNames,
                                          ref string error, ref bool cancelled)
        {
            return false;
        }
        // Null when the operation is not one of work package C
        private CadOperationResult RunSolidsAndFaces(CadOperationRequest request, string workDirectory)
        {
            return null;
        }
    }
}
