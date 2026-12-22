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
using System.Linq;
using System.Runtime.InteropServices;
using CaeMesh;
using CaeGlobals;

namespace FileInOut.Input
{
    // Builds the geometry FeMesh of a .vis from its visualization vertices and face blocks, given one at a time in
    // the order of the file by the reader of the text or of the arrays of the geometry kernel. A face block is given
    // as its sections: the nodes, the triangles and the edge polylines
    internal class VisMeshBuilder
    {
        // Variables
        private readonly GeometryMetadata _geometryMetadata;
        private readonly Dictionary<int, HashSet<int>> _surfaceIdNodeIds;
        private readonly Dictionary<int, HashSet<int>> _edgeIdNodeIds;
        private readonly HashSet<int> _vertexNodeIds;
        private readonly Dictionary<int, FeNode> _nodes;
        private readonly Dictionary<int, FeElement> _elements;
        private readonly Dictionary<int, GeomFaceType> _faceTypes;
        private readonly Dictionary<int, GeomCurveType> _edgeTypes;
        private readonly Dictionary<int, int> _elementIdSurfaceId;
        private readonly Dictionary<(int, int), int> _edgeKeyCount;
        private readonly List<int> _faceNodeIds;
        private BoundingBox _bBox;
        private int _offsetNodeId;
        private int _offsetElementId;
        //
        private int _surfaceId;
        private bool _reverse;
        private int _numOfFaceNodes;
        private int _internalEdgeId;
        private HashSet<int> _triangleNodeIds;
        private HashSet<int> _edgeNodeIds;


        // Properties
        public GeometryMetadata GeometryMetadata { get { return _geometryMetadata; } }
        // Nodes closer than this are merged
        public double MergeTolerance { get { return 1E-9 * _bBox.GetDiagonal(); } }


        // Constructor
        public VisMeshBuilder(GeometryMetadata geometryMetadata)
            : this(geometryMetadata, 0, 0)
        {
        }
        // The numbers of nodes and elements, when they are known, size the maps once
        public VisMeshBuilder(GeometryMetadata geometryMetadata, int numOfNodes, int numOfElements)
        {
            _geometryMetadata = geometryMetadata;
            _surfaceIdNodeIds = new Dictionary<int, HashSet<int>>();
            _edgeIdNodeIds = new Dictionary<int, HashSet<int>>();
            _vertexNodeIds = new HashSet<int>();
            _nodes = new Dictionary<int, FeNode>(numOfNodes);
            _elements = new Dictionary<int, FeElement>(numOfElements);
            _faceTypes = new Dictionary<int, GeomFaceType>();
            _edgeTypes = new Dictionary<int, GeomCurveType>();
            _elementIdSurfaceId = new Dictionary<int, int>(numOfElements);
            _edgeKeyCount = new Dictionary<(int, int), int>();
            _faceNodeIds = new List<int>();
            _bBox = new BoundingBox();
            _offsetNodeId = 0;
            _offsetElementId = 0;
            _edgeNodeIds = new HashSet<int>();
        }


