// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

namespace CaeGlobals
{
    public class EquationScope
    {
        // Variables                                                                                                                
        private EquationScope _parent;
        private bool _isFunction;


        // Properties                                                                                                               
        public EquationScope Parent { get { return _parent; } }
        public bool IsFunction { get { return _isFunction; } }
        public bool HasQuestionMark { get; set; }
        public bool HasColon { get; set; }
        public bool IsColonExpected { get { return HasQuestionMark && !HasColon; } }


        // Constructors                                                                                                             
        public EquationScope(EquationScope parent, bool isFunction)
        {
            _parent = parent;
            _isFunction = isFunction;
        }
    }
}
