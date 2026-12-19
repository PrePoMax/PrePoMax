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
    // Where the parts of an imported CAD file come from. A compound part is followed by its solids and shells, whose
    // ParentIndex is its index; it carries the text of the shape with its closed faces divided, and they carry the
    // visualization. The parts are added in the order of their legacy names (CadPartTree)
    internal interface ICadPartSource
    {
        // Methods                                                                                                                  
        // splitCommand is STEP_, IGES_ or BREP_ASSEMBLY_SPLIT_TO_COMPOUNDS. Null when the file could not be split, after
        // the error was shown
        CadPartData[] ImportAssembly(string assemblyFileName, string splitCommand, int numOfSplitFaces);
        // The whole .brep file is one compound, as a compound made of parts or by an operation is
        CadPartData[] ImportCompound(string brepFileName, int numOfSplitFaces);
    }
}
