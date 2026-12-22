// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace CaeGlobals
{
    // The property of the model object a property of its view sets, where the names differ: Damping.Alpha
    // A null path is for a property that takes no equation
    [AttributeUsage(AttributeTargets.Property)]
    public class EquationPropertyAttribute : Attribute
    {
        // Variables                                                                                                                
        private readonly string _path;


        // Properties                                                                                                               
        public string Path { get { return _path; } }


        // Constructors                                                                                                             
        public EquationPropertyAttribute(string path)
        {
            _path = path;
        }
    }
}
