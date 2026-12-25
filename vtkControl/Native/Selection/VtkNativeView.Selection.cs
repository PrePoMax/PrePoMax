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
using System.Runtime.InteropServices;
using System.Text;

namespace vtkControl.Native
{
    // The selection area of a native view (vtkNativeSelection.h)
    public sealed partial class VtkNativeView
    {
        // Methods
        // Picking: the screen to model step of a selection. A point pick returns false when nothing was picked; the
        // direction of projection is set either way
        public bool PickPoint(int x, int y, int selectionDistance, bool limitDistance, string[] selectableParts,
                              out double[] point, out double[] direction, out string partName, out int cellId)
        {
            return PickPoint(x, y, selectionDistance, limitDistance, selectableParts, out point, out direction,
                             out partName, out cellId, null);
        }
        internal bool PickPoint(int x, int y, int selectionDistance, bool limitDistance, string[] selectableParts,
                                out double[] point, out double[] direction, out string partName, out int cellId, int[] face)
        {
            if (face != null && face.Length != 10) throw new ArgumentException("Expected ten entries.", nameof(face));
            IntPtr handle = Handle();
            byte[] selectable = selectableParts == null ? null : VtkNativeLibrary.ToUtf8List(selectableParts);
            VtkNativePointPick pick = new VtkNativePointPick();
            byte[] buffer = ArrayPool<byte>.Shared.Rent(256);
            try
            {
                byte[] name = buffer;
                int required;
                VtkNativeStatus status = VtkNativeMethods.vtkn_view_pick_point(handle, x, y, selectionDistance,
                                                                              limitDistance ? 1 : 0, selectable, ref pick,
                                                                              name, name.Length, out required, face);
                if (status == VtkNativeStatus.BufferTooSmall)
                {
                    name = new byte[required];
                    status = VtkNativeMethods.vtkn_view_pick_point(handle, x, y, selectionDistance, limitDistance ? 1 : 0,
                                                                  selectable, ref pick, name, name.Length, out required, face);
                }
                VtkNativeLibrary.Check(status);
                direction = new double[] { pick.DirectionX, pick.DirectionY, pick.DirectionZ };
                cellId = pick.CellId;
                if (pick.Hit == 0)
                {
                    point = null;
                    partName = null;
                    return false;
                }
                point = new double[] { pick.PointX, pick.PointY, pick.PointZ };
                partName = Encoding.UTF8.GetString(name, 0, required - 1);
                return true;
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }
        //
        // An area pick: the parts rendered inside the box, and the six frustum planes as origin and normal
        public string[] PickArea(int x1, int y1, int x2, int y2, out double[][] planes)
        {
            IntPtr handle = Handle();
            double[] values = new double[36];
            // The native call actually renders the pick, even when asked only for the buffer size.
            byte[] buffer = ArrayPool<byte>.Shared.Rent(4096);
            string[] names;
            try
            {
                VtkNativeStatus status = VtkNativeMethods.vtkn_view_pick_area(handle, x1, y1, x2, y2, values,
                                                                              buffer, buffer.Length, out int required);
                if (status == VtkNativeStatus.BufferTooSmall)
                {
                    byte[] larger = ArrayPool<byte>.Shared.Rent(required);
                    ArrayPool<byte>.Shared.Return(buffer);
                    buffer = larger;
                    status = VtkNativeMethods.vtkn_view_pick_area(handle, x1, y1, x2, y2, values,
                                                                  buffer, buffer.Length, out required);
                }
                VtkNativeLibrary.Check(status);
                names = required <= 1 ? Array.Empty<string>() : Encoding.UTF8.GetString(buffer, 0, required - 2).Split('\0');
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(buffer);
            }
            planes = new double[6][];
            for (int i = 0; i < 6; i++)
            {
                planes[i] = new double[6];
                Array.Copy(values, 6 * i, planes[i], 0, 6);
            }
            return names;
        }
        // The name of the shown symbol actor under the point or closest to it within the selection distance, null
        // when there is none
        public string PickSymbol(int x, int y, int selectionDistance)
        {
            IntPtr handle = Handle();
            byte[] name = new byte[256];
            int required;
            VtkNativeStatus status = VtkNativeMethods.vtkn_view_pick_symbol(handle, x, y, selectionDistance, name,
                                                                           name.Length, out required);
            if (status == VtkNativeStatus.BufferTooSmall)
            {
                name = new byte[required];
                status = VtkNativeMethods.vtkn_view_pick_symbol(handle, x, y, selectionDistance, name, name.Length,
                                                               out required);
            }
            VtkNativeLibrary.Check(status);
            if (required <= 1) return null;
            return Encoding.UTF8.GetString(name, 0, required - 1);
        }
        public void SetSectionViewPickMode(bool partSelection, bool nodeOrElementSelection)
        {
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_set_section_view_pick_mode(Handle(), partSelection ? 1 : 0,
                                                                                          nodeOrElementSelection ? 1 : 0));
        }
        //
        // The id resolution. The surface cell closest to the point among the visible or the selectable parts, with
        // the node ids and coordinates of the cell, null when no part was searched. The element id is -1 when the
        // cell is beyond a non negative maxDistance; else the point is moved onto the cell
        public int GetClosestCell(ref double[] point, double maxDistance, string[] selectableParts, out int[] nodeIds,
                                  out double[][] nodeCoordinates)
        {
            CheckLength(point, 3, "point");
            byte[] selectable = selectableParts == null ? null : VtkNativeLibrary.ToUtf8List(selectableParts);
            VtkNativeClosestCell cell = new VtkNativeClosestCell();
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_get_closest_cell(Handle(), point, maxDistance, selectable,
                                                                              ref cell));
            nodeIds = null;
            nodeCoordinates = null;
            if (cell.NodeCount == 0) return -1;
            //
            nodeIds = new int[cell.NodeCount];
            nodeCoordinates = new double[cell.NodeCount][];
            for (int i = 0; i < cell.NodeCount; i++)
            {
                nodeIds[i] = cell.NodeIds[i];
                nodeCoordinates[i] = new double[] { cell.NodeCoordinates[3 * i], cell.NodeCoordinates[3 * i + 1],
                                                    cell.NodeCoordinates[3 * i + 2] };
            }
            point = new double[] { cell.PointX, cell.PointY, cell.PointZ };
            return cell.ElementId;
        }
        // The distance from the point to the closest cell of each named part and the normal of that cell
        public void GetClosestCellsOnParts(double[] point, string[] partNames, out double[] distances,
                                           out double[][] normals)
        {
            CheckLength(point, 3, "point");
            distances = new double[partNames.Length];
            double[] normalValues = new double[3 * partNames.Length];
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_get_closest_cells_on_parts(Handle(), point,
                VtkNativeLibrary.ToUtf8List(partNames), partNames.Length, distances, normalValues));
            normals = new double[partNames.Length][];
            for (int i = 0; i < partNames.Length; i++)
            {
                double[] normal = new double[] { normalValues[3 * i], normalValues[3 * i + 1], normalValues[3 * i + 2] };
                if (distances[i] >= 0 && (normal[0] != 0 || normal[1] != 0 || normal[2] != 0)) normals[i] = normal;
            }
        }
        public double GetSelectionPrecision(int selectionDistance)
        {
            double precision;
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_get_selection_precision(Handle(), selectionDistance,
                                                                                     out precision));
            return precision;
        }
        public double[] GetPartBounds(string name)
        {
            double[] bounds = new double[6];
            GetPartBounds(name, bounds);
            return bounds;
        }
        internal void GetPartBounds(string name, double[] bounds)
        {
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_get_part_bounds(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                             bounds));
        }
        public void SmoothPartToStl(string name, string fileName)
        {
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_smooth_part_to_stl(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                                  VtkNativeLibrary.ToUtf8(fileName)));
        }
        // The volume grid of a part, which the frustum selection searches; null removes it
        public void SetVolumeGrid(string name, VtkNativeMeshData grid)
        {
            if (grid == null)
            {
                VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_set_volume_grid(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                                 IntPtr.Zero));
                return;
            }
            using (VtkNativePinnedMesh pinnedGrid = grid.Pin()) UploadVolumeGrid(name, pinnedGrid.Mesh);
        }
        internal void UpdateVolumePoints(string name, CaeGlobals.PartExchangeData data)
        {
            int length = VtkNativeMeshData.CoordinateCount(data);
            if (length != checked(3 * data.Nodes.Ids.Length)) throw new ArgumentException("Invalid volume grid coordinates.");
            double[] coordinates = ArrayPool<double>.Shared.Rent(length);
            try
            {
                VtkNativeMeshData.CopyCoordinates(data, coordinates);
                VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_update_volume_points(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                                      coordinates, length / 3));
            }
            finally
            {
                ArrayPool<double>.Shared.Return(coordinates);
            }
        }
        internal void UploadVolumeGrid(string name, VtkNativeMesh mesh)
        {
            IntPtr gridPointer = ToUnmanaged(mesh);
            try
            {
                VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_set_volume_grid(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                                 gridPointer));
            }
            finally
            {
                Marshal.FreeHGlobal(gridPointer);
            }
        }
        // The nodes of the part's volume grid inside the frustum and its elements inside or crossing it
        public void GetIdsInsideFrustum(string name, double[][] planes, int pointCount, int cellCount,
                                        out int[] pointIds, out int[] cellIds, bool nodesOnly = false)
        {
            double[] planeValues = new double[6 * planes.Length];
            for (int i = 0; i < planes.Length; i++) Array.Copy(planes[i], 0, planeValues, 6 * i, 6);
            // Copy only the matching labels. The native vectors live through this synchronous callback.
            int[] points = null;
            int[] cells = null;
            Exception failure = null;
            void Receive(IntPtr pointData, int numPoints, IntPtr cellData, int numCells)
            {
                try
                {
                    points = numPoints == 0 ? Array.Empty<int>() : new int[numPoints];
                    cells = numCells == 0 ? Array.Empty<int>() : new int[numCells];
                    if (numPoints > 0) Marshal.Copy(pointData, points, 0, numPoints);
                    if (numCells > 0) Marshal.Copy(cellData, cells, 0, numCells);
                }
                catch (Exception ex) { failure = ex; }
            }
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_visit_frustum(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                            planeValues, planes.Length, nodesOnly ? 1 : 0, Receive));
            if (failure != null) throw failure;
            pointIds = points;
            cellIds = cells;
        }
        //
        // The selection layer
        public void AddHighlight(VtkNativeMeshData mesh, VtkNativeHighlightStyle style)
        {
            IntPtr handle = Handle();
            using (VtkNativePinnedMesh pinnedMesh = mesh.Pin())
            {
                VtkNativeMesh nativeMesh = pinnedMesh.Mesh;
                VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_add_highlight(handle, ref nativeMesh, ref style));
            }
        }
        internal bool HighlightGridNodes(string name, int[] ids, VtkNativeHighlightStyle style)
        {
            style.Points = 1;
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_highlight_grid_nodes(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                                    ids, ids.Length, ref style, out int drawn));
            return drawn != 0;
        }
        internal bool HighlightGridElements(string name, int[] nodes, int[] cells, VtkNativeHighlightStyle style)
        {
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_highlight_grid_elements(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                                       nodes, nodes.Length, cells, cells.Length,
                                                                                       ref style, out int drawn));
            return drawn != 0;
        }
        public void AddPartHighlight(string name, VtkNativeHighlightStyle style)
        {
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_add_part_highlight(Handle(), VtkNativeLibrary.ToUtf8(name),
                                                                                ref style));
        }
        public void ClearHighlights(bool currentOnly)
        {
            VtkNativeLibrary.Check(VtkNativeMethods.vtkn_view_clear_highlights(Handle(), currentOnly ? 1 : 0));
        }
    }
}
