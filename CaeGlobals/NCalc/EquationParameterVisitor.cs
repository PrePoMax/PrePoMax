// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System.Collections.Generic;
using NCalc;

namespace CaeGlobals
{
    // Collects the parameters in the order they are evaluated. Every parameter and function has the value 0, so a
    // parameter in a part of the equation that is not evaluated for these values is not collected
    public class EquationParameterVisitor : EquationEvaluationVisitor
    {
        // Variables                                                                                                                
        private HashSet<string> _parameterNames;


        // Properties                                                                                                               
        public HashSet<string> ParameterNames { get { return _parameterNames; } }


        // Constructors                                                                                                             
        public EquationParameterVisitor()
            : base(null, null)
        {
            _parameterNames = new HashSet<string>();
        }


        // Methods                                                                                                                  
        public override object Visit(Function function)
        {
            foreach (LogicalExpression parameter in function.Parameters) parameter.Accept(this);
            return 0;
        }
        public override object Visit(Identifier identifier)
        {
            _parameterNames.Add(identifier.Name);
            return 0;
        }
    }
}
