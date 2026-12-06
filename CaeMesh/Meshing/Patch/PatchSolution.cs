// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;
using System.Linq;

namespace CaeMesh
{
    /// <summary>
    /// The cuts that split a region of a PatchGraph into patches, with the worst scaled Jacobian of their trial grids and
    /// the mean of their mean scaled Jacobians weighted by their areas.
    /// </summary>
    public class PatchSolution
    {
        // Variables
        private readonly List<PatchCut> _cuts;
        private readonly double _minQuality;
        private readonly double _meanQuality;
        private readonly double _area;


        // Properties
        public List<PatchCut> Cuts { get { return _cuts; } }
        public double MinQuality { get { return _minQuality; } }
        public double MeanQuality { get { return _meanQuality; } }
        public double Area { get { return _area; } }


        // Constructors
        public PatchSolution(List<PatchCut> cuts, double minQuality, double meanQuality, double area)
        {
            _cuts = cuts;
            _minQuality = minQuality;
            _meanQuality = meanQuality;
            _area = area;
        }
    }
}
