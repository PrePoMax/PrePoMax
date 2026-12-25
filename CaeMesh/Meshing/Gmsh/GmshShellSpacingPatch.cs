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
    /// One opposite-side pair, one submapped face, the source and target sides of one sweep wall or the thin walls of
    /// one free face in the spacing graph. A sweep wall follows the faces it joins and starts no chain.
    /// </summary>
    internal class GmshShellSpacingPatch
    {
        // Variables                                                                                                    
        private readonly TransfiniteFace _face;
        private readonly SubmapFace _submap;
        private readonly int _side;
        private readonly int _wallId;
        private readonly int[][] _wallSideEdgeIds;
        private readonly int[][] _wallSideVertexIds;
        private readonly bool _isWallEdgePair;
        private readonly int[] _edgeIds;
        private GmshShellSpacingSide _first;
        private GmshShellSpacingSide _second;
        private double _length;
        private bool _leftWalls;
        private bool _isOnWalls;
        private List<(GmshShellSpacingNode First, GmshShellSpacingNode Second)> _pairs;
        private List<(GmshShellSpacingNode First, GmshShellSpacingNode Second)> _outerPairs;
        private List<(GmshShellSpacingNode Node, double Target)> _targets;


        // Properties                                                                                                   
        public int FaceId { get { return _face != null ? _face.FaceId : _submap != null ? _submap.FaceId : _wallId; } }
        public TransfiniteFace Transfinite { get { return _face; } }
        public SubmapFace Submap { get { return _submap; } }
        public int[] EdgeIds { get { return _edgeIds; } }
        public bool IsSeed { get { return _submap != null || (_face != null && _edgeIds.Length > 2); } }
        /// <summary>
        /// Whether the patch pairs one edge of the source side of a wall with the edge across from it, the wall being
        /// paired edge by edge.
        /// </summary>
        public bool IsWallEdgePair { get { return _isWallEdgePair; } }
        /// <summary>
        /// Whether the nodes of a submapped face are paired on the outline of its walls (SubmapWallOutline).
        /// </summary>
        public bool IsOnWalls { get { return _isOnWalls; } }
        public List<(GmshShellSpacingNode First, GmshShellSpacingNode Second)> Pairs { get { return _pairs; } }
        /// <summary>
        /// How much more the pairs of the face ask for than those of a face of weight 1, where they cannot all agree.
        /// </summary>
        public double Weight { get; set; } = 1;
        /// <summary>
        /// The nodes with a coordinate to aim at where their pairs leave them free, null without any.
        /// </summary>
        public List<(GmshShellSpacingNode Node, double Target)> Targets { get { return _targets; } }


        // Constructors                                                                                                 
        public GmshShellSpacingPatch(TransfiniteFace face, int side)
        {
            _face = face;
            _side = side;
            _edgeIds = face.SideEdgeIds[side].Concat(face.SideEdgeIds[side + 2]).ToArray();
        }
        public GmshShellSpacingPatch(SubmapFace face)
        {
            _submap = face;
            _edgeIds = face.Loops.Where(loop => !loop.IsRound).SelectMany(loop => loop.EdgeIds).ToArray();
        }
        /// <summary>
        /// The source and the target side of a sweep wall, each an ordered chain of edges between its two vertices,
        /// the target side running back from the vertex across from the end of the source side, or one edge of each
        /// side of a wall paired edge by edge.
        /// </summary>
        public GmshShellSpacingPatch(int wallId, int[][] sideEdgeIds, int[][] sideVertexIds, bool isWallEdgePair)
        {
            _wallId = wallId;
            _isWallEdgePair = isWallEdgePair;
            _wallSideEdgeIds = sideEdgeIds;
            _wallSideVertexIds = sideVertexIds;
            _edgeIds = sideEdgeIds[0].Concat(sideEdgeIds[1]).ToArray();
        }
        /// <summary>
        /// The thin walls of a face that is meshed free, with their pairs.
        /// </summary>
        public GmshShellSpacingPatch(GmshThinWallFace face)
        {
            _wallId = face.SurfaceId;
            _edgeIds = face.EdgeIds;
            _pairs = face.Pairs;
        }


        // Methods                                                                                                      
        public bool Prepare(Dictionary<int, GmshShellSpacingEdge> edges, int samples, double shapeTolerance)
        {
            if (_submap != null)
            {
                _isOnWalls = !_leftWalls;
                _pairs = _outerPairs = GmshShellSubmapSpacing.GetPairs(_submap, edges, false, ref _isOnWalls, out _);
                return _pairs != null && _pairs.Count > 0;
            }
            if (_face != null)
            {
                _first = GmshShellSpacingSide.Create(_face, _side, edges);
                _second = GmshShellSpacingSide.Create(_face, _side + 2, edges);
            }
            else
            {
                _first = GmshShellSpacingSide.Create(_wallSideEdgeIds[0], _wallSideVertexIds[0][0],
                                                     _wallSideVertexIds[0][1], edges);
                _second = GmshShellSpacingSide.Create(_wallSideEdgeIds[1], _wallSideVertexIds[1][0],
                                                      _wallSideVertexIds[1][1], edges);
            }
            if (_first == null || _second == null || _first.NumOfNodes != _second.NumOfNodes) return false;
            //
            double[][] a = _first.GetShapePoints(samples);
            double[][] b = _second.GetShapePoints(samples);
            int lastSample = samples - 1;
            for (int i = 0; i < samples; i++)
            {
                for (int j = i + 1; j < samples; j++)
                {
                    double first = GmshPoleChart.GetDistance(a[i], a[j]) / _first.Length;
                    double second = GmshPoleChart.GetDistance(b[lastSample - i], b[lastSample - j]) / _second.Length;
                    if (Math.Abs(first - second) > shapeTolerance) return false;
                }
            }
            //
            _length = (_first.Length + _second.Length) / 2;
            int last = _first.NumOfNodes - 1;
            _pairs = new List<(GmshShellSpacingNode First, GmshShellSpacingNode Second)>(last - 1);
            for (int k = 1; k < last; k++)
                _pairs.Add((_first.GetNode(k, _length, false), _second.GetNode(last - k, _length, true)));
            return _pairs.Count > 0;
        }
        /// <summary>
        /// Places the round holes of a submapped face in the lattice of its nodes as they lie now and aims the
        /// lattice lines at them, and aims the lines that end on a hole without corners at the ring around it. False
        /// for a face without such a hole or one that finds no place.
        /// </summary>
        public bool PlaceRoundHoles(Dictionary<int, GmshShellSpacingEdge> edges)
        {
            if (_submap == null || !(_submap.Loops.Any(loop => loop.IsRound) ||
                                     _submap.Loops.Skip(1).Any(GmshSubmapMesher.IsSmoothLoop))) return false;
            bool onWalls = _isOnWalls;
            var pairs = GmshShellSubmapSpacing.GetPairs(_submap, edges, true, ref onWalls, out var targets);
            if (pairs == null || pairs.Count == 0) return false;
            _pairs = pairs;
            _targets = targets;
            return true;
        }
        /// <summary>
        /// Pairs the nodes of a submapped face on its closed outline from now on, instead of on that of its walls. False
        /// for a face that has no such pairs.
        /// </summary>
        public bool LeaveWalls(Dictionary<int, GmshShellSpacingEdge> edges)
        {
            _leftWalls = true;
            bool onWalls = false;
            _pairs = _outerPairs = GmshShellSubmapSpacing.GetPairs(_submap, edges, false, ref onWalls, out _);
            _targets = null;
            _isOnWalls = false;
            return _pairs != null && _pairs.Count > 0;
        }
        /// <summary>
        /// Leaves the nodes of a submapped face without the targets of its round holes again.
        /// </summary>
        public void ReleaseRoundHoles()
        {
            if (_outerPairs == null) return;
            _pairs = _outerPairs;
            _targets = null;
        }
        /// <summary>
        /// Whether the patch pairs two sides, whose nodes lie across from each other where the pairs have no mismatch.
        /// </summary>
        public bool HasSides { get { return _first != null && _second != null; } }
        public bool HasMismatch(double tolerance)
        {
            return _pairs.Any(pair => Math.Abs(pair.First.Coordinate - pair.Second.Coordinate) >
                                      _length * tolerance);
        }
        public void MarkSplitEdges(HashSet<GmshShellSpacingEdge> known)
        {
            _first?.MarkSplitEdges(known);
            _second?.MarkSplitEdges(known);
        }
        public void CopyKnownSpacing(HashSet<GmshShellSpacingEdge> known)
        {
            _first?.CopyKnownSpacing(_second, known);
            _second?.CopyKnownSpacing(_first, known);
        }
    }
}
