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
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using CaeGlobals;
using vtkControl.Native;

namespace vtkControl
{
    // The geometry area: the regions of the geometry keep the actors as vtkMaxActor and the native view draws them. A
    // native call that fails is recorded rather than thrown, so that the control keeps working and the checks report
    // the failure
    public partial class vtkControl
    {
        // Variables
        private readonly HashSet<vtkMaxActor> _nativeActors = new HashSet<vtkMaxActor>();
        private readonly List<string> _nativeMirrorErrors = new List<string>();
        private bool _nativeMirrorAllGeometry;
        private bool _nativePartsOnly;
        private int _nativeTransformIndex;


        // Methods
        // The parts only mode of the checks keeps every actor of the geometry area drawn, in every layer, instead of
        // the base layer alone
        public void SetNativeMirrorAllGeometry(bool allGeometry)
        {
            _nativeMirrorAllGeometry = allGeometry;
        }
        // The parts only mode of the checks: the native view keeps the base layer only
        private void ClearToBaseLayer()
        {
            RunNative("PartsOnly", () =>
            {
                _nativeMirror.Clear(VtkNativeClear.Overlay);
                _nativeMirror.Clear(VtkNativeClear.Selection);
            });
        }
        public string[] GetNativeMirrorErrors()
        {
            return _nativeMirrorErrors.ToArray();
        }
        private bool IsNativeGeometryOn()
        {
            return _nativeMirror != null && (_nativeAreas & VtkNativeArea.Geometry) != 0;
        }
        private bool IsNativeLayerDrawn(vtkRendererLayer layer)
        {
            return !_nativePartsOnly || _nativeMirrorAllGeometry || layer == vtkRendererLayer.Base;
        }
        private void RunNative(string operation, Action action)
        {
            if (!IsNativeGeometryOn()) return;
            try
            {
                action();
            }
            catch (Exception ex)
            {
                _nativeMirrorErrors.Add(operation + ": " + ex.Message);
            }
        }
        // AddCells, AddPoints and the actors added again: the actor is built natively from the data it was built
        // from, with what changed on it since
        private void AddNativeActor(vtkMaxActor actor)
        {
            vtkMaxActorData data = actor.Data;
            if (data == null || data.Geometry == null || !IsNativeGeometryOn() || !IsNativeLayerDrawn(actor.Layer)) return;
            RunNative("AddActor " + actor.Name, () =>
            {
                _nativeMirror.AddActor(actor.Name, actor.ParentName, actor.GetNativeStyle(),
                                       VtkNativeMeshData.FromPartExchangeData(data.Geometry),
                                       VtkNativeMeshData.FromPartExchangeData(data.ModelEdges),
                                       VtkNativeMeshData.FromPartExchangeData(actor.ModelEdgesToDraw));
                FinishNativeActorAdd(actor);
            });
        }
        // AddCells of many actors: the native actors of the parts, which take most of the time, are built on several
        // threads at once and added in the order of the actors; the others are added as AddNativeActor adds them, as is
        // a part whose build failed, so that its error is recorded the same way. The first part is built alone, so that
        // VTK sets up what it shares between the threads before they start
        private void AddNativeActors(vtkMaxActor[] actors)
        {
            if (!IsNativeGeometryOn()) return;
            //
            IntPtr[] builtParts = new IntPtr[actors.Length];
            List<int> partIndices = new List<int>();
            for (int i = 0; i < actors.Length; i++)
            {
                vtkMaxActorData data = actors[i].Data;
                if (data != null && data.Geometry != null && data.IsAPart && IsNativeLayerDrawn(actors[i].Layer))
                    partIndices.Add(i);
            }
            try
            {
                IntPtr viewHandle = _nativeMirror.Handle();
                if (partIndices.Count > 0)
                    builtParts[partIndices[0]] = TryBuildNativePart(viewHandle, actors[partIndices[0]]);
                Parallel.For(1, partIndices.Count,
                             i => builtParts[partIndices[i]] = TryBuildNativePart(viewHandle, actors[partIndices[i]]));
                //
                for (int i = 0; i < actors.Length; i++)
                {
                    IntPtr builtPart = builtParts[i];
                    if (builtPart == IntPtr.Zero)
                    {
                        AddNativeActor(actors[i]);
                        continue;
                    }
                    // AddBuiltPart owns the part from its call on; a part RunNative does not add stays to be destroyed
                    int index = i;
                    vtkMaxActor actor = actors[i];
                    RunNative("AddActor " + actor.Name, () =>
                    {
                        builtParts[index] = IntPtr.Zero;
                        _nativeMirror.AddBuiltPart(actor.Name, actor.ParentName, builtPart);
                        FinishNativeActorAdd(actor);
                    });
                }
            }
            finally
            {
                foreach (IntPtr builtPart in builtParts)
                {
                    if (builtPart != IntPtr.Zero) VtkNativeView.DestroyBuiltPart(builtPart);
                }
            }
        }
        private static IntPtr TryBuildNativePart(IntPtr viewHandle, vtkMaxActor actor)
        {
            try
            {
                vtkMaxActorData data = actor.Data;
                return VtkNativeView.BuildPart(viewHandle, actor.Name, actor.GetNativeStyle(),
                                               VtkNativeMeshData.FromPartExchangeData(data.Geometry),
                                               VtkNativeMeshData.FromPartExchangeData(data.ModelEdges),
                                               VtkNativeMeshData.FromPartExchangeData(actor.ModelEdgesToDraw));
            }
            catch
            {
                return IntPtr.Zero;
            }
        }
        private void FinishNativeActorAdd(vtkMaxActor actor)
        {
            _nativeActors.Add(actor);
            if (actor.Layer == vtkRendererLayer.Base && actor.IsAPart) _nativeMirrorNames.Add(actor.Name);
            SetNativeActorColors(actor);
            double[] offset = actor.ExplodedOffset;
            if (offset[0] != 0 || offset[1] != 0 || offset[2] != 0)
                _nativeMirror.SetExplodedViewOffsets(new string[] { actor.Name }, new double[][] { offset });
        }
        // The symbol methods: the native view builds the symbol from the points and normals of the data, and draws
        // its silhouette edges when this control draws them
        private void AddNativeSymbol(vtkMaxActor actor, vtkMaxActorData data, VtkNativeSymbol kind, double symbolSize,
                                     int joint = 0, bool invert = false, bool center = false, double relativeSize = 1)
        {
            AddNativeSymbol(actor, data, kind, symbolSize, data.Geometry.Nodes.Coor, data.Geometry.Nodes.Normals, joint,
                            invert, center, relativeSize);
        }
        private void AddNativeSymbol(vtkMaxActor actor, vtkMaxActorData data, VtkNativeSymbol kind, double symbolSize,
                                     double[][] points, double[][] normals, int joint = 0, bool invert = false,
                                     bool center = false, double relativeSize = 1)
        {
            if (!IsNativeLayerDrawn(data.Layer)) return;
            RunNative("AddSymbol " + actor.Name, () =>
            {
                List<double> pointValues = new List<double>();
                foreach (double[] point in points ?? new double[0][])
                {
                    if (point != null && point.Length == 3) pointValues.AddRange(point);
                }
                double[] normalValues = null;
                if (kind != VtkNativeSymbol.Sphere && normals != null)
                {
                    normalValues = new double[3 * normals.Length];
                    for (int i = 0; i < normals.Length; i++) Array.Copy(normals[i], 0, normalValues, 3 * i, 3);
                }
                VtkNativePartStyle style = VtkNativePartStyle.FromActorData(data);
                style.Visible = actor.VtkMaxActorVisible ? 1 : 0;
                VtkNativeSymbolParameters parameters = new VtkNativeSymbolParameters();
                parameters.Kind = (int)kind;
                parameters.Joint = joint;
                parameters.SymbolSize = symbolSize;
                parameters.RelativeSize = relativeSize;
                parameters.Invert = invert ? 1 : 0;
                parameters.Center = center ? 1 : 0;
                parameters.DrawEdges = _drawSymbolEdges ? 1 : 0;
                _nativeMirror.AddSymbolActor(actor.Name, style, pointValues.ToArray(), normalValues, parameters);
                _nativeActors.Add(actor);
            });
        }
        // AddVectorFieldActor, AddTensorFieldActor and the animated plots: the line arrows of five points
        // each, followed by the points of the nodes, which the native view draws unlit in the colors of their values
        private void AddNativeGlyphActor(vtkMaxActor actor, vtkMaxActorData data, float[] coordinates, float[] values,
                                         int arrowCount, int vertexCount)
        {
            if (!IsNativeLayerDrawn(data.Layer)) return;
            RunNative("AddGlyphActor " + actor.Name, () =>
            {
                VtkNativeExtremeNodes? extremes = null;
                NodesExchangeData extremeNodes = data.Geometry.ExtremeNodes;
                if (extremeNodes != null && extremeNodes.Ids != null)
                    extremes = VtkNativeExtremeNodes.FromNodesExchangeData(extremeNodes);
                VtkNativePartStyle style = VtkNativePartStyle.FromActorData(data);
                style.Visible = actor.VtkMaxActorVisible ? 1 : 0;
                _nativeMirror.AddLinePlot(actor.Name, actor.ParentName, style, coordinates, values,
                                          arrowCount, vertexCount, extremes);
                _nativeActors.Add(actor);
            });
        }
        // AddCaptionActor and AddLabelActor: the text at its scaled size
        private void AddNativeCaption(vtkMaxCaptionActor actor, string caption, double[] position, double[] offset,
                                      double fontScaleFactor, vtkRendererLayer layer)
        {
            if (!IsNativeLayerDrawn(layer)) return;
            RunNative("AddCaption " + actor.Name, () =>
            {
                _nativeMirror.AddCaption(actor.Name, caption, position, offset, (int)(_textFontSize * fontScaleFactor),
                                         VtkNativePartStyle.ToNativeLayer(layer), actor.UseSecondaryHighlightColor);
                _nativeActors.Add(actor);
            });
        }
        private void AddNativeLabels(vtkMaxCaptionActor actor, double[][] positions, string[] labels, Color color,
                                     double fontScaleFactor, vtkRendererLayer layer)
        {
            if (!IsNativeLayerDrawn(layer)) return;
            RunNative("AddLabels " + actor.Name, () =>
            {
                _nativeMirror.AddLabels(actor.Name, positions, labels, color, (int)(_textFontSize * fontScaleFactor),
                                        VtkNativePartStyle.ToNativeLayer(layer));
                _nativeActors.Add(actor);
            });
        }
        // UpdateMeasurementAnnotation, UpdateOverlayPointsActor and UpdateOverlayCaptionActorPosition: the overlay
        // actors keep their cells and move their points
        private void SetNativeActorPoints(vtkMaxActor actor, double[][] coordinates, double[][] normals)
        {
            if (actor == null || !_nativeActors.Contains(actor)) return;
            RunNative("SetActorPoints " + actor.Name, () =>
                _nativeMirror.SetActorPoints(actor.Name, VtkNativePartStyle.ToNativeLayer(actor.Layer), coordinates, normals));
        }
        private void SetNativeCaptionPosition(vtkMaxActor actor, double[] position)
        {
            if (actor == null || !_nativeActors.Contains(actor)) return;
            RunNative("SetCaptionPosition " + actor.Name, () => _nativeMirror.SetCaptionPosition(actor.Name, position));
        }
        // AddCoordinateSystemSymbol and AddMaterialAxesSymbol
        private void AddNativeCoordinateSystemSymbol(string name, double[] origin, double[][] axisDirections,
                                                     string[] labels, double symbolSize, vtkRendererLayer layer,
                                                     bool materialAxes)
        {
            if (_nativePartsOnly && !_nativeMirrorAllGeometry) return;
            RunNative("AddCoordinateSystemSymbol", () =>
                _nativeMirror.AddCoordinateSystemSymbol(name, origin, axisDirections, labels, symbolSize,
                                                        VtkNativePartStyle.ToNativeLayer(layer), materialAxes));
        }
        // UpdateFollowerViewPint and UpdateFollowerViewPlane: the camera moves, its points by the rotation and the
        // translation and its view up by the rotation
        private void MoveNativeCamera(double[][] rotation, double[] translation)
        {
            RunNative("FollowerView", () =>
            {
                double[] camera = _nativeMirror.GetCamera();
                double[] moved = new double[10];
                for (int point = 0; point < 3; point++)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        double value = point < 2 ? translation[i] : 0;
                        for (int j = 0; j < 3; j++) value += rotation[i][j] * camera[3 * point + j];
                        moved[3 * point + i] = value;
                    }
                }
                moved[9] = camera[9];
                _nativeMirror.SetViewParameters(moved);
            });
        }
        private bool HasMatchingResultParts(CaeMesh.FeMesh mesh, bool hasOverlay, bool overlayOnly = false)
        {
            if (!IsNativeGeometryOn() || _animationActors.Count != 0 || _actorsHiddenUnderHighlight.Count != 0) return false;
            if (!overlayOnly && _transforms.Count != 0) return false;
            int count = 0;
            foreach (var entry in mesh.Parts)
            {
                CaeMesh.BasePart part = entry.Value;
                if (part.Labels.Length == 0) continue;
                if (!_actors.TryGetValue(entry.Key, out vtkMaxActor actor) || !actor.IsAPart || !_nativeActors.Contains(actor) ||
                    actor.Data == null || actor.PartElementIds != part.Labels || actor.PartNodeIds != part.NodeLabels ||
                    actor.ModelEdgesToDraw != null || actor.VtkMaxActorVisible != part.Visible ||
                    actor.Data.SmoothShaded != part.SmoothShaded || Array.Exists(actor.ExplodedOffset, x => x != 0)) return false;
                count++;
                if (actor.PendingOverlay != null)
                {
                    if (!hasOverlay || part.Visible) return false;
                }
                else if (hasOverlay)
                {
                    if (!_actors.TryGetValue(entry.Key + "_undeformed", out vtkMaxActor overlay) ||
                        !overlay.IsAPart || !_nativeActors.Contains(overlay)) return false;
                    count++;
                }
            }
            foreach (vtkMaxActor actor in _actors.Values)
            {
                if (!actor.IsAPart) continue;
                if (actor.Copies.Count != 0 && _transforms.Count == 0) return false;
                count += actor.Copies.Count - 1;
            }
            return count == 0;
        }
        public bool TryChangeUndeformedOverlay(CaeMesh.FeMesh mesh, bool hadOverlay,
                                               Func<CaeMesh.BasePart, vtkMaxActorData, vtkMaxActorData> getOverlay)
        {
            if (!HasMatchingResultParts(mesh, hadOverlay, true)) return false;
            foreach (var entry in mesh.Parts)
            {
                if (entry.Value.Labels.Length == 0 || mesh.Parts.ContainsKey(entry.Key + "_undeformed")) return false;
            }
            int errors = _nativeMirrorErrors.Count;
            bool transformed = _transforms.Count > 0;
            List<string> removed = new List<string>();
            List<vtkMaxActor> added = new List<vtkMaxActor>();
            SuspendCameraAdjustment();
            try
            {
                foreach (var entry in mesh.Parts)
                {
                    vtkMaxActor source = _actors[entry.Key];
                    if (source.PendingOverlay != null) source.PendingOverlay = null;
                    else if (hadOverlay)
                    {
                        string name = entry.Key + "_undeformed";
                        RemoveActorWithCopies(_actors[name]);
                        _nativeMirrorNames.Remove(name);
                        removed.Add(entry.Key);
                    }
                    if (getOverlay == null) continue;
                    if (!entry.Value.Visible && !transformed)
                    {
                        // Keep the factory on the source so clearing the scene also drops pending work.
                        CaeMesh.BasePart part = entry.Value;
                        vtkMaxActorData data = source.Data;
                        source.PendingOverlay = () => getOverlay(part, data);
                        continue;
                    }
                    vtkMaxActorData overlay = getOverlay(entry.Value, source.Data);
                    if (transformed && overlay.UndeformedIds == null) return false;
                    AddOverlay(added, overlay, entry.Value.Visible);
                }
                if (removed.Count > 0) RunNative("RemoveUndeformed", () => _nativeMirror.UpdateUndeformed(removed.ToArray()));
                AddNativeOverlays(added, transformed);
            }
            finally
            {
                ResumeCameraAdjustment();
            }
            if (_nativeMirrorErrors.Count != errors) return false;
            if (removed.Count > 0 || added.Count > 0) RenderScene();
            return true;
        }
        private void AddOverlay(List<vtkMaxActor> added, vtkMaxActorData data, bool visible)
        {
            vtkMaxActor actor = new vtkMaxActor(data);
            actor.VtkMaxActorVisible = visible;
            AddActorGeometry(actor, vtkRendererLayer.Base);
            added.Add(actor);
        }
        private void AddPendingOverlays(HashSet<string> shown)
        {
            List<vtkMaxActor> pending = new List<vtkMaxActor>();
            foreach (vtkMaxActor source in _actors.Values)
            {
                if (source.PendingOverlay != null && (shown == null || shown.Contains(source.Name))) pending.Add(source);
            }
            if (pending.Count == 0) return;
            List<vtkMaxActor> added = new List<vtkMaxActor>(pending.Count);
            foreach (vtkMaxActor source in pending)
            {
                AddOverlay(added, source.PendingOverlay(), source.VtkMaxActorVisible);
                source.PendingOverlay = null;
            }
            AddNativeOverlays(added, false);
        }
        private void AddNativeOverlays(List<vtkMaxActor> added, bool transform)
        {
            if (added.Count == 0) return;
            RunNative("AddUndeformed", () =>
            {
                int first = 0;
                while (first < added.Count)
                {
                    // Bound the staging buffers for assemblies, allowing one large part to occupy its own batch.
                    int count = 0;
                    int points = 0;
                    int faces = 0;
                    while (first + count < added.Count && count < 128)
                    {
                        vtkMaxActorData data = added[first + count].Data;
                        if (data.UndeformedIds == null) break;
                        if (count > 0 && data.UndeformedIds.Length > 65536 - points) break;
                        points += data.UndeformedIds.Length;
                        faces = checked(faces + data.Geometry.Cells.Types.AsSpan().Count((int)vtkCellType.VTK_QUADRATIC_QUAD));
                        count++;
                    }
                    if (count == 0)
                    {
                        AddNativeActor(added[first++]);
                        continue;
                    }
                    AddOverlayBatch(added, first, count, points, faces, transform);
                    first += count;
                }
                if (!transform) return;
                _nativeTransformIndex = 0;
                foreach (var pattern in _transforms)
                {
                    TransformAllMaxActors(pattern.Item1, pattern.Item2, added);
                    _nativeTransformIndex++;
                }
            });
        }
        private void AddOverlayBatch(List<vtkMaxActor> added, int first, int count, int pointCount, int faceCount, bool transform)
        {
            string[] sources = new string[count];
            VtkNativePartStyle[] styles = new VtkNativePartStyle[count];
            int[] sizes = new int[2 * count];
            double[] points = ArrayPool<double>.Shared.Rent(checked(pointCount * 3));
            int[] quads = null;
            try
            {
                quads = ArrayPool<int>.Shared.Rent(checked(faceCount * 9));
                int p = 0;
                int q = 0;
                for (int i = 0; i < count; i++)
                {
                    vtkMaxActor actor = added[first + i];
                    vtkMaxActorData data = actor.Data;
                    sources[i] = actor.Name.Substring(0, actor.Name.Length - "_undeformed".Length);
                    styles[i] = actor.GetNativeStyle();
                    sizes[2 * i] = data.UndeformedIds.Length;
                    for (int j = 0; j < data.UndeformedIds.Length; j++)
                    {
                        CaeMesh.FeNode node = data.GetUndeformedNode(j);
                        points[p++] = node.X;
                        points[p++] = node.Y;
                        points[p++] = node.Z;
                    }
                    if (faceCount == 0) continue;
                    // Match BuildPolyData's triangle order. Vertex and line cells add no polygons.
                    int start = q;
                    int triangle = 0;
                    int[] types = data.Geometry.Cells.Types;
                    for (int j = 0; j < types.Length; j++)
                    {
                        switch ((vtkCellType)types[j])
                        {
                            case vtkCellType.VTK_TRIANGLE: triangle++; break;
                            case vtkCellType.VTK_QUAD: triangle += 2; break;
                            case vtkCellType.VTK_QUADRATIC_TRIANGLE: triangle += 4; break;
                            case vtkCellType.VTK_QUADRATIC_QUAD:
                                quads[q++] = triangle;
                                data.Geometry.Cells.CellNodeIds[j].AsSpan(0, 8).CopyTo(quads.AsSpan(q));
                                q += 8;
                                triangle += 6;
                                break;
                        }
                    }
                    sizes[2 * i + 1] = (q - start) / 9;
                }
                _nativeMirror.UpdateUndeformed(sources, styles, sizes, points, pointCount, quads, faceCount, transform);
                for (int i = 0; i < count; i++) FinishNativeActorAdd(added[first + i]);
            }
            finally
            {
                ArrayPool<double>.Shared.Return(points);
                if (quads != null) ArrayPool<int>.Shared.Return(quads);
            }
        }
        public bool TryKeepResultParts(CaeMesh.FeMesh mesh, bool overlay, bool section)
        {
            if (section != _sectionViewData.Active || !HasMatchingResultParts(mesh, overlay)) return false;
            int errors = _nativeMirrorErrors.Count;
            ClearScene(true);
            return errors == _nativeMirrorErrors.Count;
        }
        public bool TryUpdateResultParts(CaeMesh.FeMesh mesh, bool move, bool contours,
                                          Func<CaeMesh.BasePart, int[], PartExchangeData> getValues)
        {
            bool updated = false;
            RunNative("UpdateResultParts", () =>
            {
                bool changeContours = false;
                // Keep undeformed copies untouched. Only the original parts receive new coordinates and contours.
                int remaining = 0;
                foreach (var entry in mesh.Parts)
                    if (entry.Value.Labels.Length > 0) remaining++;
                foreach (var entry in mesh.Parts)
                {
                    if (entry.Value.Labels.Length == 0) continue;
                    vtkMaxActor actor = _actors[entry.Key];
                    PartExchangeData geometry = actor.Data.Geometry;
                    if (move)
                    {
                        NodesExchangeData edgeNodes = actor.Data.ModelEdges?.Nodes;
                        int pointCount = geometry.Nodes.Ids?.Length ?? 0;
                        int edgeCount = edgeNodes?.Ids?.Length ?? 0;
                        double[] points = ArrayPool<double>.Shared.Rent(checked(3 * pointCount));
                        double[] edges = null;
                        try
                        {
                            edges = ArrayPool<double>.Shared.Rent(checked(3 * edgeCount));
                            FillMeshPoints(mesh, geometry.Nodes, points);
                            FillMeshPoints(mesh, edgeNodes, edges);
                            _nativeMirror.SetResultPoints(actor.Name, points, pointCount, edges, edgeCount, --remaining == 0);
                        }
                        finally
                        {
                            ArrayPool<double>.Shared.Return(points);
                            if (edges != null) ArrayPool<double>.Shared.Return(edges);
                        }
                        _nativeVolumeGrids?.Remove(actor.Name);
                    }
                    if (getValues != null)
                    {
                        PartExchangeData data = getValues(mesh.Parts[actor.Name], geometry.Nodes.Ids);
                        if (data != null && !geometry.Nodes.Ids.AsSpan().SequenceEqual(data.Nodes.Ids)) return;
                        actor.SetResultData(data);
                        _nativeMirror.SetActorScalars(actor.Name, actor.Values, GetNativeExtremes(actor.MinNode, actor.MaxNode));
                    }
                    if (actor.ColorContours != contours) changeContours = true;
                    actor.ColorContours = contours;
                    actor.Data.ColorContours = contours;
                }
                if (changeContours)
                {
                    List<string> names = new List<string>(mesh.Parts.Count);
                    foreach (var entry in mesh.Parts)
                        if (entry.Value.Labels.Length > 0) names.Add(entry.Key);
                    _nativeMirror.SetActorsColorContours(names.ToArray(), contours);
                }
                updated = true;
            });
            return updated;
        }
        public bool TryUpdateExplodedMesh(CaeMesh.FeMesh mesh)
        {
            if (!IsNativeGeometryOn()) return false;
            foreach (var entry in mesh.Parts)
            {
                if (entry.Value.Labels.Length == 0) continue;
                if (!_actors.TryGetValue(entry.Key, out vtkMaxActor actor) || !actor.IsAPart || !_nativeActors.Contains(actor) ||
                    actor.Data == null || actor.ModelEdgesToDraw != null) return false;
            }
            //
            bool updated = false;
            RunNative("UpdateExplodedMesh", () =>
            {
                foreach (var entry in mesh.Parts)
                {
                    if (entry.Value.Labels.Length == 0) continue;
                    vtkMaxActor actor = _actors[entry.Key];
                    double[] points = UpdateMeshPoints(mesh, actor.Data.Geometry.Nodes);
                    double[] edges = UpdateMeshPoints(mesh, actor.Data.ModelEdges?.Nodes);
                    _nativeMirror.SetPartPoints(entry.Key, points, edges);
                    actor.ExplodedOffset = new double[3];
                    _nativeVolumeGrids?.Remove(entry.Key);
                }
                string[] names = mesh.Parts.Keys.ToArray();
                _nativeMirror.SetExplodedViewOffsets(names, names.Select(name => new double[3]).ToArray());
                updated = true;
            });
            if (updated) RenderScene();
            return updated;
        }
        // Read the committed coordinates for every display point, including nodes repeated on adjoining faces.
        private static double[] UpdateMeshPoints(CaeMesh.FeMesh mesh, NodesExchangeData nodes)
        {
            if (nodes == null || nodes.Ids == null) return Array.Empty<double>();
            double[] points = new double[3 * nodes.Ids.Length];
            FillMeshPoints(mesh, nodes, points);
            return points;
        }
        private static void FillMeshPoints(CaeMesh.FeMesh mesh, NodesExchangeData nodes, Span<double> points)
        {
            if (nodes?.Ids == null) return;
            if (mesh.PendingDisplaySource is CaeMesh.IDisplayCoordinates display)
            {
                display.FillCoordinates(nodes.Ids, nodes.Coor, points);
                return;
            }
            for (int i = 0; i < nodes.Ids.Length; i++)
            {
                CaeMesh.FeNode node = mesh.GetDisplayNode(nodes.Ids[i]);
                double[] coor = nodes.Coor[i];
                points[3 * i] = coor[0] = node.X;
                points[3 * i + 1] = coor[1] = node.Y;
                points[3 * i + 2] = coor[2] = node.Z;
            }
        }
        // PreviewExplodedView and RemovePreviewedExplodedView: the positions the parts have reached
        private void SetNativeExplodedViewOffsets(IEnumerable<string> partNames)
        {
            RunNative("PreviewExplodedView", () =>
            {
                List<string> names = new List<string>();
                List<double[]> positions = new List<double[]>();
                foreach (string partName in partNames)
                {
                    vtkMaxActor actor;
                    if (!_actors.TryGetValue(partName, out actor)) continue;
                    names.Add(partName);
                    positions.Add(actor.ExplodedOffset);
                }
                _nativeMirror.SetExplodedViewOffsets(names.ToArray(), positions.ToArray());
            });
        }
        private static VtkNativeExtremeNodes? GetNativeExtremes(vtkMaxExtreemeNode minNode, vtkMaxExtreemeNode maxNode)
        {
            if (minNode == null || maxNode == null || minNode.Coor == null || maxNode.Coor == null) return null;
            NodesExchangeData extremeNodes = new NodesExchangeData();
            extremeNodes.Ids = new int[] { minNode.Id, maxNode.Id };
            extremeNodes.Coor = new double[][] { minNode.Coor, maxNode.Coor };
            extremeNodes.Values = new float[] { minNode.Value, maxNode.Value };
            return VtkNativeExtremeNodes.FromNodesExchangeData(extremeNodes);
        }
        // The result values, extreme nodes, cell values and color table of an actor
        private void SetNativeActorColors(vtkMaxActor actor)
        {
            PartExchangeData geometry = actor.Data.Geometry;
            if (actor.Layer == vtkRendererLayer.Base)
            {
                if (actor.Nodal && geometry.Nodes.Values != null)
                {
                    VtkNativeExtremeNodes? extremes = null;
                    if (geometry.ExtremeNodes != null && geometry.ExtremeNodes.Ids != null)
                        extremes = VtkNativeExtremeNodes.FromNodesExchangeData(geometry.ExtremeNodes);
                    _nativeMirror.SetActorScalars(actor.Name, geometry.Nodes.Values, extremes);
                }
                else if (actor.Values != null)
                    _nativeMirror.SetActorScalars(actor.Name, actor.Values, GetNativeExtremes(actor.MinNode, actor.MaxNode));
            }
            if ((geometry.Cells.Values != null && geometry.Cells.Ids != null) || actor.ColorTable != null)
            {
                float[] cellValues = geometry.Cells.Ids != null ? geometry.Cells.Values : null;
                _nativeMirror.SetActorCellColors(actor.NativeName, VtkNativePartStyle.ToNativeLayer(actor.Layer), cellValues,
                                                 actor.ColorTable);
            }
        }
        // UpdateScalarFormatting: the native view colors its result actors from its own extreme nodes
        private void UpdateNativeScalarFormatting()
        {
            RunNative("UpdateScalarFormatting", () =>
            {
                bool useAllFrames = _animationFrameData != null && _animationFrameData.UseAllFrameData;
                double[] range = useAllFrames ? _animationFrameData.AllFramesScalarRange : new double[] { 0, 0 };
                _nativeMirror.UpdateScalarFormatting(VtkNativeColorSpectrum.FromColorSpectrum(_colorSpectrum),
                                                     _keepScalarBarVisible, useAllFrames, range[0], range[1]);
            });
        }
        private void SetNativeActorScalarField(vtkMaxActor actor, float[] values, NodesExchangeData extremeNodes)
        {
            RunNative("UpdateActorScalarField " + actor.Name, () =>
            {
                VtkNativeExtremeNodes? extremes = null;
                if (values != null && extremeNodes != null && extremeNodes.Ids != null)
                    extremes = VtkNativeExtremeNodes.FromNodesExchangeData(extremeNodes);
                _nativeMirror.SetActorScalars(actor.Name, values, extremes);
                // The transformed copies have the values too, transformed for a directional field
                SetNativeCopyScalarFields(actor, values == null);
            });
        }
        private void SetNativeCopyScalarFields(vtkMaxActor actor, bool removed)
        {
            foreach (vtkMaxActor copy in actor.Copies)
            {
                if (!_nativeActors.Contains(copy)) continue;
                if (removed) _nativeMirror.SetActorScalars(copy.NativeName, null, null);
                else SetNativeCopyResultValues(copy);
                SetNativeCopyScalarFields(copy, removed);
            }
        }
        private void SetNativeCopyResultValues(vtkMaxActor copy)
        {
            if (copy.Values == null) return;
            _nativeMirror.SetActorScalars(copy.NativeName, copy.Values, GetNativeExtremes(copy.MinNode, copy.MaxNode));
        }
        // CreateSectionView and UpdateSectionView: every part that may be cut gets its volume grid, the color of its
        // section faces and its hatch index; the parts and surfaces the element-wise section replaces by skins are
        // read back
        private void CreateNativeSectionView(double[] point, double[] normal, bool reuseVolumes = false)
        {
            RunNative("SectionView", () =>
            {
                Dictionary<string, int> hatchIndices = new Dictionary<string, int>();
                Dictionary<string, string> shared = new Dictionary<string, string>();
                foreach (vtkMaxActor actor in _actors.Values.ToArray())
                {
                    if (!actor.SectionViewPossible || !actor.VolumeGridAvailable || !_nativeActors.Contains(actor)) continue;
                    // Removing the cut leaves the native part volume intact until points or field data change.
                    if (reuseVolumes && actor.IsAPart) continue;
                    string source = actor.VolumeGridSourceName ?? actor.Name;
                    bool copy = shared.TryGetValue(source, out string original);
                    PartExchangeData data = null;
                    if (!copy)
                    {
                        // The native upload consumes the buffer before the next part overwrites it.
                        if (_animationActors.ContainsKey(source) && Controller_GetScaledSectionData != null)
                        {
                            if (_sectionBuffer == null) _sectionBuffer = new NodesExchangeData();
                            data = Controller_GetScaledSectionData(source, _currentAnimationFrameNumber,
                                                                   _currentAnimationNextFrameNumber, _currentAnimationFrameWeight,
                                                                   _sectionBuffer);
                        }
                        if (data == null) data = GetVolumeGridData(source);
                    }
                    if (!copy && data?.Cells?.CellNodeIds == null) continue;
                    //
                    Color color = actor.Color;
                    if (_sectionViewData.LightenColors) color = color.Lighten();
                    else if (_sectionViewData.SectionColor != Color.Empty) color = _sectionViewData.SectionColor;
                    string hatchGroup = Controller_GetSectionViewHatchGroup?.Invoke(actor.Name) ?? actor.Name;
                    int hatchIndex;
                    if (!hatchIndices.TryGetValue(hatchGroup, out hatchIndex))
                    {
                        hatchIndex = hatchIndices.Count;
                        hatchIndices.Add(hatchGroup, hatchIndex);
                    }
                    if (copy)
                        _nativeMirror.CopySectionViewData(actor.NativeName, original, color, hatchIndex, actor.HasVolumeCells);
                    else
                    {
                        if (_animationActors.ContainsKey(source))
                            _nativeMirror.SetAnimationVolume(actor.NativeName, data, color, hatchIndex, actor.HasVolumeCells);
                        else
                            _nativeMirror.SetSectionViewData(actor.NativeName, VtkNativeMeshData.FromPartExchangeData(data),
                                                             data.Nodes.Values, data.Cells.Values, color, hatchIndex,
                                                             actor.HasVolumeCells);
                        if (actor.Copies.Count > 0 || actor.VolumeGridSourceName != null) shared.Add(source, actor.NativeName);
                    }
                }
                VtkNativeSectionView sectionView = new VtkNativeSectionView();
                sectionView.PointX = point[0];
                sectionView.PointY = point[1];
                sectionView.PointZ = point[2];
                sectionView.NormalX = normal[0];
                sectionView.NormalY = normal[1];
                sectionView.NormalZ = normal[2];
                sectionView.ElementWise = _sectionViewData.ElementWise ? 1 : 0;
                sectionView.Hatch = _sectionViewData.Hatch ? 1 : 0;
                sectionView.HatchSpacing = _sectionViewData.HatchSpacing;
                _nativeMirror.CreateSectionView(sectionView);
                //
                HashSet<string> hidden = new HashSet<string>(_nativeMirror.GetSectionViewHiddenActors());
                foreach (vtkMaxActor actor in _actors.Values) actor.GeometryHiddenBySectionView = hidden.Contains(actor.NativeName);
            });
        }
        // TransformAllMaxActors: a copy is named natively after the actor it starts from, the transformation and its
        // place in the row
        private void NameNativeCopy(vtkMaxActor copy, vtkMaxActor source, int item)
        {
            copy.NativeName = source.NativeName + ":t" + _nativeTransformIndex + "-" + item;
        }
        // ApplyTransforms: the copies of native actors are native, and a copy of a directional result gets the values
        // ApplyResultFieldTransformation computed for it
        private void ApplyNativeTransforms()
        {
            RunNative("ApplyTransforms", () =>
            {
                _nativeMirror.ApplyTransforms();
                bool added = true;
                while (added)
                {
                    added = false;
                    foreach (vtkMaxActor actor in _nativeActors.ToArray())
                    {
                        foreach (vtkMaxActor copy in actor.Copies)
                        {
                            if (!_nativeActors.Add(copy)) continue;
                            added = true;
                            if (copy.HasTransformedResultField) SetNativeCopyResultValues(copy);
                        }
                    }
                }
            });
        }
        // InitializeAndAddAnimatedActor: the actor and its frames, before vtkMaxActor.InitializeAnimation releases
        // the frames it took
        private void AddNativeAnimatedActor(vtkMaxActorData data, vtkMaxActor actor)
        {
            if (!IsNativeGeometryOn() || data.Geometry.NodesAnimation == null) return;
            if (!_nativeActors.Contains(actor)) AddNativeActor(actor);
            if (!_nativeActors.Contains(actor)) return;
            RunNative("AddAnimationFrames " + actor.Name, () =>
            {
                if (actor.InitializeNativeFrames(_nativeMirror)) return;
                NodesExchangeData buffer = new NodesExchangeData();
                float[] edgeCoordinates = null;
                for (int i = 0; i < data.Geometry.NodesAnimation.Length; i++)
                {
                    NodesExchangeData nodes = data.GetAnimationFrame(i, buffer);
                    NodesExchangeData modelEdgesNodes = data.ModelEdges != null && data.ModelEdges.NodesAnimation != null ?
                                                        data.ModelEdges.NodesAnimation[i] : null;
                    NodesExchangeData extremeNodes = data.Geometry.ExtremeNodesAnimation != null ?
                                                     data.Geometry.ExtremeNodesAnimation[i] : null;
                    VtkNativeExtremeNodes? extremes = null;
                    if (extremeNodes != null && extremeNodes.Ids != null)
                        extremes = VtkNativeExtremeNodes.FromNodesExchangeData(extremeNodes);
                    if (data.EdgeFrameSource != null)
                        edgeCoordinates = data.EdgeFrameSource.GetCoordinates(i, edgeCoordinates);
                    else edgeCoordinates = GetFloatCoordinates(modelEdgesNodes);
                    _nativeMirror.AddAnimationFrame(actor.Name, GetFloatCoordinates(nodes), nodes?.Values, extremes,
                                                    edgeCoordinates);
                }
            });
        }
        private static float[] GetFloatCoordinates(NodesExchangeData nodes)
        {
            if (nodes == null) return null;
            if (nodes.FlatCoor != null) return nodes.FlatCoor;
            if (nodes.Coor == null) return null;
            float[] coordinates = new float[3 * nodes.Coor.Length];
            for (int i = 0; i < nodes.Coor.Length; i++)
            {
                coordinates[3 * i] = (float)nodes.Coor[i][0];
                coordinates[3 * i + 1] = (float)nodes.Coor[i][1];
                coordinates[3 * i + 2] = (float)nodes.Coor[i][2];
            }
            return coordinates;
        }
        // UpdateActor: a new name of an actor
        private void RenameNativeActor(vtkMaxActor actor, string oldName, string newName)
        {
            if (actor == null || oldName == newName) return;
            bool part = _nativeMirrorNames != null && _nativeMirrorNames.Remove(oldName);
            if (part)
            {
                _nativeMirrorNames.Add(newName);
                if (_nativeVolumeGrids != null && _nativeVolumeGrids.Remove(oldName, out var grid))
                    _nativeVolumeGrids[newName] = grid;
            }
            if (!part && !_nativeActors.Contains(actor)) return;
            RunNative("RenameActor " + oldName, () => _nativeMirror.RenameActor(oldName, newName));
        }
        // UpdateActor: the color and the opacity of an actor
        private void SetNativeActorColor(vtkMaxActor actor, string nativeName, Color color)
        {
            if (actor == null || !_nativeActors.Contains(actor)) return;
            RunNative("SetActorColor " + nativeName, () =>
                _nativeMirror.SetActorColor(nativeName, VtkNativePartStyle.ToNativeLayer(actor.Layer), color));
        }
        private void SetNativeActorVisible(vtkMaxActor actor, bool visible)
        {
            if (actor == null || !_nativeActors.Contains(actor)) return;
            RunNative("SetActorVisible " + actor.Name, () =>
                _nativeMirror.SetActorVisible(actor.Name, VtkNativePartStyle.ToNativeLayer(actor.Layer), visible));
        }
        private void ClearNative(VtkNativeClear what)
        {
            RunNative("Clear " + what, () => _nativeMirror.Clear(what));
            HashSet<vtkMaxActor> drawn = new HashSet<vtkMaxActor>(_actors.Values);
            drawn.UnionWith(_overlayActors.Values);
            drawn.UnionWith(_selectedActors);
            foreach (vtkMaxActor actor in _actors.Values) drawn.UnionWith(actor.Copies);
            _nativeActors.IntersectWith(drawn);
            if (_nativeMirrorNames != null) _nativeMirrorNames.RemoveWhere(name => !_actors.ContainsKey(name));
        }
    }
}
