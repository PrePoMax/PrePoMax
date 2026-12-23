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

namespace CaeMesh
{
    /// <summary>
    /// Nonlinear conjugate gradients that straighten the rows of a patch mesh and even their spacing, on the tangent planes
    /// of its inner nodes and the tangents of its free curves. The coordinates lie one after the other in flat arrays, for
    /// this is the innermost loop of the meshing of curved faces.
    /// </summary>
    internal sealed class PatchRowRelaxation
    {
        // Variables                                                                                                                
        private const int MaxNumOfHalvings = 25;
        private readonly bool _polish;
        private readonly bool _repair;
        private readonly bool _scalloped;
        private readonly bool _fixedRim;
        private readonly bool _hasCurves;
        private readonly double _ceiling;
        private readonly double _weightScale;
        private readonly double _sign;
        private readonly int _begin;
        private readonly int _start;
        private readonly double[] _x;
        private readonly double[] _gradient;
        private readonly double[] _normals;
        private readonly double[] _scale;
        private readonly double[][] _axes;
        private readonly int[] _cells;
        private readonly int[] _bends;
        private readonly double[] _bendTargets;
        private readonly List<(int Wall, int Inner, double[] Tangent, int A, int B)> _walls;
        private double _energy;


        // Constructor                                                                                                              
        public PatchRowRelaxation(double[][] xyz, double[][] normals, double sign, int[][] cells,
                                  List<(int A, int B, int C)> lines, double[] allowed,
                                  List<(int Wall, int Inner, double[] Tangent, int A, int B)> walls, double[][] axes,
                                  double[] scale, int begin, int start, double initial, int stage, bool hasCurves,
                                  bool scalloped, bool polish)
        {
            _polish = polish;
            _repair = stage > 0;
            _scalloped = scalloped;
            _hasCurves = hasCurves;
            // On a recovered face with fixed edges, straightening the rows alone can
            // concentrate skew into a few corners. Keep the final fit above its initial
            // minimum and spread the correction across neighbouring rows.
            _fixedRim = !polish && !_repair && !hasCurves && !scalloped;
            // Protect the current worst corner as well as an absolute angle threshold.
            _weightScale = stage < 3 ? 0.1 : stage < 6 ? 1 : stage < 9 ? 8 : stage < 12 ? 32 : 120;
            double skew = Math.Sqrt(Math.Max(0, 1 - initial * initial));
            _ceiling = 0.639;
            if (_fixedRim) _ceiling = Math.Min(_ceiling, Math.Max(0.50, skew - 0.05));
            if (hasCurves || scalloped)
                _ceiling = Math.Min(_ceiling, scalloped ? Math.Max(0.43, skew - 0.045) : Math.Max(0.57, skew - 0.012));
            if (polish) _ceiling = Math.Min(0.594, Math.Max(0.34, skew - 0.034));
            //
            _sign = sign;
            _begin = begin;
            _start = start;
            _axes = axes;
            _scale = scale;
            _walls = walls;
            _x = Flatten(xyz);
            _normals = Flatten(normals);
            _gradient = new double[_x.Length];
            _cells = new int[4 * cells.Length];
            for (int i = 0; i < cells.Length; i++)
                for (int j = 0; j < 4; j++) _cells[4 * i + j] = 3 * cells[i][j];
            _bends = new int[3 * lines.Count];
            _bendTargets = new double[lines.Count];
            for (int i = 0; i < lines.Count; i++)
            {
                _bends[3 * i] = 3 * lines[i].A;
                _bends[3 * i + 1] = 3 * lines[i].B;
                _bends[3 * i + 2] = 3 * lines[i].C;
                if (polish) _bendTargets[i] = allowed[i];
            }
        }


