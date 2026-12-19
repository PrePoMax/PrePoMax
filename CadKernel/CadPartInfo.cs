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
    // What of a part of an imported assembly is light: enough to order the parts, to report a failed one and to know
    // whether it has a visualization. Its texts and its visualization are read with CadAssembly.GetPart when the part
    // is added. Error may be set with the status Ok: the visualization of the part failed
    public class CadPartInfo
    {
        // Variables                                                                                                                
        private readonly int _index;
        private readonly CadPartKindEnum _kind;
        private readonly int _number;
        private readonly string _legacyName;
        private readonly int _parentIndex;
        private readonly CadStatusEnum _status;
        private readonly bool _hasVisualization;
        private readonly string _error;


        // Properties                                                                                                               
        public int Index { get { return _index; } }
        public CadPartKindEnum Kind { get { return _kind; } }
        public int Number { get { return _number; } }
        public string LegacyName { get { return _legacyName; } }
        public int ParentIndex { get { return _parentIndex; } }
        public CadStatusEnum Status { get { return _status; } }
        public bool Failed { get { return _status != CadStatusEnum.Ok; } }
        public bool HasVisualization { get { return _hasVisualization; } }
        public string Error { get { return _error; } }


        // Constructor                                                                                                              
        public CadPartInfo(int index, CadPartKindEnum kind, int number, string legacyName, int parentIndex,
                           CadStatusEnum status, bool hasVisualization, string error)
        {
            _index = index;
            _kind = kind;
            _number = number;
            _legacyName = legacyName;
            _parentIndex = parentIndex;
            _status = status;
            _hasVisualization = hasVisualization;
            _error = error;
        }
    }
}
