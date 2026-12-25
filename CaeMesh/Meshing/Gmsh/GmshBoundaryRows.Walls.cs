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
using GmshCommon;

namespace CaeMesh
{
    public static partial class GmshBoundaryRows
    {
        // Variables                                                                                                                 
        private const double TriangleCost = 0.3;
        private const double MinMeanCorner = 0.8;
        private const double GoodCorner = 0.6;
        private const double MaxOtherCostShare = 0.6;
        private const double CostTolerance = 1E-6;


        // Methods                                                                                                                   
        /// <summary>
        /// How poor the mesh of the face is, the squares of what its elements fall short of a good one summed, a triangle at
        /// TriangleCost at least, and the lines of the mesh that cross the face from one node of its edges to another.
        /// False for a face without a mesh that can be read.
        /// </summary>
        internal static bool TryReadWalls(int surfaceId, out double cost, out List<(IntPtr First, IntPtr Second)> crossings)
        {
            cost = 0;
            crossings = null;
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return false;
            HashSet<(int, int)> visited = new HashSet<(int, int)>();
            crossings = new List<(IntPtr First, IntPtr Second)>();
            foreach (int[] element in face.Elements)
            {
                double shortfall = QuadCornerRaiser.GetShortfall(face.Xyz, face.Normals, element, face.Orientation);
                cost += element.Length == 3 ? Math.Max(TriangleCost, shortfall * shortfall) : shortfall * shortfall;
                for (int k = 0; k < element.Length; k++)
                {
                    int a = Math.Min(element[k], element[(k + 1) % element.Length]);
                    int b = Math.Max(element[k], element[(k + 1) % element.Length]);
                    if (b >= face.NumOfFixedNodes || visited.Add((a, b))) continue;
                    crossings.Add((face.NodeTags[a], face.NodeTags[b]));
                }
            }
            return true;
        }
        /// <summary>
        /// Whether the mesh of the face is sheared throughout, with the mean of the worst corners of its elements, which is
        /// then below MinMeanCorner.
        /// </summary>
        internal static bool IsSheared(int surfaceId, out double mean)
        {
            mean = 1;
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return false;
            mean = GetMeanCorner(face, out _);
            return mean < MinMeanCorner;
        }
        /// <summary>
        /// Lays a sheared face once more by the given mesher and puts its mesh back unless the new one is much the better
        /// one of the two by what the elements of either fall short of good ones, with a higher mean of the worst corners,
        /// a worst corner that is no lower, or good, and weak corners that are no weaker in all (GetWeakness). Returns
        /// whether the face has its mesh back.
        /// </summary>
        internal static bool KeepUnlessBetter(int surfaceId, Action mesh)
        {
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _) ||
                !TryReadWalls(surfaceId, out double cost, out _)) return true;
            bool better = false;
            try
            {
                mesh();
                better = TryReadWalls(surfaceId, out double otherCost, out _) && otherCost < MaxOtherCostShare * cost &&
                         TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace other, out _) &&
                         GetMeanCorner(other, out double otherCorner) > GetMeanCorner(face, out double corner) &&
                         otherCorner >= Math.Min(corner, GoodCorner) && GetWeakness(other) <= GetWeakness(face);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { }
            finally
            {
                if (!better) Write(face, face.Elements, face.Xyz, face.Uv, true);
            }
            return !better;
        }
        /// <summary>
        /// Lays a plane face that consists of thin walls rung by rung on the nodes of its edges (ThinWallLayout) and puts its
        /// mesh back unless the corners of the new one fall less short of good ones, with a worst corner that is no lower, or
        /// good; the proportions of the elements are those of the walls. Returns whether the face is laid.
        /// </summary>
        internal static bool LayThinWalls(int surfaceId, List<GmshThinWall> walls, out int numOfTriangles)
        {
            numOfTriangles = 0;
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _) ||
                face.Loops.Sum(loop => loop.Count) != face.NumOfFixedNodes) return false;
            double[] normal = new double[3];
            foreach (var loop in face.Loops)
            {
                for (int k = 0; k < loop.Count; k++)
                    normal = Add(normal, Cross(Subtract(face.Xyz[loop[k]], face.Xyz[0]),
                                               Subtract(face.Xyz[loop[(k + 1) % loop.Count]], face.Xyz[0])));
            }
            double area = Math.Sqrt(Dot(normal, normal));
            double[] first = Subtract(face.Xyz[face.Loops[0][1]], face.Xyz[face.Loops[0][0]]);
            double length = Math.Sqrt(Dot(first, first));
            if (!(area > 0) || !(length > 0)) return false;
            first = first.Select(value => value / length).ToArray();
            double[] second = Cross(normal, first).Select(value => value / area).ToArray();
            double[][] points = face.Xyz.Take(face.NumOfFixedNodes).Select(point =>
            {
                double[] way = Subtract(point, face.Xyz[0]);
                return new double[] { Dot(way, first), Dot(way, second) };
            }).ToArray();
            //
            Dictionary<IntPtr, int> tagNodes = new Dictionary<IntPtr, int>();
            for (int k = 0; k < face.NumOfFixedNodes; k++) tagNodes[face.NodeTags[k]] = k;
            List<(int First, int Second)> rungs = new List<(int First, int Second)>();
            foreach (GmshThinWall wall in walls)
            {
                int[] nodes = GetEdgeNodes(wall.EdgeId, tagNodes);
                int[] facing = wall.FacingEdgeIds.SelectMany(edgeId => GetEdgeNodes(edgeId, tagNodes)).ToArray();
                if (nodes.Length < 2 || nodes.Length != facing.Length) return false;
                double[] a = points[nodes[0]];
                double[] b = points[nodes[1]];
                double GetPlace(int node) => points[node][0] * (b[0] - a[0]) + points[node][1] * (b[1] - a[1]);
                rungs.AddRange(nodes.OrderBy(GetPlace).Zip(facing.OrderBy(GetPlace), (node, other) => (node, other)));
            }
            ThinWallLayout layout = ThinWallLayout.Create(points, face.Loops, rungs);
            if (layout == null) return false;
            numOfTriangles = layout.Elements.Count(element => element.Length == 3);
            double[][] inner = layout.InnerPoints.Select(point => Enumerable.Range(0, 3).Select(d =>
                face.Xyz[0][d] + point[0] * first[d] + point[1] * second[d]).ToArray()).ToArray();
            double[] uv = inner.Length == 0 ? new double[0] :
                          GmshSurfaceProjector.GetParameters(surfaceId, inner.SelectMany(point => point).ToArray());
            if (uv == null || uv.Length != 2 * inner.Length) return false;
            //
            bool better = false;
            try
            {
                Write(face, layout.Elements.ToArray(), face.Xyz.Take(face.NumOfFixedNodes).Concat(inner).ToArray(),
                      face.Uv.Take(face.NumOfFixedNodes).Concat(inner.Select((_, k) => new double[] { uv[2 * k], uv[2 * k + 1] }))
                             .ToArray(), true);
                better = TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace other, out _) &&
                         GetCornerCost(other, out double otherCorner) < GetCornerCost(face, out double corner) - CostTolerance &&
                         otherCorner >= Math.Min(corner, GoodCorner);
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException)) { }
            finally
            {
                if (!better) Write(face, face.Elements, face.Xyz, face.Uv, true);
            }
            return better;
        }
        /// <summary>
        /// The squares of what the worst corners of the elements fall short of WeakLimit summed, a triangle at TriangleCost at
        /// least, with the worst corner of all.
        /// </summary>
        private static double GetCornerCost(RowFace face, out double worst)
        {
            worst = 1;
            double cost = 0;
            foreach (int[] element in face.Elements)
            {
                double corner = QuadCornerRaiser.GetCorner(face.Xyz, face.Normals, element, face.Orientation);
                double shortfall = Math.Max(0, 1 - corner / QuadCornerRaiser.WeakLimit);
                worst = Math.Min(worst, corner);
                cost += element.Length == 3 ? Math.Max(TriangleCost, shortfall * shortfall) : shortfall * shortfall;
            }
            return cost;
        }
        private static int[] GetEdgeNodes(int edgeId, Dictionary<IntPtr, int> tagNodes)
        {
            Gmsh.Model.Mesh.GetNodes(out IntPtr[] tags, out _, 1, edgeId, true, false);
            return tags.Where(tagNodes.ContainsKey).Select(tag => tagNodes[tag]).Distinct().ToArray();
        }
        private static double GetMeanCorner(RowFace face, out double worst)
        {
            double[] corners = face.Elements.Select(element => QuadCornerRaiser.GetCorner(face.Xyz, face.Normals, element,
                                                                                          face.Orientation)).ToArray();
            worst = corners.Min();
            return corners.Average();
        }
    }
}
