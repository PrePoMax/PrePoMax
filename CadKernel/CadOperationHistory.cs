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
    // What the entities of one kind of one input became (decision 8 of the plan): for old id i (1-based) the new ids
    // NewIds[Offsets[i - 1] .. Offsets[i]) and its state (0 kept, 1 modified, 2 deleted); the ids an operation made
    // anew are GeneratedIds. Ids are counted in the order of OCCGeometry::BuildFMap
    public class CadOperationHistory
    {
        // Variables                                                                                                                
        private readonly int _input;
        private readonly CadEntityKindEnum _kind;
        private readonly int[] _offsets;
        private readonly int[] _newIds;
        private readonly int[] _states;
        private readonly int[] _generatedIds;


        // Properties                                                                                                               
        public int Input { get { return _input; } }
        public CadEntityKindEnum Kind { get { return _kind; } }
        public int[] Offsets { get { return _offsets; } }
        public int[] NewIds { get { return _newIds; } }
        public int[] States { get { return _states; } }
        public int[] GeneratedIds { get { return _generatedIds; } }


        // Constructor                                                                                                              
        public CadOperationHistory(int input, CadEntityKindEnum kind, int[] offsets, int[] newIds, int[] states,
                                   int[] generatedIds)
        {
            _input = input;
            _kind = kind;
            _offsets = offsets;
            _newIds = newIds;
            _states = states;
            _generatedIds = generatedIds;
        }
    }
}
