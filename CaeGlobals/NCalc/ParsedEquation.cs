// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using NCalc;

namespace CaeGlobals
{
    public class ParsedEquation
    {
        // Variables                                                                                                                
        private LogicalExpression _tree;
        private string _error;


        // Properties                                                                                                               
        public LogicalExpression Tree { get { return _tree; } }
        public string Error { get { return _error; } }


        // Constructors                                                                                                             
        public ParsedEquation(LogicalExpression tree)
        {
            _tree = tree;
        }
        public ParsedEquation(string error)
        {
            _error = error;
        }
    }
}
