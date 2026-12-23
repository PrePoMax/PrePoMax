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
using System.Runtime.Intrinsics;

namespace CaeMesh
{
    /// <summary>
    /// The sweeps of PatchChart.RestoreShape: every length and angle constraint of a patch mesh that is not met is projected
    /// on in turn, each node moving by its shortest edge squared, on the tangent plane of an inner node and along the axis
    /// of a station on a free curve. The coordinates lie one after the other in flat arrays, as in PatchRowRelaxation.
    /// </summary>
    internal sealed class PatchShapeProjection
    {
        // Variables                                                                                                                
        private const double Rate = 0.9;
        private readonly double[] _x;
        private readonly double[] _normals;
        private readonly double _orientation;
        private readonly int _start;
        private readonly int[] _cells;
        private readonly int[] _edges;
        private readonly List<(int A, int B, int C)> _lines;
        private readonly List<(int Wall, int Inner, double[] Tangent, int A, int B)> _walls;
        private readonly int[][] _curves;
        private readonly double[][] _axes;
        private readonly double[] _radii;
        private readonly double[][] _boundary;
        private readonly double _aim;
        private readonly bool _window;
        private readonly bool _recover;
        private readonly bool _untangle;
        private readonly double[] _pitch;
        // The sweep after the one that last moved the node
        private readonly int[] _changed;
        private int _iteration;
        private double _jump;


        // Properties                                                                                                               
        /// <summary>The largest ratio of two edges of a cell; it is lowered as an untangled mesh unfolds.</summary>
        public double Target { get; private set; }


        // Constructor                                                                                                              
        public PatchShapeProjection(double[][] xyz, double[][] normals, double orientation, int[][] cells, int start,
                                    List<(int A, int B, int C)> lines,
                                    List<(int Wall, int Inner, double[] Tangent, int A, int B)> walls, int[][] curves,
                                    double[][] axes, double[] radii, double[][] boundary, double target, double aim,
                                    double jump, bool window, bool recover, bool untangle)
        {
            _x = new double[3 * xyz.Length];
            CopyFrom(xyz);
            _normals = new double[3 * xyz.Length];
            for (int i = 0; i < xyz.Length; i++) Array.Copy(normals[i], 0, _normals, 3 * i, 3);
            _orientation = orientation;
            _start = start;
            _cells = new int[4 * cells.Length];
            HashSet<(int, int)> edges = new HashSet<(int, int)>();
            for (int i = 0; i < cells.Length; i++)
            {
                for (int j = 0; j < 4; j++)
                {
                    int a = cells[i][j];
                    int b = cells[i][(j + 1) % 4];
                    _cells[4 * i + j] = a;
                    edges.Add(a < b ? (a, b) : (b, a));
                }
            }
            _edges = new int[2 * edges.Count];
            int n = 0;
            foreach (var edge in edges)
            {
                _edges[n++] = edge.Item1;
                _edges[n++] = edge.Item2;
            }
            _lines = lines;
            _walls = walls;
            _curves = curves;
            _axes = axes;
            _radii = radii;
            _boundary = boundary;
            Target = target;
            _aim = aim;
            _jump = jump;
            _window = window;
            _recover = recover;
            _untangle = untangle;
            _pitch = new double[xyz.Length];
            _changed = new int[xyz.Length];
        }


