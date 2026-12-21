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
    /// <summary>
    /// A uniform spatial hash of the cell bounding boxes of one visualization face, or of the face bounding
    /// boxes of one cluster, used to answer the exploded view proximity queries in a time that does not depend
    /// on the box count. The grid spacing is the mean box diagonal. A box that spans more grid cells than a few,
    /// such as a sliver of a cylinder running along its whole length, is kept apart and tested on every
    /// query, and so is a query box of that kind tested against every box, since a spacing taken from such
    /// a box would put all the others into the same grid cell.
    /// </summary>
    public class ExplodedViewCellGrid
    {
        // Variables                                                                                                                
        private const int _indexOffset = 1 << 20;
        private const int _maxIndex = (1 << 20) - 1;
        private const int _maxGridCellsPerBox = 64;
        //
        private BoundingBox[] _boxes;
        private double _spacing;
        private Dictionary<long, List<int>> _boxIdsByGridCell;
        private List<int> _largeBoxIds;


        // Constructors                                                                                                             
        public ExplodedViewCellGrid(BoundingBox[] boxes)
        {
            _boxes = boxes;
            //
            _spacing = 0;
            for (int i = 0; i < _boxes.Length; i++) _spacing += _boxes[i].GetDiagonal();
            if (_boxes.Length > 0) _spacing /= _boxes.Length;
            if (!(_spacing > 0)) _spacing = 1;
            //
            _boxIdsByGridCell = new Dictionary<long, List<int>>();
            _largeBoxIds = new List<int>();
            int minIndexX, maxIndexX, minIndexY, maxIndexY, minIndexZ, maxIndexZ;
            for (int b = 0; b < _boxes.Length; b++)
            {
                if (!GetIndexRanges(_boxes[b], out minIndexX, out maxIndexX, out minIndexY, out maxIndexY,
                                    out minIndexZ, out maxIndexZ))
                {
                    _largeBoxIds.Add(b);
                    continue;
                }
                //
                for (int i = minIndexX; i <= maxIndexX; i++)
                {
                    for (int j = minIndexY; j <= maxIndexY; j++)
                    {
                        for (int k = minIndexZ; k <= maxIndexZ; k++)
                        {
                            List<int> boxIds;
                            long key = GetKey(i, j, k);
                            if (!_boxIdsByGridCell.TryGetValue(key, out boxIds))
                            {
                                boxIds = new List<int>();
                                _boxIdsByGridCell.Add(key, boxIds);
                            }
                            boxIds.Add(b);
                        }
                    }
                }
            }
        }


        // Methods                                                                                                                  
        public bool Intersects(BoundingBox box)
        {
            for (int i = 0; i < _largeBoxIds.Count; i++)
            {
                if (_boxes[_largeBoxIds[i]].Intersects(box)) return true;
            }
            //
            int minIndexX, maxIndexX, minIndexY, maxIndexY, minIndexZ, maxIndexZ;
            if (!GetIndexRanges(box, out minIndexX, out maxIndexX, out minIndexY, out maxIndexY,
                                out minIndexZ, out maxIndexZ))
            {
                for (int i = 0; i < _boxes.Length; i++)
                {
                    if (_boxes[i].Intersects(box)) return true;
                }
                return false;
            }
            //
            for (int i = minIndexX; i <= maxIndexX; i++)
            {
                for (int j = minIndexY; j <= maxIndexY; j++)
                {
                    for (int k = minIndexZ; k <= maxIndexZ; k++)
                    {
                        List<int> boxIds;
                        if (!_boxIdsByGridCell.TryGetValue(GetKey(i, j, k), out boxIds)) continue;
                        //
                        for (int n = 0; n < boxIds.Count; n++)
                        {
                            if (_boxes[boxIds[n]].Intersects(box)) return true;
                        }
                    }
                }
            }
            return false;
        }
        /// <summary>
        /// The ids of the boxes the box intersects, in ascending order
        /// </summary>
        public void GetIntersectingBoxIds(BoundingBox box, List<int> boxIds)
        {
            boxIds.Clear();
            //
            int minIndexX, maxIndexX, minIndexY, maxIndexY, minIndexZ, maxIndexZ;
            if (!GetIndexRanges(box, out minIndexX, out maxIndexX, out minIndexY, out maxIndexY,
                                out minIndexZ, out maxIndexZ))
            {
                for (int i = 0; i < _boxes.Length; i++)
                {
                    if (_boxes[i].Intersects(box)) boxIds.Add(i);
                }
                return;
            }
            //
            for (int i = 0; i < _largeBoxIds.Count; i++)
            {
                if (_boxes[_largeBoxIds[i]].Intersects(box)) boxIds.Add(_largeBoxIds[i]);
            }
            for (int i = minIndexX; i <= maxIndexX; i++)
            {
                for (int j = minIndexY; j <= maxIndexY; j++)
                {
                    for (int k = minIndexZ; k <= maxIndexZ; k++)
                    {
                        List<int> gridCellBoxIds;
                        if (!_boxIdsByGridCell.TryGetValue(GetKey(i, j, k), out gridCellBoxIds)) continue;
                        //
                        for (int n = 0; n < gridCellBoxIds.Count; n++)
                        {
                            if (_boxes[gridCellBoxIds[n]].Intersects(box)) boxIds.Add(gridCellBoxIds[n]);
                        }
                    }
                }
            }
            // A box that spans several grid cells is found in each of them
            boxIds.Sort();
            int count = 0;
            for (int i = 0; i < boxIds.Count; i++)
            {
                if (count == 0 || boxIds[i] != boxIds[count - 1]) boxIds[count++] = boxIds[i];
            }
            boxIds.RemoveRange(count, boxIds.Count - count);
        }
        /// <summary>
        /// The grid cells the box spans, or false when they are more than a box is put into
        /// </summary>
        private bool GetIndexRanges(BoundingBox box, out int minIndexX, out int maxIndexX, out int minIndexY,
                                    out int maxIndexY, out int minIndexZ, out int maxIndexZ)
        {
            minIndexX = GetIndex(box.MinX);
            maxIndexX = GetIndex(box.MaxX);
            minIndexY = GetIndex(box.MinY);
            maxIndexY = GetIndex(box.MaxY);
            minIndexZ = GetIndex(box.MinZ);
            maxIndexZ = GetIndex(box.MaxZ);
            //
            long gridCellCount = (long)(maxIndexX - minIndexX + 1) * (maxIndexY - minIndexY + 1) *
                                 (maxIndexZ - minIndexZ + 1);
            return gridCellCount <= _maxGridCellsPerBox;
        }
        private int GetIndex(double coordinate)
        {
            double index = Math.Floor(coordinate / _spacing);
            if (index < -_indexOffset) return -_indexOffset;
            else if (index > _maxIndex) return _maxIndex;
            else return (int)index;
        }
        private static long GetKey(int indexX, int indexY, int indexZ)
        {
            return ((long)(indexX + _indexOffset) << 42) |
                   ((long)(indexY + _indexOffset) << 21) |
                   (long)(indexZ + _indexOffset);
        }
    }
}
