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

namespace CaeMesh
{
    /// <summary>
    /// Keeps the nodes of edges that are moved for a spacing mirror images across the mirror planes of the part: the nodes
    /// on the negative side of a plane take the places of their images. Every movable edge is known with the edge its nodes
    /// have their images on; one whose image is not movable stays as well.
    /// </summary>
    internal class GmshSpacingMirror
    {
        // Variables                                                                                                     
        private readonly List<Dictionary<GmshShellSpacingEdge, Image>> _planeImages;


        // Constructors                                                                                                  
        public GmshSpacingMirror(IEnumerable<GmshMirrorPlane> planes, ICollection<GmshShellSpacingEdge> edges)
        {
            _planeImages = new List<Dictionary<GmshShellSpacingEdge, Image>>();
            Dictionary<long, (GmshShellSpacingEdge Edge, int Index)> tagNode =
                new Dictionary<long, (GmshShellSpacingEdge Edge, int Index)>();
            foreach (GmshShellSpacingEdge edge in edges)
            {
                for (int k = 1; k < edge.NumOfNodes - 1; k++) tagNode[edge.GetNodeTag(k).ToInt64()] = (edge, k);
            }
            foreach (GmshMirrorPlane plane in planes)
            {
                Dictionary<GmshShellSpacingEdge, Image> images = new Dictionary<GmshShellSpacingEdge, Image>();
                _planeImages.Add(images);
                if (!GmshMirrorNodes.GetEdgeNodeImages(plane, out Dictionary<long, long> nodeImage, out _, out _, out _)) continue;
                foreach (GmshShellSpacingEdge edge in edges.Where(edge => edge.IsMovable))
                {
                    Image image = Image.Create(edge, plane, nodeImage, tagNode);
                    if (image != null) images.Add(edge, image);
                }
            }
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var entry in _planeImages.SelectMany(images => images))
                {
                    if (!entry.Key.IsMovable || entry.Value.Edge.IsMovable) continue;
                    entry.Key.SetMovable(false);
                    changed = true;
                }
            }
        }


        // Methods                                                                                                       
        public IEnumerable<GmshShellSpacingEdge> GetImages(GmshShellSpacingEdge edge)
        {
            foreach (Dictionary<GmshShellSpacingEdge, Image> images in _planeImages)
            {
                if (images.TryGetValue(edge, out Image image)) yield return image.Edge;
            }
        }
        public void Apply(GmshShellSpacingEdge[] edges)
        {
            foreach (Dictionary<GmshShellSpacingEdge, Image> images in _planeImages)
            {
                foreach (GmshShellSpacingEdge edge in edges)
                {
                    if (edge.IsMovable && images.TryGetValue(edge, out Image image)) image.Apply(edge);
                }
            }
        }


        // Classes                                                                                                       
        /// <summary>
        /// The edge the nodes of an edge have their images on, whether it runs the other way, and the side of the plane each
        /// node lies on, 0 for a node that is its own image.
        /// </summary>
        private class Image
        {
            // Variables                                                                                                 
            private bool _reversed;
            private int[] _sides;
            public GmshShellSpacingEdge Edge;


            // Methods                                                                                                   
            public static Image Create(GmshShellSpacingEdge edge, GmshMirrorPlane plane, Dictionary<long, long> nodeImage,
                                       Dictionary<long, (GmshShellSpacingEdge Edge, int Index)> tagNode)
            {
                int last = edge.NumOfNodes - 1;
                Image image = new Image() { _sides = new int[last + 1] };
                bool straight = true;
                bool reversed = true;
                for (int k = 1; k < last; k++)
                {
                    if (!nodeImage.TryGetValue(edge.GetNodeTag(k).ToInt64(), out long imageTag) ||
                        !tagNode.TryGetValue(imageTag, out (GmshShellSpacingEdge Edge, int Index) node) ||
                        image.Edge != null && image.Edge != node.Edge || node.Edge.NumOfNodes != edge.NumOfNodes) return null;
                    image.Edge = node.Edge;
                    straight &= node.Index == k;
                    reversed &= node.Index == last - k;
                    if (imageTag != edge.GetNodeTag(k).ToInt64()) image._sides[k] = Math.Sign(plane.GetDistance(edge.GetPoint(k)));
                }
                if (image.Edge == null || !straight && !reversed) return null;
                image._reversed = reversed;
                if (straight && reversed)
                {
                    double[] start = plane.Mirror(edge.GetPoint(0));
                    image._reversed = GmshPoleChart.GetDistance(start, image.Edge.GetPoint(last)) <
                                      GmshPoleChart.GetDistance(start, image.Edge.GetPoint(0));
                }
                return image;
            }
            public void Apply(GmshShellSpacingEdge edge)
            {
                int last = edge.NumOfNodes - 1;
                for (int k = 1; k < last; k++)
                {
                    if (_sides[k] < 0)
                        edge.SetFraction(k, _reversed ? 1 - Edge.GetFraction(last - k) : Edge.GetFraction(k));
                    else if (_sides[k] == 0 && _reversed) edge.SetFraction(k, edge.GetMeshedFraction(k));
                }
            }
        }
    }
}
