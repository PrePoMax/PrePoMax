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
    // What is made of each output of an operation for the model to import: nothing, one part (its visualization), a
    // compound (divided with the split count and split to its solids and shells, each visualized), by the number of
    // solids (one: a part, more: a compound), every body of the output a part of its own, or the replace of a split
    // surface (the body counts and a part or a compound by the kind of the input)
    public enum CadImportFormEnum
    {
        None = 0,
        Part = 1,
        Compound = 2,
        BySolidCount = 3,
        PartsOfAssembly = 4,
        SurfaceReplace = 5,
        // The compound of the solids an operation kept: a compound for more than one solid, a part for one and nothing
        // for none, as the deletion of the faces of a compound replaces it
        KeptSolids = 6
    }
}
