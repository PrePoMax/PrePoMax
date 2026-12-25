// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Buffers;
using CaeGlobals;

namespace vtkControl.Native
{
    // A mesh as the flat arrays the C API takes: the coordinates, the cells in the VTK legacy layout, the cell types
    // and the PrePoMax ids. Pin hands the native side a vtkn_mesh that points into these arrays until it is disposed
    public sealed class VtkNativeMeshData
    {
        // Variables
        private readonly double[] _coordinates;
        private readonly int[] _cells;
        private readonly byte[] _cellTypes;
        private readonly int[] _pointIds;
        private readonly int[] _cellIds;


        // Properties
        public int PointCount { get { return _coordinates.Length / 3; } }
        public int CellCount { get { return _cellTypes.Length; } }


        // Constructors
        public VtkNativeMeshData(double[] coordinates, int[] cells, byte[] cellTypes, int[] pointIds, int[] cellIds)
        {
            if (coordinates == null || coordinates.Length % 3 != 0)
                throw new ArgumentException("The coordinates must be a multiple of 3 values.", "coordinates");
            if (cells == null) throw new ArgumentNullException("cells");
            if (cellTypes == null) throw new ArgumentNullException("cellTypes");
            if (pointIds != null && pointIds.Length != coordinates.Length / 3)
                throw new ArgumentException("There must be one point id per point.", "pointIds");
            if (cellIds != null && cellIds.Length != cellTypes.Length)
                throw new ArgumentException("There must be one cell id per cell.", "cellIds");
            //
            _coordinates = coordinates;
            _cells = cells;
            _cellTypes = cellTypes;
            _pointIds = pointIds;
            _cellIds = cellIds;
        }


        // Static methods
        internal static int CoordinateCount(PartExchangeData data)
        {
            return data.Nodes.Coor != null ? checked(3 * data.Nodes.Coor.Length) : data.Nodes.FlatCoor?.Length ?? 0;
        }
        internal static void CopyCoordinates(PartExchangeData data, double[] coordinates)
        {
            if (data.Nodes.Coor != null)
            {
                for (int i = 0; i < data.Nodes.Coor.Length; i++)
                {
                    coordinates[3 * i] = data.Nodes.Coor[i][0];
                    coordinates[3 * i + 1] = data.Nodes.Coor[i][1];
                    coordinates[3 * i + 2] = data.Nodes.Coor[i][2];
                }
            }
            else if (data.Nodes.FlatCoor != null)
            {
                for (int i = 0; i < data.Nodes.FlatCoor.Length; i++) coordinates[i] = data.Nodes.FlatCoor[i];
            }
        }
        private static void CopyCells(PartExchangeData data, int[][] cellNodeIds, int[] cells, byte[] cellTypes)
        {
            int offset = 0;
            for (int i = 0; i < cellNodeIds.Length; i++)
            {
                int[] cell = cellNodeIds[i];
                cells[offset++] = cell.Length;
                cell.AsSpan().CopyTo(cells.AsSpan(offset));
                offset += cell.Length;
                cellTypes[i] = (byte)data.Cells.Types[i];
            }
        }
        internal static int PackedLength(int[][] cellNodeIds)
        {
            int length = 0;
            for (int i = 0; i < cellNodeIds.Length; i++) length = checked(length + cellNodeIds[i].Length + 1);
            return length;
        }
        internal static long VolumeGridBytes(int points, int cells, int length)
        {
            // Include the block bounds and up to 32768 cached preview indices per label list.
            long blocks = ((points + 127L) / 128 + (cells + 127L) / 128) * 24;
            long preview = 4L * (Math.Min(points, 32768) + Math.Min(cells, 32768));
            return 24L * points + 13L * cells + 4L * (length + 1L) + blocks + preview;
        }
        internal static void UploadVolumeGrid(VtkNativeView view, string name, PartExchangeData data, int length)
        {
            int coordinatesLength = CoordinateCount(data);
            int count = data.Cells.CellNodeIds.Length;
            if (coordinatesLength % 3 != 0 || data.Nodes.Ids.Length != coordinatesLength / 3 || data.Cells.Ids.Length != count)
                throw new ArgumentException("The volume grid labels must match its points and cells.");
            double[] coordinates = null;
            int[] cells = null;
            byte[] types = null;
            try
            {
                coordinates = ArrayPool<double>.Shared.Rent(coordinatesLength);
                cells = ArrayPool<int>.Shared.Rent(length);
                types = ArrayPool<byte>.Shared.Rent(count);
                CopyCoordinates(data, coordinates);
                CopyCells(data, data.Cells.CellNodeIds, cells, types);
                using (VtkNativePinnedMesh pinned = new VtkNativePinnedMesh(coordinates, cells, types, data.Nodes.Ids,
                                                                            data.Cells.Ids))
                {
                    // Rented buffers can be larger than their logical payload.
                    VtkNativeMesh mesh = pinned.Mesh;
                    mesh.PointCount = coordinatesLength / 3;
                    mesh.CellsLength = length;
                    mesh.CellCount = count;
                    view.UploadVolumeGrid(name, mesh);
                }
            }
            finally
            {
                if (types != null) ArrayPool<byte>.Shared.Return(types);
                if (cells != null) ArrayPool<int>.Shared.Return(cells);
                if (coordinates != null) ArrayPool<double>.Shared.Return(coordinates);
            }
        }
        public static VtkNativeMeshData FromPartExchangeData(PartExchangeData data)
        {
            if (data == null) return null;
            double[] coordinates = GC.AllocateUninitializedArray<double>(CoordinateCount(data));
            CopyCoordinates(data, coordinates);
            //
            int[][] cellNodeIds = data.Cells.CellNodeIds ?? Array.Empty<int[]>();
            int length = PackedLength(cellNodeIds);
            int[] cells = GC.AllocateUninitializedArray<int>(length);
            byte[] cellTypes = new byte[cellNodeIds.Length];
            CopyCells(data, cellNodeIds, cells, cellTypes);
            //
            int[] pointIds = data.Nodes.Ids != null && data.Nodes.Ids.Length == coordinates.Length / 3 ? data.Nodes.Ids : null;
            int[] cellIds = data.Cells.Ids != null && data.Cells.Ids.Length == cellTypes.Length ? data.Cells.Ids : null;
            return new VtkNativeMeshData(coordinates, cells, cellTypes, pointIds, cellIds);
        }


        // Methods                                                                                                                  
        internal VtkNativePinnedMesh Pin()
        {
            return new VtkNativePinnedMesh(_coordinates, _cells, _cellTypes, _pointIds, _cellIds);
        }
    }
}
