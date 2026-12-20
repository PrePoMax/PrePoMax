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
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CaeGlobals;

namespace CaeMesh
{
    /// <summary>
    /// Finds the geometry parts that are placements of one shape: an assembly places a part many times, and every
    /// placement keeps the CAD text of the shape with its own placement in the table of locations at the head of the
    /// text. Two parts are placements of one shape when the CAD text past that table hashes the same, their
    /// visualizations have the same faces bounded by the same edges, edges of the same lengths and faces of the same
    /// areas, and their vertices lie the same distances apart and on the same sides of one another, so that one is
    /// the other moved and turned without being mirrored.
    /// </summary>
    public static class GeometryPartPlacements
    {
        // Variables
        private const string _shapeSectionStart = "\nCurve2ds ";
        private const double _relativeTolerance = 1E-6;


        // Static methods
        /// <summary>
        /// The index of the first part each part is a placement of the shape of, the part's own index for the first
        /// placement of a shape and for a part that is compared with none.
        /// </summary>
        public static int[] GetFirstPlacementIds(GeometryPart[] parts, FeMesh geometry, CancellationToken cancellationToken)
        {
            string[] shapeKeys = new string[parts.Length];
            ParallelOptions options = new ParallelOptions();
            options.CancellationToken = cancellationToken;
            Parallel.For(0, parts.Length, options, i => shapeKeys[i] = GetShapeKey(parts[i], GetShapeText(parts[i])));
            //
            int[] firstPlacementIds = new int[parts.Length];
            List<int> firstPartIds;
            Dictionary<string, List<int>> shapeKeyFirstPartIds = new Dictionary<string, List<int>>();
            for (int i = 0; i < parts.Length; i++)
            {
                firstPlacementIds[i] = i;
                if (shapeKeys[i] == null) continue;
                //
                if (!shapeKeyFirstPartIds.TryGetValue(shapeKeys[i], out firstPartIds))
                {
                    firstPartIds = new List<int>();
                    shapeKeyFirstPartIds.Add(shapeKeys[i], firstPartIds);
                }
                cancellationToken.ThrowIfCancellationRequested();
                foreach (var firstPartId in firstPartIds)
                {
                    if (AreVisualizationsAlike(parts[firstPartId], parts[i], geometry))
                    {
                        firstPlacementIds[i] = firstPartId;
                        break;
                    }
                }
                if (firstPlacementIds[i] == i) firstPartIds.Add(i);
            }
            return firstPlacementIds;
        }
        /// <summary>
        /// The CAD text of the part past the table of locations, or null when the part has none or the text is not
        /// laid out so.
        /// </summary>
        private static string GetShapeText(GeometryPart part)
        {
            if (!part.IsCADPart || part.Visualization == null) return null;
            //
            string cadFileData = part.CADFileData;
            if (cadFileData == null) return null;
            int shapeSectionStart = cadFileData.IndexOf(_shapeSectionStart, StringComparison.Ordinal);
            if (shapeSectionStart < 0) return null;
            //
            return cadFileData.Substring(shapeSectionStart);
        }
        private static string GetShapeKey(GeometryPart part, string shapeText)
        {
            if (shapeText == null) return null;
            //
            VisualizationData vis = part.Visualization;
            if (vis.FaceEdgeIds == null || vis.VertexNodeIds == null || vis.EdgeCellIdsByEdge == null) return null;
            //
            StringBuilder sb = new StringBuilder();
            sb.Append(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shapeText))));
            sb.Append('|');
            sb.Append(part.PartType);
            sb.Append('|');
            sb.Append(vis.FaceCount);
            sb.Append('|');
            sb.Append(vis.FaceEdgeIds.Length);
            sb.Append('|');
            sb.Append(vis.EdgeCellIdsByEdge.Length);
            sb.Append('|');
            sb.Append(vis.VertexNodeIds.Length);
            sb.Append('|');
            sb.Append(vis.Cells != null ? vis.Cells.Length : 0);
            sb.Append('|');
            sb.Append(part.NodeLabels != null ? part.NodeLabels.Length : 0);
            return sb.ToString();
        }
        private static bool AreVisualizationsAlike(GeometryPart first, GeometryPart second, FeMesh geometry)
        {
            VisualizationData firstVis = first.Visualization;
            VisualizationData secondVis = second.Visualization;
            if (first.PartType != second.PartType) return false;
            if (!AreFaceEdgeIdsEqual(firstVis.FaceEdgeIds, secondVis.FaceEdgeIds)) return false;
            if (!AreFaceTypesEqual(firstVis.FaceTypes, secondVis.FaceTypes)) return false;
            if (!AreMeasuresAlike(firstVis.EdgeLengths, secondVis.EdgeLengths)) return false;
            if (!AreMeasuresAlike(firstVis.FaceAreas, secondVis.FaceAreas)) return false;
            //
            return AreVerticesCongruent(GetVertexCoordinates(firstVis, geometry), GetVertexCoordinates(secondVis, geometry));
        }
        private static bool AreFaceEdgeIdsEqual(int[][] firstFaceEdgeIds, int[][] secondFaceEdgeIds)
        {
            if (firstFaceEdgeIds.Length != secondFaceEdgeIds.Length) return false;
            for (int i = 0; i < firstFaceEdgeIds.Length; i++)
            {
                if (firstFaceEdgeIds[i].Length != secondFaceEdgeIds[i].Length) return false;
                for (int j = 0; j < firstFaceEdgeIds[i].Length; j++)
                {
                    if (firstFaceEdgeIds[i][j] != secondFaceEdgeIds[i][j]) return false;
                }
            }
            return true;
        }
        private static bool AreFaceTypesEqual(GeomFaceType[] firstFaceTypes, GeomFaceType[] secondFaceTypes)
        {
            if (firstFaceTypes == null || secondFaceTypes == null) return firstFaceTypes == secondFaceTypes;
            if (firstFaceTypes.Length != secondFaceTypes.Length) return false;
            for (int i = 0; i < firstFaceTypes.Length; i++)
            {
                if (firstFaceTypes[i] != secondFaceTypes[i]) return false;
            }
            return true;
        }
        private static bool AreMeasuresAlike(double[] firstMeasures, double[] secondMeasures)
        {
            if (firstMeasures == null || secondMeasures == null) return firstMeasures == secondMeasures;
            if (firstMeasures.Length != secondMeasures.Length) return false;
            //
            double max = 0;
            for (int i = 0; i < firstMeasures.Length; i++) max = Math.Max(max, Math.Abs(firstMeasures[i]));
            double tolerance = _relativeTolerance * max;
            for (int i = 0; i < firstMeasures.Length; i++)
            {
                if (!(Math.Abs(firstMeasures[i] - secondMeasures[i]) <= tolerance)) return false;
            }
            return true;
        }
        private static Vec3D[] GetVertexCoordinates(VisualizationData vis, FeMesh geometry)
        {
            Vec3D[] coordinates = new Vec3D[vis.VertexNodeIds.Length];
            for (int i = 0; i < coordinates.Length; i++)
                coordinates[i] = new Vec3D(geometry.Nodes[vis.VertexNodeIds[i]].Coor);
            return coordinates;
        }
        /// <summary>
        /// Whether the second vertices are the first ones moved and turned: every vertex the same distances from three
        /// vertices of the first that do not lie on one line, and as far and on the same side of the plane they span.
        /// Vertices that all lie in one plane leave the mirror image open and are taken as not congruent.
        /// </summary>
        private static bool AreVerticesCongruent(Vec3D[] first, Vec3D[] second)
        {
            if (first.Length != second.Length || first.Length < 4) return false;
            // The first base vertex, the vertex farthest from it, and the vertex farthest from the line through both
            int a = 0;
            int b = 0;
            double size = 0;
            for (int i = 1; i < first.Length; i++)
            {
                double distance = (first[i] - first[a]).Len;
                if (distance > size)
                {
                    size = distance;
                    b = i;
                }
            }
            if (!(size > 0)) return false;
            int c = 0;
            double maxArea = 0;
            for (int i = 1; i < first.Length; i++)
            {
                double area = Vec3D.CrossProduct(first[b] - first[a], first[i] - first[a]).Len;
                if (area > maxArea)
                {
                    maxArea = area;
                    c = i;
                }
            }
            if (!(maxArea > _relativeTolerance * size * size)) return false;
            //
            double tolerance = _relativeTolerance * size;
            Vec3D firstNormal = Vec3D.CrossProduct(first[b] - first[a], first[c] - first[a]);
            Vec3D secondNormal = Vec3D.CrossProduct(second[b] - second[a], second[c] - second[a]);
            firstNormal.Normalize();
            secondNormal.Normalize();
            bool outOfPlane = false;
            for (int i = 0; i < first.Length; i++)
            {
                if (!(Math.Abs((first[i] - first[a]).Len - (second[i] - second[a]).Len) <= tolerance)) return false;
                if (!(Math.Abs((first[i] - first[b]).Len - (second[i] - second[b]).Len) <= tolerance)) return false;
                if (!(Math.Abs((first[i] - first[c]).Len - (second[i] - second[c]).Len) <= tolerance)) return false;
                double firstHeight = Vec3D.DotProduct(first[i] - first[a], firstNormal);
                double secondHeight = Vec3D.DotProduct(second[i] - second[a], secondNormal);
                if (!(Math.Abs(firstHeight - secondHeight) <= tolerance)) return false;
                if (Math.Abs(firstHeight) > 1000 * tolerance) outOfPlane = true;
            }
            return outOfPlane;
        }
    }
}
