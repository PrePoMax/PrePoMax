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
    // The side data of an operation, the side files of the commands today
    public enum CadOperationArrayEnum
    {
        SplitOrigins = 0,               // .origins of BREP_SPLIT: per solid of the result the solid it came from
        CompoundOriginOffsets = 1,      // .origins of BREP_COMPOUND: offsets into CompoundOrigins, one per solid and one
        CompoundOrigins = 2,            // more; the input solids holding each solid of the result
        PiecesCount = 3,                // .pieces of BREP_REMOVE_FACES
        OpenedSolids = 4,               // .opened of BREP_REMOVE_COMPOUND_FACES: pairs of solid and number of files
        RemovedSolids = 5,              // .removed of BREP_REMOVE_COMPOUND_FACES
        InputBodyCounts = 6,            // the solids and the shells of the visualization of each input text
        RemovedRepeatedSolids = 7
    }
}
