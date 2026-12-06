// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using DynamicTypeDescriptor;
using CaeGlobals;

namespace CaeMesh
{
    /// <summary>
    /// The edges of a face meshed free by the gmsh shell mesher that get a row of quads along them: none, the holes - every
    /// boundary loop of the face but the outer one, with the edges inside the face -, or every edge of the face.
    /// </summary>
    [PmxType(2170)]
    public enum GmshBoundaryLayerEnum
    {
        [StandardValue("None", DisplayName = "None")]
        None,
        //
        [StandardValue("Holes", DisplayName = "Holes")]
        Holes,
        //
        [StandardValue("All", DisplayName = "All edges")]
        All
    }
}
