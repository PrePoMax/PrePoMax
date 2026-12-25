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
    /// <summary>
    /// The way a plane surface with holes repeats itself: turned about its centre or mirrored across two perpendicular lines
    /// through it. It is found from the shape of its loops alone, whatever way they are split into edges. Part of the repeats is
    /// used to cut the surface into equal parts (GmshSectorMesher): the turns by one part of a full circle when the centre lies in
    /// a hole, as for a ring with holes, so that no more than two parts meet, and otherwise the two mirror lines. A surface with a
    /// single mirror line is left to the mirror planes of the part. The nodes of the edges have to repeat as well. That takes the
    /// same number of elements on a stretch of a loop and on its images and a node wherever a repeat puts a vertex or a mirror
    /// line crosses the loop (FindCountRows).
    /// </summary>
    internal class GmshFaceSymmetry
    {
        // Variables                                                                                                    
        private const int MaxNumOfEdges = 400;
        private const int NumOfCurveParts = 96;
        private const int NumOfLoopSamples = 24;
        private const int MaxNumOfSteps = 48;
        private const int MinNumOfTurns = 3;
        private const double ShapeTolerance = 1E-3;
        private const double AngleTolerance = 1E-3;
        private const double StepTolerance = 0.04;
        private const double MaxVertexMissShare = 0.1;
        private const double MinCountShare = 0.75;
        private const double MaxCountRatio = 2;
        private const double MinMeanWidth = 2;
        private const double MaxUnlikeShare = 0.5;
        private readonly int _surfaceId;
        private readonly double[] _origin;
        private readonly double[] _first;
        private readonly double[] _second;
        private readonly double _tolerance;
        private readonly double _vertexTolerance;
        private readonly List<GmshFaceLoop> _loops;
        private List<GmshFaceRepeat> _repeats;
        private bool _isTurned;
        private readonly List<int[][]> _equalSides = new List<int[][]>();
        private readonly List<Tuple<int[], int>> _multipleSides = new List<Tuple<int[], int>>();
        // The edges of every stretch without steps under every repeat, with whether they run the other way
        private readonly List<(int EdgeId, bool IsReversed)[]> _edgeImages = new List<(int, bool)[]>();
        // The edges of every stretch divided into steps, with the number of steps of each
        private readonly List<(int EdgeId, int NumOfSteps)[]> _dividedStretches = new List<(int, int)[]>();


        // Properties                                                                                                   
        public int SurfaceId { get { return _surfaceId; } }
        public IEnumerable<int> EdgeIds { get { return _loops.SelectMany(loop => loop.EdgeIds); } }
        /// <summary>The surface is cut into parts turned about its centre, and not along mirror lines.</summary>
        public bool IsTurned { get { return _isTurned; } }
        public int NumberOfParts { get { return _repeats.Count; } }
        public bool IsRingOfHoles
        {
            get { return _isTurned && _loops.Count(loop => GetLength(loop.Centre) > 2 * _tolerance) == _repeats.Count; }
        }
        /// <summary>The repeats the parts are copied by, the first of them leaving the part in place.</summary>
        public IReadOnlyList<GmshFaceRepeat> Repeats { get { return _repeats; } }


        // Constructors                                                                                                 
        private GmshFaceSymmetry(int surfaceId, double[] origin, double[] first, double[] second, List<GmshFaceLoop> loops)
        {
            _surfaceId = surfaceId;
            _origin = origin;
            _first = first;
            _second = second;
            _loops = loops;
            _tolerance = ShapeTolerance * loops.Max(loop => loop.Points.Max(GetLength));
            _vertexTolerance = Math.Min(2 * _tolerance, MaxVertexMissShare * loops.Min(loop =>
                Enumerable.Range(0, loop.EdgeIds.Length).Min(loop.GetEdgeLength)));
        }


        // Methods                                                                                                      
        /// <summary>
        /// The symmetry of the surface the parts of it are cut by, null without one.
        /// </summary>
        public static GmshFaceSymmetry Find(int surfaceId)
        {
            if (!GmshQuadSurface.IsPlane(surfaceId)) return null;
            Gmsh.Model.GetAdjacencies(2, surfaceId, out _, out int[] edgeIds);
            edgeIds = edgeIds.Select(Math.Abs).ToArray();
            if (edgeIds.Length == 0 || edgeIds.Length > MaxNumOfEdges || edgeIds.Distinct().Count() != edgeIds.Length) return null;
            Gmsh.Model.OCC.GetCenterOfMass(2, surfaceId, out double x, out double y, out double z);
            Gmsh.Model.GetParametrizationBounds(2, surfaceId, out double[] min, out double[] max);
            Gmsh.Model.GetNormal(surfaceId, new[] { 0.5 * (min[0] + max[0]), 0.5 * (min[1] + max[1]) }, out double[] normal);
            if (normal.Length != 3) return null;
            double[] origin = { x, y, z };
            int axis = Enumerable.Range(0, 3).OrderBy(c => Math.Abs(normal[c])).First();
            double[] first = GetCross(normal, Enumerable.Range(0, 3).Select(c => c == axis ? 1.0 : 0.0).ToArray());
            double length = Math.Sqrt(first.Sum(value => value * value));
            first = first.Select(value => value / length).ToArray();
            double[] second = GetCross(normal, first);
            List<GmshFaceLoop> loops = GetLoops(edgeIds, point => GetFramePoint(origin, first, second, point));
            if (loops == null || loops.Count < 2) return null;
            GmshFaceSymmetry symmetry = new GmshFaceSymmetry(surfaceId, origin, first, second, loops);
            return symmetry.FindRepeats() && symmetry.FindCountRows() ? symmetry : null;
        }
        public double[] GetFramePoint(double[] point)
        {
            return GetFramePoint(_origin, _first, _second, point);
        }
        public double[] GetSpacePoint(double[] point)
        {
            return Enumerable.Range(0, 3).Select(c => _origin[c] + point[0] * _first[c] + point[1] * _second[c]).ToArray();
        }
        /// <summary>
        /// Asks for numbers of elements that let the nodes of the edges repeat, at the preferred tier.
        /// </summary>
        public void AddCountRows(MirrorCountRows rows)
        {
            rows.EqualSides.AddRange(_equalSides);
            rows.MultipleSides.AddRange(_multipleSides);
        }
        /// <summary>
        /// The least numbers of elements of the edges divided into steps, which would otherwise be taken far below the numbers
        /// the mesh size asks for to reach a multiple.
        /// </summary>
        public Dictionary<int, int> GetLeastCounts(Func<int, int> getCount)
        {
            Dictionary<int, int> leastCounts = new Dictionary<int, int>();
            foreach (var stretch in _dividedStretches)
            {
                double share = (double)stretch.Sum(entry => getCount(entry.EdgeId)) / stretch.Sum(entry => entry.NumOfSteps);
                int times = Math.Max(1, (int)Math.Ceiling(MinCountShare * share - 1E-6));
                foreach (var entry in stretch) leastCounts[entry.EdgeId] = times * entry.NumOfSteps;
            }
            return leastCounts;
        }
        /// <summary>
        /// Whether the numbers of elements the mesh size asks for can be made to repeat: not when the surface is less than
        /// MinMeanWidth elements wide, when equal stretches ask for unlike numbers, as with one hole refined, when the steps ask for
        /// many more elements, or when an edge whose number is fixed cannot carry its steps.
        /// </summary>
        public bool FitsCounts(Func<int, int> getCount, Func<int, bool> isFixed)
        {
            double length = _loops.Sum(loop => loop.Length);
            double width = 2 * (2 * _loops.Max(loop => loop.Area) - _loops.Sum(loop => loop.Area)) / length;
            return width * EdgeIds.Sum(getCount) >= MinMeanWidth * length && _equalSides.All(AreAlike) &&
                   _dividedStretches.All(stretch =>
                       stretch.Sum(entry => entry.NumOfSteps) <= MaxCountRatio * stretch.Sum(entry => getCount(entry.EdgeId)) &&
                       stretch.All(entry => !isFixed(entry.EdgeId) || getCount(entry.EdgeId) % entry.NumOfSteps == 0));
            //
            bool AreAlike(int[][] sides)
            {
                int first = sides[0].Sum(getCount);
                int second = sides[1].Sum(getCount);
                // Every edge is rounded to whole elements on its own
                return Math.Abs(first - second) <= MaxUnlikeShare * Math.Min(first, second) +
                                                   0.5 * (sides[0].Length + sides[1].Length);
            }
        }
        /// <summary>
        /// Moves the nodes along the edges to where they repeat: those of an edge to the mean of the places its images have, those
        /// of a stretch divided into steps evenly. The edges have to carry the numbers of elements the rows ask for.
        /// </summary>
        public void PlaceNodes()
        {
            foreach (var images in _edgeImages)
            {
                double[][] shares = images.Select(image =>
                {
                    double[] own = GmshMirrorNodes.GetNodeShares(image.EdgeId);
                    return IsRunReversed(image.EdgeId) != image.IsReversed ?
                           own.Select(share => 1 - share).Reverse().ToArray() : own;
                }).ToArray();
                if (shares[0].Length == 0 || shares.Any(own => own.Length != shares[0].Length)) continue;
                double[] means = Enumerable.Range(0, shares[0].Length).Select(i => shares.Average(own => own[i])).ToArray();
                double[] reversedMeans = means.Select(share => 1 - share).Reverse().ToArray();
                foreach (var image in images.GroupBy(image => image.EdgeId).Select(group => group.First()))
                    GmshMirrorNodes.PlaceNodes(image.EdgeId, IsRunReversed(image.EdgeId) != image.IsReversed ?
                                                             reversedMeans : means);
            }
            foreach (var stretch in _dividedStretches)
            {
                foreach (var entry in stretch)
                {
                    int numOfNodes = GmshMirrorNodes.GetNodeShares(entry.EdgeId).Length;
                    GmshMirrorNodes.PlaceNodes(entry.EdgeId, Enumerable.Range(1, numOfNodes)
                                                                       .Select(i => (double)i / (numOfNodes + 1)).ToArray());
                }
            }
        }
        /// <summary>
        /// Whether the parameter of the edge falls along its loop.
        /// </summary>
        private bool IsRunReversed(int edgeId)
        {
            GmshFaceLoop loop = _loops.First(other => other.EdgeIds.Contains(edgeId));
            int e = Array.IndexOf(loop.EdgeIds, edgeId);
            Gmsh.Model.GetParametrizationBounds(1, edgeId, out double[] min, out double[] max);
            Gmsh.Model.GetValue(1, edgeId, new[] { min[0] + 0.25 * (max[0] - min[0]) }, out double[] quarter);
            double place = loop.GetPlaceOnLoop(loop.GetPlace(GetFramePoint(quarter), out _) - loop.VertexPlaces[e]);
            return place > 0.5 * loop.GetEdgeLength(e);
        }
        private static List<GmshFaceLoop> GetLoops(int[] edgeIds, Func<double[], double[]> getFramePoint)
        {
            Dictionary<int, int[]> edgeIdVertexIds = new Dictionary<int, int[]>();
            Dictionary<int, List<int>> vertexIdEdgeIds = new Dictionary<int, List<int>>();
            foreach (int edgeId in edgeIds)
            {
                Gmsh.Model.GetAdjacencies(1, edgeId, out _, out int[] vertexIds);
                if (vertexIds.Length == 1) vertexIds = new[] { vertexIds[0], vertexIds[0] };
                if (vertexIds.Length != 2) return null;
                edgeIdVertexIds.Add(edgeId, vertexIds);
                foreach (int vertexId in vertexIds)
                {
                    if (!vertexIdEdgeIds.ContainsKey(vertexId)) vertexIdEdgeIds.Add(vertexId, new List<int>());
                    vertexIdEdgeIds[vertexId].Add(edgeId);
                }
            }
            if (vertexIdEdgeIds.Values.Any(ids => ids.Count != 2)) return null;
            List<GmshFaceLoop> loops = new List<GmshFaceLoop>();
            HashSet<int> visited = new HashSet<int>();
            foreach (int start in edgeIds)
            {
                if (visited.Contains(start)) continue;
                List<int> loopEdgeIds = new List<int>();
                List<double[][]> loopPoints = new List<double[][]>();
                int vertexId = edgeIdVertexIds[start][0];
                for (int edgeId = start; edgeId != 0; edgeId = vertexIdEdgeIds[vertexId].FirstOrDefault(id => !visited.Contains(id)))
                {
                    visited.Add(edgeId);
                    double[][] points = GetEdgePoints(edgeId, vertexId, getFramePoint, out bool isReversed);
                    if (points == null) return null;
                    loopEdgeIds.Add(edgeId);
                    loopPoints.Add(isReversed ? points.Reverse().ToArray() : points);
                    vertexId = edgeIdVertexIds[edgeId][0] == vertexId ? edgeIdVertexIds[edgeId][1] : edgeIdVertexIds[edgeId][0];
                }
                GmshFaceLoop loop = new GmshFaceLoop(loopEdgeIds.ToArray(), loopPoints.ToArray());
                if (!(loop.Length > 0) || Enumerable.Range(0, loopEdgeIds.Count).Any(e => !(loop.GetEdgeLength(e) > 0))) return null;
                loops.Add(loop);
            }
            return loops;
        }
        private static double[][] GetEdgePoints(int edgeId, int startVertexId, Func<double[], double[]> getFramePoint,
                                                out bool isReversed)
        {
            isReversed = false;
            Gmsh.Model.GetParametrizationBounds(1, edgeId, out double[] min, out double[] max);
            int numOfParts = Gmsh.Model.GetType(1, edgeId) == "Line" ? 1 : NumOfCurveParts;
            double[] parameters = Enumerable.Range(0, numOfParts + 1)
                                            .Select(i => min[0] + (max[0] - min[0]) * i / numOfParts).ToArray();
            Gmsh.Model.GetValue(1, edgeId, parameters, out double[] coor);
            Gmsh.Model.GetValue(0, startVertexId, new double[0], out double[] start);
            if (coor.Length != 3 * parameters.Length || start.Length != 3) return null;
            double[][] points = Enumerable.Range(0, parameters.Length)
                .Select(i => getFramePoint(new[] { coor[3 * i], coor[3 * i + 1], coor[3 * i + 2] })).ToArray();
            double[] vertex = getFramePoint(start);
            isReversed = GetDistance(points[numOfParts], vertex) < GetDistance(points[0], vertex);
            return points;
        }
        /// <summary>
        /// Finds the repeats by the places the centre of a loop can take, of a loop that lies off the centre and has the fewest like
        /// it. Without such a loop the places the vertices can take are tried.
        /// </summary>
        private bool FindRepeats()
        {
            List<GmshFaceRepeat> turns = new List<GmshFaceRepeat>();
            List<GmshFaceRepeat> mirrors = new List<GmshFaceRepeat>();
            HashSet<(long, bool)> tried = new HashSet<(long, bool)>();
            GmshFaceLoop[] marks = _loops.Where(loop => GetLength(loop.Centre) > 2 * _tolerance)
                .Select(mark => _loops.Where(loop => Math.Abs(GetLength(loop.Centre) - GetLength(mark.Centre)) <= 2 * _tolerance &&
                                                     Math.Abs(loop.Length - mark.Length) <= 4 * _tolerance).ToArray())
                .OrderBy(alike => alike.Length).FirstOrDefault();
            if (marks != null) TryPlaces(marks.Select(loop => loop.Centre).ToList());
            else
            {
                List<double[]> vertices = _loops.SelectMany(loop => loop.VertexPlaces.Select(loop.GetPoint)).ToList();
                // A circle about the centre may be split anywhere
                if (_loops.All(loop => loop.Points.Max(GetLength) - loop.Points.Min(GetLength) <= _tolerance)) return false;
                while (vertices.Count > 0)
                {
                    double distance = GetLength(vertices[0]);
                    TryPlaces(vertices.Where(vertex => Math.Abs(GetLength(vertex) - distance) <= _tolerance).ToList());
                    vertices.RemoveAll(vertex => Math.Abs(GetLength(vertex) - distance) <= _tolerance);
                }
            }
            bool isCentreInside = _loops.Count(loop => loop.Encloses(new double[2])) % 2 == 1;
            if (!isCentreInside && (turns.Count >= MinNumOfTurns || turns.Count == 2 && mirrors.Count == 0))
            {
                _isTurned = true;
                _repeats = Enumerable.Range(0, turns.Count)
                                     .Select(i => new GmshFaceRepeat(2 * Math.PI * i / turns.Count, false)).ToList();
                return _repeats.All(IsRepeated);
            }
            if (mirrors.Count == 0 || turns.Count % 2 != 0) return false;
            // The mirror line that meets the fewest loops off the centre, so that few cuts end on them
            GmshFaceRepeat mirror = mirrors.OrderBy(repeat => _loops.Count(loop => GetLength(loop.Centre) > 2 * _tolerance &&
                                        GetDistance(repeat.Apply(loop.Centre), loop.Centre) <= 2 * _tolerance))
                                           .ThenBy(repeat => Math.Round(repeat.Angle, 6)).First();
            _repeats = new List<GmshFaceRepeat>
            {
                new GmshFaceRepeat(0, false), mirror, new GmshFaceRepeat(Math.PI, false),
                new GmshFaceRepeat(mirror.Angle + Math.PI, true)
            };
            return _repeats.All(IsRepeated);
            //
            void TryPlaces(List<double[]> places)
            {
                double start = Math.Atan2(places[0][1], places[0][0]);
                foreach (double[] place in places)
                {
                    double angle = Math.Atan2(place[1], place[0]);
                    TryRepeat(turns, new GmshFaceRepeat(angle - start, false));
                    TryRepeat(mirrors, new GmshFaceRepeat(angle + start, true));
                }
            }
            void TryRepeat(List<GmshFaceRepeat> repeats, GmshFaceRepeat repeat)
            {
                long step = (long)Math.Round(repeat.Angle / AngleTolerance);
                long numOfSteps = (long)Math.Round(2 * Math.PI / AngleTolerance);
                if (!tried.Add(((step % numOfSteps + numOfSteps) % numOfSteps, repeat.IsMirrored))) return;
                if (!repeats.Any(other => Math.Abs(Math.IEEERemainder(other.Angle - repeat.Angle, 2 * Math.PI)) <
                                          2 * AngleTolerance) && IsRepeated(repeat)) repeats.Add(repeat);
            }
        }
        private bool IsRepeated(GmshFaceRepeat repeat)
        {
            return _loops.All(loop => GetImage(loop, repeat, out _) != null);
        }
        /// <summary>
        /// The loop the repeat puts the given one on, null for none, and the place its first point comes to. All loops run the
        /// same way round, so a place goes up along the image when the repeat is a turn and down when it is mirrored.
        /// </summary>
        private GmshFaceLoop GetImage(GmshFaceLoop loop, GmshFaceRepeat repeat, out double shift)
        {
            double[] centre = repeat.Apply(loop.Centre);
            foreach (GmshFaceLoop other in _loops)
            {
                if (GetDistance(other.Centre, centre) > 2 * _tolerance ||
                    Math.Abs(other.Length - loop.Length) > 4 * _tolerance) continue;
                shift = other.GetPlace(repeat.Apply(loop.Points[0]), out double distance);
                if (distance > _tolerance) continue;
                double start = shift;
                if (Enumerable.Range(1, NumOfLoopSamples).All(i =>
                    {
                        double place = loop.Length * i / (NumOfLoopSamples + 1);
                        return GetDistance(repeat.Apply(loop.GetPoint(place)),
                                           other.GetPoint(GetImagePlace(repeat, place, start))) <= 2 * _tolerance;
                    })) return other;
            }
            shift = 0;
            return null;
        }
        private static double GetImagePlace(GmshFaceRepeat repeat, double place, double shift)
        {
            return repeat.IsMirrored ? shift - place : shift + place;
        }
        private static double GetSourcePlace(GmshFaceRepeat repeat, double imagePlace, double shift)
        {
            return repeat.IsMirrored ? shift - imagePlace : imagePlace - shift;
        }
        /// <summary>
        /// The rows of the counts. The loops are taken in stretches between the vertices all of whose images are vertices, a loop
        /// without one as a whole. A stretch is divided into equal steps, so many that every vertex of its images, and every mirror
        /// line that crosses it, lies at the end of a step; false when no small number of them does.
        /// </summary>
        private bool FindCountRows()
        {
            HashSet<int> visited = new HashSet<int>();
            foreach (GmshFaceLoop loop in _loops)
            {
                double[] ends = loop.VertexPlaces.Where(place => _repeats.All(repeat =>
                {
                    GmshFaceLoop image = GetImage(loop, repeat, out double shift);
                    double imagePlace = GetImagePlace(repeat, place, shift);
                    return image.VertexPlaces.Any(other => image.GetGap(other, imagePlace) <= _vertexTolerance);
                })).ToArray();
                bool isWhole = ends.Length == 0;
                if (isWhole) ends = new[] { loop.VertexPlaces[0] };
                for (int k = 0; k < ends.Length; k++)
                {
                    double length = k + 1 < ends.Length ? ends[k + 1] - ends[k] : loop.Length - ends[k] + ends[0];
                    if (visited.Contains(GetStretchEdges(loop, ends[k], length)[0])) continue;
                    if (!AddStretchRows(loop, ends[k], length, isWhole, visited)) return false;
                }
            }
            // The cut of a part turned about the centre is there twice, so the edges of the part add up to an even number alone
            if (_isTurned)
                _multipleSides.Add(Tuple.Create(_loops.SelectMany(loop => loop.EdgeIds).ToArray(), 2 * _repeats.Count));
            return true;
        }
        private bool AddStretchRows(GmshFaceLoop loop, double start, double length, bool isWhole, HashSet<int> visited)
        {
            List<double> shares = new List<double> { 0 };
            List<int[]> stretches = new List<int[]>();
            List<GmshFaceLoop> stretchLoops = new List<GmshFaceLoop>();
            List<(int, bool)> images = new List<(int, bool)>();
            foreach (GmshFaceRepeat repeat in _repeats)
            {
                GmshFaceLoop image = GetImage(loop, repeat, out double shift);
                double imageStart = GetImagePlace(repeat, repeat.IsMirrored ? start + length : start, shift);
                int[] edges = isWhole ? image.EdgeIds : GetStretchEdges(image, imageStart, length);
                foreach (int edgeId in edges)
                {
                    double place = image.VertexPlaces[Array.IndexOf(image.EdgeIds, edgeId)];
                    double share = GetPlaceFrom(loop, start, GetSourcePlace(repeat, place, shift));
                    if (share < length - _vertexTolerance || isWhole) shares.Add(share / length);
                }
                // A mirrored stretch that is its own image is crossed by the mirror line in its middle, a whole loop twice
                if (repeat.IsMirrored && image == loop)
                {
                    if (isWhole)
                    {
                        shares.Add((0.5 * shift - start) / length);
                        shares.Add((0.5 * shift - start) / length + 0.5);
                    }
                    else if (loop.GetGap(imageStart, start) <= _vertexTolerance) shares.Add(0.5);
                }
                images.Add((edges[0], repeat.IsMirrored));
                if (stretches.Any(other => other.Contains(edges[0]))) continue;
                stretches.Add(edges);
                stretchLoops.Add(image);
            }
            int steps = Enumerable.Range(1, MaxNumOfSteps).FirstOrDefault(number =>
                shares.All(share => Math.Abs(share * number - Math.Round(share * number)) < StepTolerance));
            if (steps == 0) return false;
            if (steps == 1) _edgeImages.Add(images.ToArray());
            for (int s = 0; s < stretches.Count; s++)
            {
                int[] ids = stretches[s];
                GmshFaceLoop own = stretchLoops[s];
                visited.UnionWith(ids);
                int[] edgeSteps = ids.Select(id =>
                    (int)Math.Round(own.GetEdgeLength(Array.IndexOf(own.EdgeIds, id)) / length * steps)).ToArray();
                if (edgeSteps.Sum() != steps || edgeSteps.Any(number => number < 1)) return false;
                for (int i = 1; i < ids.Length; i++)
                    _equalSides.Add(new[] { Enumerable.Repeat(ids[0], edgeSteps[i]).ToArray(),
                                            Enumerable.Repeat(ids[i], edgeSteps[0]).ToArray() });
                if (s > 0) _equalSides.Add(new[] { stretches[0], ids });
                if (steps == 1) continue;
                _multipleSides.Add(Tuple.Create(ids, steps));
                _dividedStretches.Add(ids.Select((id, i) => (id, edgeSteps[i])).ToArray());
            }
            return true;
        }
        /// <summary>
        /// The edges of the loop that start within the length from the place on, in their order.
        /// </summary>
        private int[] GetStretchEdges(GmshFaceLoop loop, double start, double length)
        {
            return Enumerable.Range(0, loop.EdgeIds.Length)
                             .Select(e => (Id: loop.EdgeIds[e], Place: GetPlaceFrom(loop, start, loop.VertexPlaces[e])))
                             .Where(entry => entry.Place < length - _vertexTolerance).OrderBy(entry => entry.Place)
                             .Select(entry => entry.Id).ToArray();
        }
        /// <summary>
        /// How far the place lies behind the start along the loop, just below zero for one that is the start but for the tolerance.
        /// </summary>
        private double GetPlaceFrom(GmshFaceLoop loop, double start, double place)
        {
            return loop.GetPlaceOnLoop(place - start + _vertexTolerance) - _vertexTolerance;
        }
        private static double[] GetFramePoint(double[] origin, double[] first, double[] second, double[] point)
        {
            double[] result = new double[2];
            for (int c = 0; c < 3; c++)
            {
                result[0] += (point[c] - origin[c]) * first[c];
                result[1] += (point[c] - origin[c]) * second[c];
            }
            return result;
        }
        private static double[] GetCross(double[] a, double[] b)
        {
            return new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        }
        private static double GetLength(double[] point)
        {
            return Math.Sqrt(point[0] * point[0] + point[1] * point[1]);
        }
        private static double GetDistance(double[] a, double[] b)
        {
            return GetLength(new[] { a[0] - b[0], a[1] - b[1] });
        }
    }
}
