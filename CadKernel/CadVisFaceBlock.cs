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
    // The triangulation of one face as a .vis file carries it in a "Face mesh number" block: its nodes, triangles and
    // edge polylines are ranges of the arrays of CadVisData, counted in nodes, triangles and polylines
    public class CadVisFaceBlock
    {
        // Variables                                                                                                                
        private readonly int _faceId;
        private readonly int _firstNode;
        private readonly int _numOfNodes;
        private readonly int _firstTriangle;
        private readonly int _numOfTriangles;
        private readonly int _firstPolyline;
        private readonly int _numOfPolylines;


        // Properties                                                                                                               
        public int FaceId { get { return _faceId; } }
        public int FirstNode { get { return _firstNode; } }
        public int NumOfNodes { get { return _numOfNodes; } }
        public int FirstTriangle { get { return _firstTriangle; } }
        public int NumOfTriangles { get { return _numOfTriangles; } }
        public int FirstPolyline { get { return _firstPolyline; } }
        public int NumOfPolylines { get { return _numOfPolylines; } }


        // Constructor                                                                                                              
        public CadVisFaceBlock(int faceId, int firstNode, int numOfNodes, int firstTriangle, int numOfTriangles,
                               int firstPolyline, int numOfPolylines)
        {
            _faceId = faceId;
            _firstNode = firstNode;
            _numOfNodes = numOfNodes;
            _firstTriangle = firstTriangle;
            _numOfTriangles = numOfTriangles;
            _firstPolyline = firstPolyline;
            _numOfPolylines = numOfPolylines;
        }
    }
}
