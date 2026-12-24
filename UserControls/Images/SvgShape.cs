// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace UserControls
{
    internal sealed class SvgShape
    {
        // Variables                                                                                                                
        public GraphicsPath Path;
        public Color Fill;
        public Color Stroke;
        public float StrokeWidth;
        public LineJoin LineJoin;
        public LineCap LineCap;
    }
}
