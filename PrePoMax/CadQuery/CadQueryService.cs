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
using CadKernel;
using CaeGlobals;
using CaeMesh;

namespace PrePoMax
{
    // Questions to the geometry kernel about the faces, edges and vertices of the geometry parts, named by the geometry
    // ids PrePoMax uses (item id, geometry type, part id). A part is asked through its own CAD text, so a sub part of
    // a compound is asked through the text of its solid, which its visualization was made from. A face or an edge of
    // the visualization carries the kernel id it was made from (FaceKernelIds, EdgeKernelIds; a part of a file saved
    // before they were kept is numbered as the kernel numbers it); a vertex is the kernel vertex at its node. Points
    // are in the coordinates of the model, without the offset of an exploded view. Before the first question every CAD
    // part of the geometry not qualified yet is given to the worker in one run
    internal class CadQueryService
    {
        // Variables                                                                                                                
        private readonly Func<FeMesh> _getGeometry;
        private readonly Func<BasePart, double[]> _getExplodedOffset;
        private readonly Dictionary<string, double[]> _textHashVertexCoordinates;


        // Constructor                                                                                                              
        public CadQueryService(Func<FeMesh> getGeometry, Func<BasePart, double[]> getExplodedOffset)
        {
            _getGeometry = getGeometry;
            _getExplodedOffset = getExplodedOffset;
            _textHashVertexCoordinates = new Dictionary<string, double[]>();
        }


