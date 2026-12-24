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
        private const int MaxSharedPhases = 16;
        //
        private double[][] _coordinates;
        private int[] _resultIndices;
        private float[][][] _deformations;
        private float[] _scales;
        private float[] _values;
        private float[] _valueScales;
        private double[] _origins;
        private float[] _magnitudes;
        private float[] _phases;
        private byte[] _phaseIndices;
        private float _harmonicScale;
        private float[] _angles;


        // Properties                                                                                                               
        public Func<int, ResultFieldExchangeData> ResultFieldProvider { get; set; }
        public bool ScalesValues { get { return _values != null; } }
        public long BufferBytes
        {
            get
            {
                if (_origins != null)
                    return (long)_origins.Length * (sizeof(double) + sizeof(float)) +
                           (long)_phases.Length * sizeof(float) + (_phaseIndices?.Length ?? 0);
                if (_resultIndices == null) return 0;
                return (long)_resultIndices.Length * sizeof(int) + (long)_scales.Length * (2 * sizeof(float) + IntPtr.Size);
            }
        }


        // Methods                                                                                                                  
        public void Initialize(double[][] coordinates, int[] resultIndices, int frameCount, float[] values)
        {
            ResultFieldProvider = null;
            _origins = null;
            _angles = null;
            _magnitudes = null;
            _phases = null;
            _phaseIndices = null;
            _coordinates = coordinates;
            _resultIndices = resultIndices;
            _deformations = new float[frameCount][][];
            _scales = new float[frameCount];
            _values = values;
            _valueScales = new float[frameCount];
        }
        public void SetHarmonicDeformation(float[][] magnitudes, float[][] phases, float[] angles, float scale)
        {
            int length = 3 * _coordinates.Length;
            double[] origins = new double[length];
            float[] amplitudes = new float[length];
            float[] offsets = new float[length];
            for (int i = 0; i < _coordinates.Length; i++)
            {
                int index = _resultIndices[i];
                for (int j = 0; j < 3; j++)
                {
                    origins[3 * i + j] = _coordinates[i][j];
                    if (index < 0) continue;
                    amplitudes[3 * i + j] = magnitudes[j][index];
                    offsets[3 * i + j] = phases[j][index];
                }
            }
            SetHarmonicBuffers(origins, amplitudes, offsets, angles, scale);
        }
        //
        public static AnimationFrameSource CreateHarmonic(double[] origins, float[] magnitudes, float[] phases, float[] angles,
                                                           float scale)
        {
            AnimationFrameSource source = new AnimationFrameSource();
            source.SetHarmonicBuffers(origins, magnitudes, phases, angles, scale);
            return source;
        }
        private void SetHarmonicBuffers(double[] origins, float[] magnitudes, float[] phases, float[] angles, float scale)
        {
            _origins = origins;
            _magnitudes = magnitudes;
            _phases = phases;
            _phaseIndices = null;
            // Many modes share a small set of phases. Compute one cosine per distinct phase in that case.
            if (phases.Length >= 4 * MaxSharedPhases) CompactPhases();
            _angles = angles;
            _harmonicScale = scale;
        }
        private void CompactPhases()
        {
            Span<float> unique = stackalloc float[MaxSharedPhases];
            int count = 0;
            foreach (float phase in _phases)
            {
                if (unique[..count].Contains(phase)) continue;
                if (count == unique.Length) return;
                unique[count++] = phase;
            }
            _phaseIndices = new byte[_phases.Length];
            for (int i = 0; i < _phaseIndices.Length; i++)
                _phaseIndices[i] = (byte)unique[..count].IndexOf(_phases[i]);
            _phases = unique[..count].ToArray();
        }
        //
        public void SetFrame(int frame, float[][] deformations, float scale, float valueScale)
        {
            _deformations[frame] = scale == 0 ? null : deformations;
            _scales[frame] = scale;
            _valueScales[frame] = valueScale;
        }
        public float[] GetCoordinates(int frame, float[] buffer)
        {
            if (_angles != null) return GetHarmonicCoordinates(_angles[frame], buffer);
            int length = 3 * _coordinates.Length;
            if (buffer == null || buffer.Length != length) buffer = new float[length];
            for (int i = 0; i < _coordinates.Length; i++) WritePoint(frame, i, buffer.AsSpan(3 * i, 3));
            return buffer;
        }
        private float[] GetHarmonicCoordinates(float angle, float[] buffer)
        {
            if (buffer == null || buffer.Length != _origins.Length) buffer = new float[_origins.Length];
            if (_phaseIndices != null)
            {
                Span<float> cosines = stackalloc float[MaxSharedPhases];
                for (int j = 0; j < _phases.Length; j++)
                    cosines[j] = Tools.GetComplexRealAtAngleFromMagAndPha(1, _phases[j], angle);
                for (int j = 0; j < buffer.Length; j++)
                {
                    float value = _magnitudes[j] * cosines[_phaseIndices[j]];
                    buffer[j] = (float)(_origins[j] + _harmonicScale * value);
                }
                return buffer;
            }
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                Vector<float> degrees = new Vector<float>(angle);
                Vector<float> radians = new Vector<float>((float)(Math.PI / 180f));
                Vector<float> scale = new Vector<float>(_harmonicScale);
                for (; i <= buffer.Length - Vector<float>.Count; i += Vector<float>.Count)
                {
                    // Match Tools.GetComplexRealAtAngleFromMagAndPha and the double precision origin addition.
                    Vector<float> phase = (new Vector<float>(_phases, i) + degrees) * radians;
                    Vector.Widen(phase, out Vector<double> lo, out Vector<double> hi);
                    Vector<float> cosine = Vector.Narrow(Vector.Cos(lo), Vector.Cos(hi));
                    Vector<float> delta = scale * (new Vector<float>(_magnitudes, i) * cosine);
                    Vector.Widen(delta, out lo, out hi);
                    lo += new Vector<double>(_origins, i);
                    hi += new Vector<double>(_origins, i + Vector<double>.Count);
                    Vector.Narrow(lo, hi).CopyTo(buffer, i);
                }
            }
            for (; i < buffer.Length; i++) buffer[i] = GetHarmonicCoordinate(i, angle);
            return buffer;
        }
        private float GetHarmonicCoordinate(int index, float angle)
        {
            int phase = _phaseIndices == null ? index : _phaseIndices[index];
            float value = Tools.GetComplexRealAtAngleFromMagAndPha(_magnitudes[index], _phases[phase], angle);
            return (float)(_origins[index] + _harmonicScale * value);
        }
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private void WritePoint(int frame, int point, Span<float> destination)
        {
            if (_angles != null)
            {
                for (int i = 0; i < 3; i++) destination[i] = GetHarmonicCoordinate(3 * point + i, _angles[frame]);
                return;
            }
            double[] xyz = _coordinates[point];
            float[][] delta = _deformations[frame];
            int index = _resultIndices[point];
            if (delta != null && index >= 0)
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
            int count = _origins == null ? _coordinates.Length : _origins.Length / 3;
            if ((uint)point >= (uint)count) return null;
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
