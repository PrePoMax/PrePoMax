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
    /// A closed loop of edges of a plane surface as a line of points in the frame of the surface, run counter-clockwise. A
    /// place on it is the length from its first point.
    /// </summary>
    internal class GmshFaceLoop
    {
        // Variables                                                                                                    
        private readonly int[] _edgeIds;
        private readonly double[] _vertexPlaces;
        private readonly double[][] _points;
        private readonly double[] _places;


        // Properties                                                                                                   
        public int[] EdgeIds { get { return _edgeIds; } }
        /// <summary>The place every edge starts at.</summary>
        public double[] VertexPlaces { get { return _vertexPlaces; } }
        public double[][] Points { get { return _points; } }
        public double Length { get; }
        public double[] Centre { get; }
        public double Area { get; }


        // Constructors                                                                                                 
        /// <summary>
        /// The points of every edge, in the order and the way the loop runs through them, its last point being the first one
        /// of the next edge.
        /// </summary>
        public GmshFaceLoop(int[] edgeIds, double[][][] edgePoints)
        {
            if (GetArea(edgePoints.SelectMany(points => points.Take(points.Length - 1)).ToArray(), out _) < 0)
            {
                edgeIds = edgeIds.Reverse().ToArray();
                edgePoints = edgePoints.Reverse().Select(points => points.Reverse().ToArray()).ToArray();
            }
            _edgeIds = edgeIds;
            _points = edgePoints.SelectMany(points => points.Take(points.Length - 1)).ToArray();
            _places = new double[_points.Length + 1];
            for (int i = 1; i < _places.Length; i++)
                _places[i] = _places[i - 1] + GetDistance(_points[i - 1], _points[i % _points.Length]);
            Length = _places[_points.Length];
            _vertexPlaces = new double[edgeIds.Length];
            int start = 0;
            for (int e = 0; e < edgeIds.Length; e++)
            {
                _vertexPlaces[e] = _places[start];
                start += edgePoints[e].Length - 1;
            }
            Area = GetArea(_points, out double[] centre);
            Centre = centre;
        }


        // Methods                                                                                                      
        public double GetEdgeLength(int e)
        {
            return (e + 1 < _vertexPlaces.Length ? _vertexPlaces[e + 1] : Length) - _vertexPlaces[e];
        }
        public double[] GetPoint(double place)
        {
            place = GetPlaceOnLoop(place);
            int i = Array.BinarySearch(_places, place);
            if (i < 0) i = ~i - 1;
            i = Math.Min(i, _points.Length - 1);
            double[] a = _points[i];
            double[] b = _points[(i + 1) % _points.Length];
            double share = _places[i + 1] > _places[i] ? (place - _places[i]) / (_places[i + 1] - _places[i]) : 0;
            return new[] { a[0] + share * (b[0] - a[0]), a[1] + share * (b[1] - a[1]) };
        }
        public double GetPlaceOnLoop(double place)
        {
            place %= Length;
            return place < 0 ? place + Length : place;
        }
        /// <summary>
        /// The place of the loop nearest to the point.
        /// </summary>
        public double GetPlace(double[] point, out double distance)
        {
            distance = double.MaxValue;
            double place = 0;
            for (int i = 0; i < _points.Length; i++)
            {
                double[] a = _points[i];
                double[] b = _points[(i + 1) % _points.Length];
                double x = b[0] - a[0];
                double y = b[1] - a[1];
                double share = Math.Max(0, Math.Min(1, ((point[0] - a[0]) * x + (point[1] - a[1]) * y) / (x * x + y * y)));
                double length = GetDistance(point, new[] { a[0] + share * x, a[1] + share * y });
                if (length >= distance) continue;
                distance = length;
                place = _places[i] + share * (_places[i + 1] - _places[i]);
            }
            return place;
        }
        /// <summary>
        /// How far two places lie from each other along the loop.
        /// </summary>
        public double GetGap(double first, double second)
        {
            double gap = GetPlaceOnLoop(first - second);
            return Math.Min(gap, Length - gap);
        }
        public bool Encloses(double[] point)
        {
            bool inside = false;
            for (int i = 0; i < _points.Length; i++)
            {
                double[] a = _points[i];
                double[] b = _points[(i + 1) % _points.Length];
                if (a[1] > point[1] != b[1] > point[1] &&
                    point[0] < a[0] + (point[1] - a[1]) / (b[1] - a[1]) * (b[0] - a[0])) inside = !inside;
            }
            return inside;
        }
        private static double GetArea(double[][] points, out double[] centre)
        {
            double area = 0;
            centre = new double[2];
            double[] origin = points[0];
            for (int i = 0; i < points.Length; i++)
            {
                double[] a = { points[i][0] - origin[0], points[i][1] - origin[1] };
                double[] next = points[(i + 1) % points.Length];
                double[] b = { next[0] - origin[0], next[1] - origin[1] };
                double part = 0.5 * (a[0] * b[1] - b[0] * a[1]);
                area += part;
                for (int c = 0; c < 2; c++) centre[c] += part * (a[c] + b[c]) / 3;
            }
            for (int c = 0; c < 2; c++) centre[c] = origin[c] + (area != 0 ? centre[c] / area : 0);
            return area;
        }
        private static double GetDistance(double[] a, double[] b)
        {
            return Math.Sqrt((a[0] - b[0]) * (a[0] - b[0]) + (a[1] - b[1]) * (a[1] - b[1]));
        }
    }
}
