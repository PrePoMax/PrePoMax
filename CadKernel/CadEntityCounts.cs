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
    // The number of the entities of a shape, counted in the order OCCGeometry::BuildFMap numbers them
    public class CadEntityCounts
    {
        // Variables                                                                                                                
        private readonly int _numOfSolids;
        private readonly int _numOfShells;
        private readonly int _numOfFaces;
        private readonly int _numOfWires;
        private readonly int _numOfEdges;
        private readonly int _numOfVertices;


        // Properties                                                                                                               
        public int NumOfSolids { get { return _numOfSolids; } }
        public int NumOfShells { get { return _numOfShells; } }
        public int NumOfFaces { get { return _numOfFaces; } }
        public int NumOfWires { get { return _numOfWires; } }
        public int NumOfEdges { get { return _numOfEdges; } }
        public int NumOfVertices { get { return _numOfVertices; } }


        // Constructor                                                                                                              
        public CadEntityCounts(int numOfSolids, int numOfShells, int numOfFaces, int numOfWires, int numOfEdges,
                               int numOfVertices)
        {
            _numOfSolids = numOfSolids;
            _numOfShells = numOfShells;
            _numOfFaces = numOfFaces;
            _numOfWires = numOfWires;
            _numOfEdges = numOfEdges;
            _numOfVertices = numOfVertices;
        }
    }
}
