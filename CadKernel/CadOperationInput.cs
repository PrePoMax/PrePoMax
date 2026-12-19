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
    // One shape an operation reads: the text of a .brep, as File.WriteAllText would write the stored CAD text, with its
    // role and a key (the part id of a source of a split tool)
    public class CadOperationInput
    {
        // Variables                                                                                                                
        private readonly CadOperationInputRoleEnum _role;
        private readonly int _key;
        private readonly string _brepText;


        // Properties                                                                                                               
        public CadOperationInputRoleEnum Role { get { return _role; } }
        public int Key { get { return _key; } }
        public string BrepText { get { return _brepText; } }


        // Constructor                                                                                                              
        public CadOperationInput(CadOperationInputRoleEnum role, int key, string brepText)
        {
            _role = role;
            _key = key;
            _brepText = brepText;
        }
    }
}
