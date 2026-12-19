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
    // What the import of an assembly in one pass does, as the split and visualization commands do it today
    public class CadImportOptions
    {
        // Variables                                                                                                                
        private CadFileKindEnum _fileKind;
        private int _numOfSplitFaces;
        private bool _closeShells;
        private bool _buildVisualization;
        private CadVisParameters _visParameters;


        // Properties                                                                                                               
        public CadFileKindEnum FileKind { get { return _fileKind; } set { _fileKind = value; } }
        public int NumOfSplitFaces { get { return _numOfSplitFaces; } set { _numOfSplitFaces = value; } }
        public bool CloseShells { get { return _closeShells; } set { _closeShells = value; } }
        public bool BuildVisualization { get { return _buildVisualization; } set { _buildVisualization = value; } }
        public CadVisParameters VisParameters { get { return _visParameters; } set { _visParameters = value; } }


        // Constructor                                                                                                              
        public CadImportOptions(CadFileKindEnum fileKind, int numOfSplitFaces, bool closeShells, bool buildVisualization,
                                CadVisParameters visParameters)
        {
            _fileKind = fileKind;
            _numOfSplitFaces = numOfSplitFaces;
            _closeShells = closeShells;
            _buildVisualization = buildVisualization;
            _visParameters = visParameters;
        }
    }
}
