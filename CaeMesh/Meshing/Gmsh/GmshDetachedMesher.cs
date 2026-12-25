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
using CaeMesh.Sweep;
using GmshCommon;

namespace CaeMesh
{
    /// <summary>
    /// Meshes a plane surface freely in a gmsh model of its own, on the nodes its edges have. In the model of the surface gmsh would
    /// mesh all the curves again and clear every surface, as soon as one of the curves was not meshed by gmsh itself.
    /// </summary>
    internal static class GmshDetachedMesher
    {
        // Variables                                                                                                    
        private const string ModelName = "Detached";


        // Methods                                                                                                      
        /// <summary>
        /// Lays the free mesh on the surface. setSizes gives the current model the element sizes. False when the nodes of the
        /// edges of the surface do not close loops.
        /// </summary>
        public static bool Mesh(int surfaceId, Action setSizes)
        {
            if (!TryGetLoops(surfaceId, out IntPtr[] tags, out double[][] points, out List<int[]> loops)) return false;
            double[] rim = GmshSurfaceProjector.GetParameters(surfaceId, points.SelectMany(point => point).ToArray());
            if (HasCrossings(rim, loops)) return false;
            Generate(points, loops, setSizes, null, out double[][] coor, out int[][] elements);
            SetMesh(surfaceId, tags, coor, elements);
            return true;
        }
        /// <summary>
        /// Gives the plane surface the mesh of the elements, its first points being the nodes of the edges with the given tags.
        /// </summary>
        internal static void SetMesh(int surfaceId, IntPtr[] tags, double[][] coor, int[][] elements)
        {
            double[] parameters = GmshSurfaceProjector.GetParameters(surfaceId, coor.SelectMany(point => point).ToArray());
            double[][] uv = Enumerable.Range(0, coor.Length).Select(k => new[] { parameters[2 * k], parameters[2 * k + 1] })
                                      .ToArray();
            foreach (int[] element in elements)
                if (QuadSmoothing.GetElementScaledJacobian(uv, element, 0, 1) < 0) Array.Reverse(element);
            GmshThreeBlockMesher.ReplaceSurfaceElements(surfaceId, tags, elements, uv.Skip(tags.Length).ToArray(),
                                                        coor.Skip(tags.Length).ToArray(),
                                                        GmshThreeBlockMesher.GetGmshOrientation(surfaceId) < 0, true);
        }
        // The nodes of the edges of the surface and the loops their elements form, the longest one first
        internal static bool TryGetLoops(int surfaceId, out IntPtr[] tags, out double[][] points, out List<int[]> loops)
        {
            Dictionary<long, int> tagNode = new Dictionary<long, int>();
            List<IntPtr> nodeTags = new List<IntPtr>();
            Dictionary<int, List<int>> neighbours = new Dictionary<int, List<int>>();
            List<double[]> nodePoints = new List<double[]>();
            Gmsh.Model.GetBoundary(new[] { Tuple.Create(2, surfaceId) }, out Tuple<int, int>[] boundary, false, false, false);
            foreach (int edgeId in boundary.Select(dimTag => dimTag.Item2))
            {
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] edgeTags, out double[] coor, 1, edgeId, true, false);
                for (int k = 0; k < edgeTags.Length; k++)
                {
                    if (tagNode.ContainsKey(edgeTags[k].ToInt64())) continue;
                    tagNode.Add(edgeTags[k].ToInt64(), nodeTags.Count);
                    nodeTags.Add(edgeTags[k]);
                    nodePoints.Add(new[] { coor[3 * k], coor[3 * k + 1], coor[3 * k + 2] });
                }
                Gmsh.Model.Mesh.GetElements(out _, out _, out IntPtr[][] elementNodes, 1, edgeId);
                foreach (IntPtr[] group in elementNodes)
                {
                    for (int k = 0; k + 1 < group.Length; k += 2)
                    {
                        AddNeighbour(tagNode[group[k].ToInt64()], tagNode[group[k + 1].ToInt64()]);
                        AddNeighbour(tagNode[group[k + 1].ToInt64()], tagNode[group[k].ToInt64()]);
                    }
                }
            }
            tags = nodeTags.ToArray();
            points = nodePoints.ToArray();
            loops = new List<int[]>();
            if (neighbours.Count != tags.Length || neighbours.Values.Any(nodes => nodes.Count != 2)) return false;
            HashSet<int> visited = new HashSet<int>();
            for (int start = 0; start < tags.Length; start++)
            {
                if (visited.Contains(start)) continue;
                List<int> loop = new List<int>();
                for (int node = start; node >= 0; node = neighbours[node].FirstOrDefault(next => !visited.Contains(next), -1))
                {
                    visited.Add(node);
                    loop.Add(node);
                }
                loops.Add(loop.ToArray());
            }
            double[][] nodesOfLoops = points;
            loops = loops.OrderByDescending(loop => GetDiagonal(loop.Select(node => nodesOfLoops[node]).ToArray())).ToList();
            return true;
            //
            void AddNeighbour(int node, int next)
            {
                if (!neighbours.ContainsKey(node)) neighbours.Add(node, new List<int>());
                neighbours[node].Add(next);
            }
        }
        // Whether two elements of the edges cross, as the chords of close arcs may: gmsh does not end on such a rim
        internal static bool HasCrossings(double[] uv, List<int[]> loops)
        {
            (int A, int B)[] sides = loops.SelectMany(loop => loop.Select((node, k) => (node, loop[(k + 1) % loop.Length])))
                                          .ToArray();
            for (int i = 0; i < sides.Length; i++)
            {
                for (int j = i + 1; j < sides.Length; j++)
                {
                    (int a, int b) = sides[i];
                    (int c, int d) = sides[j];
                    if (a == c || a == d || b == c || b == d) continue;
                    if (GetTurn(a, b, c) * GetTurn(a, b, d) < 0 && GetTurn(c, d, a) * GetTurn(c, d, b) < 0) return true;
                }
            }
            return false;
            //
            double GetTurn(int a, int b, int c)
            {
                return (uv[2 * b] - uv[2 * a]) * (uv[2 * c + 1] - uv[2 * a + 1]) -
                       (uv[2 * b + 1] - uv[2 * a + 1]) * (uv[2 * c] - uv[2 * a]);
            }
        }
        private static double GetDiagonal(double[][] points)
        {
            return Enumerable.Range(0, 3).Sum(c => Math.Pow(points.Max(point => point[c]) - points.Min(point => point[c]), 2));
        }
        /// <summary>
        /// Meshes the plane surface inside the loops in a gmsh model of its own. The given points come first among the nodes, in
        /// their order. finishMesh works on the mesh of the surface of the given id before it is read.
        /// </summary>
        internal static void Generate(double[][] points, List<int[]> loops, Action setSizes, Action<int> finishMesh,
                                      out double[][] coor, out int[][] elements)
        {
            string modelName = Gmsh.Model.GetCurrent();
            Gmsh.Model.Add(ModelName);
            try
            {
                GenerateInModel(points, loops, setSizes, finishMesh, out coor, out elements);
            }
            finally
            {
                Gmsh.Model.Remove();
                Gmsh.Model.SetCurrent(modelName);
                setSizes();
            }
        }
        private static void GenerateInModel(double[][] points, List<int[]> loops, Action setSizes, Action<int> finishMesh,
                                            out double[][] coor, out int[][] elements)
        {
            int[] vertices = points.Select(point => Gmsh.Model.OCC.AddPoint(point[0], point[1], point[2])).ToArray();
            List<int> lines = new List<int>();
            List<int> wires = new List<int>();
            foreach (int[] loop in loops)
            {
                int[] wire = Enumerable.Range(0, loop.Length)
                                       .Select(k => Gmsh.Model.OCC.AddLine(vertices[loop[k]],
                                                                           vertices[loop[(k + 1) % loop.Length]])).ToArray();
                lines.AddRange(wire);
                wires.Add(Gmsh.Model.OCC.AddCurveLoop(wire));
            }
            int surface = Gmsh.Model.OCC.AddPlaneSurface(wires.ToArray());
            Gmsh.Model.OCC.Synchronize();
            foreach (int line in lines) Gmsh.Model.Mesh.SetTransfiniteCurve(line, 2);
            Gmsh.Model.Mesh.SetRecombine(2, surface);
            setSizes();
            Gmsh.Model.Mesh.Generate(2);
            finishMesh?.Invoke(surface);
            //
            Dictionary<long, int> tagNode = new Dictionary<long, int>();
            List<double[]> nodes = new List<double[]>();
            for (int k = 0; k < vertices.Length; k++)
            {
                Gmsh.Model.Mesh.GetNodes(out IntPtr[] tag, out _, 0, vertices[k], false, false);
                tagNode.Add(tag[0].ToInt64(), k);
                nodes.Add(points[k]);
            }
            Gmsh.Model.Mesh.GetNodes(out IntPtr[] innerTags, out double[] innerCoor, 2, surface, false, false);
            for (int k = 0; k < innerTags.Length; k++)
            {
                tagNode.Add(innerTags[k].ToInt64(), nodes.Count);
                nodes.Add(new[] { innerCoor[3 * k], innerCoor[3 * k + 1], innerCoor[3 * k + 2] });
            }
            Gmsh.Model.Mesh.GetElements(out int[] types, out _, out IntPtr[][] elementNodes, 2, surface);
            List<int[]> cells = new List<int[]>();
            for (int t = 0; t < types.Length; t++)
            {
                int size = types[t] == (int)GmshElementType.LinearQuadrilateral ? 4 : 3;
                for (int k = 0; k < elementNodes[t].Length; k += size)
                    cells.Add(Enumerable.Range(k, size).Select(j => tagNode[elementNodes[t][j].ToInt64()]).ToArray());
            }
            coor = nodes.ToArray();
            elements = cells.ToArray();
        }
    }
}
