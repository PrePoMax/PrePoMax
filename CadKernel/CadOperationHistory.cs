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
    // What the entities of one kind of one input became in one output (decision 8 of the plan): for old id i (1-based)
    // the new ids NewIds[Offsets[i - 1] .. Offsets[i]) and its state (CadOperationHistoryStateEnum: 0 kept, 1 modified,
    // 2 deleted, 3 unknown); the ids of the output no input entity became are GeneratedIds. A table is per input and
    // output, so "deleted" means "not in this output": a piece or a pattern copy is another output, Output the index
    // of the output in CadOperationResult.Outputs. Completeness says whether every entity was traced. Ids are counted
    // in the order of OCCGeometry::BuildFMap, the new ids in the final text of the output
    public class CadOperationHistory
    {
        // Variables                                                                                                                
        private readonly int _input;
        private readonly int _output;
        private readonly CadOperationHistoryCompletenessEnum _completeness;
        private readonly CadEntityKindEnum _kind;
        private readonly int[] _offsets;
        private readonly int[] _newIds;
        private readonly int[] _states;
        private readonly int[] _generatedIds;


        // Properties                                                                                                               
        public int Input { get { return _input; } }
        public int Output { get { return _output; } }
        public CadOperationHistoryCompletenessEnum Completeness { get { return _completeness; } }
        public CadEntityKindEnum Kind { get { return _kind; } }
        public int[] Offsets { get { return _offsets; } }
        public int[] NewIds { get { return _newIds; } }
        public int[] States { get { return _states; } }
        public int[] GeneratedIds { get { return _generatedIds; } }
        public int NumOfOldIds { get { return _states == null ? 0 : _states.Length; } }


        // Constructors                                                                                                             
        public CadOperationHistory(int input, CadEntityKindEnum kind, int[] offsets, int[] newIds, int[] states,
                                   int[] generatedIds)
            : this(input, 0, kind, CadOperationHistoryCompletenessEnum.Complete, offsets, newIds, states, generatedIds)
        {
        }
        public CadOperationHistory(int input, int output, CadEntityKindEnum kind,
                                   CadOperationHistoryCompletenessEnum completeness, int[] offsets, int[] newIds,
                                   int[] states, int[] generatedIds)
        {
            _input = input;
            _output = output;
            _completeness = completeness;
            _kind = kind;
            _offsets = offsets;
            _newIds = newIds;
            _states = states;
            _generatedIds = generatedIds;
        }


        // Methods                                                                                                                  
        // The state of the old id (1-based)
        public CadOperationHistoryStateEnum GetState(int oldId)
        {
            return (CadOperationHistoryStateEnum)_states[oldId - 1];
        }
        // The new ids of the old id (1-based) in the output
        public int[] GetNewIds(int oldId)
        {
            int first = _offsets[oldId - 1];
            int[] ids = new int[_offsets[oldId] - first];
            System.Array.Copy(_newIds, first, ids, 0, ids.Length);
            return ids;
        }
    }
}
