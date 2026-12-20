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
using CaeGlobals;

namespace CaeMesh
{
    /// <summary>
    /// The maps of a part's visualization that the sweep detection asks for again on every source it tries.
    /// They depend on the part alone, so one instance of them serves every way of one detection. They are
    /// read and never written, and one instance belongs to one detection, so nothing is shared between the
    /// detections of two groups running at the same time.
    /// </summary>
    public class SweepPartMaps
    {
        // Variables
        private Dictionary<int, Dictionary<int, HashSet<int>>> _partIdSurfaceIdSurfaceNeighbourIds;
        private Dictionary<int, Dictionary<int, HashSet<int>>> _partIdVertexIdEdgeIds;
        private Dictionary<int, int[][]> _partIdEdgeIdVertexIds;
        private Dictionary<int, List<HashSet<int>>> _partIdSmoothSurfaceIdGroups;
        private Dictionary<int, bool> _partIdIsTransfiniteBlock;
        private Dictionary<int, Dictionary<int, GeomFaceData>> _partIdSurfaceIdFaceData;
        private Dictionary<int, Dictionary<int[], double[]>> _partIdSurfaceIdPairAngles;
        private Dictionary<int, Dictionary<string, SweepBlockValidation>> _partIdSourceValidations;
        private Dictionary<int, Dictionary<string, HashSet<int>>> _partIdSourceExtensions;
        private Dictionary<int, int[]> _partIdSurfaceIdNumOfEdgeLoops;
        private Dictionary<int, bool?[]> _partIdSurfaceIdIsCylinderLike;
        private Dictionary<int, int[][]> _partIdEdgeIdSurfaceIds;
        private Dictionary<int, Dictionary<int, int[]>> _partIdVertexIdOrderedEdgeIds;
        private Dictionary<int, Dictionary<long, Vec3D>> _partIdEdgeVertexTangents;
        private Dictionary<int, HashSet<int>[]> _partIdVertexEdgeIds;
        private Dictionary<int, int[][]> _partIdEdgeIdVertexPositions;
        private Dictionary<int, HashSet<int>> _partIdVertexNodeIdSet;
        private Dictionary<int, int[][]> _partIdEdgeIdVertexNodeIds;


        // Constructors
        public SweepPartMaps()
        {
            _partIdSurfaceIdSurfaceNeighbourIds = new Dictionary<int, Dictionary<int, HashSet<int>>>();
            _partIdVertexIdEdgeIds = new Dictionary<int, Dictionary<int, HashSet<int>>>();
            _partIdEdgeIdVertexIds = new Dictionary<int, int[][]>();
            _partIdSmoothSurfaceIdGroups = new Dictionary<int, List<HashSet<int>>>();
            _partIdIsTransfiniteBlock = new Dictionary<int, bool>();
            _partIdSurfaceIdFaceData = new Dictionary<int, Dictionary<int, GeomFaceData>>();
            _partIdSurfaceIdPairAngles = new Dictionary<int, Dictionary<int[], double[]>>();
            _partIdSourceValidations = new Dictionary<int, Dictionary<string, SweepBlockValidation>>();
            _partIdSourceExtensions = new Dictionary<int, Dictionary<string, HashSet<int>>>();
            _partIdSurfaceIdNumOfEdgeLoops = new Dictionary<int, int[]>();
            _partIdSurfaceIdIsCylinderLike = new Dictionary<int, bool?[]>();
            _partIdEdgeIdSurfaceIds = new Dictionary<int, int[][]>();
            _partIdVertexIdOrderedEdgeIds = new Dictionary<int, Dictionary<int, int[]>>();
            _partIdEdgeVertexTangents = new Dictionary<int, Dictionary<long, Vec3D>>();
            _partIdVertexEdgeIds = new Dictionary<int, HashSet<int>[]>();
            _partIdEdgeIdVertexPositions = new Dictionary<int, int[][]>();
            _partIdVertexNodeIdSet = new Dictionary<int, HashSet<int>>();
            _partIdEdgeIdVertexNodeIds = new Dictionary<int, int[][]>();
        }


