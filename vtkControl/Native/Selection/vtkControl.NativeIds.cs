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
using CaeGlobals;
using CaeMesh;
using vtkControl.Native;

namespace vtkControl
{
    // The id resolution of the Selection region through the native view: the helpers the Controller resolves the
    // picks with (GetGeometryPickProperties, GetPointAndCellIdsInsideFrustum, GetClosestCellsOnActors,
    // GetSelectionPrecision) take their cells, distances and frustum ids from it
    public partial class vtkControl
    {
        // Variables
        private WeakReference<PartExchangeData> _selectionGrid;
        private readonly double[] _selectionPlanes = new double[36];
        private int[] _selectionPoints;
        private int[] _selectionCells;
        private Dictionary<string, Tuple<VtkNativeView, vtkMaxActor, double, PartExchangeData>> _nativeVolumeGrids;


        // Methods
        private string[] GetNativeSelectableParts()
        {
            if (_selectableActorsFilter == null) return null;
            string[] selectableParts = new string[_selectableActorsFilter.Count];
            _selectableActorsFilter.CopyTo(selectableParts);
            return selectableParts;
        }
        // The closest cell of the visible parts to a point: a pick by the user is limited to the selection precision,
        // a regeneration takes the closest cell
        private int NativeGetClosestCell(ref double[] point, out int[] cellFaceNodeIds, out double[][] cellFaceNodeCoor)
        {
            double maxDistance = _renderingOn && _userPick ? _nativeMirror.GetSelectionPrecision(_selectionDistance) : -1;
            return _nativeMirror.GetClosestCell(ref point, maxDistance, GetNativeSelectableParts(), out cellFaceNodeIds,
                                                out cellFaceNodeCoor);
        }
        private void NativeGetGeometryPickProperties(double[] point, out int elementId, out int[] edgeNodeIds,
                                                     out int[] cellFaceNodeIds)
        {
            elementId = NativeGetClosestCell(ref point, out cellFaceNodeIds, out _);
            if (cellFaceNodeIds == null)
            {
                edgeNodeIds = null;
                return;
            }
            edgeNodeIds = GetEdgeNodeIds(point, elementId, cellFaceNodeIds);
        }
        private int[] GetEdgeNodeIds(double[] point, int globalCellId, int[] globalCellFaceNodeIds)
        {
            vtkMaxActorData cellFaceData = Controller_GetCellFaceActorData(globalCellId, globalCellFaceNodeIds);
            int[] nodeIds;
            GetClosestEdgeCell(point, cellFaceData, out nodeIds, out _, out _, out _);
            return nodeIds;
        }
        // The node of the closest surface cell nearest to the point
        private int NativeGetNodeIdOnCellFaceClosestToPoint(double[] point)
        {
            int[] nodeIds;
            double[][] coor;
            if (NativeGetClosestCell(ref point, out nodeIds, out coor) == -1) return -1;
            double distance;
            double minDistance = double.MaxValue;
            int minId = -1;
            for (int i = 0; i < coor.Length; i++)
            {
                distance = (coor[i][0] - point[0]) * (coor[i][0] - point[0]) +
                           (coor[i][1] - point[1]) * (coor[i][1] - point[1]) +
                           (coor[i][2] - point[2]) * (coor[i][2] - point[2]);
                if (distance < minDistance)
                {
                    minDistance = distance;
                    minId = i;
                }
            }
            return nodeIds[minId];
        }
        // The ids inside a frustum from the bounds and the frustum extraction of the native view
        private void NativeGetPointAndCellIdsInsideFrustum(double[][] planeParameters, out int[] pointIds,
                                                           out int[] cellIds)
        {
            HashSet<int> globalPointIds = new HashSet<int>();
            HashSet<int> globalCellIds = new HashSet<int>();
            foreach (var entry in _actors)
            {
                vtkMaxActor actor = entry.Value;
                bool visible = IsGeometryDrawnOrCut(actor);
                if (_selectableActorsFilter != null) visible = _selectableActorsFilter.Contains(actor.Name);
                if (!visible || !actor.VolumeGridAvailable || !_nativeMirrorNames.Contains(entry.Key)) continue;
                //
                BoundingBox bb = new BoundingBox(_nativeMirror.GetPartBounds(entry.Key));
                FrustumBoxResultEnum boxResult = bb.TestBoundsAgainstFrustum(planeParameters);
                if (boxResult == FrustumBoxResultEnum.Outside) continue;
                if (boxResult == FrustumBoxResultEnum.Inside && TryAddWholePart(actor, globalPointIds, globalCellIds))
                    continue;
                PartExchangeData grid = SendNativeVolumeGrid(entry.Key, actor);
                if (grid == null) continue;
                if (boxResult == FrustumBoxResultEnum.Inside)
                {
                    globalPointIds.UnionWith(grid.Nodes.Ids);
                    globalCellIds.UnionWith(grid.Cells.Ids);
                    continue;
                }
                int[] insidePointIds;
                int[] insideCellIds;
                GetGridSelection(entry.Key, grid, planeParameters, false, out insidePointIds, out insideCellIds);
                // A single FE grid already has unique node and element labels. Keep cache ownership private.
                if (_actors.Count == 1)
                {
                    pointIds = (int[])insidePointIds.Clone();
                    cellIds = (int[])insideCellIds.Clone();
                    return;
                }
                globalPointIds.UnionWith(insidePointIds);
                globalCellIds.UnionWith(insideCellIds);
            }
            pointIds = new int[globalPointIds.Count];
            globalPointIds.CopyTo(pointIds);
            cellIds = new int[globalCellIds.Count];
            globalCellIds.CopyTo(cellIds);
        }
        // Preview and release use the same six planes. A grid upload creates a new label object,
        // so an actor, frame or view replacement cannot hit this cache.
        private void GetGridSelection(string name, PartExchangeData grid, double[][] planes, bool nodesOnly,
                                      out int[] points, out int[] cells)
        {
            if (_selectionGrid != null && _selectionGrid.TryGetTarget(out PartExchangeData previous) &&
                previous == grid && (nodesOnly || _selectionCells != null) && planes.Length == 6)
            {
                int i = 0;
                while (i < 6 && planes[i].AsSpan().SequenceEqual(_selectionPlanes.AsSpan(i * 6, 6))) i++;
                if (i == 6)
                {
                    points = _selectionPoints;
                    cells = nodesOnly ? Array.Empty<int>() : _selectionCells;
                    return;
                }
            }
            _nativeMirror.GetIdsInsideFrustum(name, planes, grid.Nodes.Ids.Length, grid.Cells.Ids.Length,
                                               out points, out cells, nodesOnly);
            if (points.Length + cells.Length > 65536) return;
            if (_selectionGrid == null) _selectionGrid = new WeakReference<PartExchangeData>(grid);
            else _selectionGrid.SetTarget(grid);
            for (int i = 0; i < 6; i++) Array.Copy(planes[i], 0, _selectionPlanes, i * 6, 6);
            _selectionPoints = points;
            _selectionCells = nodesOnly ? null : cells;
        }
        // The faces of a part are drawn when it is shown, unless the wireframe of the edges takes their place; a part
        // the section view cuts is selected through its cut
        private bool IsGeometryDrawnOrCut(vtkMaxActor actor)
        {
            if (!actor.VtkMaxActorVisible) return false;
            if (actor.GeometryHiddenBySectionView) return true;
            return !(actor.UseEdgeVisibility && _edgesVisibility == vtkEdgesVisibility.Wireframe);
        }
        // The volume grid of a part for the native view: the grid the actor's provider returns is sent once per view,
        // actor and animation frame, as vtkMaxActor keeps its grid until the actor is replaced (new scalars change
        // no id). A transformed copy is not ported: its grid is the source part's, untransformed
        private PartExchangeData SendNativeVolumeGrid(string name, vtkMaxActor actor)
        {
            if (actor.VolumeGridProvider == null) return null;
            string sourceName = actor.VolumeGridSourceName ?? name;
            double framePosition = _animationActors.ContainsKey(sourceName)
                ? _currentAnimationFrameNumber + _currentAnimationFrameWeight : -1;
            if (_nativeVolumeGrids == null)
                _nativeVolumeGrids = new Dictionary<string, Tuple<VtkNativeView, vtkMaxActor, double, PartExchangeData>>();
            //
            Tuple<VtkNativeView, vtkMaxActor, double, PartExchangeData> sent;
            if (_nativeVolumeGrids.TryGetValue(name, out sent) && sent.Item1 == _nativeMirror && sent.Item2 == actor &&
                sent.Item3 == framePosition) return sent.Item4;
            //
            PartExchangeData data = actor.VolumeGridProvider(sourceName);
            if (data == null || data.Nodes == null || data.Nodes.Ids == null || data.Cells == null ||
                data.Cells.CellNodeIds == null || data.Cells.Ids == null) return null;
            _nativeMirror.SetVolumeGrid(name, VtkNativeMeshData.FromPartExchangeData(data));
            // VTK owns the copied coordinates and connectivity. Frustum selection only needs the ID arrays.
            PartExchangeData labels = new PartExchangeData();
            labels.Nodes.Ids = data.Nodes.Ids;
            labels.Cells.Ids = data.Cells.Ids;
            _nativeVolumeGrids[name] = Tuple.Create(_nativeMirror, actor, framePosition, labels);
            return labels;
        }
    }
}
