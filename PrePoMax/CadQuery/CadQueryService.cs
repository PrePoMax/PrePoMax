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
    // before they were kept is resolved through the source_id of its metadata, or by its place only where the kernel
    // counts as many entities as the visualization); a vertex is the kernel vertex at its node. An entity is never
    // answered for on a guess: before an answer the kernel entity is checked against the metadata of the item - its
    // type and its exact area or length - or, without metadata, against the area or length of the visualization, and
    // a mismatch throws, so the caller answers as it did without the kernel. Points are in the coordinates of the
    // model, without the offset of an exploded view. A part the worker has not checked yet is not answered for: the
    // CAD parts of the geometry are given to the worker on a thread of the pool and the question throws, unless
    // QualifyGeometryParts was called, which waits for the worker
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
                return CreateReference(geometryPart, CadEntityKindEnum.Face, itemId,
                                       geometryType == GeometryType.ShellBackSurface);
            }
            else if (geometryType.IsEdge())
            {
                CheckItemId(itemId, vis.EdgeCount, "edge", part);
                return CreateReference(geometryPart, CadEntityKindEnum.Edge, itemId, false);
            }
            else if (geometryType == GeometryType.Vertex)
            {
                int numOfVertices = vis.VertexNodeIds != null ? vis.VertexNodeIds.Length : 0;
                CheckItemId(itemId, numOfVertices, "vertex", part);
                FeNode node = geometry.Nodes[vis.VertexNodeIds[itemId]];
                double[] point = RemoveExplodedOffset(part, new double[] { node.X, node.Y, node.Z });
                return new CadEntityReference(geometryPart, CadEntityKindEnum.Vertex, FindKernelVertex(geometryPart, point),
                                              itemId, false, true);
            }
            else throw new CaeException("The geometry id " + geometryId + " names no face, edge or vertex.");
        }
        public CadEntityReference ResolveFace(string partName, int faceId)
        {
            GeometryPart part = GetPart(partName);
            CheckItemId(faceId, part.Visualization.FaceCount, "face", part);
            return CreateReference(part, CadEntityKindEnum.Face, faceId, false);
        }
        public CadEntityReference ResolveEdge(string partName, int edgeId)
        {
            GeometryPart part = GetPart(partName);
            CheckItemId(edgeId, part.Visualization.EdgeCount, "edge", part);
            return CreateReference(part, CadEntityKindEnum.Edge, edgeId, false);
        }
        // Single entity
        public CadSurfaceInfo GetSurface(int geometryId)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Face);
            return UseEntity(entity, shape => shape.GetSurface(entity.KernelId));
        }
        public CadCurveInfo GetCurve(int geometryId)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Edge);
            return UseEntity(entity, shape => shape.GetCurve(entity.KernelId));
        }
        public double GetFaceArea(int geometryId)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Face);
            return UseEntity(entity, shape => shape.GetFaceArea(entity.KernelId));
        }
        public double GetEdgeLength(int geometryId)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Edge);
            return UseEntity(entity, shape => shape.GetEdgeLength(entity.KernelId));
        }
        // The unit normal of the face at the point of it nearest to the given point, null where it is not defined
        public double[] GetNormal(int geometryId, double[] point, out double[] closestPoint)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Face);
            double[] closest = null;
            double[] normal = UseEntity(entity, shape =>
            {
                CadProjection projection = shape.ProjectPointsOnFace(entity.KernelId, point);
                closest = projection.GetClosest(0);
                shape.EvaluateFace(entity.KernelId, projection.Parameters, out double[] points, out double[] normals,
                                   out bool[] defined);
                if (!defined[0]) return null;
                double sign = entity.BackSide ? -1 : 1;
                return new double[] { sign * normals[0], sign * normals[1], sign * normals[2] };
            });
            closestPoint = closest;
            return normal;
        }
        // The principal curvatures of the face at the point of it nearest to the given point, the maximum first; false
        // where they are not defined
        public bool GetCurvatures(int geometryId, double[] point, out double maxCurvature, out double minCurvature)
        {
            CadEntityReference entity = ResolveKind(geometryId, CadEntityKindEnum.Face);
            double[] curvatures = UseEntity(entity, shape =>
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
                return UseEntity(entity, shape => shape.ProjectPointsOnFace(entity.KernelId, points));
            else if (entity.Kind == CadEntityKindEnum.Edge)
                return UseEntity(entity, shape => shape.ProjectPointsOnEdge(entity.KernelId, points));
            else throw new CaeException("Points are projected onto a face or an edge.");
        }
        // The minimum distance between two faces, edges or vertices, of one part or of two
        public CadDistance GetDistance(int geometryId1, int geometryId2)
        {
            CadEntityReference entity1 = Resolve(geometryId1);
            CadEntityReference entity2 = Resolve(geometryId2);
            return UseEntity(entity1, shape1 =>
                UseEntity(entity2, shape2 =>
                    CadShape.GetDistance(shape1, entity1.Kind, entity1.KernelId, shape2, entity2.Kind, entity2.KernelId)));
        }
        public void ClearCache()
        {
            lock (_textHashVertexCoordinates) _textHashVertexCoordinates.Clear();
        }
        // A part the worker has not checked yet starts the check of every unchecked CAD part of the geometry on a
        // thread of the pool and is not answered for now
        private T Use<T>(GeometryPart part, Func<CadShape, T> function)
        {
            string error;
            if (!CadShapeCache.TryGetQualification(part, out error))
            {
                CadShapeCache.QualifyInBackground(GetUnqualifiedParts());
                string runError = CadShapeCache.RunError;
                if (runError != null && !CadShapeCache.IsQualifying)
                    throw new CaeException("The CAD geometry of the part " + part.Name + " could not be checked by " +
                                           "the geometry kernel worker: " + runError);
                throw new CaeException("The CAD geometry of the part " + part.Name + " is being checked by the " +
                                       "geometry kernel worker.");
            }
            return CadShapeCache.Use(part, function);
        }
        // The function on the shape of the entity, once the entity is verified to be the item
        private T UseEntity<T>(CadEntityReference entity, Func<CadShape, T> function)
        {
            return Use(entity.Part, shape =>
            {
                Verify(entity, shape);
                return function(shape);
            });
        }
        // Every CAD part of the geometry the worker was not asked about yet, in one run on the calling thread
        public void QualifyGeometryParts()
        {
            GeometryPart[] parts = GetUnqualifiedParts();
            if (parts.Length > 0) CadShapeCache.Qualify(parts);
        }
        private GeometryPart[] GetUnqualifiedParts()
        {
            FeMesh geometry = _getGeometry();
            if (geometry == null) return new GeometryPart[0];
            List<GeometryPart> parts = new List<GeometryPart>();
            string error;
            foreach (BasePart part in geometry.Parts.Values)
            {
                if (IsCadPart(part) && !CadShapeCache.TryGetQualification((GeometryPart)part, out error))
                    parts.Add((GeometryPart)part);
            }
            return parts.ToArray();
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
        // The kernel id of a face or an edge: from the map of the visualization when there is one - an entry 0, a map
        // that does not fit the count or no entry is no answer - else from the source_id of the metadata of the item,
        // else by its place, which Verify accepts only when the kernel has as many entities as the visualization
        private static CadEntityReference CreateReference(GeometryPart part, CadEntityKindEnum kind, int itemId,
                                                          bool backSide)
        {
            VisualizationData vis = part.Visualization;
            bool isFace = kind == CadEntityKindEnum.Face;
            int[] kernelIds = isFace ? vis.FaceKernelIds : vis.EdgeKernelIds;
            int count = isFace ? vis.FaceCount : vis.EdgeCount;
            string name = isFace ? "face" : "edge";
            if (kernelIds != null)
            {
                if (kernelIds.Length != count || kernelIds[itemId] <= 0)
                    throw new CaeException("The " + name + " " + (itemId + 1) + " of the part " + part.Name +
                                           " has no entity of the CAD geometry.");
                return new CadEntityReference(part, kind, kernelIds[itemId], itemId, backSide, true);
            }
            GeometryMetadataEntity entity = part.GeometryMetadata?.GetEntity(name, itemId + 1);
            double[] sourceIds;
            if (entity != null && entity.TryGetCanonicalNumbers("source_id", out sourceIds) && sourceIds.Length == 1 &&
                sourceIds[0] >= 1) return new CadEntityReference(part, kind, (int)sourceIds[0], itemId, backSide, true);
            return new CadEntityReference(part, kind, itemId + 1, itemId, backSide, false);
        }
        // Throws when the kernel entity is not the item: an id the shape does not have, a guess by place on a shape
        // that counts other entities than the visualization, or a type, area or length that disagrees
        private static void Verify(CadEntityReference entity, CadShape shape)
        {
            if (entity.Kind != CadEntityKindEnum.Face && entity.Kind != CadEntityKindEnum.Edge) return;
            GeometryPart part = entity.Part;
            bool isFace = entity.Kind == CadEntityKindEnum.Face;
            string name = isFace ? "face" : "edge";
            CadEntityCounts counts = shape.GetEntityCounts();
            int kernelCount = isFace ? counts.NumOfFaces : counts.NumOfEdges;
            int visCount = isFace ? part.Visualization.FaceCount : part.Visualization.EdgeCount;
            string what = "The " + name + " " + (entity.ItemId + 1) + " of the part " + part.Name;
            if (entity.KernelId < 1 || entity.KernelId > kernelCount)
                throw new CaeException(what + " names no entity of the CAD geometry.");
            if (!entity.Mapped && kernelCount != visCount)
                throw new CaeException(what + " cannot be matched with the CAD geometry.");
            //
            double size = isFace ? shape.GetFaceArea(entity.KernelId) : shape.GetEdgeLength(entity.KernelId);
            string type = isFace ? shape.GetSurface(entity.KernelId).Type.ToString() :
                                   shape.GetCurve(entity.KernelId).Type.ToString();
            GeometryMetadataEntity metadata = part.GeometryMetadata?.GetEntity(name, entity.ItemId + 1);
            double[] values;
            string[] texts;
            if (metadata != null && metadata.TryGetCanonicalNumbers(isFace ? "area" : "length", out values) &&
                values.Length == 1)
            {
                if (!AreClose(size, values[0], 1E-9))
                    throw new CaeException(what + " does not agree with the CAD geometry.");
                if (metadata.TryGetCanonicalText("type", out texts) && texts.Length == 1 &&
                    NormalizeType(texts[0]) != NormalizeType(type))
                    throw new CaeException(what + " does not agree with the CAD geometry.");
                return;
            }
            double[] visSizes = isFace ? part.Visualization.FaceAreas : part.Visualization.EdgeLengths;
            if (visSizes == null || entity.ItemId >= visSizes.Length || !AreClose(size, visSizes[entity.ItemId], 0.05))
                throw new CaeException(what + " cannot be matched with the CAD geometry.");
        }
        private static bool AreClose(double a, double b, double relativeTolerance)
        {
            return Math.Abs(a - b) <= relativeTolerance * Math.Max(Math.Abs(a), Math.Abs(b)) + 1E-12;
        }
        private static string NormalizeType(string type)
        {
            return type.ToLowerInvariant().Replace("_", "").Replace("surfaceof", "").Replace("surface", "")
                       .Replace("curve", "");
        }
    }
}
