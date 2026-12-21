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
    public class EquationToken
    {
        // Variables                                                                                                                
        private EquationTokenTypeEnum _type;
        private string _text;
        private object _value;
        private int _position;


        // Properties                                                                                                               
        public EquationTokenTypeEnum Type { get { return _type; } }
        /// <summary>
        /// The operator as NCalc writes it or the name of a parameter or a function
        /// </summary>
        public string Text { get { return _text; } }
        public object Value { get { return _value; } }
        public int Position { get { return _position; } }


        // Constructors                                                                                                             
        public EquationToken(EquationTokenTypeEnum type, string text, object value, int position)
        {
            _type = type;
            _text = text;
            _value = value;
            _position = position;
        }
    }
}
