// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Numerics;

namespace CaeGlobals
{
    // Native VTK copies the frame on upload. Keep the source arrays for managed point queries instead of every frame.
    public sealed class AnimationFrameSource
    {
        // Variables                                                                                                                
        private double[][] _coordinates;
        private int[] _resultIndices;
        private float[][][] _deformations;
        private float[] _scales;
        private float[] _values;
        private float[] _valueScales;
        private float[][] _magnitudes;
        private float[][] _phases;
        private float[] _angles;


        // Properties                                                                                                               
        public Func<int, ResultFieldExchangeData> ResultFieldProvider { get; set; }
        public bool ScalesValues { get { return _values != null; } }
        public long BufferBytes
        {
            get
            {
                if (_resultIndices == null) return 0;
                return (long)_resultIndices.Length * sizeof(int) + (long)_scales.Length * (2 * sizeof(float) + IntPtr.Size);
            }
        }


        // Methods                                                                                                                  
        public void Initialize(double[][] coordinates, int[] resultIndices, int frameCount, float[] values)
        {
            ResultFieldProvider = null;
            _angles = null;
            _magnitudes = null;
            _phases = null;
            _coordinates = coordinates;
            _resultIndices = resultIndices;
            _deformations = new float[frameCount][][];
            _scales = new float[frameCount];
            _values = values;
            _valueScales = new float[frameCount];
        }
        public void SetHarmonicDeformation(float[][] magnitudes, float[][] phases, float[] angles, float scale)
        {
            _magnitudes = magnitudes;
            _phases = phases;
            _angles = angles;
            Array.Fill(_scales, scale);
        }
        public void SetFrame(int frame, float[][] deformations, float scale, float valueScale)
        {
            _deformations[frame] = scale == 0 ? null : deformations;
            _scales[frame] = scale;
            _valueScales[frame] = valueScale;
        }
        public float[] GetCoordinates(int frame, float[] buffer)
        {
            int length = 3 * _coordinates.Length;
            if (buffer == null || buffer.Length != length) buffer = new float[length];
            for (int i = 0; i < _coordinates.Length; i++) WritePoint(frame, i, buffer.AsSpan(3 * i, 3));
            return buffer;
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void WritePoint(int frame, int point, Span<float> destination)
        {
            double[] xyz = _coordinates[point];
            float[][] delta = _deformations[frame];
            int index = _resultIndices[point];
            if (_angles != null && index >= 0)
            {
                for (int i = 0; i < 3; i++)
                {
                    float value = Tools.GetComplexRealAtAngleFromMagAndPha(_magnitudes[i][index], _phases[i][index], _angles[frame]);
                    destination[i] = (float)(xyz[i] + _scales[frame] * value);
                }
            }
            else if (delta != null && index >= 0)
            {
                float scale = _scales[frame];
                destination[0] = (float)(xyz[0] + scale * delta[0][index]);
                destination[1] = (float)(xyz[1] + scale * delta[1][index]);
                destination[2] = (float)(xyz[2] + scale * delta[2][index]);
            }
            else
            {
                destination[0] = (float)xyz[0];
                destination[1] = (float)xyz[1];
                destination[2] = (float)xyz[2];
            }
        }
        public double[] GetPoint(int point, int frame, int nextFrame, float weight)
        {
            if ((uint)point >= (uint)_coordinates.Length) return null;
            Span<float> first = stackalloc float[3];
            WritePoint(frame, point, first);
            if (weight > 0)
            {
                Span<float> second = stackalloc float[3];
                WritePoint(nextFrame, point, second);
                for (int i = 0; i < 3; i++) first[i] = (1 - weight) * first[i] + weight * second[i];
            }
            return new double[] { first[0], first[1], first[2] };
        }
        public float[] GetValues(int frame, float[] frameValues, float[] buffer)
        {
            if (_values == null) return frameValues;
            if (buffer == null || buffer.Length != _values.Length) buffer = new float[_values.Length];
            ScaleValues(_values, _valueScales[frame], buffer);
            return buffer;
        }
        public static void ScaleValues(float[] values, float scale, float[] buffer)
        {
            if (scale == 0)
            {
                Array.Clear(buffer);
                return;
            }
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= values.Length - Vector<float>.Count; i += Vector<float>.Count)
                    (new Vector<float>(values, i) * scale).CopyTo(buffer, i);
            }
            for (; i < values.Length; i++) buffer[i] = values[i] * scale;
        }
        public float[] GetBlendedValues(int frame, int nextFrame, float weight, float[] buffer)
        {
            if (weight == 0) return GetValues(frame, null, buffer);
            if (buffer == null || buffer.Length != _values.Length) buffer = new float[_values.Length];
            float a = _valueScales[frame];
            float b = _valueScales[nextFrame];
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= buffer.Length - Vector<float>.Count; i += Vector<float>.Count)
                {
                    Vector<float> values = new Vector<float>(_values, i);
                    Vector<float> left = a == 0 ? Vector<float>.Zero : values * a;
                    Vector<float> right = b == 0 ? Vector<float>.Zero : values * b;
                    ((1 - weight) * left + weight * right).CopyTo(buffer, i);
                }
            }
            for (; i < buffer.Length; i++)
            {
                float first = a == 0 ? 0 : _values[i] * a;
                float second = b == 0 ? 0 : _values[i] * b;
                buffer[i] = (1 - weight) * first + weight * second;
            }
            return buffer;
        }
    }
}
