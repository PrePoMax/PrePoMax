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
    // cadn_curve_type, GeomAbs_CurveType, the "type" property of an edge in the vis metadata
    public enum CadCurveTypeEnum
    {
        Line = 0,
        Circle = 1,
        Ellipse = 2,
        Hyperbola = 3,
        Parabola = 4,
        Bezier = 5,
        BSpline = 6,
        Offset = 7,
        Other = 8
    }
}