        // Methods
        // Visualization vertices - the nodes are merged with them later
        public void AddVertex(int id, double x, double y, double z)
        {
            AddNode(id, x, y, z, _nodes);
        }
        public void EndVertices(int numOfVertices)
        {
            _offsetNodeId = numOfVertices;
            _vertexNodeIds.UnionWith(_nodes.Keys);
        }
        // Face blocks
        public void BeginFace(int surfaceId, int nodeCount = 0)
        {
            GeometryMetadataEntity face = _geometryMetadata.GetEntity("face", surfaceId);
            if (face == null) throw new FormatException("The visualization face " + surfaceId +
                                                        " has no geometry definition.");
            string[] values;
            if (!face.TryGetText("orientation", out values) || values.Length != 1)
                throw new FormatException("The geometry face " + surfaceId + " has no orientation.");
            bool reverse = values[0] == "Reversed";
            if (!face.TryGetCanonicalText("type", out values) || values.Length != 1)
                throw new FormatException("The geometry face " + surfaceId + " has no type.");
            GeomFaceType faceType = (GeomFaceType)Enum.Parse(typeof(GeomFaceType), values[0]);
            //
            if (!_faceTypes.ContainsKey(surfaceId)) _faceTypes.Add(surfaceId, faceType);
            //
            _surfaceId = surfaceId;
            _reverse = reverse;
            _numOfFaceNodes = 0;
            // Some triangles might be missing - use only trinagle nodes for surface definition - fix geometry problems
            _triangleNodeIds = new HashSet<int>(nodeCount);
            _faceNodeIds.EnsureCapacity(nodeCount);
            _faceNodeIds.Clear();
            _edgeKeyCount.Clear();
        }
        public void ReserveNodes(int count, bool vertices)
        {
            if (_nodes.Count == 0 || _nodes.Count == _vertexNodeIds.Count) _nodes.EnsureCapacity(_nodes.Count + count);
            if (!vertices)
            {
                _triangleNodeIds.EnsureCapacity(count);
                _faceNodeIds.EnsureCapacity(count);
            }
        }
        public void AddFaceNode(int id, double x, double y, double z)
        {
            AddNode(id + _offsetNodeId, x, y, z, _nodes);
            _faceNodeIds.Add(id + _offsetNodeId);
        }
        public void EndFaceNodes(int numOfNodes)
        {
            _numOfFaceNodes = numOfNodes;
        }
        public void BeginTriangles(int count)
        {
            // A triangulated surface has about three shared edges for every two triangles.
            if (_edgeKeyCount.EnsureCapacity(0) < count)
                _edgeKeyCount.EnsureCapacity(count + count / 2);
            if (_elements.Count == 0)
            {
                _elements.EnsureCapacity(count);
                _elementIdSurfaceId.EnsureCapacity(count);
            }
        }
        public void AddTriangle(int id, int n1, int n2, int n3)
        {
            int[] nodeIds = new int[3];
            nodeIds[0] = n1 + _offsetNodeId;
            if (_reverse)
            {
                nodeIds[1] = n3 + _offsetNodeId;
                nodeIds[2] = n2 + _offsetNodeId;
            }
            else
            {
                nodeIds[1] = n2 + _offsetNodeId;
                nodeIds[2] = n3 + _offsetNodeId;
            }
            _triangleNodeIds.Add(nodeIds[0]);
            _triangleNodeIds.Add(nodeIds[1]);
            _triangleNodeIds.Add(nodeIds[2]);
            //
            LinearTriangleElement element = new LinearTriangleElement(id + _offsetElementId, nodeIds);
            //
            _elements.Add(element.Id, element);
            //
            CountEdgeKey(GetEdgeKey(nodeIds[0], nodeIds[1]));
            CountEdgeKey(GetEdgeKey(nodeIds[1], nodeIds[2]));
            CountEdgeKey(GetEdgeKey(nodeIds[2], nodeIds[0]));
        }
        private void CountEdgeKey((int, int) key)
        {
            CollectionsMarshal.GetValueRefOrAddDefault(_edgeKeyCount, key, out _)++;
        }
        private static (int, int) GetEdgeKey(int nodeId1, int nodeId2)
        {
            return nodeId1 < nodeId2 ? (nodeId1, nodeId2) : (nodeId2, nodeId1);
        }
        public void EndTriangles(int numOfTriangles)
        {
            for (int j = 1; j <= numOfTriangles; j++) _elementIdSurfaceId[_offsetElementId + j] = _surfaceId;
            _offsetElementId += numOfTriangles;
        }
        public void BeginPolylines()
        {
            _internalEdgeId = 1;
        }
        public void AddPolyline(int edgeId, ReadOnlySpan<int> nodeIds)
        {
            GeometryMetadataEntity edge = _geometryMetadata.GetEntity("edge", edgeId);
            string[] values;
            if (edge == null || !edge.TryGetCanonicalText("type", out values) || values.Length != 1)
                throw new FormatException("The geometry edge " + edgeId + " has no type.");
            GeomCurveType edgeType = (GeomCurveType)Enum.Parse(typeof(GeomCurveType), values[0]);
            // An internal edge lies inside the face, with triangles on both sides, so none of its segments
            // is a free triangle edge
            bool internalEdge = edge.TryGetText("orientation", out values) && values.Length == 1 &&
                                values[0] == "Internal";
            //
            int id;
            int edgeKeyCount;
            LinearBeamElement element;
            _edgeNodeIds.Clear();
            for (int j = 0; j < nodeIds.Length - 1; j++)
            {
                int start = nodeIds[j] + _offsetNodeId;
                int end = nodeIds[j + 1] + _offsetNodeId;
                //
                _edgeNodeIds.Add(start);
                _edgeNodeIds.Add(end);
                // Only the segments of the polyline are edge elements. A face the kernel triangulated only in
                // part has free triangle edges that join polyline nodes far apart, and as edge elements they
                // close loops along the edge that split it into overlapping visualization edges
                if (start != end &&
                    _edgeKeyCount.TryGetValue(GetEdgeKey(start, end), out edgeKeyCount))
                {
                    if (edgeKeyCount == 1 || internalEdge)
                    {
                        id = _internalEdgeId + _offsetElementId;
                        element = new LinearBeamElement(id, new int[] { Math.Min(start, end), Math.Max(start, end) });
                        _elements.Add(element.Id, element);
                        _internalEdgeId++;
                    }
                }
            }
            //
            HashSet<int> edgeNodeIdsOut;
            if (_edgeIdNodeIds.TryGetValue(edgeId, out edgeNodeIdsOut)) edgeNodeIdsOut.UnionWith(_edgeNodeIds);
            else _edgeIdNodeIds.Add(edgeId, new HashSet<int>(_edgeNodeIds));      // create a copy!!!
            //
            GeomCurveType prevEdgeType;
            if (_edgeTypes.TryGetValue(edgeId, out prevEdgeType))
            {
                if (prevEdgeType != edgeType) throw new NotSupportedException();
            }
            else _edgeTypes.Add(edgeId, edgeType);
        }
        public void EndPolylines()
        {
            _offsetElementId += _internalEdgeId - 1;
        }
        public void EndFace()
        {
            _offsetNodeId += _numOfFaceNodes;
            // Remove missing nodes from edge node ids - fix geometry problems
            HashSet<int> missingNodes = new HashSet<int>();
            foreach (int nodeId in _faceNodeIds)
            {
                if (!_triangleNodeIds.Contains(nodeId)) missingNodes.Add(nodeId);
            }
            if (missingNodes.Count > 0)
            {
                foreach (var entry in _edgeIdNodeIds) entry.Value.ExceptWith(missingNodes);
            }
            // Add surface node ids if it contains more than 1 node
            if (_triangleNodeIds.Count > 0)
            {
                HashSet<int> surface;
                if (_surfaceIdNodeIds.TryGetValue(_surfaceId, out surface)) surface.UnionWith(_triangleNodeIds);
                else _surfaceIdNodeIds.Add(_surfaceId, _triangleNodeIds);
            }
            //
            _triangleNodeIds = null;
            _faceNodeIds.Clear();
            _edgeKeyCount.Clear();
        }
        // Mesh
        public FeMesh CreateMesh()
        {
            Dictionary<string, Dictionary<int, int>> partLocalFaceIdSourceFaceId;
            Dictionary<string, Dictionary<int, int>> partLocalEdgeIdSourceEdgeId;
            FeMesh mesh = CreateVisualizationMesh(out partLocalFaceIdSourceFaceId, out partLocalEdgeIdSourceEdgeId);
            ApplyGeometryMetadata(mesh, _geometryMetadata, partLocalFaceIdSourceFaceId, partLocalEdgeIdSourceEdgeId);
            return mesh;
        }
        // The mesh before the geometry metadata is given to its parts, with the maps of the local face and edge ids
        public FeMesh CreateVisualizationMesh(out Dictionary<string, Dictionary<int, int>> partLocalFaceIdSourceFaceId,
                                              out Dictionary<string, Dictionary<int, int>> partLocalEdgeIdSourceEdgeId)
        {
            ImportOptions importOptions = ImportOptions.DetectEdges;
            // Import solid geometry
            if (_geometryMetadata != null && _geometryMetadata.GetEntities("solid").Length > 0)
            {
                importOptions = ImportOptions.ImportOneCADSolidPart;
            }
            // Import shell geometry
            else if (_geometryMetadata != null &&
                     (_geometryMetadata.GetEntities("shell").Length > 0 ||
                      _geometryMetadata.GetEntities("face").Length > 0))
            {
                importOptions = ImportOptions.ImportCADShellParts;
            }
            //
            MergeNodes(_nodes, _elements, _surfaceIdNodeIds, _edgeIdNodeIds, MergeTolerance, out _);
            MergeEdgeElements(_elements);
            //
            FeMesh mesh;
            List<FeElement1D> edgeElements;
            Dictionary<int, FeElement> faceElements;
            if (importOptions == ImportOptions.ImportOneCADSolidPart &&
                TrySplitOffEdgeElements(out faceElements, out edgeElements))
            {
                mesh = new FeMesh(_nodes, faceElements, MeshRepresentation.Geometry, importOptions);
                mesh.ConvertLineFeElementsToEdges(edgeElements, mesh.Parts.Keys.ToArray(), _vertexNodeIds, false);
            }
            else
            {
                mesh = new FeMesh(_nodes, _elements, MeshRepresentation.Geometry, importOptions);
                mesh.ConvertLineFeElementsToEdges(_vertexNodeIds, false);
            }
            GroupVisualizationFacesByGeometryFace(mesh, _elementIdSurfaceId);
            //
            partLocalFaceIdSourceFaceId = new Dictionary<string, Dictionary<int, int>>();
            partLocalEdgeIdSourceEdgeId = new Dictionary<string, Dictionary<int, int>>();
            mesh.RenumberVisualizationSurfaces(_surfaceIdNodeIds, _faceTypes, partLocalFaceIdSourceFaceId);
            mesh.RenumberVisualizationEdges(_edgeIdNodeIds, _edgeTypes, partLocalEdgeIdSourceEdgeId);
            //
            mesh.RemoveElementsByType<FeElement1D>();
            mesh.RemoveElementsByType<FeElement3D>();
            return mesh;
        }
        // The metadata entity IDs are converted from OCC IDs to the same local, 1-based IDs
        // used by PrePoMax selections. Exact CAD measurements become the canonical values of
        // geometry parts; later mesh transfer only fills values that the mesh does not have.
        public static void ApplyGeometryMetadata(FeMesh mesh, GeometryMetadata geometryMetadata,
                                                 Dictionary<string, Dictionary<int, int>> partLocalFaceIdSourceFaceId,
                                                 Dictionary<string, Dictionary<int, int>> partLocalEdgeIdSourceEdgeId)
        {
            if (geometryMetadata == null) return;
            //
            foreach (var entry in mesh.Parts)
            {
                Dictionary<int, int> localFaceIdSourceFaceId;
                Dictionary<int, int> localEdgeIdSourceEdgeId;
                partLocalFaceIdSourceFaceId.TryGetValue(entry.Key, out localFaceIdSourceFaceId);
                partLocalEdgeIdSourceEdgeId.TryGetValue(entry.Key, out localEdgeIdSourceEdgeId);
                entry.Value.GeometryMetadata =
                    GeometryMetadataReader.CreatePartMetadata(geometryMetadata,
                                                              localFaceIdSourceFaceId,
                                                              localEdgeIdSourceEdgeId);
                GeometryMetadataReader.ApplyCanonicalMeasurements(entry.Value);
                entry.Value.CADColor = GeometryMetadataReader.GetCADColor(entry.Value.GeometryMetadata);
            }
        }
        // The edge elements only give the model edges of the face part: as a wire part of their own they would be
        // visualized, renumbered and removed again. The nodes that only they use are left out, as their removal does.
        // Not when an edge element comes first, since the parts are named and numbered from the first element
        private bool TrySplitOffEdgeElements(out Dictionary<int, FeElement> faceElements,
                                             out List<FeElement1D> edgeElements)
        {
            faceElements = null;
            edgeElements = null;
            int firstElementId = int.MaxValue;
            foreach (var entry in _elements)
            {
                if (entry.Key < firstElementId) firstElementId = entry.Key;
                if (entry.Value is FeElement3D) return false;
            }
            if (_elements.Count == 0 || _elements[firstElementId] is FeElement1D) return false;
            //
            faceElements = new Dictionary<int, FeElement>(_elements.Count);
            edgeElements = new List<FeElement1D>();
            HashSet<int> faceNodeIds = new HashSet<int>();
            foreach (var entry in _elements)
            {
                if (entry.Value is FeElement1D edgeElement) edgeElements.Add(edgeElement);
                else
                {
                    faceElements.Add(entry.Key, entry.Value);
                    faceNodeIds.UnionWith(entry.Value.NodeIds);
                }
            }
            edgeElements.Sort((element1, element2) => element1.Id.CompareTo(element2.Id));
            //
            foreach (var edgeElement in edgeElements)
            {
                foreach (int nodeId in edgeElement.NodeIds)
                {
                    if (!faceNodeIds.Contains(nodeId)) _nodes.Remove(nodeId);
                }
            }
            return true;
        }
        private void AddNode(int id, double x, double y, double z, Dictionary<int, FeNode> nodes)
        {
            FeNode node = new FeNode();
            node.Id = id;
            node.X = x;
            node.Y = y;
            node.Z = z;
            //
            _bBox.IncludeNode(node);
            //
            nodes.Add(node.Id, node);
        }
        private static void MergeDenseGroup(FeNode[] nodes, int first, int end, double epsilon, Dictionary<int, int> merged)
        {
            int length = end - first;
            double[] y = new double[length];
            int[] indices = new int[length];
            for (int i = 0; i < length; i++)
            {
                y[i] = nodes[first + i].Y;
                indices[i] = first + i;
            }
            Array.Sort(y, indices);
            // Visit representatives in the original X order. A node within tolerance of two representatives
            // must still belong to the first one, including when those two are not within tolerance of each other.
            for (int i = first; i < end - 1; i++)
            {
                ref readonly FeNode node = ref nodes[i];
                if (merged.ContainsKey(node.Id)) continue;
                int low = 0;
                int high = length;
                while (low < high)
                {
                    int mid = low + (high - low) / 2;
                    if (node.Y - y[mid] >= epsilon) low = mid + 1;
                    else high = mid;
                }
                for (int k = low; k < length && y[k] - node.Y < epsilon; k++)
                {
                    int j = indices[k];
                    if (j <= i) continue;
                    ref readonly FeNode other = ref nodes[j];
                    if (other.X - node.X < epsilon && Math.Abs(node.Z - other.Z) < epsilon)
                        merged.TryAdd(other.Id, node.Id);
                }
            }
        }
        private static void MergeNodes(Dictionary<int, FeNode> nodes,
                                       Dictionary<int, FeElement> elements,
                                       Dictionary<int, HashSet<int>> surfaceIdNodeIds,
                                       Dictionary<int, HashSet<int>> edgeIdNodeIds,
                                       double epsilon,
                                       out int[] mergedNodeIds)
        {
            int count = 0;
            FeNode[] sortedNodes = new FeNode[nodes.Count];
            // Sort the nodes by x
            foreach (var entry in nodes) sortedNodes[count++] = entry.Value;
            //
            IComparer<FeNode> comparerByX = new CompareFeNodeByX();
            Array.Sort(sortedNodes, comparerByX);
            // Create a map of node ids to be merged to another node id
            Dictionary<int, int> oldIdNewIdMap = new Dictionary<int, int>();
            // A gap of at least epsilon in X separates independent groups. On a plane normal to X the
            // entire face can be in one group, so also restrict candidates by their Y coordinate.
            int first = 0;
            while (first < sortedNodes.Length)
            {
                int end = first + 1;
                while (end < sortedNodes.Length && sortedNodes[end].X - sortedNodes[end - 1].X < epsilon) end++;
                if (end - first >= 512) MergeDenseGroup(sortedNodes, first, end, epsilon, oldIdNewIdMap);
                else
                {
                    for (int i = first; i < end - 1; i++)
                    {
                        ref readonly FeNode node = ref sortedNodes[i];
                        if (oldIdNewIdMap.ContainsKey(node.Id)) continue;
                        for (int j = i + 1; j < end; j++)
                        {
                            ref readonly FeNode other = ref sortedNodes[j];
                            if (other.X - node.X >= epsilon) break;
                            if (Math.Abs(node.Y - other.Y) < epsilon && Math.Abs(node.Z - other.Z) < epsilon)
                                oldIdNewIdMap.TryAdd(other.Id, node.Id);
                        }
                    }
                }
                first = end;
            }
            // Collect close nodes into bins
            HashSet<int> allNodeIds;
            Dictionary<int, HashSet<int>> newNodeIdAllNodeIds = new Dictionary<int, HashSet<int>>();
            foreach (var entry in oldIdNewIdMap)
            {
                if (newNodeIdAllNodeIds.TryGetValue(entry.Value, out allNodeIds)) allNodeIds.Add(entry.Key);
                else newNodeIdAllNodeIds.Add(entry.Value, new HashSet<int>() { entry.Value, entry.Key });
            }
            // Find the smallest node id
            oldIdNewIdMap.Clear();
            int[] sortedNodeIds;
            foreach (var entry in newNodeIdAllNodeIds)
            {
                sortedNodeIds = entry.Value.ToArray();
                Array.Sort(sortedNodeIds);
                //
                for (int i = 1; i < sortedNodeIds.Length; i++) oldIdNewIdMap.Add(sortedNodeIds[i], sortedNodeIds[0]);
            }
            // Remove unused nodes
            mergedNodeIds = oldIdNewIdMap.Keys.ToArray();
            foreach (int mergedNode in mergedNodeIds) nodes.Remove(mergedNode);
            // Apply the map to the elements
            int newId;
            HashSet<int> nodeIds = new HashSet<int>();
            List<int> elementIdsToRemove = new List<int>();
            foreach (var entry in elements)
            {
                nodeIds.Clear();
                for (int i = 0; i < entry.Value.NodeIds.Length; i++)
                {
                    if (oldIdNewIdMap.TryGetValue(entry.Value.NodeIds[i], out newId)) entry.Value.NodeIds[i] = newId;
                    //
                    nodeIds.Add(entry.Value.NodeIds[i]);
                }
                if (nodeIds.Count != entry.Value.NodeIds.Length) elementIdsToRemove.Add(entry.Key);
            }
            // Remove collapsed elements
            foreach (var elementId in elementIdsToRemove)
            {
                elements.Remove(elementId);
                // Might be also necessary to remove some nodes ?
            }
            // Surface node ids
            HashSet<int> newIds = new HashSet<int>();
            foreach (var entry in surfaceIdNodeIds)
            {
                newIds.Clear();
                foreach (var nodeId in entry.Value)
                {
                    if (oldIdNewIdMap.TryGetValue(nodeId, out newId)) newIds.Add(newId);
                    else newIds.Add(nodeId);
                }
                entry.Value.Clear();
                entry.Value.UnionWith(newIds);
            }
            // Edge node ids
            foreach (var entry in edgeIdNodeIds)
            {
                newIds.Clear();
                foreach (var nodeId in entry.Value)
                {
                    if (oldIdNewIdMap.TryGetValue(nodeId, out newId)) newIds.Add(newId);
                    else newIds.Add(nodeId);
                }
                entry.Value.Clear();
                entry.Value.UnionWith(newIds);
            }
        }
        private static void MergeEdgeElements(Dictionary<int, FeElement> elements)
        {
            // All polyline segments are two-node beams. Keep the first occurrence of each unordered pair.
            HashSet<(int, int)> edges = new HashSet<(int, int)>();
            foreach (var entry in elements)
            {
                if (entry.Value is FeElement1D edge)
                {
                    int[] ids = edge.NodeIds;
                    if (ids[0] > ids[1]) (ids[0], ids[1]) = (ids[1], ids[0]);
                    if (!edges.Add((ids[0], ids[1]))) elements.Remove(entry.Key);
                }
            }
        }
        // The visualization faces are flood filled over the cell edges that are not model edges, so they differ from the
        // geometry faces in two ways. An internal edge that runs from boundary to boundary cuts its face, although the
        // geometry face stays one. And two faces that both fill the sliver between a curved edge and its chords with
        // triangles of the same nodes share a chord with four cells, so the flood fill leaks from one face into the
        // other. Regroup the cells by the geometry face they were read from, so the visualization faces are the
        // geometry faces.
        private static void GroupVisualizationFacesByGeometryFace(FeMesh mesh, Dictionary<int, int> elementIdSurfaceId)
        {
            foreach (var part in mesh.Parts.Values)
            {
                VisualizationData vis = part.Visualization;
                if (vis.CellIdsByFace == null || vis.FaceEdgeIds == null ||
                    vis.FaceEdgeIds.Length != vis.CellIdsByFace.Length) continue;
                //
                int surfaceId;
                int newFaceId;
                bool split = false;
                Dictionary<int, int> surfaceIdNewFaceId = new Dictionary<int, int>();
                List<List<int>> faceCellIds = new List<List<int>>();
                List<List<int>> faceEdgeIds = new List<List<int>>();
                List<bool> splitFaces = new List<bool>();
                for (int faceId = 0; faceId < vis.CellIdsByFace.Length; faceId++)
                {
                    HashSet<int> faceNewFaceIds = new HashSet<int>();
                    foreach (int cellId in vis.CellIdsByFace[faceId])
                    {
                        // A cell of unknown origin stays in its face
                        if (!elementIdSurfaceId.TryGetValue(vis.CellIds[cellId], out surfaceId)) surfaceId = -1 - faceId;
                        //
                        if (!surfaceIdNewFaceId.TryGetValue(surfaceId, out newFaceId))
                        {
                            newFaceId = faceCellIds.Count;
                            surfaceIdNewFaceId.Add(surfaceId, newFaceId);
                            faceCellIds.Add(new List<int>());
                            faceEdgeIds.Add(new List<int>());
                            splitFaces.Add(false);
                        }
                        faceCellIds[newFaceId].Add(cellId);
                        faceNewFaceIds.Add(newFaceId);
                    }
                    if (faceNewFaceIds.Count > 1)
                    {
                        split = true;
                        foreach (int faceNewFaceId in faceNewFaceIds) splitFaces[faceNewFaceId] = true;
                    }
                    foreach (int faceNewFaceId in faceNewFaceIds)
                    {
                        foreach (int edgeId in vis.FaceEdgeIds[faceId])
                        {
                            if (!faceEdgeIds[faceNewFaceId].Contains(edgeId)) faceEdgeIds[faceNewFaceId].Add(edgeId);
                        }
                    }
                }
                if (!split && faceCellIds.Count == vis.CellIdsByFace.Length) continue;
                // The edges of a face that was split are those that bound its own cells
                if (split)
                {
                    int edgeId;
                    int[] key;
                    CompareIntArray comparer = new CompareIntArray();
                    Dictionary<int[], int> edgeCellKeyEdgeId = new Dictionary<int[], int>(comparer);
                    for (int i = 0; i < vis.EdgeCellIdsByEdge.Length; i++)
                    {
                        foreach (int edgeCellId in vis.EdgeCellIdsByEdge[i])
                        {
                            key = vis.EdgeCells[edgeCellId].ToArray();
                            Array.Sort(key);
                            if (!edgeCellKeyEdgeId.ContainsKey(key)) edgeCellKeyEdgeId.Add(key, i);
                        }
                    }
                    //
                    for (int i = 0; i < faceCellIds.Count; i++)
                    {
                        if (!splitFaces[i]) continue;
                        //
                        faceEdgeIds[i].Clear();
                        foreach (int cellId in faceCellIds[i])
                        {
                            foreach (int[] cellEdge in FeMesh.GetVisualizationEdgeCells(vis.Cells[cellId],
                                                                                      ElementFaceType.Face))
                            {
                                key = cellEdge.ToArray();
                                Array.Sort(key);
                                if (edgeCellKeyEdgeId.TryGetValue(key, out edgeId) && !faceEdgeIds[i].Contains(edgeId))
                                    faceEdgeIds[i].Add(edgeId);
                            }
                        }
                    }
                }
                //
                vis.CellIdsByFace = faceCellIds.Select(cellIds => cellIds.ToArray()).ToArray();
                vis.FaceEdgeIds = faceEdgeIds.Select(edgeIds => edgeIds.ToArray()).ToArray();
                vis.FaceAreas = new double[vis.CellIdsByFace.Length];
                for (int i = 0; i < vis.FaceAreas.Length; i++) vis.FaceAreas[i] = mesh.ComputeFaceArea(vis, i, mesh.Nodes);
                vis.FaceTypes = null;
            }
        }
    }
}
