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
    // A typed parameter of an operation: integers, reals or a text, named by a key
    public class CadOperationParameter
    {
        // Variables                                                                                                                
        private readonly string _key;
        private readonly int[] _ints;
        private readonly double[] _reals;
        private readonly string _text;


        // Properties                                                                                                               
        public string Key { get { return _key; } }
        public int[] Ints { get { return _ints; } }
        public double[] Reals { get { return _reals; } }
        public string Text { get { return _text; } }


        // Constructors                                                                                                             
        public CadOperationParameter(string key, int[] ints)
        {
            _key = key;
            _ints = ints;
        }
        public CadOperationParameter(string key, double[] reals)
        {
            _key = key;
            _reals = reals;
        }
        public CadOperationParameter(string key, string text)
        {
            _key = key;
            _text = text;
        }
    }
}
