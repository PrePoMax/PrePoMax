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
    /// The points of a surface nearest to given ones, and their parameters. gmsh searches the whole surface for every
    /// point, up to 1 ms for one on a spline surface. Here a point is found by Newton steps from the parameters it had
    /// or from those of the nearest point of a coarse grid on the surface, all the points of a call at once, in some
    /// 20 us each. A point whose steps do not settle, or end beside the seam of a closed surface, where it has
    /// parameters on both sides, is left to gmsh.
    /// </summary>
    internal class GmshSurfaceProjector
    {
        // Variables                                                                                                                
        private const int _numOfGridCells = 24;
        private const int _maxNumOfSteps = 12;
        private const int _minNumOfPoints = 8;
        private const double _stepTolerance = 1E-12;
        private const double _maxSurfaceDistance = 1E-4;
        private const double _seamTolerance = 1E-6;
        private static readonly double[] _cellShares = new double[] { 0.382, 0.17 };
        private readonly int _surfaceId;
        private readonly double[] _low;
        private readonly double[] _high;
        private readonly bool[] _closed;
        private double _cellSize;
        private double[] _gridXyz;
        private double[] _gridUv;


        // Properties                                                                                                               
        public bool IsValid { get { return _low != null && _high != null && _low.Length == 2 && _high.Length == 2 &&
                                           _high[0] > _low[0] && _high[1] > _low[1]; } }


        // Constructor                                                                                                              
        public GmshSurfaceProjector(int surfaceId)
        {
            _surfaceId = surfaceId;
            _closed = new bool[2];
            Gmsh.Model.GetParametrizationBounds(2, surfaceId, out _low, out _high);
        }


        // Methods                                                                                                                  
        /// <summary>
        /// The parameters of points of a surface, two for every point, as Gmsh.Model.GetParametrization gives them.
        /// </summary>
        public static double[] GetParameters(int surfaceId, double[] xyz)
        {
            double[] parameters;
            int numOfPoints = xyz.Length / 3;
            if (numOfPoints < _minNumOfPoints || HasExactProjection(surfaceId))
            {
                Gmsh.Model.GetParametrization(2, surfaceId, xyz, out parameters);
                return parameters;
            }
            double[][] targets = new double[numOfPoints][];
            double[] low = new double[] { double.MaxValue, double.MaxValue, double.MaxValue };
            double[] high = new double[] { double.MinValue, double.MinValue, double.MinValue };
            for (int i = 0; i < numOfPoints; i++)
            {
                targets[i] = new double[] { xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2] };
                for (int d = 0; d < 3; d++)
                {
                    low[d] = Math.Min(low[d], targets[i][d]);
                    high[d] = Math.Max(high[d], targets[i][d]);
                }
            }
            double size = Math.Sqrt(GetDistance2(low, high));
            double maxDistance = _maxSurfaceDistance * size;
            GmshSurfaceProjector projector = new GmshSurfaceProjector(surfaceId);
            List<int> left = projector.Project(targets, null, Enumerable.Repeat(maxDistance * maxDistance, numOfPoints).ToArray(),
                                               size, out _, out double[][] uv);
            if (left.Count > 0)
            {
                double[] leftXyz = left.SelectMany(i => targets[i]).ToArray();
                Gmsh.Model.GetParametrization(2, surfaceId, leftXyz, out double[] leftParameters);
                if (leftParameters == null || leftParameters.Length != 2 * left.Count) return leftParameters;
                for (int j = 0; j < left.Count; j++)
                    uv[left[j]] = new double[] { leftParameters[2 * j], leftParameters[2 * j + 1] };
            }
            parameters = new double[2 * numOfPoints];
            for (int i = 0; i < numOfPoints; i++)
            {
                parameters[2 * i] = uv[i][0];
                parameters[2 * i + 1] = uv[i][1];
            }
            return parameters;
        }
        /// <summary>
        /// Whether the surface is of a kind on which gmsh finds the nearest point by a formula.
        /// </summary>
        public static bool HasExactProjection(int surfaceId)
        {
            string type = Gmsh.Model.GetType(2, surfaceId);
            return type == "Plane" || type == "Cylinder" || type == "Cone" || type == "Sphere" || type == "Torus" ||
                   type == "Discrete surface";
        }
        /// <summary>
        /// Whether a point is so far from every point of the grid that it cannot lie on the surface. gmsh takes milliseconds
        /// to find that out on a spline surface.
        /// </summary>
        public bool IsFarFromSurface(double[] point)
        {
            if (!IsValid || !SetGrid()) return false;
            SetCellSize();
            return GetGridDistance(GetNearestGridIndex(point), point) > _cellSize;
        }
        /// <summary>
        /// Whether the grid comes near a point at two places, as on a surface folded back beside itself, so that the
        /// nearest point of the grid may lie on another sheet than the nearest point of the surface.
        /// </summary>
        public bool IsBetweenSheets(double[] point)
        {
            if (!IsValid || !SetGrid()) return false;
            SetCellSize();
            int n = _numOfGridCells + 1;
            int nearest = GetNearestGridIndex(point);
            if (IsFolded(nearest / n, nearest % n)) return true;
            double maxDistance = GetGridDistance(nearest, point) + _cellSize;
            for (int index = 0; index < n * n; index++)
            {
                double distance = GetGridDistance(index, point);
                if (distance > maxDistance || GetGridStep(index / n, nearest / n, 0) <= 2 &&
                                              GetGridStep(index % n, nearest % n, 1) <= 2) continue;
                bool isLeast = true;
                for (int i = -1; i <= 1 && isLeast; i++)
                {
                    for (int j = -1; j <= 1 && isLeast; j++)
                    {
                        int row = GetGridLine(index / n + i, 0);
                        int column = GetGridLine(index % n + j, 1);
                        isLeast = row < 0 || column < 0 || GetGridDistance(row * n + column, point) >= distance;
                    }
                }
                if (isLeast) return true;
            }
            return false;
        }
        /// <summary>
        /// Whether the normals of two cells within two steps of a point of the grid are more than a right angle apart.
        /// </summary>
        private bool IsFolded(int row, int column)
        {
            int n = _numOfGridCells + 1;
            List<double[]> normals = new List<double[]>();
            for (int i = -2; i < 2; i++)
            {
                for (int j = -2; j < 2; j++)
                {
                    int row1 = GetGridLine(row + i, 0);
                    int row2 = GetGridLine(row + i + 1, 0);
                    int column1 = GetGridLine(column + j, 1);
                    int column2 = GetGridLine(column + j + 1, 1);
                    if (row1 < 0 || row2 < 0 || column1 < 0 || column2 < 0) continue;
                    double[] a = new double[3];
                    double[] b = new double[3];
                    for (int d = 0; d < 3; d++)
                    {
                        a[d] = _gridXyz[3 * (row2 * n + column2) + d] - _gridXyz[3 * (row1 * n + column1) + d];
                        b[d] = _gridXyz[3 * (row1 * n + column2) + d] - _gridXyz[3 * (row2 * n + column1) + d];
                    }
                    double[] normal = new double[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2],
                                                     a[0] * b[1] - a[1] * b[0] };
                    if (normals.Any(other => other[0] * normal[0] + other[1] * normal[1] + other[2] * normal[2] < 0)) return true;
                    normals.Add(normal);
                }
            }
            return false;
        }
        /// <summary>
        /// The points of the surface nearest to the targets, from the given parameters or, without them, from the grid.
        /// Returns the targets left to gmsh, among them those farther from the surface than their greatest distance.
        /// </summary>
        public List<int> Project(double[][] targets, double[][] start, double[] maxDistance2, double size,
                                 out double[][] points, out double[][] parameters)
        {
            points = new double[targets.Length][];
            parameters = new double[targets.Length][];
            List<int> active = Enumerable.Range(0, targets.Length).ToList();
            if (!IsValid || !SetGrid()) return active;
            for (int i = 0; i < targets.Length; i++)
                parameters[i] = start != null ? (double[])start[i].Clone() : GetNearestGridPoint(targets[i]);
            List<int> left = new List<int>();
            double tolerance2 = _stepTolerance * size * _stepTolerance * size;
            for (int step = 0; step < _maxNumOfSteps && active.Count > 0; step++)
            {
                double[] uv = new double[2 * active.Count];
                for (int j = 0; j < active.Count; j++)
                {
                    uv[2 * j] = parameters[active[j]][0];
                    uv[2 * j + 1] = parameters[active[j]][1];
                }
                Gmsh.Model.GetValue(2, _surfaceId, uv, out double[] values);
                Gmsh.Model.GetDerivative(2, _surfaceId, uv, out double[] derivatives);
                if (values == null || values.Length != 3 * active.Count || derivatives == null ||
                    derivatives.Length != 6 * active.Count) break;
                List<int> next = new List<int>();
                for (int j = 0; j < active.Count; j++)
                {
                    int i = active[j];
                    double a = 0;
                    double b = 0;
                    double c = 0;
                    double ru = 0;
                    double rv = 0;
                    double distance2 = 0;
                    for (int d = 0; d < 3; d++)
                    {
                        double su = derivatives[6 * j + d];
                        double sv = derivatives[6 * j + 3 + d];
                        double r = targets[i][d] - values[3 * j + d];
                        a += su * su;
                        b += su * sv;
                        c += sv * sv;
                        ru += su * r;
                        rv += sv * r;
                        distance2 += r * r;
                    }
                    double determinant = a * c - b * b;
                    if (!(determinant > 1E-12 * a * c))
                    {
                        left.Add(i);
                        continue;
                    }
                    // A step beyond the parameters of the surface ends at their bound
                    double u = GetBounded(parameters[i][0] + (c * ru - b * rv) / determinant, 0);
                    double v = GetBounded(parameters[i][1] + (a * rv - b * ru) / determinant, 1);
                    double du = u - parameters[i][0];
                    double dv = v - parameters[i][1];
                    if (a * du * du + 2 * b * du * dv + c * dv * dv <= tolerance2)
                    {
                        if (distance2 <= maxDistance2[i] && !IsBesideSeam(parameters[i]))
                            points[i] = new double[] { values[3 * j], values[3 * j + 1], values[3 * j + 2] };
                        else left.Add(i);
                    }
                    else
                    {
                        parameters[i] = new double[] { u, v };
                        next.Add(i);
                    }
                }
                active = next;
            }
            left.AddRange(active);
            left.Sort();
            return left;
        }
        private double GetBounded(double parameter, int direction)
        {
            return Math.Max(_low[direction], Math.Min(_high[direction], parameter));
        }
        private bool IsBesideSeam(double[] parameters)
        {
            for (int k = 0; k < 2; k++)
            {
                double margin = _seamTolerance * (_high[k] - _low[k]);
                if (_closed[k] && (parameters[k] < _low[k] + margin || parameters[k] > _high[k] - margin)) return true;
            }
            return double.IsNaN(parameters[0] + parameters[1]);
        }
        /// <summary>
        /// The grid of points on the surface, and the directions in which its first and its last line are the same.
        /// </summary>
        private bool SetGrid()
        {
            if (_gridXyz != null) return _gridXyz.Length > 0;
            int n = _numOfGridCells + 1;
            _gridUv = new double[2 * n * n];
            for (int i = 0; i < n; i++)
            {
                for (int j = 0; j < n; j++)
                {
                    _gridUv[2 * (i * n + j)] = _low[0] + (_high[0] - _low[0]) * i / (n - 1);
                    _gridUv[2 * (i * n + j) + 1] = _low[1] + (_high[1] - _low[1]) * j / (n - 1);
                }
            }
            Gmsh.Model.GetValue(2, _surfaceId, _gridUv, out _gridXyz);
            if (_gridXyz == null || _gridXyz.Length != 3 * n * n || _gridXyz.Any(value => double.IsNaN(value) ||
                                                                                          double.IsInfinity(value)))
            {
                _gridXyz = new double[0];
                return false;
            }
            for (int k = 0; k < 2; k++)
            {
                double gap2 = 0;
                double size2 = 0;
                for (int i = 0; i < n; i++)
                {
                    int first = k == 0 ? i : i * n;
                    int last = k == 0 ? (n - 1) * n + i : i * n + n - 1;
                    int middle = k == 0 ? (n / 2) * n + i : i * n + n / 2;
                    for (int d = 0; d < 3; d++)
                    {
                        gap2 += Math.Pow(_gridXyz[3 * first + d] - _gridXyz[3 * last + d], 2);
                        size2 += Math.Pow(_gridXyz[3 * first + d] - _gridXyz[3 * middle + d], 2);
                    }
                }
                _closed[k] = gap2 <= 1E-10 * size2;
            }
            return true;
        }
        /// <summary>
        /// The longest cell of the grid in both directions together, twice as far as a point of the surface is from the grid.
        /// A surface that repeats with the grid is farther from it inside the cells than their sides tell.
        /// </summary>
        private void SetCellSize()
        {
            if (_cellSize > 0) return;
            int n = _numOfGridCells + 1;
            for (int k = 0; k < 2; k++)
            {
                double max2 = 0;
                int stride = k == 0 ? n : 1;
                for (int i = 0; i < n * n; i++)
                {
                    if (k == 0 ? i >= n * n - n : i % n == n - 1) continue;
                    double side2 = 0;
                    for (int d = 0; d < 3; d++) side2 += Math.Pow(_gridXyz[3 * (i + stride) + d] - _gridXyz[3 * i + d], 2);
                    max2 = Math.Max(max2, side2);
                }
                _cellSize += Math.Sqrt(max2);
            }
            foreach (double share in _cellShares)
            {
                double[] uv = new double[2 * _numOfGridCells * _numOfGridCells];
                for (int i = 0; i < _numOfGridCells; i++)
                {
                    for (int j = 0; j < _numOfGridCells; j++)
                    {
                        int index = 2 * (i * _numOfGridCells + j);
                        uv[index] = _low[0] + (_high[0] - _low[0]) * (i + share) / _numOfGridCells;
                        uv[index + 1] = _low[1] + (_high[1] - _low[1]) * (j + share) / _numOfGridCells;
                    }
                }
                Gmsh.Model.GetValue(2, _surfaceId, uv, out double[] xyz);
                for (int i = 0; i < uv.Length / 2 && xyz.Length == 3 * (uv.Length / 2); i++)
                {
                    double[] point = new double[] { xyz[3 * i], xyz[3 * i + 1], xyz[3 * i + 2] };
                    double distance = GetGridDistance(i / _numOfGridCells * n + i % _numOfGridCells, point);
                    if (2 * distance > _cellSize) _cellSize = 2 * distance;
                }
            }
        }
        private double GetGridDistance(int index, double[] point)
        {
            double distance2 = 0;
            for (int d = 0; d < 3; d++) distance2 += (_gridXyz[3 * index + d] - point[d]) * (_gridXyz[3 * index + d] - point[d]);
            return Math.Sqrt(distance2);
        }
        // The first and the last line of a closed direction are the same
        private int GetGridStep(int a, int b, int direction)
        {
            int step = Math.Abs(a - b);
            return _closed[direction] ? Math.Min(step, _numOfGridCells - step) : step;
        }
        private int GetGridLine(int line, int direction)
        {
            if (line >= 0 && line <= _numOfGridCells) return line;
            if (!_closed[direction]) return -1;
            return line < 0 ? line + _numOfGridCells : line - _numOfGridCells;
        }
        private double[] GetNearestGridPoint(double[] target)
        {
            int nearest = GetNearestGridIndex(target);
            return new double[] { _gridUv[2 * nearest], _gridUv[2 * nearest + 1] };
        }
        private int GetNearestGridIndex(double[] target)
        {
            int nearest = 0;
            double min = double.MaxValue;
            for (int i = 0; i < _gridXyz.Length; i += 3)
            {
                double x = _gridXyz[i] - target[0];
                double y = _gridXyz[i + 1] - target[1];
                double z = _gridXyz[i + 2] - target[2];
                double distance2 = x * x + y * y + z * z;
                if (distance2 < min)
                {
                    min = distance2;
                    nearest = i / 3;
                }
            }
            return nearest;
        }
        private static double GetDistance2(double[] a, double[] b)
        {
            double sum = 0;
            for (int d = 0; d < a.Length; d++) sum += (a[d] - b[d]) * (a[d] - b[d]);
            return sum;
        }
    }
}