        // Methods                                                                                                                  
        public void CopyFrom(double[][] xyz)
        {
            for (int i = 0; i < xyz.Length; i++) Array.Copy(xyz[i], 0, _x, 3 * i, 3);
        }
        public void CopyTo(double[][] xyz)
        {
            for (int i = 0; i < xyz.Length; i++) Array.Copy(_x, 3 * i, xyz[i], 0, 3);
        }
        /// <summary>
        /// One sweep over the curves, the walls, the rows and the cells; false when an edge has no length. On a stretched
        /// mesh with free curves no pitch falls far below the longest edge at its node.
        /// </summary>
        public bool Sweep(int iteration, bool stretched)
        {
            _iteration = iteration;
            if (_untangle)
            {
                // Unfold the layout first, then tighten the shape and spacing targets.
                double fraction = Math.Min(1, Math.Max(0, (iteration - 160) / 260.0));
                Target = 3.16 + (1 - fraction) * 9;
                _jump = 1.91 + (1 - fraction) * 18;
            }
            SetPitches(stretched);
            ProjectWalls();
            foreach (var line in _lines)
            {
                if (_changed[line.A] < iteration && _changed[line.B] < iteration && _changed[line.C] < iteration) continue;
                double u = GetDistance(line.A, line.B);
                double v = GetDistance(line.C, line.B);
                Limit(line.A, line.B, line.C, line.B, u, v, _jump);
            }
            double aspect = _untangle ? 0.13 + 0.10 * Math.Min(1, iteration / 300.0) : 0;
            double cosine = _untangle ? 0.38 * Math.Min(1, Math.Max(0, (iteration - 160) / 300.0)) : _aim;
            for (int i = 0; i < _cells.Length; i += 4)
            {
                if (_changed[_cells[i]] < iteration && _changed[_cells[i + 1]] < iteration &&
                    _changed[_cells[i + 2]] < iteration && _changed[_cells[i + 3]] < iteration) continue;
                if (!IsMet(i, cosine, aspect) && !ProjectCell(i, cosine, aspect)) return false;
            }
            return true;
        }
        private void SetPitches(bool stretched)
        {
            for (int i = 0; i < _pitch.Length; i++)
                _pitch[i] = i >= _start || (_curves != null && _axes[i] != null) ? double.MaxValue : 0;
            for (int e = 0; e < _edges.Length; e += 2)
            {
                int a = _edges[e];
                int b = _edges[e + 1];
                double length = GetDistance(a, b);
                length *= length;
                if (length < _pitch[a]) _pitch[a] = length;
                if (length < _pitch[b]) _pitch[b] = length;
            }
            if (_curves != null)
            {
                for (int i = 0; i < _start; i++) _pitch[i] *= 0.5;
                foreach (var row in _curves)
                {
                    for (int j = 1; j + 1 < row.Length; j++)
                    {
                        int a = row[j - 1], b = row[j], c = row[j + 1];
                        Limit(a, b, c, b, GetDistance(a, b), GetDistance(b, c), _jump);
                    }
                }
                if (_recover || stretched)
                {
                    double share = _recover ? 0.30 : 0.10;
                    for (int e = 0; e < _edges.Length; e += 2)
                    {
                        int a = _edges[e];
                        int b = _edges[e + 1];
                        double length = share * GetDistance(a, b);
                        length *= length;
                        if (a >= _start && length > _pitch[a]) _pitch[a] = length;
                        if (b >= _start && length > _pitch[b]) _pitch[b] = length;
                    }
                }
            }
            if (!_untangle) return;
            for (int i = 0; i < _cells.Length; i += 4)
            {
                double reach = 0;
                for (int j = 0; j < 4; j++)
                    reach = Math.Max(reach, GetDistance(_cells[i + j], _cells[i + (j + 1) % 4]));
                for (int j = 0; j < 4; j++)
                {
                    int a = _cells[i + j];
                    if (a >= _start || _axes[a] != null) _pitch[a] = Math.Max(_pitch[a], 0.09 * reach * reach);
                }
            }
        }
        private void ProjectWalls()
        {
            foreach (var wall in _walls)
            {
                int i = wall.Wall;
                int node = wall.Inner;
                double[] tangent = wall.Tangent;
                double along = 0;
                for (int k = 0; k < 3; k++) along += tangent[k] * (_x[3 * node + k] - _x[3 * i + k]);
                double error = Math.Abs(along) - (_window ? 0.06 : 0.16) * GetDistance(i, node);
                if (error <= 0) continue;
                double weight = _window ? 0.14 * Math.Max(0.08, 1 - _iteration / 232.0) :
                                          0.1 * Math.Max(0, 1 - _iteration / 165.0);
                if (_curves != null)
                {
                    weight = _recover ? 0.12 * Math.Max(0, 1 - _iteration / 132.0) :
                                        0.30 * Math.Max(0.25, 1 - _iteration / 360.0);
                    if (_axes[i] != null)
                        Move(i, tangent[0], tangent[1], tangent[2], 0.45 * weight * Math.Sign(along) * error / _pitch[i]);
                }
                Move(node, tangent[0], tangent[1], tangent[2], -weight * Math.Sign(along) * error / _pitch[node]);
            }
        }
        /// <summary>
        /// Whether no constraint of the cell asks for a move: the tests of ProjectCell for the four corners at once.
        /// </summary>
        private bool IsMet(int cell, double cosine, double aspect)
        {
            int a = 3 * _cells[cell];
            int b = 3 * _cells[cell + 1];
            int c = 3 * _cells[cell + 2];
            int d = 3 * _cells[cell + 3];
            Vector256<double> x = Vector256.Create(_x[a], _x[b], _x[c], _x[d]);
            Vector256<double> y = Vector256.Create(_x[a + 1], _x[b + 1], _x[c + 1], _x[d + 1]);
            Vector256<double> z = Vector256.Create(_x[a + 2], _x[b + 2], _x[c + 2], _x[d + 2]);
            Vector256<long> toNext = Vector256.Create(1L, 2, 3, 0);
            Vector256<long> toLast = Vector256.Create(3L, 0, 1, 2);
            Vector256<double> nextX = Vector256.Shuffle(x, toNext) - x;
            Vector256<double> nextY = Vector256.Shuffle(y, toNext) - y;
            Vector256<double> nextZ = Vector256.Shuffle(z, toNext) - z;
            Vector256<double> u = Vector256.Sqrt(nextX * nextX + nextY * nextY + nextZ * nextZ);
            Vector256<double> v = Vector256.Shuffle(u, toLast);
            Vector256<double> opposite = Vector256.Shuffle(u, Vector256.Create(2L, 3, 0, 1));
            if (!Vector256.GreaterThanAll(u * v, Vector256<double>.Zero)) return false;
            if (!Vector256.LessThanOrEqualAll(Vector256.Max(u, v), Target * Vector256.Min(u, v))) return false;
            if (!Vector256.LessThanOrEqualAll(Vector256.Max(u, opposite), Target * Vector256.Min(u, opposite))) return false;
            Vector256<double> lastX = Vector256.Shuffle(x, toLast) - x;
            Vector256<double> lastY = Vector256.Shuffle(y, toLast) - y;
            Vector256<double> lastZ = Vector256.Shuffle(z, toLast) - z;
            Vector256<double> normalX = Vector256.Create(_normals[a], _normals[b], _normals[c], _normals[d]);
            Vector256<double> normalY = Vector256.Create(_normals[a + 1], _normals[b + 1], _normals[c + 1], _normals[d + 1]);
            Vector256<double> normalZ = Vector256.Create(_normals[a + 2], _normals[b + 2], _normals[c + 2], _normals[d + 2]);
            Vector256<double> dot = nextX * lastX + nextY * lastY + nextZ * lastZ;
            Vector256<double> cross = nextX * (lastY * normalZ - lastZ * normalY) + nextY * (lastZ * normalX - lastX * normalZ) +
                                      nextZ * (lastX * normalY - lastY * normalX);
            Vector256<double> error = cosine * Vector256.Abs(dot) + aspect * (u * u + v * v) - _orientation * cross;
            return Vector256.LessThanOrEqualAll(error, Vector256<double>.Zero);
        }
        private bool ProjectCell(int cell, double cosine, double aspect)
        {
            for (int j = 0; j < 4; j++)
            {
                int a = _cells[cell + (j + 1) % 4];
                int b = _cells[cell + j];
                int c = _cells[cell + (j + 3) % 4];
                int d = _cells[cell + (j + 2) % 4];
                double u = GetDistance(a, b);
                double v = GetDistance(c, b);
                if (!(u * v > 0)) return false;
                Limit(a, b, c, b, u, v, Target);
                if (j < 2) Limit(a, b, c, d, u, GetDistance(c, d), Target);
                // The signed area must exceed the cosine times the absolute dot product.
                // Its gradient also works when a trial vertex crosses the adjacent edge.
                double nx = _normals[3 * b], ny = _normals[3 * b + 1], nz = _normals[3 * b + 2];
                double ax = _x[3 * a] - _x[3 * b], ay = _x[3 * a + 1] - _x[3 * b + 1], az = _x[3 * a + 2] - _x[3 * b + 2];
                double cx = _x[3 * c] - _x[3 * b], cy = _x[3 * c + 1] - _x[3 * b + 1], cz = _x[3 * c + 2] - _x[3 * b + 2];
                double dot = ax * cx + ay * cy + az * cz;
                double cross = ax * (cy * nz - cz * ny) + ay * (cz * nx - cx * nz) + az * (cx * ny - cy * nx);
                double error = cosine * Math.Abs(dot) + aspect * (u * u + v * v) - _orientation * cross;
                if (error <= 0) continue;
                double slope = cosine * Math.Sign(dot);
                double gax = _orientation * (cy * nz - cz * ny) - slope * cx - 2 * aspect * ax;
                double gay = _orientation * (cz * nx - cx * nz) - slope * cy - 2 * aspect * ay;
                double gaz = _orientation * (cx * ny - cy * nx) - slope * cz - 2 * aspect * az;
                double gcx = _orientation * (az * ny - ay * nz) - slope * ax - 2 * aspect * cx;
                double gcy = _orientation * (ax * nz - az * nx) - slope * ay - 2 * aspect * cy;
                double gcz = _orientation * (ay * nx - ax * ny) - slope * az - 2 * aspect * cz;
                double pa = _pitch[a], pb = _pitch[b], pc = _pitch[c];
                double denominator = pa * gax * gax + pc * gcx * gcx + pb * (gax + gcx) * (gax + gcx) +
                                     pa * gay * gay + pc * gcy * gcy + pb * (gay + gcy) * (gay + gcy) +
                                     pa * gaz * gaz + pc * gcz * gcz + pb * (gaz + gcz) * (gaz + gcz);
                if (!(denominator > 0)) continue;
                double step = Rate * error / denominator;
                Move(a, gax, gay, gaz, step);
                Move(c, gcx, gcy, gcz, step);
                Move(b, gax + gcx, gay + gcy, gaz + gcz, -step);
            }
            return true;
        }
        /// <summary>
        /// Moves the nodes of the edges from a to b and from c to d, of the lengths u and v, towards a ratio of max.
        /// </summary>
        private void Limit(int a, int b, int c, int d, double u, double v, double max)
        {
            if (u < v)
            {
                (a, b, c, d) = (c, d, a, b);
                (u, v) = (v, u);
            }
            if (u <= max * v || !(v > 0)) return;
            double denominator = _pitch[a] + _pitch[b] + max * max * (_pitch[c] + _pitch[d]);
            if (!(denominator > 0)) return;
            double step = (max == _jump ? Rate * 0.32 : Rate) * (u - max * v) / denominator;
            double ax = (_x[3 * a] - _x[3 * b]) / u;
            double ay = (_x[3 * a + 1] - _x[3 * b + 1]) / u;
            double az = (_x[3 * a + 2] - _x[3 * b + 2]) / u;
            double cx = (_x[3 * c] - _x[3 * d]) / v;
            double cy = (_x[3 * c + 1] - _x[3 * d + 1]) / v;
            double cz = (_x[3 * c + 2] - _x[3 * d + 2]) / v;
            Move(a, ax, ay, az, -step);
            Move(b, ax, ay, az, step);
            Move(c, cx, cy, cz, max * step);
            Move(d, cx, cy, cz, -max * step);
        }
        private void Move(int i, double gx, double gy, double gz, double factor)
        {
            int n = 3 * i;
            if (i < _start)
            {
                double[] axis = _axes[i];
                if (axis == null) return;
                double[] origin = _boundary[i];
                double amount = factor * _pitch[i] * (axis[0] * gx + axis[1] * gy + axis[2] * gz);
                double progress = axis[0] * _x[n] + axis[1] * _x[n + 1] + axis[2] * _x[n + 2] -
                                  (axis[0] * origin[0] + axis[1] * origin[1] + axis[2] * origin[2]);
                amount = Math.Max(-_radii[i] - progress, Math.Min(_radii[i] - progress, amount));
                for (int k = 0; k < 3; k++) _x[n + k] += amount * axis[k];
            }
            else
            {
                double off = _normals[n] * gx + _normals[n + 1] * gy + _normals[n + 2] * gz;
                double scale = factor * _pitch[i];
                _x[n] += scale * (gx - off * _normals[n]);
                _x[n + 1] += scale * (gy - off * _normals[n + 1]);
                _x[n + 2] += scale * (gz - off * _normals[n + 2]);
            }
            _changed[i] = _iteration + 1;
        }
        private double GetDistance(int a, int b)
        {
            a *= 3;
            b *= 3;
            double x = _x[b] - _x[a];
            double y = _x[b + 1] - _x[a + 1];
            double z = _x[b + 2] - _x[a + 2];
            return Math.Sqrt(x * x + y * y + z * z);
        }
    }
}
