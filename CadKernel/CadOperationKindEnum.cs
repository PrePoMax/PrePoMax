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
    // The geometry operations of NetGenMesher, one per command they replace
    public enum CadOperationKindEnum
    {
        Transform = 0,              // BREP_TRANSFORM
        ReverseFaces = 1,           // BREP_REVERSE_FACES
        ConvertShellToSolid = 2,    // BREP_CONVERT_SHELL_TO_SOLID
        ConvertSolidToShell = 3,    // BREP_CONVERT_SOLID_TO_SHELL
        OffsetFaces = 4,            // BREP_OFFSET_FACES
        SplitFaceTwoPoints = 5,     // BREP_SPLIT_A_FACE_USING_TWO_POINTS
        Split = 6,                  // BREP_SPLIT
        SplitPreview = 7,           // BREP_SPLIT_PREVIEW
        Defeature = 8,              // BREP_DEFEATURE
        DefeatureCompound = 9,      // BREP_DEFEATURE_COMPOUND
        FuseFaces = 10,             // BREP_FUSE_FACES
        Repair = 11,                // BREP_REPAIR
        RepairPreview = 12,         // BREP_REPAIR_PREVIEW
        SplitClosedFaces = 13,      // BREP_SPLIT_CLOSED_FACES
        RemoveFaces = 14,           // BREP_REMOVE_FACES
        RemoveCompoundFaces = 15,   // BREP_REMOVE_COMPOUND_FACES
        RemoveSolids = 16,          // BREP_REMOVE_SOLIDS
        MergeSolids = 17,           // BREP_MERGE_SOLIDS
        Compound = 18,              // BREP_COMPOUND
        SaveAsStep = 19,            // SAVE_BREP_AS_STEP
        StepAssembly = 20,          // STEP_ASSEMBLY
        BrepAssembly = 21,          // BREP_ASSEMBLY
        Import = 22                 // no command: the text of the shape input is the result, for the import forms alone
    }
}
