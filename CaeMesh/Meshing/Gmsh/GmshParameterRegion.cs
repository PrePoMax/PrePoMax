// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using GmshCommon;
using System;
using System.Collections.Generic;
using System.Linq;

namespace CaeMesh
{
    /// <summary>
    /// The region of the parameters of a surface its edges enclose, for asking whether the nodes of a mesh lie on the
    /// face. gmsh classifies every point by a search over all the edges of the face, 1 ms for a point on a face of 100
    /// edges. Here every edge is a chain of chords in the parameter plane and a point is counted by the chords beside
    /// it; only the points nearer to a chord than it may be off its edge are left to gmsh. An edge that closes no
    /// loop with the others - at a pole, or an edge inside the face - leaves all of them to gmsh, and a point the
    /// chords put outside is asked for again.
    /// </summary>
    internal class GmshParameterRegion
    {
        // Variables                                                                                                                
        private const int _minNumOfChords = 32;
        private const int _maxNumOfChords = 1024;
        private const int _numOfBands = 128;
        private const double _maxDeviation = 1E-4;
        private const double _minMargin = 1E-5;
        private const double _deviationFactor = 4;
        private const double _joinTolerance = 1E-6;
        private readonly int _surfaceId;
        private readonly double[] _low;
        private readonly double[] _size;
        private readonly List<double[]> _chords;
        private readonly List<int>[] _bandChords;
        private double _lowV;
        private double _sizeV;


        // Constructor                                                                                                              
        private GmshParameterRegion(int surfaceId, double[] low, double[] high)
        {
            _surfaceId = surfaceId;
            _low = low;
            _size = new double[] { high[0] - low[0], high[1] - low[1] };
            _chords = new List<double[]>();
            _bandChords = new List<int>[_numOfBands];
        }


