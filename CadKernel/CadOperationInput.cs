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
    // role and a key (the part id of a source of a split tool). Name is the file the command would read it from, null
    // for the default of the worker; the worker uses it in its messages, and a split tool definition text finds its
    // sources by it, so a source named by a "Source file:" line must carry exactly that path
    public class CadOperationInput
    {
        // Variables                                                                                                                
        private readonly CadOperationInputRoleEnum _role;
        private readonly int _key;
        private readonly string _brepText;
        private readonly string _name;


        // Properties                                                                                                               
        public CadOperationInputRoleEnum Role { get { return _role; } }
        public int Key { get { return _key; } }
        public string BrepText { get { return _brepText; } }
        public string Name { get { return _name; } }


        // Constructors                                                                                                             
        public CadOperationInput(CadOperationInputRoleEnum role, int key, string brepText)
            : this(role, key, brepText, null)
        {
        }
        public CadOperationInput(CadOperationInputRoleEnum role, int key, string brepText, string name)
        {
            _role = role;
            _key = key;
            _brepText = brepText;
            _name = name;
        }
    }
}
