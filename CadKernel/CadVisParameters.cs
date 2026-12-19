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
    // The deflections BREP_VISUALIZATION triangulates a shape with
    public class CadVisParameters
    {
        // Variables                                                                                                                
        private double _linearDeflection;
        private bool _relative;
        private double _angularDeflection;


        // Properties                                                                                                               
        public double LinearDeflection { get { return _linearDeflection; } set { _linearDeflection = value; } }
        public bool Relative { get { return _relative; } set { _relative = value; } }
        public double AngularDeflection { get { return _angularDeflection; } set { _angularDeflection = value; } }


        // Constructor                                                                                                              
        public CadVisParameters(double linearDeflection, bool relative, double angularDeflection)
        {
            _linearDeflection = linearDeflection;
            _relative = relative;
            _angularDeflection = angularDeflection;
        }
    }
}
