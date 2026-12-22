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
using System.Text;
using System.Threading.Tasks;
using CaeMesh;
using CaeGlobals;

namespace CaeModel
{
    [PmxType(3219)]
    public abstract class StepControlParameter : IContainsPropertyEquations
    {
        // Variables                                                                                                                
        [PmxKey(0)] protected PropertyEquations _propertyEquations;


        // Properties                                                                                                               
        public PropertyEquations PropertyEquations
        {
            get
            {
                // Compatibility for version v3.0.0
                if (_propertyEquations == null) _propertyEquations = new PropertyEquations();
                return _propertyEquations;
            }
        }


        // Constructors                                                                                                             


        // Methods                                                                                                                  
        public abstract void Reset();
    }
}
