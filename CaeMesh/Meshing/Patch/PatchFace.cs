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
    /// A plane face split by straight cuts into patches (PatchPartition), as GmshPatchMesher meshes it. The loops run
    /// with the face on their left in its plane: the outer loop first, then the holes; vertex k of a loop starts its edge
    /// k, and the edges are numbered over all loops in that order. A point of the plane has the coordinates
    /// ToPlane gives in the frame, the second of them negated when the frame is mirrored.
    /// A cut runs between two points on the loops, each a vertex, by its index over all loops, or a point inside an edge
    /// at a share of the length of the edge from the vertex it starts at. A patch is a lattice of SubmapMapping or an
    /// annulus between its outer cycle and one hole; its pieces run with it on their left: parts of edges between two
    /// shares of their length, or cuts, forward from their start or reversed. A lattice gives every piece the direction
    /// of its first logical side, 0, 1, 2 and 3 for +i, +j, -i and -j, and the quarter turns it takes along the piece,
    /// where the piece splits into that many more logical sides of as many elements.
    /// A face split along a mirror line of its own names the image of every edge across that line, which runs
    /// against it. A curved face of one loop with four corners that stand out may name them as the corners of the
    /// transition strip it is laid as when its patches cannot be kept (GmshPatchMesher.LayStrip).
    /// </summary>
    [PmxType(2156)]
    public class PatchFace
    {
        // Variables
        [PmxKey(0)] private int _faceId;
        [PmxKey(1)] private int[][] _loopEdgeIds;
        [PmxKey(2)] private int[][] _loopVertexIds;
        [PmxKey(3)] private double[] _frame;
        [PmxKey(4)] private bool _mirrored;
        [PmxKey(5)] private int[] _cutStartVertices;
        [PmxKey(6)] private int[] _cutStartEdges;
        [PmxKey(7)] private double[] _cutStartShares;
        [PmxKey(8)] private int[] _cutEndVertices;
        [PmxKey(9)] private int[] _cutEndEdges;
        [PmxKey(10)] private double[] _cutEndShares;
        [PmxKey(11)] private bool[] _annuli;
        [PmxKey(12)] private int[][] _pieceKinds;
        [PmxKey(13)] private int[][] _pieceIds;
        [PmxKey(14)] private double[][] _pieceFromShares;
        [PmxKey(15)] private double[][] _pieceToShares;
        [PmxKey(16)] private int[][] _pieceDirections;
        [PmxKey(17)] private int[][] _pieceEdgeTurns;
        [PmxKey(18)] private int[][] _pieceCycles;
        [PmxKey(19)] private double[] _cutLengths;
        [PmxKey(21)] private int[] _edgeImages;
        [PmxKey(22)] private bool _charted;
        [PmxKey(23)] private double[] _cutTurnsDeg;
        [PmxKey(24)] private int[] _stripCorners;
        [NonSerialized] private bool _laidAsStrip;


        // Properties
        public int FaceId { get { return _faceId; } }
        public int[][] LoopEdgeIds { get { return _loopEdgeIds; } }
        public int[][] LoopVertexIds { get { return _loopVertexIds; } }
        /// <summary>
        /// The centre, the normal and the two axes of the plane of the face, three coordinates each.
        /// </summary>
        public double[] Frame { get { return _frame; } }
        public bool IsMirrored { get { return _mirrored; } }
        /// <summary>
        /// A curved face, whose plane is its chart (PatchChart), made again from the mesh gmsh lays on it; its frame is
        /// not used.
        /// </summary>
        public bool IsCharted { get { return _charted; } }
        /// <summary>
        /// The angle the normal of a curved face turns through along every cut, every turn added whichever way it goes,
        /// in degrees; null for a plane face.
        /// </summary>
        public double[] CutTurnsDeg { get { return _cutTurnsDeg; } }
        /// <summary>
        /// The vertices of the outer loop, in its order, that are the four corners of the transition strip; null when the
        /// face has none.
        /// </summary>
        public int[] StripCorners { get { return _stripCorners; } }
        /// <summary>
        /// Whether the face is laid as its transition strip instead of its patches.
        /// </summary>
        public bool IsLaidAsStrip { get { return _laidAsStrip; } set { _laidAsStrip = value; } }
        public int NumberOfCuts { get { return _cutStartVertices.Length; } }
        public int[] CutStartVertices { get { return _cutStartVertices; } }
        public int[] CutStartEdges { get { return _cutStartEdges; } }
        public double[] CutStartShares { get { return _cutStartShares; } }
        public int[] CutEndVertices { get { return _cutEndVertices; } }
        public int[] CutEndEdges { get { return _cutEndEdges; } }
        public double[] CutEndShares { get { return _cutEndShares; } }
        public double[] CutLengths { get { return _cutLengths; } }
        public int NumberOfPatches { get { return _annuli.Length; } }
        public bool[] Annuli { get { return _annuli; } }
        public int[][] PieceKinds { get { return _pieceKinds; } }
        /// <summary>
        /// The index of the edge over all loops of every part of an edge, and of the cut of every cut.
        /// </summary>
        public int[][] PieceIds { get { return _pieceIds; } }
        public double[][] PieceFromShares { get { return _pieceFromShares; } }
        public double[][] PieceToShares { get { return _pieceToShares; } }
        public int[][] PieceDirections { get { return _pieceDirections; } }
        public int[][] PieceEdgeTurns { get { return _pieceEdgeTurns; } }
        /// <summary>
        /// The cycle of every piece of an annulus: 0 for the outer one, 1 for the hole.
        /// </summary>
        public int[][] PieceCycles { get { return _pieceCycles; } }
        /// <summary>
        /// The index over all loops of the mirror image of every edge, of an edge the mirror line crosses its own;
        /// null when the face was not split along a mirror line.
        /// </summary>
        public int[] EdgeImages { get { return _edgeImages; } }


        // Constructors
        public PatchFace(int faceId, int[][] loopEdgeIds, int[][] loopVertexIds, double[] frame, bool mirrored,
                         int[] cutStartVertices, int[] cutStartEdges, double[] cutStartShares, int[] cutEndVertices,
                         int[] cutEndEdges, double[] cutEndShares, double[] cutLengths, bool[] annuli, int[][] pieceKinds, int[][] pieceIds,
                         double[][] pieceFromShares, double[][] pieceToShares, int[][] pieceDirections,
                         int[][] pieceEdgeTurns, int[][] pieceCycles, int[] edgeImages = null, bool charted = false,
                         double[] cutTurnsDeg = null, int[] stripCorners = null)
        {
            _faceId = faceId;
            _loopEdgeIds = loopEdgeIds;
            _loopVertexIds = loopVertexIds;
            _frame = frame;
            _mirrored = mirrored;
            _cutStartVertices = cutStartVertices;
            _cutStartEdges = cutStartEdges;
            _cutStartShares = cutStartShares;
            _cutEndVertices = cutEndVertices;
            _cutEndEdges = cutEndEdges;
            _cutEndShares = cutEndShares;
            _cutLengths = cutLengths;
            _annuli = annuli;
            _pieceKinds = pieceKinds;
            _pieceIds = pieceIds;
            _pieceFromShares = pieceFromShares;
            _pieceToShares = pieceToShares;
            _pieceDirections = pieceDirections;
            _pieceEdgeTurns = pieceEdgeTurns;
            _pieceCycles = pieceCycles;
            _edgeImages = edgeImages;
            _charted = charted;
            _cutTurnsDeg = cutTurnsDeg;
            _stripCorners = stripCorners;
        }


        // Methods
        /// <summary>
        /// The same face with other ids of its face and edges.
        /// </summary>
        public PatchFace WithIds(int faceId, Func<int, int> getEdgeId)
        {
            return new PatchFace(faceId, _loopEdgeIds.Select(loop => loop.Select(getEdgeId).ToArray()).ToArray(),
                                 _loopVertexIds, _frame, _mirrored, _cutStartVertices, _cutStartEdges,
                                 _cutStartShares, _cutEndVertices, _cutEndEdges, _cutEndShares, _cutLengths, _annuli, _pieceKinds,
                                 _pieceIds, _pieceFromShares, _pieceToShares, _pieceDirections, _pieceEdgeTurns,
                                 _pieceCycles, _edgeImages, _charted, _cutTurnsDeg,
                                 _stripCorners);
        }
        /// <summary>
        /// The same face with other ids of its face, edges and vertices.
        /// </summary>
        public PatchFace WithIds(int faceId, int[][] loopEdgeIds, int[][] loopVertexIds)
        {
            return new PatchFace(faceId, loopEdgeIds, loopVertexIds, _frame, _mirrored, _cutStartVertices,
                                 _cutStartEdges, _cutStartShares, _cutEndVertices, _cutEndEdges, _cutEndShares, _cutLengths, _annuli,
                                 _pieceKinds, _pieceIds, _pieceFromShares, _pieceToShares, _pieceDirections,
                                 _pieceEdgeTurns, _pieceCycles, _edgeImages, _charted, _cutTurnsDeg,
                                 _stripCorners);
        }
        /// <summary>
        /// The fewest elements a cut takes for the elements per full turn of the normal that the curvature of the surface
        /// asks for; one when it asks for none or the face is plane.
        /// </summary>
        public int GetCutMinimum(int cut, double elementsPerTurn)
        {
            if (_cutTurnsDeg == null || !(elementsPerTurn > 0)) return 1;
            return Math.Max(1, (int)Math.Ceiling(_cutTurnsDeg[cut] * elementsPerTurn / 360 - 1E-6));
        }
        /// <summary>
        /// Why the patches would put other than two elements at a point inside an edge, where the boundary is smooth: a
        /// lattice that turns along a part of an edge, or the patches meeting at the end of a cut on an edge with
        /// corners that do not add up to two elements; null when they do not. A lattice corner that turns by t quarters
        /// takes 2 - t elements. A loop of one closed edge, a round hole, has no vertex for the corners of a lattice
        /// along it, which therefore turns inside it.
        /// </summary>
        public string GetSmoothBoundaryCountReason(Func<int, int> getEdgeId)
        {
            HashSet<int> closedLoopEdges = new HashSet<int>();
            int first = 0;
            foreach (var loop in _loopEdgeIds)
            {
                if (loop.Length == 1) closedLoopEdges.Add(first);
                first += loop.Length;
            }
            int numOfCuts = NumberOfCuts;
            int[] startCounts = new int[numOfCuts];
            int[] endCounts = new int[numOfCuts];
            for (int p = 0; p < NumberOfPatches; p++)
            {
                if (_annuli[p]) continue;
                int m = _pieceKinds[p].Length;
                for (int i = 0; i < m; i++)
                {
                    int turn = _pieceEdgeTurns[p][i];
                    if (_pieceKinds[p][i] == PatchPiece.EdgePart && turn != 0 &&
                        !closedLoopEdges.Contains(_pieceIds[p][i]))
                        return "a lattice of its patches turns along Edge " + getEdgeId(_pieceIds[p][i]) + ", leaving " +
                               (2 - Math.Sign(turn)) + " elements at a point inside the edge";
                    int j = (i + 1) % m;
                    int junctionTurn = ((_pieceDirections[p][j] - _pieceDirections[p][i] - turn) % 4 + 4) % 4;
                    if (junctionTurn == 3) junctionTurn = -1;
                    int numOfElements = 2 - junctionTurn;
                    if (_pieceKinds[p][j] != PatchPiece.EdgePart)
                    {
                        int c = _pieceIds[p][j];
                        if (_pieceKinds[p][j] == PatchPiece.ForwardCut) startCounts[c] += numOfElements;
                        else endCounts[c] += numOfElements;
                    }
                    else if (_pieceKinds[p][i] != PatchPiece.EdgePart)
                    {
                        int c = _pieceIds[p][i];
                        if (_pieceKinds[p][i] == PatchPiece.ForwardCut) endCounts[c] += numOfElements;
                        else startCounts[c] += numOfElements;
                    }
                }
            }
            for (int c = 0; c < numOfCuts; c++)
            {
                if (_cutStartVertices[c] < 0 && startCounts[c] != 2)
                    return "its patches leave " + startCounts[c] + " elements where a cut meets Edge " +
                           getEdgeId(_cutStartEdges[c]);
                if (_cutEndVertices[c] < 0 && endCounts[c] != 2)
                    return "its patches leave " + endCounts[c] + " elements where a cut meets Edge " +
                           getEdgeId(_cutEndEdges[c]);
            }
            return null;
        }
        /// <summary>
        /// The point in the plane of the face.
        /// </summary>
        public double[] ToPlane(double[] point)
        {
            double[] r = new double[] { point[0] - _frame[0], point[1] - _frame[1], point[2] - _frame[2] };
            double u = r[0] * _frame[6] + r[1] * _frame[7] + r[2] * _frame[8];
            double v = r[0] * _frame[9] + r[1] * _frame[10] + r[2] * _frame[11];
            return new double[] { u, _mirrored ? -v : v };
        }
        /// <summary>
        /// The point in space of the point in the plane of the face.
        /// </summary>
        public double[] FromPlane(double[] uv)
        {
            double v = _mirrored ? -uv[1] : uv[1];
            return new double[] { _frame[0] + uv[0] * _frame[6] + v * _frame[9],
                                  _frame[1] + uv[0] * _frame[7] + v * _frame[10],
                                  _frame[2] + uv[0] * _frame[8] + v * _frame[11] };
        }
    }
}
