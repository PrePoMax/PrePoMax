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
    /// length of a cut over the element size, the share of a piece. On a face split along its mirror line the mirror
    /// rows ask the part of an edge and the cut for the count of their images, which an edge the line crosses can
    /// give with an even count only; they are kept apart from the rows, since the mesh can do without them.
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
        private readonly HashSet<int[]> _annulusSides = new HashSet<int[]>();
        private readonly List<int[][]> _mirrorRows;
        private readonly int _lastVirtualId;
        internal int[][] FanIds { get; private set; }
        internal HashSet<int> ReversedFans { get; } = new HashSet<int>();
        internal Dictionary<int, int> StripMinimums { get; } = new Dictionary<int, int>();
        internal HashSet<int> RimSpokes { get; } = new HashSet<int>();
        private const double ShareTolerance = 1E-9;
        private const double MirrorShareTolerance = 5E-3;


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
        internal bool IsAnnulus(int[] side) { return _annulusSides.Contains(side); }
        /// <summary>
        /// The rows of a mirrored face: each a variable and its image, whose counts are equal on a mirrored mesh.
        /// </summary>
        public List<int[][]> MirrorRows { get { return _mirrorRows; } }
        public int LastVirtualId { get { return _lastVirtualId; } }


        // Constructors
        public PatchCountLayout(PatchFace face, Func<int, int> getEdgeId, Func<int, int> getEdgeCount,
                                double[] cutLengths, double size, int firstVirtualId)
            : this(face, getEdgeId, getEdgeCount, cutLengths, size, firstVirtualId, false)
        {
        }
        internal PatchCountLayout(PatchFace face, Func<int, int> getEdgeId, Func<int, int> getEdgeCount,
                                  double[] cutLengths, double size, int firstVirtualId, bool fixedBoundary,
                                  Func<int, double> getLength = null)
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
            // A pair of bores in a tapered web may have room for just one row next to each boundary.
            double gapLimit = face.HasNarrowWeb ? 0.63 * face.ScallopBoreDiameter : 0;
            // The rows of every patch
            _pieceIds = new int[face.NumberOfPatches][];
            FanIds = new int[face.NumberOfPatches][];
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
                if (face.HasWindow && getLength != null && m == 4 && face.PieceDirections[p].Max() == 3)
                {
                    // A sweep between two slot flanks joins a fan at either end. Each fan needs
                    // two rows on each rim. Aim for a longitudinal pitch at most twice that width.
                    int side = face.PieceKinds[p][0] == PatchPiece.EdgePart ? 0 : 1;
                    int opposite = side + 2;
                    if (face.PieceKinds[p][side] == PatchPiece.EdgePart && face.PieceKinds[p][opposite] == PatchPiece.EdgePart &&
                        face.PieceKinds[p][1 - side] != PatchPiece.EdgePart && face.PieceKinds[p][3 - side] != PatchPiece.EdgePart)
                    {
                        int[] ids = face.PieceIds[p];
                        double width = (cutLengths[ids[1 - side]] + cutLengths[ids[3 - side]]) / 2;
                        if (width > 0 && width <= 2 * size && Math.Min(ids[side], ids[opposite]) >= face.LoopEdgeIds[0].Length &&
                            _segmentIds[ids[side]].Length >= 3 && _segmentIds[ids[opposite]].Length >= 3)
                        {
                            double length = 0;
                            foreach (int i in new int[] { side, opposite })
                                length += getLength(ids[i]) * (face.PieceToShares[p][i] - face.PieceFromShares[p][i]) / 2;
                            int minimum = (int)Math.Ceiling(2 * length / width);
                            if (minimum > 1 && minimum <= 4 * Math.Max(1, length / size))
                            {
                                StripMinimums[_pieceIds[p][side]] = minimum;
                                StripMinimums[_pieceIds[p][opposite]] = minimum;
                            }
                        }
                    }
                }
                // Match the longitudinal pitch to the width of the sweep even across a CAD split.
                if (face.HasThinWeb && getLength != null && face.PieceDirections[p].Max() == 3)
                {
                    int[] cuts = Enumerable.Range(0, m).Where(index => face.PieceKinds[p][index] != PatchPiece.EdgePart)
                                                      .Select(index => face.PieceIds[p][index]).ToArray();
                    // A radial strip can flare sharply from its throat to the tip of a slot.
                    // Start grading when the narrow end needs it, even if the other end is wider.
                    bool narrow = cuts.Length == 2 && (face.RadialSweeps ?
                                  Math.Min(face.CutLengths[cuts[0]], face.CutLengths[cuts[1]]) :
                                  Math.Max(face.CutLengths[cuts[0]], face.CutLengths[cuts[1]])) < gapLimit * 0.21;
                    if (narrow)
                    {
                        double width = (face.CutLengths[cuts[0]] + face.CutLengths[cuts[1]]) / 2;
                        for (int j = 0; j < m; j++)
                        {
                            if (face.PieceKinds[p][j] != PatchPiece.EdgePart) continue;
                            double span = getLength(face.PieceIds[p][j]) * (face.PieceToShares[p][j] - face.PieceFromShares[p][j]);
                            double factor = face.RadialSweeps ? 1.38 : 1.04;
                            int divisions = Math.Min(9, Math.Max(1, (int)Math.Ceiling(factor * span / width)));
                            if (divisions > 1) StripMinimums[_pieceIds[p][j]] = divisions;
                        }
                    }
                }
                // On either shoulder, grow intervals geometrically into the adjoining fan.
                if (face.HasThinWeb && getLength != null && face.PieceDirections[p].Max() > 3)
                {
                    for (int j = 0; j < m; j++)
                    {
                        if (face.PieceKinds[p][j] != PatchPiece.EdgePart) continue;
                        int e = face.PieceIds[p][j];
                        double span = getLength(e) * (face.PieceToShares[p][j] - face.PieceFromShares[p][j]);
                        double width = double.MaxValue;
                        foreach (int k in new int[] { (j + m - 1) % m, (j + 1) % m })
                            if (face.PieceKinds[p][k] != PatchPiece.EdgePart)
                                width = Math.Min(width, face.CutLengths[face.PieceIds[p][k]]);
                        if (!(width > 0 && width < 0.22 * gapLimit)) continue;
                        int target = (int)Math.Ceiling(Math.Log(1 + span * 1.15 / width) / Math.Log(1.7));
                        if (target > 1) StripMinimums[_pieceIds[p][j]] = target;
                    }
                }
                if (face.Annuli[p])
                {
                    int[] outer = Enumerable.Range(0, m).Where(i => face.PieceCycles[p][i] == 0)
                                            .Select(i => _pieceIds[p][i]).ToArray();
                    int[] hole = Enumerable.Range(0, m).Where(i => face.PieceCycles[p][i] == 1)
                                           .Select(i => _pieceIds[p][i]).ToArray();
                    _annulusSides.Add(outer);
                    _rows.Add(new int[][] { outer, hole });
                    continue;
                }
                int sides = face.PieceDirections[p].Max() + 1;
                if (sides == 4 && face.HasSmoothOpenings && TryTransition(face, p, getEdgeCount, ref nextId)) continue;
                if (sides > 4 || face.IsThreeSidedFan(p))
                {
                    // In a corner block the two boundary runs match the neighbouring spokes.
                    // A long six-sided gap has a strip between two fans, shared by sides 0 and 3.
                    int[][] runs = new int[sides][];
                    int[] lengths = new int[sides];
                    int[] fan = new int[sides == 8 ? 10 : sides == 6 ? 7 : sides];
                    FanIds[p] = fan;
                    for (int i = 0; i < sides; i++)
                    {
                        runs[i] = Enumerable.Range(0, m).Where(k => face.PieceDirections[p][k] == i)
                                            .Select(k => _pieceIds[p][k]).ToArray();
                        lengths[i] = runs[i].Sum(id => GetTarget(id, getEdgeCount));
                        fan[i] = nextId--;
                        if (Enumerable.Range(0, m).Any(k => face.PieceDirections[p][k] == i &&
                                                           face.PieceKinds[p][k] == PatchPiece.EdgePart))
                            RimSpokes.Add(fan[i]);
                    }
                    if (sides == 8)
                    {
                        for (int i = 0; i < 4; i += 2)
                        {
                            int strip = nextId--;
                            fan[8 + i / 2] = strip;
                            _targets[strip] = Math.Max(1, Math.Min(lengths[i], lengths[i + 4]) -
                                                        (lengths[i + 1] + lengths[i + 5]) / 2);
                            lengths[i] -= _targets[strip];
                            lengths[i + 4] -= _targets[strip];
                        }
                    }
                    if (sides == 6)
                    {
                        fan[6] = nextId--;
                        int span = Math.Max(1, Math.Min(lengths[0], lengths[3]) - (lengths[1] + lengths[5]) / 3);
                        if (face.HasWindow)
                        {
                            // Account for both ends. The global solve can still grow the boundary.
                            // Reserve more room for the fans only when no trim bands remain to be added.
                            int ends = lengths[1] + lengths[5] + lengths[2] + lengths[4];
                            int allowance = fixedBoundary ? (ends + 1) / 4 : ends / 6;
                            span = Math.Max(1, Math.Min(lengths[0], lengths[3]) - allowance);
                        }
                        _targets[fan[6]] = span;
                        lengths[0] -= span;
                        lengths[3] -= span;
                    }
                    for (int i = 0; i < sides; i++)
                    {
                        int prev = (i + sides - 1) % sides, next = (i + 1) % sides;
                        if (gapLimit > 0 && RimSpokes.Contains(fan[i]))
                        {
                            for (int j = 0; j < m; j++)
                            {
                                int d = face.PieceDirections[p][j];
                                if (d != prev && d != next || face.PieceKinds[p][j] == PatchPiece.EdgePart) continue;
                                int cut = face.PieceIds[p][j];
                                // A strip with four required intervals can carry two on each flank.
                                // Retain both spokes instead of moving a junction into its first row.
                                if (face.RadialSweeps && face.GetCutMinimum(cut, 0) >= 4) continue;
                                if (face.CutLengths[cut] < gapLimit) RimSpokes.Remove(fan[i]);
                            }
                        }
                        _targets[fan[i]] = Math.Max(1, (lengths[prev] + lengths[next] + 2) / 4);
                        int strip = sides == 8 && i % 2 == 0 ? 8 + (i % 4) / 2 : sides == 6 && i % 3 == 0 ? 6 : -1;
                        int[] other = strip >= 0 ? new int[] { fan[prev], fan[strip], fan[next] } :
                                                   new int[] { fan[prev], fan[next] };
                        _rows.Add(new int[][] { runs[i], other });
                    }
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
            _mirrorRows = new List<int[][]>();
            if (face.EdgeImages != null) AddMirrorRows(face);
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
        /// <summary>
        /// The mirror rows: the part of an edge between two shares and the part of its image between the shares
        /// counted from its other end, and a cut and the cut between the images of its ends.
        /// </summary>
        private void AddMirrorRows(PatchFace face)
        {
            int[] images = face.EdgeImages;
            int numOfEdges = images.Length;
            int[] nextEdges = new int[numOfEdges];
            int first = 0;
            foreach (var loop in face.LoopEdgeIds)
            {
                for (int k = 0; k < loop.Length; k++) nextEdges[first + k] = first + (k + 1) % loop.Length;
                first += loop.Length;
            }
            for (int e = 0; e < numOfEdges; e++)
            {
                int image = images[e];
                for (int j = 0; j < _segmentIds[e].Length; j++)
                {
                    int imageIndex = GetMirrorSplitIndex(image, 1 - _splits[e][j + 1]);
                    if (imageIndex < 0 || imageIndex >= _segmentIds[image].Length ||
                        Math.Abs(_splits[image][imageIndex + 1] - (1 - _splits[e][j])) > MirrorShareTolerance) continue;
                    int id = _segmentIds[e][j];
                    int imageId = _segmentIds[image][imageIndex];
                    if (id == imageId || !_targets.ContainsKey(id) || !_targets.ContainsKey(imageId)) continue;
                    if (image > e || (image == e && imageIndex > j))
                        _mirrorRows.Add(new int[][] { new int[] { id }, new int[] { imageId } });
                }
            }
            int numOfCuts = face.NumberOfCuts;
            for (int c = 0; c < numOfCuts; c++)
            {
                int startVertex = face.CutStartVertices[c] < 0 ? -1 : nextEdges[images[face.CutStartVertices[c]]];
                int startEdge = face.CutStartVertices[c] < 0 ? images[face.CutStartEdges[c]] : -1;
                int endVertex = face.CutEndVertices[c] < 0 ? -1 : nextEdges[images[face.CutEndVertices[c]]];
                int endEdge = face.CutEndVertices[c] < 0 ? images[face.CutEndEdges[c]] : -1;
                double startShare = 1 - face.CutStartShares[c];
                double endShare = 1 - face.CutEndShares[c];
                for (int i = c + 1; i < numOfCuts; i++)
                {
                    bool forward = IsCutEnd(face.CutStartVertices[i], face.CutStartEdges[i], face.CutStartShares[i],
                                            startVertex, startEdge, startShare) &&
                                   IsCutEnd(face.CutEndVertices[i], face.CutEndEdges[i], face.CutEndShares[i], endVertex,
                                            endEdge, endShare);
                    bool reversed = IsCutEnd(face.CutStartVertices[i], face.CutStartEdges[i], face.CutStartShares[i],
                                             endVertex, endEdge, endShare) &&
                                    IsCutEnd(face.CutEndVertices[i], face.CutEndEdges[i], face.CutEndShares[i],
                                             startVertex, startEdge, startShare);
                    if (!forward && !reversed) continue;
                    _mirrorRows.Add(new int[][] { new int[] { _cutIds[c] }, new int[] { _cutIds[i] } });
                    break;
                }
            }
        }
        private int GetMirrorSplitIndex(int edge, double share)
        {
            double[] splits = _splits[edge];
            for (int j = 0; j < splits.Length; j++)
            {
                if (Math.Abs(splits[j] - share) < MirrorShareTolerance) return j;
            }
            return -1;
        }
        private static bool IsCutEnd(int vertex, int edge, double share, int otherVertex, int otherEdge,
                                     double otherShare)
        {
            if (vertex >= 0 || otherVertex >= 0) return vertex == otherVertex;
            return edge == otherEdge && Math.Abs(share - otherShare) < MirrorShareTolerance;
        }
        // In a flared sweep, matching the short and long cuts pinches the wall rows. Divide the sector
        // into a pentagon next to the bore and a triangle at the remote corner. Their 5- and 3-way
        // centres change the number of rows without introducing a hanging node or a boundary defect.
        private bool TryTransition(PatchFace face, int p, Func<int, int> getEdgeCount, ref int nextId)
        {
            int[][] runs = new int[4][];
            int[] lengths = new int[4];
            double[] span = new double[4];
            for (int i = 0; i < 4; i++)
            {
                int[] ids = Enumerable.Range(0, _pieceIds[p].Length).Where(k => face.PieceDirections[p][k] == i).ToArray();
                if (ids.Length == 0) return false;
                if (i % 2 != 0)
                {
                    if (ids.Length != 1 || face.PieceKinds[p][ids[0]] == PatchPiece.EdgePart) return false;
                    span[i] = face.CutLengths[face.PieceIds[p][ids[0]]];
                }
                else
                {
                    int outerCount = face.LoopEdgeIds[0].Length;
                    if (ids.Any(k => face.PieceKinds[p][k] != PatchPiece.EdgePart ||
                                     (face.PieceIds[p][k] < outerCount) != (i == 0))) return false;
                }
                runs[i] = ids.Select(k => _pieceIds[p][k]).ToArray();
                lengths[i] = runs[i].Sum(id => GetTarget(id, getEdgeCount));
            }
            int a = span[1] > span[3] ? 1 : 3, b = 4 - a;
            if (span[a] < 2 * span[b] || !(span[b] > 0)) return false;
            if (a == 3) ReversedFans.Add(p);
            // Spokes 0..4 face the outer wall, seam, long cut, bore and short cut. Spokes
            // 5..7 face the remaining wall, the rest of the long cut and the same seam.
            int[] f = new int[8];
            FanIds[p] = f;
            for (int i = 0; i < 8; i++) f[i] = nextId--;
            foreach (int i in new int[] { 0, 3, 5 }) RimSpokes.Add(f[i]);
            int h = Math.Max(2, (lengths[b] + 1) / 2);
            int halfBore = Math.Max(1, (lengths[2] + 1) / 2);
            int t = Math.Max(1, (lengths[0] + lengths[a] + 3) / 6);
            _targets[f[0]] = _targets[f[3]] = h;
            _targets[f[2]] = _targets[f[4]] = halfBore;
            _targets[f[5]] = Math.Max(2, h + (lengths[a] - lengths[b] - lengths[0] + lengths[2]) / 2);
            _targets[f[6]] = Math.Max(1, h + halfBore - _targets[f[5]]);
            _targets[f[7]] = t;
            _targets[f[1]] = Math.Max(1, lengths[a] - _targets[f[5]] - t - h);
            _rows.Add(new int[][] { runs[0], new int[] { f[4], f[1], f[7], f[6] } });
            _rows.Add(new int[][] { runs[a], new int[] { f[5], f[7], f[1], f[3] } });
            _rows.Add(new int[][] { runs[2], new int[] { f[2], f[4] } });
            _rows.Add(new int[][] { runs[b], new int[] { f[3], f[0] } });
            _rows.Add(new int[][] { new int[] { f[0], f[2] }, new int[] { f[5], f[6] } });
            return true;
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
