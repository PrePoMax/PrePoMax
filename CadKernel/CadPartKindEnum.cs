// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

namespace CadKernel
{
    // How the split processes named the file of a part: solid_NNNN, compound_solid_NNNN, shell_NNNN, and the solids
    // and shells of a compound numbered as BREP_ASSEMBLY_SPLIT_TO_PARTS numbers them
    public enum CadPartKindEnum
    {
        Solid = 0,
        Compound = 1,
        Shell = 2,
        CompoundSolid = 3,
        CompoundShell = 4,
        Face = 5
    }
}