        // Methods
        public Dictionary<int, HashSet<int>> GetSurfaceIdSurfaceNeighbourIds(BasePart part)
        {
            Dictionary<int, HashSet<int>> surfaceIdSurfaceNeighbourIds;
            if (_partIdSurfaceIdSurfaceNeighbourIds.TryGetValue(part.PartId, out surfaceIdSurfaceNeighbourIds))
                return surfaceIdSurfaceNeighbourIds;
            //
            surfaceIdSurfaceNeighbourIds = part.Visualization.GetSurfaceIdSurfaceNeighbourIds();
            _partIdSurfaceIdSurfaceNeighbourIds.Add(part.PartId, surfaceIdSurfaceNeighbourIds);
            //
            return surfaceIdSurfaceNeighbourIds;
        }
        public Dictionary<int, HashSet<int>> GetVertexIdEdgeIds(BasePart part)
        {
            Dictionary<int, HashSet<int>> vertexIdEdgeIds;
            if (_partIdVertexIdEdgeIds.TryGetValue(part.PartId, out vertexIdEdgeIds)) return vertexIdEdgeIds;
            //
            vertexIdEdgeIds = part.Visualization.GetVertexIdEdgeIds();
            _partIdVertexIdEdgeIds.Add(part.PartId, vertexIdEdgeIds);
            //
            return vertexIdEdgeIds;
        }
        /// <summary>
        /// The free edge loops of the given surfaces of the part, found as VisualizationData.GetFreeEdgeLoops finds them
        /// with GetVertexIdEdgeIds but reading only the vertices of the free edges.
        /// </summary>
        public HashSet<int>[] GetFreeEdgeLoops(BasePart part, int[] surfaceIds)
        {
            HashSet<int>[] vertexEdgeIds;
            int[][] edgeIdVertexPositions;
            if (!_partIdVertexEdgeIds.TryGetValue(part.PartId, out vertexEdgeIds))
            {
                Dictionary<int, HashSet<int>> vertexIdEdgeIds = GetVertexIdEdgeIds(part);
                vertexEdgeIds = vertexIdEdgeIds.Values.ToArray();
                List<int>[] edgeIdVertexPositionList = new List<int>[part.Visualization.EdgeCellIdsByEdge.Length];
                for (int i = 0; i < vertexEdgeIds.Length; i++)
                {
                    foreach (var edgeId in vertexEdgeIds[i])
                    {
                        if (edgeIdVertexPositionList[edgeId] == null) edgeIdVertexPositionList[edgeId] = new List<int>();
                        edgeIdVertexPositionList[edgeId].Add(i);
                    }
                }
                edgeIdVertexPositions = new int[edgeIdVertexPositionList.Length][];
                for (int i = 0; i < edgeIdVertexPositions.Length; i++)
                {
                    edgeIdVertexPositions[i] = edgeIdVertexPositionList[i] != null ? edgeIdVertexPositionList[i].ToArray()
                                                                                   : new int[0];
                }
                _partIdVertexEdgeIds.Add(part.PartId, vertexEdgeIds);
                _partIdEdgeIdVertexPositions.Add(part.PartId, edgeIdVertexPositions);
            }
            else edgeIdVertexPositions = _partIdEdgeIdVertexPositions[part.PartId];
            //
            return part.Visualization.GetFreeEdgeLoops(surfaceIds, vertexEdgeIds, edgeIdVertexPositions);
        }
        /// <summary>
        /// The vertices lying on the given edges of the part, the set VisualizationData.GetVertexNodeIdsForEdgeIds gives,
        /// gathered from the vertices of every edge found the first time the edge is asked for.
        /// </summary>
        public HashSet<int> GetVertexNodeIdsForEdgeIds(BasePart part, IEnumerable<int> edgeIds)
        {
            VisualizationData vis = part.Visualization;
            HashSet<int> vertexNodeIdSet;
            int[][] edgeIdVertexNodeIds;
            if (!_partIdVertexNodeIdSet.TryGetValue(part.PartId, out vertexNodeIdSet))
            {
                vertexNodeIdSet = new HashSet<int>(vis.VertexNodeIds);
                _partIdVertexNodeIdSet.Add(part.PartId, vertexNodeIdSet);
                _partIdEdgeIdVertexNodeIds.Add(part.PartId, new int[vis.EdgeCellIdsByEdge.Length][]);
            }
            edgeIdVertexNodeIds = _partIdEdgeIdVertexNodeIds[part.PartId];
            //
            HashSet<int> vertexNodeIds = new HashSet<int>();
            foreach (var edgeId in edgeIds)
            {
                if (edgeIdVertexNodeIds[edgeId] == null)
                {
                    HashSet<int> edgeVertexNodeIds = vis.GetNodeIdsForEdgeId(edgeId);
                    edgeVertexNodeIds.IntersectWith(vertexNodeIdSet);
                    edgeIdVertexNodeIds[edgeId] = edgeVertexNodeIds.ToArray();
                }
                vertexNodeIds.UnionWith(edgeIdVertexNodeIds[edgeId]);
            }
            return vertexNodeIds;
        }
        /// <summary>
        /// The vertices of an edge, as the visualization gives them, found the first time the edge is asked for. The
        /// array is the kept one and must not be changed.
        /// </summary>
        public int[] GetEdgeVertexIds(BasePart part, int edgeId)
        {
            int[][] edgeIdVertexIds;
            if (!_partIdEdgeIdVertexIds.TryGetValue(part.PartId, out edgeIdVertexIds))
            {
                edgeIdVertexIds = new int[part.Visualization.EdgeCellIdsByEdge.Length][];
                _partIdEdgeIdVertexIds.Add(part.PartId, edgeIdVertexIds);
            }
            if (edgeIdVertexIds[edgeId] == null)
                edgeIdVertexIds[edgeId] = part.Visualization.GetVertexNodeIdsForEdgeId(edgeId);
            //
            return edgeIdVertexIds[edgeId];
        }
        /// <summary>
        /// Whether the part is a block the transfinite mesher accepts, asked of the caller once per part.
        /// </summary>
        public bool IsTransfiniteBlock(BasePart part, Func<BasePart, bool> isTransfiniteBlock)
        {
            bool isBlock;
            if (_partIdIsTransfiniteBlock.TryGetValue(part.PartId, out isBlock)) return isBlock;
            //
            isBlock = isTransfiniteBlock(part);
            _partIdIsTransfiniteBlock.Add(part.PartId, isBlock);
            //
            return isBlock;
        }
        public List<HashSet<int>> GetSmoothSurfaceIdGroups(FeMesh geometry, BasePart part, double angleDeg)
        {
            List<HashSet<int>> smoothSurfaceIdGroups;
            if (_partIdSmoothSurfaceIdGroups.TryGetValue(part.PartId, out smoothSurfaceIdGroups))
                return smoothSurfaceIdGroups;
            //
            smoothSurfaceIdGroups = geometry.GetSmoothSurfaceIdGroups(part, angleDeg);
            _partIdSmoothSurfaceIdGroups.Add(part.PartId, smoothSurfaceIdGroups);
            //
            return smoothSurfaceIdGroups;
        }
        /// <summary>
        /// The recognized face data of the part's surfaces, filled by the caller as it asks for a surface and
        /// kept for every later way.
        /// </summary>
        public Dictionary<int, GeomFaceData> GetSurfaceIdFaceData(BasePart part)
        {
            Dictionary<int, GeomFaceData> surfaceIdFaceData;
            if (_partIdSurfaceIdFaceData.TryGetValue(part.PartId, out surfaceIdFaceData)) return surfaceIdFaceData;
            //
            surfaceIdFaceData = new Dictionary<int, GeomFaceData>();
            _partIdSurfaceIdFaceData.Add(part.PartId, surfaceIdFaceData);
            //
            return surfaceIdFaceData;
        }
        public Dictionary<int[], double[]> GetSurfaceIdPairAngles(FeMesh geometry, BasePart part)
        {
            Dictionary<int[], double[]> surfaceIdPairAngles;
            if (_partIdSurfaceIdPairAngles.TryGetValue(part.PartId, out surfaceIdPairAngles)) return surfaceIdPairAngles;
            //
            surfaceIdPairAngles = geometry.GetSurfaceIdPairAngles(part);
            _partIdSurfaceIdPairAngles.Add(part.PartId, surfaceIdPairAngles);
            //
            return surfaceIdPairAngles;
        }
        /// <summary>
        /// The validation of a block of the part swept from the given source, made once and read again by every
        /// way that reaches the same source. Whether the surfaces the parts share were known to the validation
        /// is part of the key, since a validation made without them reads a target differently.
        /// </summary>
        public SweepBlockValidation GetSweepBlockValidation(BasePart part, HashSet<int> sourceSurfaceIds,
                                                            bool sharedSurfacesKnown, Func<SweepBlockValidation> validate)
        {
            Dictionary<string, SweepBlockValidation> validations;
            if (!_partIdSourceValidations.TryGetValue(part.PartId, out validations))
            {
                validations = new Dictionary<string, SweepBlockValidation>();
                _partIdSourceValidations.Add(part.PartId, validations);
            }
            string key = (sharedSurfacesKnown ? "shared:" : "alone:") + string.Join(",", sourceSurfaceIds.OrderBy(id => id));
            SweepBlockValidation validation;
            if (validations.TryGetValue(key, out validation)) return validation;
            //
            validation = validate();
            validations.Add(key, validation);
            //
            return validation;
        }
        /// <summary>
        /// The source surfaces a source of the part grows to before its block is validated - over the surfaces in
        /// its plane, and for a source the sweep derived over the surfaces leaning on it - grown once per source
        /// and read again by every way that reaches the same source. The set is kept, so a caller only reads it.
        /// </summary>
        public HashSet<int> GetExtendedSourceSurfaceIds(BasePart part, HashSet<int> sourceSurfaceIds, bool derived,
                                                        Func<HashSet<int>> extend)
        {
            Dictionary<string, HashSet<int>> extensions;
            if (!_partIdSourceExtensions.TryGetValue(part.PartId, out extensions))
            {
                extensions = new Dictionary<string, HashSet<int>>();
                _partIdSourceExtensions.Add(part.PartId, extensions);
            }
            string key = (derived ? "derived:" : "selected:") + string.Join(",", sourceSurfaceIds.OrderBy(id => id));
            HashSet<int> extendedSourceSurfaceIds;
            if (extensions.TryGetValue(key, out extendedSourceSurfaceIds)) return extendedSourceSurfaceIds;
            //
            extendedSourceSurfaceIds = extend();
            extensions.Add(key, extendedSourceSurfaceIds);
            //
            return extendedSourceSurfaceIds;
        }
        /// <summary>
        /// The number of closed edge loops a surface of the part is bounded by, counted by the caller the first time the
        /// surface is asked for.
        /// </summary>
        public int GetNumOfEdgeLoops(BasePart part, int surfaceId, Func<int> countEdgeLoops)
        {
            int[] surfaceIdNumOfEdgeLoops;
            if (!_partIdSurfaceIdNumOfEdgeLoops.TryGetValue(part.PartId, out surfaceIdNumOfEdgeLoops))
            {
                surfaceIdNumOfEdgeLoops = Enumerable.Repeat(-1, part.Visualization.FaceEdgeIds.Length).ToArray();
                _partIdSurfaceIdNumOfEdgeLoops.Add(part.PartId, surfaceIdNumOfEdgeLoops);
            }
            if (surfaceIdNumOfEdgeLoops[surfaceId] < 0) surfaceIdNumOfEdgeLoops[surfaceId] = countEdgeLoops();
            //
            return surfaceIdNumOfEdgeLoops[surfaceId];
        }
        public bool IsSurfaceACylinderLike(BasePart part, int surfaceId)
        {
            bool?[] surfaceIdIsCylinderLike;
            if (!_partIdSurfaceIdIsCylinderLike.TryGetValue(part.PartId, out surfaceIdIsCylinderLike))
            {
                surfaceIdIsCylinderLike = new bool?[part.Visualization.FaceEdgeIds.Length];
                _partIdSurfaceIdIsCylinderLike.Add(part.PartId, surfaceIdIsCylinderLike);
            }
            if (surfaceIdIsCylinderLike[surfaceId] == null)
                surfaceIdIsCylinderLike[surfaceId] = part.Visualization.IsSurfaceACylinderLike(surfaceId, out _);
            //
            return surfaceIdIsCylinderLike[surfaceId].Value;
        }
        /// <summary>
        /// The surfaces every edge of the part bounds, each surface once and in the order of the surface ids.
        /// </summary>
        public int[][] GetEdgeIdSurfaceIds(BasePart part)
        {
            int[][] edgeIdSurfaceIds;
            if (_partIdEdgeIdSurfaceIds.TryGetValue(part.PartId, out edgeIdSurfaceIds)) return edgeIdSurfaceIds;
            //
            VisualizationData vis = part.Visualization;
            List<int>[] edgeIdSurfaceIdList = new List<int>[vis.EdgeCellIdsByEdge.Length];
            for (int surfaceId = 0; surfaceId < vis.FaceEdgeIds.Length; surfaceId++)
            {
                foreach (var edgeId in vis.FaceEdgeIds[surfaceId])
                {
                    if (edgeIdSurfaceIdList[edgeId] == null) edgeIdSurfaceIdList[edgeId] = new List<int>();
                    if (!edgeIdSurfaceIdList[edgeId].Contains(surfaceId)) edgeIdSurfaceIdList[edgeId].Add(surfaceId);
                }
            }
            edgeIdSurfaceIds = new int[edgeIdSurfaceIdList.Length][];
            for (int i = 0; i < edgeIdSurfaceIds.Length; i++)
                edgeIdSurfaceIds[i] = edgeIdSurfaceIdList[i] != null ? edgeIdSurfaceIdList[i].ToArray() : new int[0];
            _partIdEdgeIdSurfaceIds.Add(part.PartId, edgeIdSurfaceIds);
            //
            return edgeIdSurfaceIds;
        }
        /// <summary>
        /// The edges meeting at a vertex of the part in the order of their ids. The array is the kept one and must not be
        /// changed.
        /// </summary>
        public int[] GetOrderedVertexEdgeIds(BasePart part, int vertexId)
        {
            Dictionary<int, int[]> vertexIdOrderedEdgeIds;
            if (!_partIdVertexIdOrderedEdgeIds.TryGetValue(part.PartId, out vertexIdOrderedEdgeIds))
            {
                vertexIdOrderedEdgeIds = new Dictionary<int, int[]>();
                _partIdVertexIdOrderedEdgeIds.Add(part.PartId, vertexIdOrderedEdgeIds);
            }
            int[] orderedEdgeIds;
            if (!vertexIdOrderedEdgeIds.TryGetValue(vertexId, out orderedEdgeIds))
            {
                orderedEdgeIds = GetVertexIdEdgeIds(part)[vertexId].OrderBy(id => id).ToArray();
                vertexIdOrderedEdgeIds.Add(vertexId, orderedEdgeIds);
            }
            return orderedEdgeIds;
        }
        /// <summary>
        /// The direction an edge of the part leaves one of its vertices in, as AddEdgeTangent kept it. The vector is the
        /// kept one and must not be changed.
        /// </summary>
        public bool TryGetEdgeTangent(BasePart part, int edgeId, int vertexId, out Vec3D tangent)
        {
            Dictionary<long, Vec3D> edgeVertexTangents;
            if (!_partIdEdgeVertexTangents.TryGetValue(part.PartId, out edgeVertexTangents))
            {
                tangent = null;
                return false;
            }
            return edgeVertexTangents.TryGetValue(GetEdgeVertexKey(edgeId, vertexId), out tangent);
        }
        public void AddEdgeTangent(BasePart part, int edgeId, int vertexId, Vec3D tangent)
        {
            Dictionary<long, Vec3D> edgeVertexTangents;
            if (!_partIdEdgeVertexTangents.TryGetValue(part.PartId, out edgeVertexTangents))
            {
                edgeVertexTangents = new Dictionary<long, Vec3D>();
                _partIdEdgeVertexTangents.Add(part.PartId, edgeVertexTangents);
            }
            edgeVertexTangents[GetEdgeVertexKey(edgeId, vertexId)] = tangent;
        }
        private static long GetEdgeVertexKey(int edgeId, int vertexId)
        {
            return ((long)edgeId << 32) | (uint)vertexId;
        }
    }
}
