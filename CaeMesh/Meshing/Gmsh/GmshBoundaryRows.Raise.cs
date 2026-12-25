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
        private const int NumOfRaisedRings = 2;
        private static readonly List<(GmshMirrorPlane Plane, Dictionary<long, long> NodeImage)> NoMirrors =
            new List<(GmshMirrorPlane Plane, Dictionary<long, long> NodeImage)>();


        // Methods                                                                                                                  
        /// <summary>
        /// Raises the weak elements of the finished mesh of the face (QuadCornerRaiser): the inner nodes within
        /// NumOfRaisedRings rings of elements around them are moved on the surface, each connected region of its own, and
        /// the nodes on the edges and the elements stay as they are, and so do the nodes of the first row of a free face
        /// along the loops the boundary layer setting asks rows for by name. On a structured face only the corners are
        /// raised. A face whose mesh is its own mirror image across the planes, with the images of its nodes for each, keeps
        /// it so. Returns whether a node was moved.
        /// </summary>
        internal static bool RaiseWeakElements(int surfaceId, bool structured, GmshBoundaryLayerEnum boundaryLayer,
                                               List<(GmshMirrorPlane Plane, Dictionary<long, long> NodeImage)> mirrors)
        {
            if (!TryReadFace(surfaceId, GmshBoundaryLayerEnum.All, out RowFace face, out _)) return false;
            HashSet<int> heldNodes = new HashSet<int>(Enumerable.Range(0, face.NumOfFixedNodes));
            if (!structured && boundaryLayer != GmshBoundaryLayerEnum.Irregular &&
                TryReadFace(surfaceId, boundaryLayer, out RowFace rowFace, out _)) heldNodes.UnionWith(GetRowNodes(rowFace));
            HashSet<int> reached = GetRaisedNodes(face.Xyz, face.Normals, face.Elements, face.Orientation, heldNodes, structured);
            GmshMirrorPlane[] planes = new GmshMirrorPlane[0];
            int[][] nodeImages = new int[0][];
            if (reached.Count > 0 && mirrors.Count > 0)
            {
                var held = mirrors.Select(mirror => (mirror.Plane, Images: GetNodeImages(face, mirror.NodeImage)))
                                  .Where(mirror => mirror.Images != null).ToArray();
                planes = held.Select(mirror => mirror.Plane).ToArray();
                nodeImages = held.Select(mirror => mirror.Images).ToArray();
                foreach (int[] images in nodeImages) reached.UnionWith(reached.Select(node => images[node]).ToArray());
                if (reached.Overlaps(heldNodes)) return false;
            }
            double longestSide = QuadCornerRaiser.GetLongestSide(face.Xyz, face.Elements);
            bool moved = false;
            while (reached.Count > 0)
            {
                List<int> region = new List<int>() { reached.Min() };
                reached.Remove(region[0]);
                for (int i = 0; i < region.Count; i++)
                {
                    foreach (int node in face.NodeElements[region[i]].SelectMany(e => face.Elements[e])
                                             .Concat(nodeImages.Select(images => images[region[i]])))
                        if (reached.Remove(node)) region.Add(node);
                }
                int[] nodes = region.OrderBy(node => node).ToArray();
                int[][] elements = nodes.SelectMany(node => face.NodeElements[node]).Distinct().OrderBy(e => e)
                                        .Select(e => face.Elements[e]).ToArray();
                int[][] places = nodeImages.Select(images => nodes.Select(node => Array.BinarySearch(nodes, images[node]))
                                                                  .ToArray()).ToArray();
                if (!GmshQuadSurface.RaiseOnTangents(surfaceId, face.Xyz, face.Uv, elements, nodes, structured,
                                                     longestSide, planes, places)) continue;
                foreach (int node in nodes) Gmsh.Model.Mesh.SetNode(face.NodeTags[node], face.Xyz[node], face.Uv[node]);
                moved = true;
            }
            return moved;
        }
        /// <summary>
        /// Raises the weak elements of a mesh of a plane face given in uv, as RaiseWeakElements those of a finished one. The
        /// first nodes are those on the edges of the face.
        /// </summary>
        internal static void RaiseInPlane(double[][] uv, int[][] elements, int numOfFixedNodes, double orientation)
        {
            double[][] xyz = uv.Select(point => new double[] { point[0], point[1], 0 }).ToArray();
            double[][] normals = Enumerable.Repeat(new double[] { 0, 0, 1 }, uv.Length).ToArray();
            int[] nodes = GetRaisedNodes(xyz, normals, elements, orientation,
                                         new HashSet<int>(Enumerable.Range(0, numOfFixedNodes)), false).OrderBy(node => node)
                                                                                                       .ToArray();
            if (nodes.Length == 0) return;
            QuadCornerRaiser.Raise(xyz, normals, elements, nodes, orientation, false,
                                   QuadCornerRaiser.GetLongestSide(xyz, elements), new GmshMirrorPlane[0], new int[0][]);
            foreach (int node in nodes) uv[node] = new double[] { xyz[node][0], xyz[node][1] };
        }
        private static HashSet<int> GetRaisedNodes(double[][] xyz, double[][] normals, int[][] elements, double orientation,
                                                   HashSet<int> heldNodes, bool structured)
        {
            HashSet<int> reached = new HashSet<int>(
                elements.Where(element => element.Any(node => !heldNodes.Contains(node)) &&
                                          QuadCornerRaiser.IsWeak(xyz, normals, element, orientation, structured))
                        .SelectMany(element => element));
            for (int ring = 0; ring < NumOfRaisedRings && reached.Count > 0; ring++)
            {
                foreach (int[] element in elements.Where(element => element.Any(reached.Contains)).ToArray())
                    reached.UnionWith(element);
            }
            reached.ExceptWith(heldNodes);
            return reached;
        }
        private static IEnumerable<int> GetRowNodes(RowFace face)
        {
            HashSet<int> loopNodes = new HashSet<int>(face.RowLoops.SelectMany(loop => face.Loops[loop]));
            foreach (int[] element in face.Elements)
            {
                for (int k = 0; k < element.Length; k++)
                {
                    int next = element[(k + 1) % element.Length];
                    if (loopNodes.Contains(element[k])) yield return next;
                    if (loopNodes.Contains(next)) yield return element[k];
                }
            }
        }
        /// <summary>
        /// The image of every node of the face among its nodes, null when a node has none there or an inner node has a node
        /// of an edge as its image.
        /// </summary>
        private static int[] GetNodeImages(RowFace face, Dictionary<long, long> nodeImage)
        {
            Dictionary<long, int> tagNode = Enumerable.Range(0, face.NodeTags.Count)
                                                      .ToDictionary(node => face.NodeTags[node].ToInt64());
            int[] images = new int[face.NodeTags.Count];
            for (int node = 0; node < images.Length; node++)
            {
                if (!nodeImage.TryGetValue(face.NodeTags[node].ToInt64(), out long imageTag) ||
                    !tagNode.TryGetValue(imageTag, out images[node]) ||
                    node < face.NumOfFixedNodes != images[node] < face.NumOfFixedNodes) return null;
            }
            return images;
        }
    }
}
