// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Runtime.Intrinsics;

namespace CaeMesh
{
    /// <summary>
    /// The corners of quads and triangles in a plane that one node changes, measured for four positions of the node at once
    /// as QuadSmoothing measures them for one. Both sides of a corner are kept as a constant part and the sign the position
    /// of the node takes in them, 0 for a side the node does not change.
    /// </summary>
    internal sealed class QuadPlaneStencil
    {
        // Variables                                                                                                                
        private const int NumOfValues = 6;
        private static readonly double TriangleScale = 2 / Math.Sqrt(3);
        private static readonly double SqrtThree = Math.Sqrt(3);
        private readonly double[][] _points;
        private readonly double _orientation;
        private double[] _values;
        private bool[] _isTriangle;
        private int _numOfCorners;


        // Constructor                                                                                                              
        public QuadPlaneStencil(double[][] points, double orientation)
        {
            _points = points;
            _orientation = orientation;
            _values = new double[NumOfValues * 24];
            _isTriangle = new bool[24];
        }


        // Methods                                                                                                                  
        public void Load(int node, int[][] elements, int[] cornerElements, int[] cornerIndices, int start, int end)
        {
            _numOfCorners = end - start;
            if (_numOfCorners > _isTriangle.Length)
            {
                _values = new double[NumOfValues * 2 * _numOfCorners];
                _isTriangle = new bool[2 * _numOfCorners];
            }
            for (int i = 0; i < _numOfCorners; i++)
            {
                int[] element = elements[cornerElements[start + i]];
                int n = element.Length, c = cornerIndices[start + i];
                int corner = element[c];
                Span<double> values = new Span<double>(_values, NumOfValues * i, NumOfValues);
                LoadSide(node, corner, element[c + 1 == n ? 0 : c + 1], values);
                LoadSide(node, corner, element[c == 0 ? n - 1 : c - 1], values.Slice(3));
                _isTriangle[i] = n == 3;
            }
        }
        private void LoadSide(int node, int from, int to, Span<double> values)
        {
            double x = 0, y = 0, sign = 0;
            if (to != node)
            {
                x = _points[to][0];
                y = _points[to][1];
            }
            else sign++;
            if (from != node)
            {
                x -= _points[from][0];
                y -= _points[from][1];
            }
            else sign--;
            values[0] = x;
            values[1] = y;
            values[2] = sign;
        }
        private void GetSides(int corner, Vector256<double> x, Vector256<double> y, out Vector256<double> ax,
                              out Vector256<double> ay, out Vector256<double> bx, out Vector256<double> by)
        {
            ReadOnlySpan<double> values = new ReadOnlySpan<double>(_values, NumOfValues * corner, NumOfValues);
            ax = Vector256.Create(values[0]) + values[2] * x;
            ay = Vector256.Create(values[1]) + values[2] * y;
            bx = Vector256.Create(values[3]) + values[5] * x;
            by = Vector256.Create(values[4]) + values[5] * y;
        }
        /// <summary>
        /// The worst scaled Jacobian of the corners for each of the four positions of the node, and their condition energy.
        /// </summary>
        public void Measure(Vector256<double> x, Vector256<double> y, out Vector256<double> min, out Vector256<double> energy)
        {
            double[] values = _values;
            Vector256<double> zero = Vector256<double>.Zero, folded = Vector256.Create(-1.0);
            Vector256<double> infinity = Vector256.Create(double.PositiveInfinity);
            Vector256<double> worst = Vector256.Create(double.MaxValue), sum = zero;
            // A corner is measured in the loop itself, as most of the smoothing is spent in these loops
            for (int i = 0, v = 0; i < _numOfCorners; i++, v += NumOfValues)
            {
                Vector256<double> ax = Vector256.Create(values[v]) + values[v + 2] * x;
                Vector256<double> ay = Vector256.Create(values[v + 1]) + values[v + 2] * y;
                Vector256<double> bx = Vector256.Create(values[v + 3]) + values[v + 5] * x;
                Vector256<double> by = Vector256.Create(values[v + 4]) + values[v + 5] * y;
                Vector256<double> cross = _orientation * (ax * by - ay * bx);
                Vector256<double> aa = ax * ax + ay * ay, bb = bx * bx + by * by;
                Vector256<double> lengths = Vector256.Sqrt(aa * bb);
                Vector256<double> hasLength = Vector256.GreaterThan(lengths, zero);
                Vector256<double> isSound = Vector256.GreaterThan(cross, zero) & hasLength;
                Vector256<double> scaledJacobian, cornerEnergy;
                if (_isTriangle[i])
                {
                    scaledJacobian = TriangleScale * cross / lengths;
                    cornerEnergy = (aa + bb - (ax * bx + ay * by)) / (SqrtThree * cross);
                }
                else
                {
                    scaledJacobian = cross / lengths;
                    cornerEnergy = (aa + bb) / (2 * cross);
                }
                scaledJacobian = Vector256.ConditionalSelect(hasLength, scaledJacobian, folded);
                worst = Vector256.ConditionalSelect(Vector256.LessThan(scaledJacobian, worst), scaledJacobian, worst);
                sum += Vector256.ConditionalSelect(isSound, cornerEnergy, infinity);
            }
            min = worst;
            energy = sum;
        }
        /// <summary>The worst scaled Jacobian alone, of quads only.</summary>
        public Vector256<double> MeasureCorners(Vector256<double> x, Vector256<double> y)
        {
            Vector256<double> min = Vector256.Create(double.MaxValue);
            for (int i = 0; i < _numOfCorners; i++)
            {
                Vector256<double> ax, ay, bx, by;
                GetSides(i, x, y, out ax, out ay, out bx, out by);
                Vector256<double> lengths = Vector256.Sqrt((ax * ax + ay * ay) * (bx * bx + by * by));
                TakeWorst(_orientation * (ax * by - ay * bx) / lengths,
                          Vector256.GreaterThan(lengths, Vector256<double>.Zero), ref min);
            }
            return min;
        }
        /// <summary>The condition energy alone, of quads only, infinite when a corner folds.</summary>
        public Vector256<double> MeasureEnergy(Vector256<double> x, Vector256<double> y)
        {
            double[] values = _values;
            Vector256<double> infinity = Vector256.Create(double.PositiveInfinity);
            Vector256<double> energy = Vector256<double>.Zero;
            for (int v = 0; v < NumOfValues * _numOfCorners; v += NumOfValues)
            {
                Vector256<double> ax = Vector256.Create(values[v]) + values[v + 2] * x;
                Vector256<double> ay = Vector256.Create(values[v + 1]) + values[v + 2] * y;
                Vector256<double> bx = Vector256.Create(values[v + 3]) + values[v + 5] * x;
                Vector256<double> by = Vector256.Create(values[v + 4]) + values[v + 5] * y;
                Vector256<double> cross = _orientation * (ax * by - ay * bx);
                energy += Vector256.ConditionalSelect(Vector256.GreaterThan(cross, Vector256<double>.Zero),
                                                      (ax * ax + ay * ay + bx * bx + by * by) / (2 * cross), infinity);
            }
            return energy;
        }
        private static void TakeWorst(Vector256<double> scaledJacobian, Vector256<double> hasLength, ref Vector256<double> min)
        {
            scaledJacobian = Vector256.ConditionalSelect(hasLength, scaledJacobian, Vector256.Create(-1.0));
            min = Vector256.ConditionalSelect(Vector256.LessThan(scaledJacobian, min), scaledJacobian, min);
        }
    }
}
