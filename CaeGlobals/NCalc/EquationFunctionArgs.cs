// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using NCalc;

namespace CaeGlobals
{
    public class EquationFunctionArgs
    {
        // Variables                                                                                                                
        private LogicalExpressionList _parameters;
        private EquationEvaluationVisitor _visitor;
        private object _result;
        private bool _hasResult;


        // Properties                                                                                                               
        public int Count { get { return _parameters.Count; } }
        public bool HasResult { get { return _hasResult; } }
        public object Result
        {
            get { return _result; }
            set
            {
                _result = value;
                _hasResult = true;
            }
        }


        // Constructors                                                                                                             
        public EquationFunctionArgs(LogicalExpressionList parameters, EquationEvaluationVisitor visitor)
        {
            _parameters = parameters;
            _visitor = visitor;
        }


        // Methods                                                                                                                  
        public object Evaluate(int index)
        {
            return _parameters[index].Accept(_visitor);
        }
        public double EvaluateToDouble(int index)
        {
            return Convert.ToDouble(Evaluate(index));
        }
    }
}
