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
using System.Numerics;

namespace CaeMesh
{
    // One display index per node per face. Coordinates and element IDs always come from the current mesh.
    internal sealed class DisplayTopology
    {
        // Variables                                                                                                                
        private readonly int[] _nodeIds;
        private volatile int[] _plotNodeIds;
        private readonly int[] _faceSizes;
        private readonly int _cellCount;
        private readonly int _cellWidth;
        private readonly ushort[] _smallConnectivity;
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
            int width = -1;
            for (int i = 0; i < faces.Length; i++)
            {
                int[] face = faces[i];
                _faceSizes[i] = face.Length;
                _cellCount += face.Length;
                HashSet<int> uniqueIds = new HashSet<int>(face.Length / 2);
                foreach (int cellId in face)
                {
                    int[] cell = cells[cellId];
                    if (width < 0) width = cell.Length;
                    else if (width != cell.Length) width = 0;
                    length = checked(length + cell.Length);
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
            // Uniform cells need no length prefix. Only display indices, never mesh labels, are narrowed.
            _cellWidth = Math.Max(0, width);
            if (_cellWidth == 0) length = checked(length + _cellCount);
            if (nodeCount <= ushort.MaxValue + 1)
            {
                _smallConnectivity = new ushort[length];
                Fill(visualization, faceNodes, _smallConnectivity);
            }
            else
            {
                _connectivity = new int[length];
                Fill(visualization, faceNodes, _connectivity);
            }
        }
        private void Fill<T>(VisualizationData visualization, int[][] faceNodes, T[] connectivity) where T : IBinaryInteger<T>
        {
            int[][] faces = visualization.CellIdsByFace;
            int[][] cells = visualization.Cells;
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
                    if (_cellWidth == 0) connectivity[offset++] = T.CreateChecked(cell.Length);
                    foreach (int id in cell) connectivity[offset++] = T.CreateChecked(displayIds[id]);
                }
            }
        }


        // Methods                                                                                                                  
        public bool Matches(VisualizationData visualization)
        {
            if (_smallConnectivity != null) return Matches(visualization, _smallConnectivity);
            return Matches(visualization, _connectivity);
        }
        private bool Matches<T>(VisualizationData visualization, T[] connectivity) where T : IBinaryInteger<T>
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
                    int length = _cellWidth == 0 ? int.CreateChecked(connectivity[offset++]) : _cellWidth;
                    if (cell.Length != length) return false;
                    foreach (int id in cell)
                    {
                        if (id != _nodeIds[int.CreateChecked(connectivity[offset++])]) return false;
                    }
                }
            }
            return true;
        }
        public int[] CopyPlotNodeIds(int[] existing = null)
        {
            int[] ids = _plotNodeIds;
            if (ids == null)
            {
                // A shared edge repeats its nodes on both faces. Keep the first occurrence in display order.
                HashSet<int> seen = new HashSet<int>(_nodeIds.Length);
                ids = new int[_nodeIds.Length];
                int count = 0;
                foreach (int id in _nodeIds)
                    if (seen.Add(id)) ids[count++] = id;
                if (count != ids.Length) Array.Resize(ref ids, count);
                _plotNodeIds = ids;
            }
            return existing != null && ids.AsSpan().SequenceEqual(existing) ? existing : (int[])ids.Clone();
        }
        public int[] CopyNodeIds(int[] existing = null)
        {
            if (existing != null && _nodeIds.AsSpan().SequenceEqual(existing)) return existing;
            return (int[])_nodeIds.Clone();
        }
        public void CopyCells(VisualizationData visualization, out int[] cellIds, out int[][] cells, out int[] cellTypes)
        {
            cellIds = new int[_cellCount];
            cells = new int[_cellCount][];
            cellTypes = new int[_cellCount];
            if (_smallConnectivity != null) CopyCells(visualization, _smallConnectivity, cellIds, cells, cellTypes);
            else CopyCells(visualization, _connectivity, cellIds, cells, cellTypes);
        }
        private void CopyCells<T>(VisualizationData visualization, T[] connectivity, int[] cellIds, int[][] cells,
                                  int[] cellTypes) where T : IBinaryInteger<T>
        {
            int index = 0;
            int offset = 0;
            foreach (int[] face in visualization.CellIdsByFace)
            {
                foreach (int cellId in face)
                {
                    int length = _cellWidth == 0 ? int.CreateChecked(connectivity[offset++]) : _cellWidth;
                    if (length == 3) cellTypes[index] = (int)vtkCellType.VTK_TRIANGLE;
                    else if (length == 4) cellTypes[index] = (int)vtkCellType.VTK_QUAD;
                    else if (length == 6) cellTypes[index] = (int)vtkCellType.VTK_QUADRATIC_TRIANGLE;
                    else if (length == 8) cellTypes[index] = (int)vtkCellType.VTK_QUADRATIC_QUAD;
                    else throw new NotSupportedException();
                    cellIds[index] = visualization.CellIds[cellId];
                    int[] row = new int[length];
                    for (int j = 0; j < length; j++) row[j] = int.CreateChecked(connectivity[offset++]);
                    cells[index++] = row;
                }
            }
        }
    }
}
