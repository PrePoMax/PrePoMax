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
    // The surface of a face as cadn_face_get_surface gives it: the parameters of the vis metadata, located. A field
    // the type does not use is 0
    public class CadSurfaceInfo
    {
        // Variables                                                                                                                
        private readonly CadSurfaceTypeEnum _type;
        private readonly bool _reversed;
        private readonly bool _uPeriodic;
        private readonly bool _vPeriodic;
        private readonly double _uMin;
        private readonly double _uMax;
        private readonly double _vMin;
        private readonly double _vMax;
        private readonly double _uPeriod;
        private readonly double _vPeriod;
        private readonly double[] _location;
        private readonly double[] _axis;
        private readonly double[] _xDirection;
        private readonly double _radius;
        private readonly double _minorRadius;
        private readonly double _semiAngle;


        // Properties                                                                                                               
        public CadSurfaceTypeEnum Type { get { return _type; } }
        public bool Reversed { get { return _reversed; } }
        public bool UPeriodic { get { return _uPeriodic; } }
        public bool VPeriodic { get { return _vPeriodic; } }
        public double UMin { get { return _uMin; } }
        public double UMax { get { return _uMax; } }
        public double VMin { get { return _vMin; } }
        public double VMax { get { return _vMax; } }
        public double UPeriod { get { return _uPeriod; } }
        public double VPeriod { get { return _vPeriod; } }
        public double[] Location { get { return (double[])_location.Clone(); } }
        public double[] Axis { get { return (double[])_axis.Clone(); } }
        public double[] XDirection { get { return (double[])_xDirection.Clone(); } }
        public double Radius { get { return _radius; } }
        public double MinorRadius { get { return _minorRadius; } }
        public double SemiAngle { get { return _semiAngle; } }


        // Constructor                                                                                                              
        internal unsafe CadSurfaceInfo(CadNativeMethods.cadn_surface_info info)
        {
            _type = (CadSurfaceTypeEnum)info.type;
            _reversed = info.reversed != 0;
            _uPeriodic = info.u_periodic != 0;
            _vPeriodic = info.v_periodic != 0;
            _uMin = info.u_min;
            _uMax = info.u_max;
            _vMin = info.v_min;
            _vMax = info.v_max;
            _uPeriod = info.u_period;
            _vPeriod = info.v_period;
            _location = new double[] { info.location[0], info.location[1], info.location[2] };
            _axis = new double[] { info.axis[0], info.axis[1], info.axis[2] };
            _xDirection = new double[] { info.x_direction[0], info.x_direction[1], info.x_direction[2] };
            _radius = info.radius;
            _minorRadius = info.minor_radius;
            _semiAngle = info.semi_angle;
        }
    }
}
