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
    // cadn_surface_type, GeomAbs_SurfaceType, the "type" property of a face in the vis metadata
    public enum CadSurfaceTypeEnum
    {
        Plane = 0,
        Cylinder = 1,
        Cone = 2,
        Sphere = 3,
        Torus = 4,
        Bezier = 5,
        BSpline = 6,
        Revolution = 7,
        Extrusion = 8,
        Offset = 9,
        Other = 10
    }
}