        // Methods                                                                                                                  
        /// <summary>
        /// Whether the face holds every one of the points, given by their two parameters one after another.
        /// </summary>
        public static bool ContainsAll(int surfaceId, double[] parameters)
        {
            if (parameters.Length == 0) return true;
            GmshParameterRegion region = Create(surfaceId);
            double[] left = region != null ? region.GetUnsettled(parameters) : parameters;
            return left == null ? Gmsh.Model.IsInside(2, surfaceId, parameters, true) == parameters.Length / 2 :
                                  left.Length == 0 || Gmsh.Model.IsInside(2, surfaceId, left, true) == left.Length / 2;
        }
        private static GmshParameterRegion Create(int surfaceId)
        {
            Gmsh.Model.GetParametrizationBounds(2, surfaceId, out double[] low, out double[] high);
            if (low == null || high == null || low.Length < 2 || high.Length < 2 || !(high[0] > low[0]) ||
                !(high[1] > low[1]) || double.IsInfinity(high[0] - low[0]) || double.IsInfinity(high[1] - low[1]))
                return null;
            GmshParameterRegion region = new GmshParameterRegion(surfaceId, low, high);
            Gmsh.Model.GetAdjacencies(2, surfaceId, out _, out int[] edgeIds);
            if (edgeIds == null || edgeIds.Length == 0) return null;
            List<double[]> ends = new List<double[]>();
            foreach (var edgeId in edgeIds.Distinct())
            {
                if (!region.AddEdge(edgeId, ends)) return null;
            }
            // Every end of a chain of chords meets the end of another one
            while (ends.Count > 0)
            {
                double[] end = ends[ends.Count - 1];
                ends.RemoveAt(ends.Count - 1);
                int other = ends.FindIndex(p => Math.Abs(p[0] - end[0]) < _joinTolerance &&
                                                Math.Abs(p[1] - end[1]) < _joinTolerance);
                if (other < 0) return null;
                ends.RemoveAt(other);
            }
            region.SetBands();
            return region;
        }
        private bool AddEdge(int edgeId, List<double[]> ends)
        {
            Gmsh.Model.GetParametrizationBounds(1, edgeId, out double[] low, out double[] high);
            if (low == null || high == null || low.Length < 1 || high.Length < 1 || !(high[0] > low[0])) return false;
            for (int numOfChords = _minNumOfChords; numOfChords <= _maxNumOfChords; numOfChords *= 4)
            {
                // The points between the ends of the chords measure how far the edge is from them
                double[] stations = new double[2 * numOfChords + 1];
                for (int i = 0; i < stations.Length; i++)
                    stations[i] = low[0] + (high[0] - low[0]) * i / (stations.Length - 1);
                double[][] first = GetPoints(edgeId, stations, 0);
                double[][] second = GetPoints(edgeId, stations, 1);
                if (first == null || second == null) return false;
                // A seam runs along both sides of the parameter range
                bool isSeam = Enumerable.Range(0, stations.Length)
                                        .Any(i => Math.Abs(first[i][0] - second[i][0]) > _joinTolerance ||
                                                  Math.Abs(first[i][1] - second[i][1]) > _joinTolerance);
                List<double[]> chords = new List<double[]>();
                double deviation = 0;
                foreach (var points in isSeam ? new double[][][] { first, second } : new double[][][] { first })
                {
                    for (int i = 0; i + 2 < points.Length; i += 2)
                    {
                        double distance = Math.Sqrt(GetDistance2(points[i + 1], points[i], points[i + 2]));
                        deviation = Math.Max(deviation, distance);
                        double margin = Math.Max(_minMargin, _deviationFactor * distance);
                        chords.Add(new double[] { points[i][0], points[i][1], points[i + 1][0], points[i + 1][1], margin });
                        chords.Add(new double[] { points[i + 1][0], points[i + 1][1], points[i + 2][0], points[i + 2][1],
                                                  margin });
                    }
                }
                if (!(deviation <= _maxDeviation) && numOfChords < _maxNumOfChords) continue;
                _chords.AddRange(chords);
                foreach (var points in isSeam ? new double[][][] { first, second } : new double[][][] { first })
                {
                    ends.Add(points[0]);
                    ends.Add(points[points.Length - 1]);
                }
                return true;
            }
            return false;
        }
        /// <summary>
        /// The points of an edge on the surface, in parts of the parameter range of the surface.
        /// </summary>
        private double[][] GetPoints(int edgeId, double[] stations, int side)
        {
            Gmsh.Model.ReparametrizeOnSurface(1, edgeId, stations, _surfaceId, out double[] parameters, side);
            if (parameters == null || parameters.Length != 2 * stations.Length) return null;
            double[][] points = new double[stations.Length][];
            for (int i = 0; i < points.Length; i++)
            {
                points[i] = new double[] { (parameters[2 * i] - _low[0]) / _size[0],
                                           (parameters[2 * i + 1] - _low[1]) / _size[1] };
                if (double.IsNaN(points[i][0] + points[i][1]) || double.IsInfinity(points[i][0] + points[i][1])) return null;
            }
            return points;
        }
        private void SetBands()
        {
            double low = _chords.Min(chord => Math.Min(chord[1], chord[3]) - chord[4]);
            double high = _chords.Max(chord => Math.Max(chord[1], chord[3]) + chord[4]);
            _lowV = low;
            _sizeV = high - low;
            for (int i = 0; i < _numOfBands; i++) _bandChords[i] = new List<int>();
            for (int i = 0; i < _chords.Count; i++)
            {
                double[] chord = _chords[i];
                int last = GetBand(Math.Max(chord[1], chord[3]) + chord[4]);
                for (int band = GetBand(Math.Min(chord[1], chord[3]) - chord[4]); band <= last; band++)
                    _bandChords[band].Add(i);
            }
        }
        private int GetBand(double v)
        {
            return Math.Max(0, Math.Min(_numOfBands - 1, (int)Math.Floor((v - _lowV) / _sizeV * _numOfBands)));
        }
        /// <summary>
        /// The points the chords do not settle: those beside an edge and those they put outside. Null when the chords
        /// contradict gmsh at the first point inside.
        /// </summary>
        private double[] GetUnsettled(double[] parameters)
        {
            List<double> unsettled = new List<double>();
            bool isChecked = false;
            for (int i = 0; i + 1 < parameters.Length; i += 2)
            {
                double u = (parameters[i] - _low[0]) / _size[0];
                double v = (parameters[i + 1] - _low[1]) / _size[1];
                bool isInside = false;
                bool isNear = !(v >= _lowV && v <= _lowV + _sizeV);
                if (!isNear)
                {
                    double[] point = new double[] { u, v };
                    foreach (var index in _bandChords[GetBand(v)])
                    {
                        double[] chord = _chords[index];
                        double margin = chord[4];
                        if (Math.Min(chord[0], chord[2]) - margin <= u && u <= Math.Max(chord[0], chord[2]) + margin &&
                            GetDistance2(point, chord[0], chord[1], chord[2], chord[3]) <= margin * margin)
                        {
                            isNear = true;
                            break;
                        }
                        if (chord[1] > v != chord[3] > v &&
                            u < chord[0] + (v - chord[1]) / (chord[3] - chord[1]) * (chord[2] - chord[0])) isInside = !isInside;
                    }
                }
                if (!isNear && isInside)
                {
                    if (!isChecked && Gmsh.Model.IsInside(2, _surfaceId, new double[] { parameters[i], parameters[i + 1] },
                                                          true) != 1) return null;
                    isChecked = true;
                    continue;
                }
                unsettled.Add(parameters[i]);
                unsettled.Add(parameters[i + 1]);
            }
            return unsettled.ToArray();
        }
        private static double GetDistance2(double[] point, double[] a, double[] b)
        {
            return GetDistance2(point, a[0], a[1], b[0], b[1]);
        }
        private static double GetDistance2(double[] point, double ax, double ay, double bx, double by)
        {
            double dx = bx - ax;
            double dy = by - ay;
            double length2 = dx * dx + dy * dy;
            double t = length2 > 0 ? ((point[0] - ax) * dx + (point[1] - ay) * dy) / length2 : 0;
            t = Math.Max(0, Math.Min(1, t));
            double x = point[0] - ax - t * dx;
            double y = point[1] - ay - t * dy;
            return x * x + y * y;
        }
    }
}
