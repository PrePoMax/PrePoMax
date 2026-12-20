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
    // A transform of BREP_TRANSFORM: translate by Direction, rotate about the axis through Point along Direction by
    // AngleDeg degrees, mirror in the plane through Point with the normal Direction, scale about Point by Factors.
    // NumOfCopies 0 transforms the shape once; n makes n shapes, copy k moved k times (translate and rotate)
    public class CadTransform
    {
        // Variables                                                                                                                
        private CadTransformTypeEnum _type;
        private double[] _point;
        private double[] _direction;
        private double _angleDeg;
        private double[] _factors;
        private int _numOfCopies;


        // Properties                                                                                                               
        public CadTransformTypeEnum Type { get { return _type; } set { _type = value; } }
        public double[] Point { get { return _point; } set { _point = value; } }
        public double[] Direction { get { return _direction; } set { _direction = value; } }
        public double AngleDeg { get { return _angleDeg; } set { _angleDeg = value; } }
        public double[] Factors { get { return _factors; } set { _factors = value; } }
        public int NumOfCopies { get { return _numOfCopies; } set { _numOfCopies = value; } }


        // Constructor                                                                                                              
        public CadTransform(CadTransformTypeEnum type)
        {
            _type = type;
            _point = new double[3];
            _direction = new double[3];
            _angleDeg = 0;
            _factors = new double[] { 1, 1, 1 };
            _numOfCopies = 0;
        }
    }
}
