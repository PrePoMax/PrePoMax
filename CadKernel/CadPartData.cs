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
    // One part of an imported assembly: what the split processes would have written for it into the files of its
    // legacy name - the .brep text, the .colors text and the .vis - or the error of this part alone
    public class CadPartData
    {
        // Variables                                                                                                                
        private readonly CadPartKindEnum _kind;
        private readonly int _number;
        private readonly string _legacyName;
        private readonly int _parentIndex;
        private readonly CadStatusEnum _status;
        private readonly string _brepText;
        private readonly string _companionText;
        private readonly CadVisData _visData;
        private readonly string _error;


        // Properties                                                                                                               
        public CadPartKindEnum Kind { get { return _kind; } }
        public int Number { get { return _number; } }
        public string LegacyName { get { return _legacyName; } }
        public int ParentIndex { get { return _parentIndex; } }
        public CadStatusEnum Status { get { return _status; } }
        public bool Failed { get { return _status != CadStatusEnum.Ok; } }
        public string BrepText { get { return _brepText; } }
        public string CompanionText { get { return _companionText; } }
        public CadVisData VisData { get { return _visData; } }
        public string Error { get { return _error; } }


        // Constructor                                                                                                              
        public CadPartData(CadPartKindEnum kind, int number, string legacyName, int parentIndex, CadStatusEnum status,
                           string brepText, string companionText, CadVisData visData, string error)
        {
            _kind = kind;
            _number = number;
            _legacyName = legacyName;
            _parentIndex = parentIndex;
            _status = status;
            _brepText = brepText;
            _companionText = companionText;
            _visData = visData;
            _error = error;
        }
    }
}
