// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;

namespace CaeMesh
{
    // One display index per node per face. Coordinates and element IDs always come from the current mesh.
    internal sealed class DisplayTopology
    {
        // Variables                                                                                                                
        private readonly int[] _nodeIds;
        private readonly int[] _faceSizes;
        private readonly int _cellCount;
        private readonly int[] _connectivity;


        // Constructor                                                                                                              
        public DisplayTopology(VisualizationData visualization)
        {
            int[][] faces = visualization.CellIdsByFace;
            int[][] cells = visualization.Cells;
            _faceSizes = new int[faces.Length];
            int[][] faceNodes = new int[faces.Length][];
            int nodeCount = 0;
            int length = 0;
            for (int i = 0; i < faces.Length; i++)
            {
                int[] face = faces[i];
                _faceSizes[i] = face.Length;
                _cellCount += face.Length;
                HashSet<int> uniqueIds = new HashSet<int>(face.Length / 2);
                foreach (int cellId in face)
                {
                    int[] cell = cells[cellId];
                    length = checked(length + cell.Length + 1);
                    foreach (int id in cell) uniqueIds.Add(id);
                }
                int[] ids = new int[uniqueIds.Count];
                uniqueIds.CopyTo(ids);
                Array.Sort(ids);
                faceNodes[i] = ids;
                nodeCount += ids.Length;
            }
            //
            _nodeIds = faces.Length == 1 ? faceNodes[0] : new int[nodeCount];
            _connectivity = new int[length];
            int nodeIndex = 0;
            int offset = 0;
            for (int i = 0; i < faces.Length; i++)
            {
                int[] ids = faceNodes[i];
                if (faces.Length > 1) ids.CopyTo(_nodeIds, nodeIndex);
                Dictionary<int, int> displayIds = new Dictionary<int, int>(ids.Length);
                foreach (int id in ids) displayIds.Add(id, nodeIndex++);
                foreach (int cellId in faces[i])
                {
                    int[] cell = cells[cellId];
                    _connectivity[offset++] = cell.Length;
                    foreach (int id in cell) _connectivity[offset++] = displayIds[id];
                }
            }
        }


        // Methods                                                                                                                  
        public bool Matches(VisualizationData visualization)
        {
            // The source arrays can be edited in place. Check the exact ordered labels, including face boundaries.
            int[][] faces = visualization.CellIdsByFace;
            if (faces.Length != _faceSizes.Length) return false;
            int offset = 0;
            for (int i = 0; i < faces.Length; i++)
            {
                if (faces[i].Length != _faceSizes[i]) return false;
                foreach (int cellId in faces[i])
                {
                    int[] cell = visualization.Cells[cellId];
                    if (cell.Length != _connectivity[offset++]) return false;
                    foreach (int id in cell)
                    {
                        if (id != _nodeIds[_connectivity[offset++]]) return false;
                    }
                }
            }
            return true;
        }
        public int[] CopyNodeIds()
        {
            return (int[])_nodeIds.Clone();
        }
        public void CopyCells(VisualizationData visualization, out int[] cellIds, out int[][] cells, out int[] cellTypes)
        {
            cellIds = new int[_cellCount];
            cells = new int[_cellCount][];
            cellTypes = new int[_cellCount];
            int index = 0;
            int offset = 0;
            foreach (int[] face in visualization.CellIdsByFace)
            {
                foreach (int cellId in face)
                {
                    int length = _connectivity[offset++];
                    if (length == 3) cellTypes[index] = (int)vtkCellType.VTK_TRIANGLE;
                    else if (length == 4) cellTypes[index] = (int)vtkCellType.VTK_QUAD;
                    else if (length == 6) cellTypes[index] = (int)vtkCellType.VTK_QUADRATIC_TRIANGLE;
                    else if (length == 8) cellTypes[index] = (int)vtkCellType.VTK_QUADRATIC_QUAD;
                    else throw new NotSupportedException();
                    cellIds[index] = visualization.CellIds[cellId];
                    cells[index++] = _connectivity.AsSpan(offset, length).ToArray();
                    offset += length;
                }
            }
        }
    }
}
