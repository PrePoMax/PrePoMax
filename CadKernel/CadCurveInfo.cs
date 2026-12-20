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
    // The curve of an edge as cadn_edge_get_curve gives it, located; TMin and TMax are the range of the edge
    public class CadCurveInfo
    {
        // Variables                                                                                                                
        private readonly CadCurveTypeEnum _type;
        private readonly bool _reversed;
        private readonly bool _periodic;
        private readonly bool _closed;
        private readonly bool _degenerated;
        private readonly double _tMin;
        private readonly double _tMax;
        private readonly double _period;
        private readonly double[] _location;
        private readonly double[] _direction;
        private readonly double[] _xDirection;
        private readonly double _radius;
        private readonly double _minorRadius;


        // Properties                                                                                                               
        public CadCurveTypeEnum Type { get { return _type; } }
        public bool Reversed { get { return _reversed; } }
        public bool Periodic { get { return _periodic; } }
        public bool Closed { get { return _closed; } }
        public bool Degenerated { get { return _degenerated; } }
        public double TMin { get { return _tMin; } }
        public double TMax { get { return _tMax; } }
        public double Period { get { return _period; } }
        public double[] Location { get { return (double[])_location.Clone(); } }
        public double[] Direction { get { return (double[])_direction.Clone(); } }
        public double[] XDirection { get { return (double[])_xDirection.Clone(); } }
        public double Radius { get { return _radius; } }
        public double MinorRadius { get { return _minorRadius; } }


        // Constructor                                                                                                              
        internal unsafe CadCurveInfo(CadNativeMethods.cadn_curve_info info)
        {
            _type = (CadCurveTypeEnum)info.type;
            _reversed = info.reversed != 0;
            _periodic = info.periodic != 0;
            _closed = info.closed != 0;
            _degenerated = info.degenerated != 0;
            _tMin = info.t_min;
            _tMax = info.t_max;
            _period = info.period;
            _location = new double[] { info.location[0], info.location[1], info.location[2] };
            _direction = new double[] { info.direction[0], info.direction[1], info.direction[2] };
            _xDirection = new double[] { info.x_direction[0], info.x_direction[1], info.x_direction[2] };
            _radius = info.radius;
            _minorRadius = info.minor_radius;
        }
    }
}
