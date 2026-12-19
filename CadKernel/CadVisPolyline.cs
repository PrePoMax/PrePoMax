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
    // One "Edge polyline" line of a face block: the edge and a range of the polyline nodes of CadVisData
    public class CadVisPolyline
    {
        // Variables                                                                                                                
        private readonly int _edgeId;
        private readonly int _firstIndex;
        private readonly int _numOfIndices;


        // Properties                                                                                                               
        public int EdgeId { get { return _edgeId; } }
        public int FirstIndex { get { return _firstIndex; } }
        public int NumOfIndices { get { return _numOfIndices; } }


        // Constructor                                                                                                              
        public CadVisPolyline(int edgeId, int firstIndex, int numOfIndices)
        {
            _edgeId = edgeId;
            _firstIndex = firstIndex;
            _numOfIndices = numOfIndices;
        }
    }
}
