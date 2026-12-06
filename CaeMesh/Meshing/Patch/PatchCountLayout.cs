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
    /// The numbers of elements of a face split into patches as count variables and rows of equal sums: an edge no cut
    /// splits is its own variable, an edge split by cuts has a variable for every part between two of them, adding up
    /// to the edge; a cut is a variable, and so is every logical side a piece of a lattice splits into where the
    /// lattice turns along it, the sides of a piece equal and adding up to the piece. The sides of a lattice that run
    /// one way add up to those that run back; the outer cycle of an annulus adds up to its hole. The variables that are no
    /// edges get ids counting down from the first virtual id, and targets: the share of the count of their edge, the
    /// length of a cut over the element size, the share of a piece.
    /// </summary>
    public class PatchCountLayout
    {
        // Variables
        private readonly double[][] _splits;
        private readonly int[][] _segmentIds;
        private readonly int[] _cutIds;
        private readonly int[][] _pieceIds;
        private readonly List<int[]>[] _sideIds;
        private readonly List<int>[] _sideDirections;
        private readonly Dictionary<int, int> _targets;
        private readonly List<int[][]> _rows;
        private readonly int _lastVirtualId;
        private const double ShareTolerance = 1E-9;


        // Properties
        /// <summary>
        /// The shares of its length at which every edge, by its index over all loops, is split, 0 and 1 included.
        /// </summary>
        public double[][] Splits { get { return _splits; } }
        public int[][] SegmentIds { get { return _segmentIds; } }
        public int[] CutIds { get { return _cutIds; } }
        public int[][] PieceIds { get { return _pieceIds; } }
        /// <summary>
        /// The logical sides of every lattice: the index of the piece, which of its sides it is, and its variable.
        /// </summary>
        public List<int[]>[] SideIds { get { return _sideIds; } }
        public List<int>[] SideDirections { get { return _sideDirections; } }
        public Dictionary<int, int> Targets { get { return _targets; } }
        /// <summary>
        /// The rows: each two lists of variables whose sums are equal.
        /// </summary>
        public List<int[][]> Rows { get { return _rows; } }
        public int LastVirtualId { get { return _lastVirtualId; } }


        // Constructors
        public PatchCountLayout(PatchFace face, Func<int, int> getEdgeId, Func<int, int> getEdgeCount,
                                double[] cutLengths, double size, int firstVirtualId)
        {
            int numOfEdges = face.LoopEdgeIds.Sum(loop => loop.Length);
            int nextId = firstVirtualId;
            _targets = new Dictionary<int, int>();
            _rows = new List<int[][]>();
            // The shares at which the cuts split every edge
            List<double>[] splits = new List<double>[numOfEdges];
            for (int e = 0; e < numOfEdges; e++) splits[e] = new List<double> { 0, 1 };
            for (int p = 0; p < face.NumberOfPatches; p++)
            {
                for (int i = 0; i < face.PieceKinds[p].Length; i++)
                {
                    if (face.PieceKinds[p][i] != PatchPiece.EdgePart) continue;
                    AddShare(splits[face.PieceIds[p][i]], face.PieceFromShares[p][i]);
                    AddShare(splits[face.PieceIds[p][i]], face.PieceToShares[p][i]);
                }
            }
            _splits = new double[numOfEdges][];
            _segmentIds = new int[numOfEdges][];
            for (int e = 0; e < numOfEdges; e++)
            {
                splits[e].Sort();
                _splits[e] = splits[e].ToArray();
                int edgeId = getEdgeId(e);
                int numOfSegments = _splits[e].Length - 1;
                _segmentIds[e] = new int[numOfSegments];
                if (numOfSegments == 1)
                {
                    _segmentIds[e][0] = edgeId;
                    continue;
                }
                int count = getEdgeCount(edgeId);
                for (int j = 0; j < numOfSegments; j++)
                {
                    int id = nextId--;
                    _targets[id] = Math.Max(1, (int)Math.Round(count * (_splits[e][j + 1] - _splits[e][j])));
                    _segmentIds[e][j] = id;
                }
                _rows.Add(new int[][] { _segmentIds[e], new int[] { edgeId } });
            }
            int numOfCuts = face.NumberOfCuts;
            _cutIds = new int[numOfCuts];
            for (int c = 0; c < numOfCuts; c++)
            {
                int id = nextId--;
                _targets[id] = Math.Max(1, (int)Math.Round(cutLengths[c] / size));
                _cutIds[c] = id;
            }
            // The rows of every patch
            _pieceIds = new int[face.NumberOfPatches][];
            _sideIds = new List<int[]>[face.NumberOfPatches];
            _sideDirections = new List<int>[face.NumberOfPatches];
            for (int p = 0; p < face.NumberOfPatches; p++)
            {
                int m = face.PieceKinds[p].Length;
                _pieceIds[p] = new int[m];
                for (int i = 0; i < m; i++)
                {
                    if (face.PieceKinds[p][i] != PatchPiece.EdgePart)
                    {
                        _pieceIds[p][i] = _cutIds[face.PieceIds[p][i]];
                        continue;
                    }
                    int e = face.PieceIds[p][i];
                    int j = GetSplitIndex(e, face.PieceFromShares[p][i]);
                    if (j < 0 || j >= _segmentIds[e].Length || Math.Abs(_splits[e][j + 1] - face.PieceToShares[p][i]) >
                        ShareTolerance)
                        throw new ArgumentException("A piece of Patch " + p + " is no part of an edge between two cuts.");
                    _pieceIds[p][i] = _segmentIds[e][j];
                }
                if (face.Annuli[p])
                {
                    int[] outer = Enumerable.Range(0, m).Where(i => face.PieceCycles[p][i] == 0)
                                            .Select(i => _pieceIds[p][i]).ToArray();
                    int[] hole = Enumerable.Range(0, m).Where(i => face.PieceCycles[p][i] == 1)
                                           .Select(i => _pieceIds[p][i]).ToArray();
                    _rows.Add(new int[][] { outer, hole });
                    continue;
                }
                _sideIds[p] = new List<int[]>();
                _sideDirections[p] = new List<int>();
                List<int>[] byDirection = new List<int>[] { new List<int>(), new List<int>(), new List<int>(),
                                                            new List<int>() };
                for (int i = 0; i < m; i++)
                {
                    int turn = face.PieceEdgeTurns[p][i];
                    int numOfParts = Math.Abs(turn) + 1;
                    int[] parts = new int[numOfParts];
                    if (numOfParts == 1) parts[0] = _pieceIds[p][i];
                    else
                    {
                        int pieceTarget = GetTarget(_pieceIds[p][i], getEdgeCount);
                        for (int q = 0; q < numOfParts; q++)
                        {
                            int id = nextId--;
                            _targets[id] = Math.Max(1, (int)Math.Round((double)pieceTarget / numOfParts));
                            parts[q] = id;
                            if (q > 0) _rows.Add(new int[][] { new int[] { parts[0] }, new int[] { id } });
                        }
                        _rows.Add(new int[][] { parts, new int[] { _pieceIds[p][i] } });
                    }
                    for (int q = 0; q < numOfParts; q++)
                    {
                        int direction = ((face.PieceDirections[p][i] + Math.Sign(turn) * q) % 4 + 4) % 4;
                        _sideIds[p].Add(new int[] { i, q, parts[q] });
                        _sideDirections[p].Add(direction);
                        byDirection[direction].Add(parts[q]);
                    }
                }
                for (int d = 0; d < 2; d++) _rows.Add(new int[][] { byDirection[d].ToArray(), byDirection[d + 2].ToArray() });
            }
            _lastVirtualId = nextId + 1;
        }


        // Methods
        public int GetSplitIndex(int edge, double share)
        {
            double[] splits = _splits[edge];
            for (int j = 0; j < splits.Length; j++)
            {
                if (Math.Abs(splits[j] - share) < ShareTolerance) return j;
            }
            return -1;
        }
        private int GetTarget(int id, Func<int, int> getEdgeCount)
        {
            int target;
            return _targets.TryGetValue(id, out target) ? target : getEdgeCount(id);
        }
        private static void AddShare(List<double> shares, double share)
        {
            if (!shares.Any(other => Math.Abs(other - share) < ShareTolerance)) shares.Add(share);
        }
    }
}