        // Methods                                                                                                                  
        private static double[] Flatten(double[][] points)
        {
            double[] flat = new double[3 * points.Length];
            for (int i = 0; i < points.Length; i++) Array.Copy(points[i], 0, flat, 3 * i, 3);
            return flat;
        }
        /// <summary>The points moved by at most the given number of iterations; the fixed ones are not copied.</summary>
        public double[][] Run(double[][] xyz, int maxNumOfIterations)
        {
            // Backtracking, with a restart on a non-descent direction. A displacement is scaled by the shortest edge at its
            // node, to handle fine bands and ordinary rows together
            int numOfNodes = xyz.Length;
            double[] direction = new double[_x.Length];
            double[] last = new double[_x.Length];
            double[] from = new double[_x.Length];
            double previous = 0;
            int numOfHalvings = 0;
            for (int iter = 0; iter < maxNumOfIterations; iter++)
            {
                double old = Evaluate(true, double.PositiveInfinity);
                double norm = 0, change = 0;
                for (int i = _begin; i < numOfNodes; i++)
                {
                    int n = 3 * i;
                    double gx = _gradient[n], gy = _gradient[n + 1], gz = _gradient[n + 2], off = 0;
                    if (i < _start)
                    {
                        double[] axis = _axes[i];
                        if (axis == null) continue;
                        double tangent = gx * axis[0] + gy * axis[1] + gz * axis[2];
                        gx = tangent * axis[0];
                        gy = tangent * axis[1];
                        gz = tangent * axis[2];
                    }
                    else off = gx * _normals[n] + gy * _normals[n + 1] + gz * _normals[n + 2];
                    gx = (gx - off * _normals[n]) * _scale[i];
                    gy = (gy - off * _normals[n + 1]) * _scale[i];
                    gz = (gz - off * _normals[n + 2]) * _scale[i];
                    _gradient[n] = gx;
                    _gradient[n + 1] = gy;
                    _gradient[n + 2] = gz;
                    norm += gx * gx + gy * gy + gz * gz;
                    change += gx * last[n] + gy * last[n + 1] + gz * last[n + 2];
                }
                if (!(norm > 1E-14) || double.IsInfinity(norm)) break;
                double beta = previous > 0 ? Math.Min(1.5, Math.Max(0, (norm - change) / previous)) : 0;
                previous = norm;
                double descent = 0;
                for (int i = _begin; i < numOfNodes; i++)
                {
                    int n = 3 * i;
                    descent += _gradient[n] * direction[n] + _gradient[n + 1] * direction[n + 1] +
                               _gradient[n + 2] * direction[n + 2];
                }
                if (descent * beta >= norm) beta = 0;
                double limit = 0;
                for (int i = _begin; i < numOfNodes; i++)
                {
                    if (i < _start && _axes[i] == null) continue;
                    int n = 3 * i;
                    double square = 0;
                    for (int k = n; k < n + 3; k++)
                    {
                        last[k] = _gradient[k];
                        direction[k] = beta * direction[k] - _gradient[k];
                        square += direction[k] * direction[k];
                    }
                    limit = Math.Max(limit, square);
                }
                // The step is halved about as often as in the iteration before, so one halving less is tried first
                double step = Math.Min(1, 0.35 / Math.Sqrt(limit)) * Math.Pow(0.5, Math.Max(0, numOfHalvings - 1));
                numOfHalvings = Math.Max(0, numOfHalvings - 1);
                Array.Copy(_x, from, _x.Length);
                bool accepted = false;
                while (!accepted && numOfHalvings < MaxNumOfHalvings)
                {
                    Move(from, direction, step);
                    accepted = Evaluate(false, old) < old;
                    if (accepted) break;
                    step *= 0.5;
                    numOfHalvings++;
                }
                if (!accepted)
                {
                    Array.Copy(from, _x, _x.Length);
                    break;
                }
            }
            double[][] moved = (double[][])xyz.Clone();
            for (int i = _begin; i < numOfNodes; i++) moved[i] = new double[] { _x[3 * i], _x[3 * i + 1], _x[3 * i + 2] };
            return moved;
        }
        private void Move(double[] from, double[] direction, double step)
        {
            for (int i = _begin; i < _scale.Length; i++)
            {
                double factor = step * _scale[i];
                for (int k = 3 * i; k < 3 * i + 3; k++) _x[k] = from[k] + factor * direction[k];
            }
        }
        /// <summary>
        /// The energy and, where asked for, half its derivative. No term is negative, so the sum stops once it reaches the
        /// bound.
        /// </summary>
        private double Evaluate(bool gradient, double bound)
        {
            _energy = 0;
            if (gradient) Array.Clear(_gradient, 0, _gradient.Length);
            double[] x = _x;
            double sideLimit = _repair ? 3.406 : _polish ? 2.92 : 3.04;
            double sideWeight = _repair ? 1940 * _weightScale : _polish ? 92 : 48;
            for (int i = 0; i < _cells.Length; i += 4)
            {
                int a = _cells[i], b = _cells[i + 1], c = _cells[i + 2], d = _cells[i + 3];
                double abx = x[b] - x[a], aby = x[b + 1] - x[a + 1], abz = x[b + 2] - x[a + 2];
                double bcx = x[c] - x[b], bcy = x[c + 1] - x[b + 1], bcz = x[c + 2] - x[b + 2];
                double cdx = x[d] - x[c], cdy = x[d + 1] - x[c + 1], cdz = x[d + 2] - x[c + 2];
                double dax = x[a] - x[d], day = x[a + 1] - x[d + 1], daz = x[a + 2] - x[d + 2];
                double ab = Math.Sqrt(abx * abx + aby * aby + abz * abz);
                double bc = Math.Sqrt(bcx * bcx + bcy * bcy + bcz * bcz);
                double cd = Math.Sqrt(cdx * cdx + cdy * cdy + cdz * cdz);
                double da = Math.Sqrt(dax * dax + day * day + daz * daz);
                if (_repair)
                {
                    AddRepairCorner(b, a, d, abx, aby, abz, -dax, -day, -daz, ab, da, gradient);
                    AddRepairCorner(c, b, a, bcx, bcy, bcz, -abx, -aby, -abz, bc, ab, gradient);
                    AddRepairCorner(d, c, b, cdx, cdy, cdz, -bcx, -bcy, -bcz, cd, bc, gradient);
                    AddRepairCorner(a, d, c, dax, day, daz, -cdx, -cdy, -cdz, da, cd, gradient);
                }
                else
                {
                    AddCorner(b, a, d, abx, aby, abz, -dax, -day, -daz, ab, da, gradient);
                    AddCorner(c, b, a, bcx, bcy, bcz, -abx, -aby, -abz, bc, ab, gradient);
                    AddCorner(d, c, b, cdx, cdy, cdz, -bcx, -bcy, -bcz, cd, bc, gradient);
                    AddCorner(a, d, c, dax, day, daz, -cdx, -cdy, -cdz, da, cd, gradient);
                }
                if (IsApart(ab, cd, sideLimit))
                    AddRatio(a, b, c, d, -abx, -aby, -abz, -cdx, -cdy, -cdz, ab, cd, sideLimit, sideWeight, gradient);
                if (IsApart(bc, da, sideLimit))
                    AddRatio(b, c, d, a, -bcx, -bcy, -bcz, -dax, -day, -daz, bc, da, sideLimit, sideWeight, gradient);
                if (!(_energy < bound)) return _energy;
            }
            for (int i = 0; i < _bendTargets.Length; i++)
            {
                AddBend(_bends[3 * i], _bends[3 * i + 1], _bends[3 * i + 2], _bendTargets[i], gradient);
                if (!(_energy < bound)) return _energy;
            }
            foreach (var wall in _walls)
            {
                int i = 3 * wall.Inner, b = 3 * wall.Wall;
                if (_hasCurves)
                {
                    int a = 3 * wall.A, c = 3 * wall.B;
                    double px = x[a] - x[b], py = x[a + 1] - x[b + 1], pz = x[a + 2] - x[b + 2];
                    double qx = x[b] - x[c], qy = x[b + 1] - x[c + 1], qz = x[b + 2] - x[c + 2];
                    double v = Math.Sqrt(px * px + py * py + pz * pz), w = Math.Sqrt(qx * qx + qy * qy + qz * qz);
                    if (IsApart(v, w, 1.86)) AddRatio(a, b, b, c, px, py, pz, qx, qy, qz, v, w, 1.86, 2.5, gradient);
                }
                double[] dir = wall.Tangent;
                double ix = x[i] - x[b], iy = x[i + 1] - x[b + 1], iz = x[i + 2] - x[b + 2];
                double u = Math.Sqrt(ix * ix + iy * iy + iz * iz);
                double h = (dir[0] * x[i] + dir[1] * x[i + 1] + dir[2] * x[i + 2] -
                            (dir[0] * x[b] + dir[1] * x[b + 1] + dir[2] * x[b + 2])) / u;
                if (double.IsNaN(h) || double.IsInfinity(h)) return double.PositiveInfinity;
                double excess = Math.Max(0, Math.Abs(h) - (_polish ? 0.071 : _fixedRim ? 0.09 : 0.16));
                double strict = _polish ? 19.0 : _fixedRim ? 2 : 1.4;
                _energy += 0.28 * h * h + strict * excess * excess;
                if (!gradient) continue;
                double weight = (0.28 * h + strict * Math.Sign(h) * excess) / u;
                AddOpposite(i, b, weight * (dir[0] - h * ix / u), weight * (dir[1] - h * iy / u),
                            weight * (dir[2] - h * iz / u));
            }
            return _energy;
        }
        private static bool IsApart(double u, double w, double limit)
        {
            return !(Math.Max(u, w) <= limit * Math.Min(u, w) && u > 0 && w > 0) || double.IsInfinity(u) || double.IsInfinity(w);
        }
        // Log ratios give scale invariance. The first length is that of the vector p from b to a, the second that of the
        // vector q from e to c
        private void AddRatio(int a, int b, int c, int e, double px, double py, double pz, double qx, double qy, double qz,
                              double u, double w, double limit, double weight, bool gradient)
        {
            if (!(u > 0 && w > 0) || double.IsInfinity(u) || double.IsInfinity(w))
            {
                _energy = double.PositiveInfinity;
                return;
            }
            double excess = u > w ? Math.Log(u / (limit * w)) : Math.Log(limit * u / w);
            _energy += weight * excess * excess;
            if (!gradient) return;
            double p = weight * excess / (u * u), q = weight * excess / (w * w);
            AddOpposite(a, b, p * px, p * py, p * pz);
            AddOpposite(e, c, q * qx, q * qy, q * qz);
        }
        private void AddOpposite(int a, int b, double vx, double vy, double vz)
        {
            double[] g = _gradient;
            g[a] += vx;
            g[a + 1] += vy;
            g[a + 2] += vz;
            g[b] -= vx;
            g[b + 1] -= vy;
            g[b + 2] -= vz;
        }
        private void AddAtCorner(int a, int b, int c, double lx, double ly, double lz, double rx, double ry, double rz)
        {
            double[] g = _gradient;
            g[a] += lx;
            g[a + 1] += ly;
            g[a + 2] += lz;
            g[b] -= lx + rx;
            g[b + 1] -= ly + ry;
            g[b + 2] -= lz + rz;
            g[c] += rx;
            g[c + 1] += ry;
            g[c + 2] += rz;
        }
        // The corner at b between the vectors p to a and q to c, of the lengths u and w
        private void AddCorner(int a, int b, int c, double px, double py, double pz, double qx, double qy, double qz,
                               double u, double w, bool gradient)
        {
            double limit = _polish ? 2.92 : 3.04;
            if (IsApart(u, w, limit))
                AddRatio(a, b, c, b, px, py, pz, qx, qy, qz, u, w, limit, _polish ? 92 : 48, gradient);
            double h = (px * qx + py * qy + pz * qz) / (u * w);
            if (double.IsNaN(h) || double.IsInfinity(h))
            {
                _energy = double.PositiveInfinity;
                return;
            }
            // Recover the common skew as well as the worst cell. A steeper
            // penalty protects angles near the minimum acceptable corner sine.
            double steep = _polish ? 17 : 3;
            double abs = Math.Abs(h);
            double mid = Math.Max(0, abs - 0.40), high = Math.Max(0, abs - (_polish ? 0.548 : 0.57));
            double peak = Math.Max(0, abs - _ceiling);
            _energy += 0.014 * h * h + 0.10 * mid * mid + steep * high * high + 72 * peak * peak;
            if (!gradient) return;
            AddCosine(a, b, c, px, py, pz, qx, qy, qz, u, w, h,
                      0.014 * h + Math.Sign(h) * (0.10 * mid + steep * high + 72 * peak));
        }
        private void AddCosine(int a, int b, int c, double px, double py, double pz, double qx, double qy, double qz,
                               double u, double w, double h, double p)
        {
            double mx = px / u, my = py / u, mz = pz / u, nx = qx / w, ny = qy / w, nz = qz / w;
            AddAtCorner(a, b, c, (nx - h * mx) * p / u, (ny - h * my) * p / u, (nz - h * mz) * p / u,
                        (mx - h * nx) * p / w, (my - h * ny) * p / w, (mz - h * nz) * p / w);
        }
        // Use signed sine for folded corners. The scaled determinant also penalizes a long,
        // thin rectangle where both directions are perpendicular but the pitch is mismatched.
        private void AddRepairCorner(int a, int b, int c, double px, double py, double pz, double qx, double qy, double qz,
                                     double u, double w, bool gradient)
        {
            if (IsApart(u, w, 2.96)) AddRatio(a, b, c, b, px, py, pz, qx, qy, qz, u, w, 2.96, 42, gradient);
            double mx = _normals[b], my = _normals[b + 1], mz = _normals[b + 2];
            double lx = qy * mz - qz * my, ly = qz * mx - qx * mz, lz = qx * my - qy * mx;
            double det = px * lx + py * ly + pz * lz;
            double denom = u * u + w * w;
            if (!(u > 0 && w > 0))
            {
                _energy = double.PositiveInfinity;
                return;
            }
            double sine = _sign * det / (u * w);
            double quality = _sign * det / denom;
            double deficit = Math.Max(0, 0.261 - quality);
            double skew = Math.Max(0, 0.795 - sine);
            double extreme = Math.Max(0, 0.666 - sine);
            _energy += 400 * deficit * deficit + 200 * skew * skew + 7600 * _weightScale * extreme * extreme;
            if (IsApart(u, w, 3.406))
                AddRatio(a, b, c, b, px, py, pz, qx, qy, qz, u, w, 3.406, 1940 * _weightScale, gradient);
            if (!gradient || deficit == 0 && skew == 0) return;
            double slope = -400 * deficit / denom;
            double angle = -(200 * skew + 7600 * _weightScale * extreme) / (u * w);
            double sum = slope + angle;
            double left = 2 * slope * quality + angle * sine * w / u, right = 2 * slope * quality + angle * sine * u / w;
            AddAtCorner(a, b, c, sum * (_sign * lx) - px * left, sum * (_sign * ly) - py * left, sum * (_sign * lz) - pz * left,
                        sum * (_sign * (pz * my - py * mz)) - qx * right, sum * (_sign * (px * mz - pz * mx)) - qy * right,
                        sum * (_sign * (py * mx - px * my)) - qz * right);
        }
        private void AddBend(int a, int b, int c, double targetCosine, bool gradient)
        {
            double[] x = _x;
            double px = x[a] - x[b], py = x[a + 1] - x[b + 1], pz = x[a + 2] - x[b + 2];
            double qx = x[c] - x[b], qy = x[c + 1] - x[b + 1], qz = x[c + 2] - x[b + 2];
            double u = Math.Sqrt(px * px + py * py + pz * pz), w = Math.Sqrt(qx * qx + qy * qy + qz * qz);
            // A tighter bound for consecutive intervals of a regular row
            double limit = _polish ? 1.74 : _fixedRim ? 1.73 : 1.83;
            if (IsApart(u, w, limit))
                AddRatio(a, b, c, b, px, py, pz, qx, qy, qz, u, w, limit, _polish ? 28 : 6, gradient);
            double h = (px * qx + py * qy + pz * qz) / (u * w);
            if (double.IsNaN(h) || double.IsInfinity(h))
            {
                _energy = double.PositiveInfinity;
                return;
            }
            double error = _polish ? Math.Max(0, targetCosine + h) : _scalloped ? Math.Max(0, 0.919 + h) : 0;
            double penalty = _polish ? 14 : 1.35;
            _energy += (_scalloped ? 0.045 : 0.055) * (1 + h) + penalty * error * error;
            if (gradient)
                AddCosine(a, b, c, px, py, pz, qx, qy, qz, u, w, h, (_scalloped ? 0.0225 : 0.0275) + penalty * error);
        }
    }
}
