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
    // One output of an operation: the text the model keeps (after the division and, for a compound, after the division
    // its import makes), whether a division was made (-1 not asked, 0 nothing done or failed, 1 done), the numbers of
    // solids and shells its visualization counts (-1 when the visualization failed) and its parts in the import form:
    // one part, or the compound followed by its solids and shells
    public class CadOperationOutput
    {
        // Variables                                                                                                                
        private readonly CadOperationOutputRoleEnum _role;
        private readonly int _index;
        private readonly int _sourceSolid;
        private readonly int _divided;
        private readonly string _brepText;
        private readonly int _numOfSolids;
        private readonly int _numOfShells;
        private readonly CadPartData[] _parts;


        // Properties                                                                                                               
        public CadOperationOutputRoleEnum Role { get { return _role; } }
        public int Index { get { return _index; } }
        public int SourceSolid { get { return _sourceSolid; } }
        public int Divided { get { return _divided; } }
        public string BrepText { get { return _brepText; } }
        public int NumOfSolids { get { return _numOfSolids; } }
        public int NumOfShells { get { return _numOfShells; } }
        public bool BodiesCounted { get { return _numOfSolids >= 0 && _numOfShells >= 0; } }
        public CadPartData[] Parts { get { return _parts; } }


        // Constructor                                                                                                              
        public CadOperationOutput(CadOperationOutputRoleEnum role, int index, int sourceSolid, int divided,
                                  string brepText, int numOfSolids, int numOfShells, CadPartData[] parts)
        {
            _role = role;
            _index = index;
            _sourceSolid = sourceSolid;
            _divided = divided;
            _brepText = brepText;
            _numOfSolids = numOfSolids;
            _numOfShells = numOfShells;
            _parts = parts ?? new CadPartData[0];
        }
    }
}
