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
    // Where a geometry operation runs: today's processes (FileCadOperationSource) or the geometry kernel worker
    // (KernelCadOperationSource). Run answers with a result that failed when the operation could not be made; a result
    // that failed with no error means the user was told already (no work directory) and the part is left as it was
    internal interface ICadOperationSource
    {
        // Methods                                                                                                                  
        CadOperationResult Run(CadOperationRequest request);
    }
}
