// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace CadKernel
{
    // What a .vis file carries, without the file: the geometry text from "VIS file format" to the visualization
    // section, exactly as the file has it, and the triangulation as arrays. The visualization vertices have the ids
    // 1, 2, ... in order. The face blocks are in file order; the node ids of a block's triangles and polylines are
    // 1-based inside the block, and the triangles are as written, before a Reversed face swaps them
    public class CadVisData
    {
        // Variables                                                                                                                
        private readonly string _geometryText;
        private readonly double[] _vertexCoordinates;
        private readonly CadVisFaceBlock[] _faceBlocks;
        private readonly double[] _nodeCoordinates;
        private readonly int[] _triangleNodes;
        private readonly CadVisPolyline[] _polylines;
        private readonly int[] _polylineNodes;
        private readonly int _numOfFallbackEdges;
        private readonly int _numOfFacesWithoutTriangulation;


        // Properties                                                                                                               
        public string GeometryText { get { return _geometryText; } }
        public int NumOfVertices { get { return _vertexCoordinates.Length / 3; } }
        public double[] VertexCoordinates { get { return _vertexCoordinates; } }
        public CadVisFaceBlock[] FaceBlocks { get { return _faceBlocks; } }
        public int NumOfNodes { get { return _nodeCoordinates.Length / 3; } }
        public double[] NodeCoordinates { get { return _nodeCoordinates; } }
        public int NumOfTriangles { get { return _triangleNodes.Length / 3; } }
        public int[] TriangleNodes { get { return _triangleNodes; } }
        public CadVisPolyline[] Polylines { get { return _polylines; } }
        public int[] PolylineNodes { get { return _polylineNodes; } }
        public int NumOfFallbackEdges { get { return _numOfFallbackEdges; } }
        public int NumOfFacesWithoutTriangulation { get { return _numOfFacesWithoutTriangulation; } }


        // Constructor                                                                                                              
        public CadVisData(string geometryText, double[] vertexCoordinates, CadVisFaceBlock[] faceBlocks,
                          double[] nodeCoordinates, int[] triangleNodes, CadVisPolyline[] polylines, int[] polylineNodes,
                          int numOfFallbackEdges, int numOfFacesWithoutTriangulation)
        {
            if (geometryText == null) throw new ArgumentNullException(nameof(geometryText));
            if (vertexCoordinates == null) throw new ArgumentNullException(nameof(vertexCoordinates));
            if (faceBlocks == null) throw new ArgumentNullException(nameof(faceBlocks));
            if (nodeCoordinates == null) throw new ArgumentNullException(nameof(nodeCoordinates));
            if (triangleNodes == null) throw new ArgumentNullException(nameof(triangleNodes));
            if (polylines == null) throw new ArgumentNullException(nameof(polylines));
            if (polylineNodes == null) throw new ArgumentNullException(nameof(polylineNodes));
            //
            _geometryText = geometryText;
            _vertexCoordinates = vertexCoordinates;
            _faceBlocks = faceBlocks;
            _nodeCoordinates = nodeCoordinates;
            _triangleNodes = triangleNodes;
            _polylines = polylines;
            _polylineNodes = polylineNodes;
            _numOfFallbackEdges = numOfFallbackEdges;
            _numOfFacesWithoutTriangulation = numOfFacesWithoutTriangulation;
            //
            CheckRanges();
        }


        // Methods                                                                                                                  
        private void CheckRanges()
        {
            if (_vertexCoordinates.Length % 3 != 0 || _nodeCoordinates.Length % 3 != 0 || _triangleNodes.Length % 3 != 0)
                throw new ArgumentException("The coordinates and the triangles must come in threes.");
            //
            foreach (CadVisFaceBlock faceBlock in _faceBlocks)
            {
                if (faceBlock == null) throw new ArgumentException("A face block is missing.");
                CheckRange(faceBlock.FirstNode, faceBlock.NumOfNodes, NumOfNodes, "nodes", faceBlock.FaceId);
                CheckRange(faceBlock.FirstTriangle, faceBlock.NumOfTriangles, NumOfTriangles, "triangles",
                           faceBlock.FaceId);
                CheckRange(faceBlock.FirstPolyline, faceBlock.NumOfPolylines, _polylines.Length, "polylines",
                           faceBlock.FaceId);
                //
                for (int i = 3 * faceBlock.FirstTriangle; i < 3 * (faceBlock.FirstTriangle + faceBlock.NumOfTriangles); i++)
                {
                    if (_triangleNodes[i] < 1 || _triangleNodes[i] > faceBlock.NumOfNodes)
                        throw new ArgumentException("A triangle of the face block " + faceBlock.FaceId +
                                                    " uses the node " + _triangleNodes[i] + " the block does not have.");
                }
                for (int i = faceBlock.FirstPolyline; i < faceBlock.FirstPolyline + faceBlock.NumOfPolylines; i++)
                {
                    CadVisPolyline polyline = _polylines[i];
                    if (polyline == null) throw new ArgumentException("A polyline is missing.");
                    CheckRange(polyline.FirstIndex, polyline.NumOfIndices, _polylineNodes.Length, "polyline nodes",
                               faceBlock.FaceId);
                }
            }
        }
        private static void CheckRange(int first, int count, int length, string name, int faceId)
        {
            if (first < 0 || count < 0 || (long)first + count > length)
                throw new ArgumentException("The " + name + " of the face block " + faceId + " are out of range.");
        }
    }
}