        // Methods                                                                                                                  
        // A part that can be asked at all: a CAD part with a visualization, not a compound
        public bool IsCadPart(BasePart part)
        {
            return part is GeometryPart geometryPart && !(part is CompoundGeometryPart) && geometryPart.IsCADPart &&
                   part.Visualization != null;
        }
        public CadEntityReference Resolve(int geometryId)
        {
            int[] itemTypePartIds = FeMesh.GetItemTypePartIdsFromGeometryId(geometryId);
            int itemId = itemTypePartIds[0];
            GeometryType geometryType = (GeometryType)itemTypePartIds[1];
            FeMesh geometry = _getGeometry();
            BasePart part = geometry?.GetPartFromId(itemTypePartIds[2]);
            if (part == null) throw new CaeException("The geometry id " + geometryId + " names no geometry part.");
            if (part is CompoundGeometryPart)
                throw new CaeException("The compound part " + part.Name + " is asked through its sub parts.");
            if (!IsCadPart(part)) throw new CaeException("The part " + part.Name + " has no CAD geometry.");
            //
            GeometryPart geometryPart = (GeometryPart)part;
            VisualizationData vis = part.Visualization;
            if (geometryType.IsSurface())
            {
                CheckItemId(itemId, vis.FaceCount, "face", part);
                return new CadEntityReference(geometryPart, CadEntityKindEnum.Face, GetKernelId(vis.FaceKernelIds, itemId),
                                              itemId);
            }
            else if (geometryType.IsEdge())
            {
                CheckItemId(itemId, vis.EdgeCount, "edge", part);
                return new CadEntityReference(geometryPart, CadEntityKindEnum.Edge, GetKernelId(vis.EdgeKernelIds, itemId),
                                              itemId);
            }
            else if (geometryType == GeometryType.Vertex)
            {
                int numOfVertices = vis.VertexNodeIds != null ? vis.VertexNodeIds.Length : 0;
                CheckItemId(itemId, numOfVertices, "vertex", part);
                FeNode node = geometry.Nodes[vis.VertexNodeIds[itemId]];
                double[] point = RemoveExplodedOffset(part, new double[] { node.X, node.Y, node.Z });
                return new CadEntityReference(geometryPart, CadEntityKindEnum.Vertex, FindKernelVertex(geometryPart, point),
                                              itemId);
            }
            else throw new CaeException("The geometry id " + geometryId + " names no face, edge or vertex.");
        }
        public CadEntityReference ResolveFace(string partName, int faceId)
        {
            GeometryPart part = GetPart(partName);
            CheckItemId(faceId, part.Visualization.FaceCount, "face", part);
            return new CadEntityReference(part, CadEntityKindEnum.Face, GetKernelId(part.Visualization.FaceKernelIds, faceId),
                                          faceId);
        }
        public CadEntityReference ResolveEdge(string partName, int edgeId)
        {
            GeometryPart part = GetPart(partName);
            CheckItemId(edgeId, part.Visualization.EdgeCount, "edge", part);
            return new CadEntityReference(part, CadEntityKindEnum.Edge, GetKernelId(part.Visualization.EdgeKernelIds, edgeId),
                                          edgeId);
        }
        // Single entity
        public CadSurfaceInfo GetSurface(int geometryId)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Face);
            return Use(entity.Part, shape => shape.GetSurface(entity.KernelId));
        }
        public CadCurveInfo GetCurve(int geometryId)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Edge);
            return Use(entity.Part, shape => shape.GetCurve(entity.KernelId));
        }
        public double GetFaceArea(int geometryId)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Face);
            return Use(entity.Part, shape => shape.GetFaceArea(entity.KernelId));
        }
        public double GetEdgeLength(int geometryId)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Edge);
            return Use(entity.Part, shape => shape.GetEdgeLength(entity.KernelId));
        }
        // The unit normal of the face at the point of it nearest to the given point, null where it is not defined
        public double[] GetNormal(int geometryId, double[] point, out double[] closestPoint)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Face);
            double[] closest = null;
            double[] normal = Use(entity.Part, shape =>
            {
                CadProjection projection = shape.ProjectPointsOnFace(entity.KernelId, point);
                closest = projection.GetClosest(0);
                shape.EvaluateFace(entity.KernelId, projection.Parameters, out double[] points, out double[] normals,
                                   out bool[] defined);
                return defined[0] ? new double[] { normals[0], normals[1], normals[2] } : null;
            });
            closestPoint = closest;
            return normal;
        }
        // The principal curvatures of the face at the point of it nearest to the given point, the maximum first; false
        // where they are not defined
        public bool GetCurvatures(int geometryId, double[] point, out double maxCurvature, out double minCurvature)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Face);
            double[] curvatures = Use(entity.Part, shape =>
            {
                CadProjection projection = shape.ProjectPointsOnFace(entity.KernelId, point);
                shape.GetFaceCurvatures(entity.KernelId, projection.Parameters, out double[] values,
                                        out double[] directions, out bool[] defined);
                return defined[0] ? values : null;
            });
            maxCurvature = curvatures != null ? curvatures[0] : 0;
            minCurvature = curvatures != null ? curvatures[1] : 0;
            return curvatures != null;
        }
        // The nearest points of a face or an edge to the points, 3 values per point
        public CadProjection ProjectPoints(int geometryId, double[] points)
        {
            return ProjectPoints(Resolve(geometryId), points);
        }
        // Projection of mesh nodes onto the CAD: faceId and edgeId are the 0-based ids of the part's visualization
        public CadProjection ProjectPointsOnFace(string partName, int faceId, double[] points)
        {
            return ProjectPoints(ResolveFace(partName, faceId), points);
        }
        public CadProjection ProjectPointsOnEdge(string partName, int edgeId, double[] points)
        {
            return ProjectPoints(ResolveEdge(partName, edgeId), points);
        }
        public CadProjection ProjectPoints(CadEntityReference entity, double[] points)
        {
            if (entity.Kind == CadEntityKindEnum.Face)
                return Use(entity.Part, shape => shape.ProjectPointsOnFace(entity.KernelId, points));
            else if (entity.Kind == CadEntityKindEnum.Edge)
                return Use(entity.Part, shape => shape.ProjectPointsOnEdge(entity.KernelId, points));
            else throw new CaeException("Points are projected onto a face or an edge.");
        }
        // The minimum distance between two faces, edges or vertices, of one part or of two
        public CadDistance GetDistance(int geometryId1, int geometryId2)
        {
            CadEntityReference entity1 = Resolve(geometryId1);
            CadEntityReference entity2 = Resolve(geometryId2);
            return Use(entity1.Part, shape1 =>
                Use(entity2.Part, shape2 =>
                    CadShape.GetDistance(shape1, entity1.Kind, entity1.KernelId, shape2, entity2.Kind, entity2.KernelId)));
        }
        public void ClearCache()
        {
            lock (_textHashVertexCoordinates) _textHashVertexCoordinates.Clear();
        }
        private T Use<T>(GeometryPart part, Func<CadShape, T> function)
        {
            QualifyGeometryParts();
            return CadShapeCache.Use(part, function);
        }
        // Every CAD part of the geometry the worker was not asked about yet, in one run
        private void QualifyGeometryParts()
        {
            FeMesh geometry = _getGeometry();
            if (geometry == null) return;
            List<GeometryPart> parts = new List<GeometryPart>();
            string error;
            foreach (BasePart part in geometry.Parts.Values)
            {
                if (IsCadPart(part) && !CadShapeCache.TryGetQualification((GeometryPart)part, out error))
                    parts.Add((GeometryPart)part);
            }
            if (parts.Count > 0) CadShapeCache.Qualify(parts);
        }
        private CadEntityReference ResolveKind(int geometryId, CadEntityKindEnum kind)
        {
            CadEntityReference entity = Resolve(geometryId);
            if (entity.Kind != kind)
                throw new CaeException("The geometry id " + geometryId + " names a " + entity.Kind.ToString().ToLower() +
                                       ", not a " + kind.ToString().ToLower() + ".");
            return entity;
        }
        private GeometryPart GetPart(string partName)
        {
            FeMesh geometry = _getGeometry();
            BasePart part;
            if (geometry == null || !geometry.Parts.TryGetValue(partName, out part))
                throw new CaeException("The geometry part " + partName + " does not exist.");
            if (!IsCadPart(part)) throw new CaeException("The part " + partName + " has no CAD geometry to ask.");
            return (GeometryPart)part;
        }
        // The kernel vertex at the point, found among the vertices of the shape, whose positions are kept per text
        private int FindKernelVertex(GeometryPart part, double[] point)
        {
            double[] coordinates;
            lock (_textHashVertexCoordinates) _textHashVertexCoordinates.TryGetValue(part.CADFileDataHash, out coordinates);
            if (coordinates == null)
            {
                coordinates = Use(part, shape =>
                {
                    int numOfVertices = shape.GetEntityCounts().NumOfVertices;
                    double[] values = new double[3 * numOfVertices];
                    for (int i = 0; i < numOfVertices; i++)
                    {
                        double[] vertex = CadShape.GetDistance(shape, CadEntityKindEnum.Vertex, i + 1, shape,
                                                               CadEntityKindEnum.Vertex, i + 1).PointA;
                        Array.Copy(vertex, 0, values, 3 * i, 3);
                    }
                    return values;
                });
                lock (_textHashVertexCoordinates) _textHashVertexCoordinates[part.CADFileDataHash] = coordinates;
            }
            int kernelId = -1;
            double minDistanceSquared = double.MaxValue;
            for (int i = 0; i < coordinates.Length / 3; i++)
            {
                double dx = coordinates[3 * i] - point[0];
                double dy = coordinates[3 * i + 1] - point[1];
                double dz = coordinates[3 * i + 2] - point[2];
                double distanceSquared = dx * dx + dy * dy + dz * dz;
                if (distanceSquared < minDistanceSquared)
                {
                    minDistanceSquared = distanceSquared;
                    kernelId = i + 1;
                }
            }
            double size = part.BoundingBox != null ? part.BoundingBox.GetDiagonal() : 0;
            if (kernelId < 0 || Math.Sqrt(minDistanceSquared) > Math.Max(1E-6 * size, 1E-9))
                throw new CaeException("The vertex of the part " + part.Name + " at " + string.Join(" ", point) +
                                       " has no vertex of the CAD geometry at its place.");
            return kernelId;
        }
        private double[] RemoveExplodedOffset(BasePart part, double[] point)
        {
            double[] offset = _getExplodedOffset?.Invoke(part);
            if (offset == null) return point;
            return new double[] { point[0] - offset[0], point[1] - offset[1], point[2] - offset[2] };
        }
        private static void CheckItemId(int itemId, int count, string name, BasePart part)
        {
            if (itemId < 0 || itemId >= count)
                throw new CaeException("The part " + part.Name + " has no " + name + " " + (itemId + 1) + ".");
        }
        private static int GetKernelId(int[] kernelIds, int itemId)
        {
            if (kernelIds != null && itemId >= 0 && itemId < kernelIds.Length && kernelIds[itemId] > 0)
                return kernelIds[itemId];
            return itemId + 1;
        }
    }
}
