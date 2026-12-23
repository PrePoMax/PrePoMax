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
    /// The corners of quads and triangles in space that one node changes, measured for four positions of the node at once as
    /// QuadSmoothing.GetSpaceCornerQuality measures them for one.
    /// </summary>
    internal sealed class QuadNodeStencil
    {
        // Variables                                                                                                                
        private const int NumOfValues = 21;
        private static readonly double TriangleScale = 2 / Math.Sqrt(3);
        private static readonly double SqrtThree = Math.Sqrt(3);
        private readonly double[][] _xyz;
        private readonly double[][] _normals;
        private readonly double _orientation;
        private double[] _values;
        private int[][] _elements;
        private int[] _corners;
        private bool[] _hasNormals;
        private int _numOfElements;


        // Constructor                                                                                                              
        public QuadNodeStencil(double[][] xyz, double[][] normals, double orientation)
        {
            _xyz = xyz;
            _normals = normals;
            _orientation = orientation;
            Allocate(8);
        }


        // Methods                                                                                                                  
        private void Allocate(int numOfElements)
        {
            _values = new double[NumOfValues * numOfElements];
            _elements = new int[numOfElements][];
            _corners = new int[numOfElements];
            _hasNormals = new bool[numOfElements];
        }
        /// <summary>
        /// Takes the elements around a node from the list of the corners it changes, three for each element with its own
        /// corner first.
        /// </summary>
        public void Load(int[][] elements, int[] cornerElements, int[] cornerIndices, int start, int end)
        {
            _numOfElements = (end - start) / 3;
            if (_numOfElements > _corners.Length) Allocate(2 * _numOfElements);
            for (int i = 0; i < _numOfElements; i++)
            {
                int[] element = elements[cornerElements[start + 3 * i]];
                int n = element.Length, c = cornerIndices[start + 3 * i];
                int node = element[c], nextNode = element[(c + 1) % n], previousNode = element[(c + n - 1) % n];
                double[] normal = _normals[node], nextNormal = _normals[nextNode], previousNormal = _normals[previousNode];
                _elements[i] = element;
                _corners[i] = c;
                _hasNormals[i] = normal != null && nextNormal != null && previousNormal != null;
                if (!_hasNormals[i]) continue;
                // The side of the next and that of the previous corner that the node does not change
                double[] next = _xyz[nextNode], previous = _xyz[previousNode];
                double[] nextEnd = n == 3 ? previous : _xyz[element[(c + 2) % n]], previousEnd = n == 3 ? next : nextEnd;
                int p = NumOfValues * i;
                for (int d = 0; d < 3; d++)
                {
                    double nextSide = nextEnd[d] - next[d], previousSide = previousEnd[d] - previous[d];
                    _values[p + d] = next[d];
                    _values[p + 3 + d] = previous[d];
                    _values[p + 6 + d] = nextSide;
                    _values[p + 9 + d] = previousSide;
                    _values[p + 12 + d] = normal[d];
                    _values[p + 15 + d] = nextNormal[d];
                    _values[p + 18 + d] = previousNormal[d];
                }
            }
        }
        /// <summary>
        /// The worst scaled Jacobian of the corners for each of the four positions of the node, and their condition energy.
        /// </summary>
        public void Measure(Vector256<double> x, Vector256<double> y, Vector256<double> z, out Vector256<double> min,
                            out Vector256<double> energy)
        {
            min = Vector256.Create(double.MaxValue);
            energy = Vector256<double>.Zero;
            for (int i = 0; i < _numOfElements; i++)
            {
                if (!_hasNormals[i])
                {
                    MeasureOneByOne(i, x, y, z, ref min, ref energy);
                    continue;
                }
                ReadOnlySpan<double> values = new ReadOnlySpan<double>(_values, NumOfValues * i, NumOfValues);
                bool triangle = _elements[i].Length == 3;
                Vector256<double> rx = Vector256.Create(values[0]) - x;
                Vector256<double> ry = Vector256.Create(values[1]) - y;
                Vector256<double> rz = Vector256.Create(values[2]) - z;
                Vector256<double> sx = Vector256.Create(values[3]) - x;
                Vector256<double> sy = Vector256.Create(values[4]) - y;
                Vector256<double> sz = Vector256.Create(values[5]) - z;
                Vector256<double> rr = rx * rx + ry * ry + rz * rz;
                Vector256<double> ss = sx * sx + sy * sy + sz * sz;
                AddCorner(rx, ry, rz, sx, sy, sz, rr, ss, values.Slice(12, 3), triangle, ref min, ref energy);
                Vector256<double> tx = Vector256.Create(values[9]);
                Vector256<double> ty = Vector256.Create(values[10]);
                Vector256<double> tz = Vector256.Create(values[11]);
                AddCorner(-sx, -sy, -sz, tx, ty, tz, ss, tx * tx + ty * ty + tz * tz, values.Slice(18, 3), triangle, ref min,
                          ref energy);
                tx = Vector256.Create(values[6]);
                ty = Vector256.Create(values[7]);
                tz = Vector256.Create(values[8]);
                AddCorner(tx, ty, tz, -rx, -ry, -rz, tx * tx + ty * ty + tz * tz, rr, values.Slice(15, 3), triangle, ref min,
                          ref energy);
            }
        }
        private void AddCorner(Vector256<double> ax, Vector256<double> ay, Vector256<double> az, Vector256<double> bx,
                               Vector256<double> by, Vector256<double> bz, Vector256<double> aa, Vector256<double> bb,
                               ReadOnlySpan<double> normal, bool triangle, ref Vector256<double> min,
                               ref Vector256<double> energy)
        {
            Vector256<double> cross = _orientation * ((ay * bz - az * by) * normal[0] + (az * bx - ax * bz) * normal[1] +
                                                      (ax * by - ay * bx) * normal[2]);
            Vector256<double> lengths = Vector256.Sqrt(aa * bb);
            Vector256<double> hasLength = Vector256.GreaterThan(lengths, Vector256<double>.Zero);
            Vector256<double> isSound = Vector256.GreaterThan(cross, Vector256<double>.Zero) & hasLength;
            Vector256<double> scaledJacobian, cornerEnergy;
            if (triangle)
            {
                scaledJacobian = TriangleScale * cross / lengths;
                cornerEnergy = (aa + bb - (ax * bx + ay * by + az * bz)) / (SqrtThree * cross);
            }
            else
            {
                scaledJacobian = cross / lengths;
                cornerEnergy = (aa + bb) / (2 * cross);
            }
            scaledJacobian = Vector256.ConditionalSelect(hasLength, scaledJacobian, Vector256.Create(-1.0));
            min = Vector256.ConditionalSelect(Vector256.LessThan(scaledJacobian, min), scaledJacobian, min);
            energy += Vector256.ConditionalSelect(isSound, cornerEnergy, Vector256.Create(double.PositiveInfinity));
        }
        // An element beside a pole of the surface, where a corner is measured against the normal of the element
        private void MeasureOneByOne(int index, Vector256<double> x, Vector256<double> y, Vector256<double> z,
                                     ref Vector256<double> min, ref Vector256<double> energy)
        {
            int[] element = _elements[index];
            int n = element.Length, c = _corners[index];
            double[] point = _xyz[element[c]];
            _xyz[element[c]] = new double[3];
            for (int lane = 0; lane < 4; lane++)
            {
                _xyz[element[c]][0] = x[lane];
                _xyz[element[c]][1] = y[lane];
                _xyz[element[c]][2] = z[lane];
                for (int j = 0; j < 3; j++)
                {
                    int corner = j == 0 ? c : j == 1 ? (c + n - 1) % n : (c + 1) % n;
                    double scaledJacobian = QuadSmoothing.GetSpaceCornerQuality(_xyz, _normals, element, corner, _orientation,
                                                                                out double cornerEnergy);
                    if (scaledJacobian < min[lane]) min = min.WithElement(lane, scaledJacobian);
                    energy = energy.WithElement(lane, energy[lane] + cornerEnergy);
                }
            }
            _xyz[element[c]] = point;
        }
    }
}
