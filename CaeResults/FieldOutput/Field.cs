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
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CaeMesh;
using CaeGlobals;
using System.ComponentModel;
using System.Xml.Linq;
using System.Numerics;
using System.Diagnostics.Eventing.Reader;

namespace CaeResults
{
    [PmxType(5009)]
    public enum DataTypeEnum
    {
        None,
        Scalar,
        Vector,
        Tensor
    }

    [PmxType(5010)]
    public enum DataStateEnum
    {
        OK,
        UpdateComplexMinMax,
        UpdateResultFieldOutput
    }


    [PmxType(5011)]
    public struct IDValuePair
    {
        [PmxKey(0)] public int Id;
        [PmxKey(1)] public float Value;
    }

    [PmxType(5012)]
    public class Field : NamedClass
    {
        // Variables                                                                                                                
        [NonSerialized] private float[][] _invariantInputs;
        [PmxKey(0)] private DataTypeEnum _dataType;                                     // add to binary writer/reader
        [PmxKey(1)] private CaeGlobals.OrderedDictionary<string,  FieldComponent> _components;     // add to binary writer/reader
        [PmxKey(2)] private bool _complex;                                              // add to binary writer/reader
        [PmxKey(3)] private DataStateEnum _dataState;                                   // add to binary writer/reader


        // Properties                                                                                                               
        public DataTypeEnum DataType
        {
            get { return _dataType == DataTypeEnum.None ? FOFieldNames.GetDataType(_name) : _dataType; }
            set { _dataType = value; }
        }
        internal bool HasComponents { get { return _components.Count != 0; } }
        public bool Complex { get { return _complex; } set { _complex = value; } }
        public DataStateEnum DataState { get { return _dataState; } set { _dataState = value; } }


        // Constructor                                                                                                              
        public Field(string name)
            : base(name)
        {
            _components = new CaeGlobals.OrderedDictionary<string, FieldComponent>("Components");
            //
            _complex = false;
            _dataState = DataStateEnum.OK;
            _dataType = DataType;
        }
        public Field(Field field)
            : this(field, true)
        {
        }
        private Field(Field field, bool copyComponents)
            : base(field)
        {
            _components = new CaeGlobals.OrderedDictionary<string, FieldComponent>("Components");
            if (copyComponents)
            {
                field.MaterializeInvariants();
                foreach (var entry in field._components) _components.Add(entry.Key, new FieldComponent(entry.Value));
            }
            //
            _dataType = field._dataType;
            _complex = field._complex;
            _dataState = field._dataState;
        }


        // Static methods                                                                                                           
        internal void WriteOriginalComponents(System.IO.BinaryWriter writer, string name, bool recompute)
        {
            // The component list is private to the writer. Its value arrays are read only during the write.
            Field stored = new Field(this, false);
            stored.Name = name;
            if (recompute) stored.DataState = DataStateEnum.UpdateResultFieldOutput;
            foreach (var entry in _components) stored.AddComponent(entry.Value);
            stored.RemoveInvariants();
            WriteToBinaryWriter(stored, writer);
        }
        public static void WriteToBinaryWriter(Field field, System.IO.BinaryWriter bw)
        {
            if (field == null)
            {
                bw.Write((int)0);
            }
            else
            {
                bw.Write((int)1);
                // Name
                field.MaterializeInvariants();
                bw.Write(field._name);
                // Components
                if (field._components == null) bw.Write((int)0);
                else
                {
                    bw.Write((int)1);
                    //
                    bw.Write(field._components.Count);
                    foreach (var entry in field._components) FieldComponent.WriteToBinaryWriter(entry.Value, bw);
                }
                //
                bw.Write((int)field.DataType);
                bw.Write(field.Complex);
                bw.Write((int)field.DataState);
                //
                bw.Write(field.Active);
                bw.Write(field.Visible);
                bw.Write(field.Valid);
                bw.Write(field.Internal);
            }
        }
        public static Field ReadFromBinaryReader(System.IO.BinaryReader br, int version)
        {
            int numItems;
            FieldComponent component;
            //
            int exists = br.ReadInt32();
            if (exists == 1)
            {
                string name = br.ReadString();
                Field field = new Field(name);
                // Components
                exists = br.ReadInt32();
                if (exists == 1)
                {
                    numItems = br.ReadInt32();
                    //
                    field._components = new CaeGlobals.OrderedDictionary<string, FieldComponent>("Components");
                    for (int i = 0; i < numItems; i++)
                    {
                        component = FieldComponent.ReadFromBinaryReader(br, version);
                        field._components.Add(component.Name, component);
                    }
                }
                //
                if (version >= 1_004_000)
                {
                    if (version >= 2_005_003) field.DataType = (DataTypeEnum)br.ReadInt32();
                    field.Complex = br.ReadBoolean();
                    field.DataState = (DataStateEnum)br.ReadInt32();
                    //
                    field.Active = br.ReadBoolean();
                    field.Visible = br.ReadBoolean();
                    field.Valid = br.ReadBoolean();
                    field.Internal = br.ReadBoolean();
                }
                return field;
            }
            return null;
        }


        // Methods                                                                                                                  
        public void AddComponent(FieldComponent component)
        {
            MaterializeInvariants();
            _components.Add(component.Name, component);
        }
        public void AddComponent(string name, float[] values, bool invariant = false)
        {
            MaterializeInvariants();
            _components.Add(name, new FieldComponent(name, values, invariant));
        }
        public string[] GetComponentNames()
        {
            return _components.Keys.ToArray();
        }
        public bool ContainsComponent(string name)
        {
            return _components.ContainsKey(name);
        }
        public bool IsComponentInvariant(string name)
        {
            return _components[name].Invariant;
        }
        public float[] GetComponentValues(string name)
        {
            if (!_components.TryGetValue(name, out FieldComponent component)) return null;
            return ResolveComponent(component).Values;
        }
        public float GetComponentAbsMax(string name)
        {
            FieldComponent component = ResolveComponent(_components[name]);
            float max = Math.Abs(component.Max.Value);
            float min = Math.Abs(component.Min.Value);
            return Math.Max(min, max);
        }
        public float GetComponentMax(string name)
        {
            return ResolveComponent(_components[name]).Max.Value;
        }
        public int GetComponentMaxId(string name)
        {
            return ResolveComponent(_components[name]).Max.Id;
        }
        public float GetComponentMin(string name)
        {
            return ResolveComponent(_components[name]).Min.Value;
        }
        public int GetComponentMinId(string name)
        {
            return ResolveComponent(_components[name]).Min.Id;
        }
        public void ReplaceComponent(string name, FieldComponent newComponent)
        {
            MaterializeInvariants();
            _components.Replace(name, name, newComponent);
        }
        public void ScaleComponentValues(float factor)
        {
            MaterializeInvariants();
            foreach (var entry in _components)
            {
                if (entry.Value.Values == null) continue;
                for (int i = 0; i < entry.Value.Values.Length; i++) entry.Value.Values[i] *= factor;
                entry.Value.UpdateMaxMin();
            }
        }
        public FieldComponent RemoveComponent(string name)
        {
            MaterializeInvariants();
            FieldComponent removedComponent;
            _components.TryRemove(name, out removedComponent);
            return removedComponent;
        }
        //
        public void RemoveInvariants()
        {
            _invariantInputs = null;
            int count = 0;
            if (_dataType == DataTypeEnum.Vector)
            {
                count += _components.ContainsKey(FOComponentNames.All) ? 1 : 0;
                if (_components.Count() - count == 3)
                {
                    _components.Remove(FOComponentNames.All);
                }
            }
            else if (_dataType == DataTypeEnum.Tensor)
            {
                count += _components.ContainsKey(FOComponentNames.Mises) ? 1 : 0;
                count += _components.ContainsKey(FOComponentNames.Tresca) ? 1 : 0;
                count += _components.ContainsKey(FOComponentNames.Equivalent) ? 1 : 0;
                count += _components.ContainsKey(FOComponentNames.SgnMaxAbsPri) ? 1 : 0;
                count += _components.ContainsKey(FOComponentNames.PrincipalMax) ? 1 : 0;
                count += _components.ContainsKey(FOComponentNames.PrincipalMid) ? 1 : 0;
                count += _components.ContainsKey(FOComponentNames.PrincipalMin) ? 1 : 0;
                //
                if (_components.Count - count == 6)
                {
                    _components.Remove(FOComponentNames.Mises);
                    _components.Remove(FOComponentNames.Tresca);
                    _components.Remove(FOComponentNames.Equivalent);
                    _components.Remove(FOComponentNames.SgnMaxAbsPri);
                    _components.Remove(FOComponentNames.PrincipalMax);
                    _components.Remove(FOComponentNames.PrincipalMid);
                    _components.Remove(FOComponentNames.PrincipalMin);
                }
            }
        }
        // Register derived component names in display order without allocating their value arrays.
        internal void PrepareInvariants()
        {
            bool vector = _dataType == DataTypeEnum.Vector;
            if (!vector && _dataType != DataTypeEnum.Tensor) return;
            RemoveInvariants();
            int count = vector ? 3 : 6;
            if (_components.Count != count || !ContainsAllNecessaryComponents())
            {
                ComputeInvariants();
                return;
            }
            float[][] inputs = new float[count][];
            int i = 0;
            foreach (var entry in _components)
            {
                float[] values = entry.Value.Values;
                if (entry.Value.Invariant || values == null || values.Length == 0 || (i > 0 && values.Length != inputs[0].Length))
                {
                    ComputeInvariants();
                    return;
                }
                inputs[i++] = values;
            }
            if (vector) _components.Insert(0, FOComponentNames.All, new FieldComponent(FOComponentNames.All, null, true));
            else
            {
                bool strain = FOFieldNames.IsStrain(_name);
                string name = strain ? FOComponentNames.Equivalent : FOComponentNames.Mises;
                _components.Insert(0, name, new FieldComponent(name, null, true));
                if (!strain) _components.Insert(1, FOComponentNames.Tresca, new FieldComponent(FOComponentNames.Tresca, null, true));
                AddComponent(FOComponentNames.SgnMaxAbsPri, null, true);
                AddComponent(FOComponentNames.PrincipalMax, null, true);
                AddComponent(FOComponentNames.PrincipalMid, null, true);
                AddComponent(FOComponentNames.PrincipalMin, null, true);
            }
            _invariantInputs = inputs;
        }
        private void MaterializeInvariants()
        {
            if (_invariantInputs == null) return;
            foreach (var entry in _components) ResolveComponent(entry.Value);
            _invariantInputs = null;
        }
        private FieldComponent ResolveComponent(FieldComponent component)
        {
            float[][] inputs = _invariantInputs;
            if (inputs == null || !component.Invariant || Volatile.Read(ref component.Values) != null) return component;
            // Keep the ordered component dictionary stable during concurrent reads. Publish extrema before values.
            lock (inputs)
            {
                if (component.Values != null) return component;
                if (component.Name == FOComponentNames.All)
                {
                    float[] magnitude = new float[inputs[0].Length];
                    ComputeMagnitude(inputs, magnitude);
                    PublishInvariant(component, magnitude);
                }
                else if (component.Name == FOComponentNames.Mises || component.Name == FOComponentNames.Equivalent)
                {
                    float[] equivalent = new float[inputs[0].Length];
                    ComputeEquivalent(inputs, equivalent, component.Name == FOComponentNames.Equivalent);
                    PublishInvariant(component, equivalent);
                }
                else
                {
                    FieldComponent max = _components[FOComponentNames.PrincipalMax];
                    FieldComponent min = _components[FOComponentNames.PrincipalMin];
                    if (max.Values == null) ComputeAndAddPrincipalInvariants(inputs);
                    if (component.Name == FOComponentNames.Tresca)
                    {
                        float[] tresca = new float[inputs[0].Length];
                        ComputeTresca(max.Values, min.Values, tresca);
                        PublishInvariant(component, tresca);
                    }
                }
            }
            return component;
        }
        private static void PublishInvariant(FieldComponent component, float[] values)
        {
            FieldComponent calculated = new FieldComponent(component.Name, values, true);
            component.Min = calculated.Min;
            component.Max = calculated.Max;
            Volatile.Write(ref component.Values, values);
        }
        public void ComputeInvariants()
        {
            _invariantInputs = null;
            if (_dataType == DataTypeEnum.Vector) ComputeVectorFieldInvariant();
            else if (_dataType == DataTypeEnum.Tensor) ComputeTensorFieldInvariant();
        }
        private void ComputeVectorFieldInvariant()
        {
            int count = 0;
            count += _components.ContainsKey(FOComponentNames.All) ? 1 : 0;
            //
            if (_components.Count - count == 3)
            {
                _components.Remove(FOComponentNames.All);
                //
                count = 0;
                float[][] values = new float[3][];
                foreach (var entry in _components)
                {
                    values[count++] = entry.Value.Values;
                }
                //
                float[] magnitude = new float[values[0].Length];
                ComputeMagnitude(values, magnitude);
                _components.Insert(0, FOComponentNames.All, new FieldComponent(FOComponentNames.All, magnitude, true));
            }
        }
        private void ComputeTensorFieldInvariant()
        {
            if (FOFieldNames.IsStrain(_name)) ComputeStrainTensorFieldInvariant();
            else ComputeStressTensorFieldInvariant();
        }
        private void ComputeStrainTensorFieldInvariant()
        {
            int count = 0;
            count += _components.ContainsKey(FOComponentNames.Equivalent) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.SgnMaxAbsPri) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.PrincipalMax) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.PrincipalMid) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.PrincipalMin) ? 1 : 0;
            //
            if (_components.Count - count == 6)
            {
                _components.Remove(FOComponentNames.Equivalent);
                _components.Remove(FOComponentNames.SgnMaxAbsPri);
                _components.Remove(FOComponentNames.PrincipalMax);
                _components.Remove(FOComponentNames.PrincipalMid);
                _components.Remove(FOComponentNames.PrincipalMin);
                //
                count = 0;
                float[][] values = new float[6][];
                foreach (var entry in _components)
                {
                    values[count++] = entry.Value.Values;
                }
                //
                float[] equivalent = new float[values[0].Length];
                ComputeEquivalent(values, equivalent, true);
                // Equivalent
                _components.Insert(0, FOComponentNames.Equivalent, new FieldComponent(FOComponentNames.Equivalent, equivalent, true));
                // Principal
                ComputeAndAddPrincipalInvariants(values);
            }
        }
        private void ComputeStressTensorFieldInvariant()
        {
            bool isStrain = FOFieldNames.IsStrain(_name);
            //
            int count = 0;
            count += _components.ContainsKey(FOComponentNames.Mises) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.Tresca) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.SgnMaxAbsPri) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.PrincipalMax) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.PrincipalMid) ? 1 : 0;
            count += _components.ContainsKey(FOComponentNames.PrincipalMin) ? 1 : 0;
            //
            if (_components.Count - count == 6)
            {
                _components.Remove(FOComponentNames.Mises);
                _components.Remove(FOComponentNames.Tresca);
                _components.Remove(FOComponentNames.SgnMaxAbsPri);
                _components.Remove(FOComponentNames.PrincipalMax);
                _components.Remove(FOComponentNames.PrincipalMid);
                _components.Remove(FOComponentNames.PrincipalMin);
                //
                count = 0;
                float[][] values = new float[6][];
                foreach (var entry in _components)
                {
                    values[count++] = entry.Value.Values;
                }
                //
                float[] vonMises = new float[values[0].Length];
                ComputeEquivalent(values, vonMises, false);
                // Mises
                _components.Insert(0, FOComponentNames.Mises, new FieldComponent(FOComponentNames.Mises, vonMises, true));
                // Principal
                ComputeAndAddPrincipalInvariants(values);
                // Tresca
                float[] tresca = new float[values[0].Length];
                float[] eMax = GetComponentValues(FOComponentNames.PrincipalMax);
                float[] eMin = GetComponentValues(FOComponentNames.PrincipalMin);
                ComputeTresca(eMax, eMin, tresca);
                //
                _components.Insert(1, FOComponentNames.Tresca, new FieldComponent(FOComponentNames.Tresca, tresca, true));
            }
        }
        
        private static void ComputeMagnitude(float[][] values, float[] result)
        {
            float[] x = values[0];
            float[] y = values[1];
            float[] z = values[2];
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= result.Length - Vector<float>.Count; i += Vector<float>.Count)
                {
                    Vector<float> a = new Vector<float>(x, i);
                    Vector<float> b = new Vector<float>(y, i);
                    Vector<float> c = new Vector<float>(z, i);
                    Vector.SquareRoot(a * a + b * b + c * c).CopyTo(result, i);
                }
            }
            for (; i < result.Length; i++) result[i] = MathF.Sqrt(x[i] * x[i] + y[i] * y[i] + z[i] * z[i]);
        }
        private static void ComputeEquivalent(float[][] values, float[] result, bool strain)
        {
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= result.Length - Vector<float>.Count; i += Vector<float>.Count)
                {
                    Vector<float> x = new Vector<float>(values[0], i);
                    Vector<float> y = new Vector<float>(values[1], i);
                    Vector<float> z = new Vector<float>(values[2], i);
                    Vector<float> xy = new Vector<float>(values[3], i);
                    Vector<float> yz = new Vector<float>(values[4], i);
                    Vector<float> zx = new Vector<float>(values[5], i);
                    Vector<float> a = x - y;
                    Vector<float> b = y - z;
                    Vector<float> c = z - x;
                    Vector<float> shear = xy * xy + yz * yz + zx * zx;
                    Vector<float> v = Vector.SquareRoot(0.5f * (a * a + b * b + c * c + 6f * shear));
                    if (strain) v *= 2f / 3f;
                    v.CopyTo(result, i);
                }
            }
            for (; i < result.Length; i++)
            {
                float a = values[0][i] - values[1][i];
                float b = values[1][i] - values[2][i];
                float c = values[2][i] - values[0][i];
                float shear = values[3][i] * values[3][i] + values[4][i] * values[4][i] + values[5][i] * values[5][i];
                float v = MathF.Sqrt(0.5f * (a * a + b * b + c * c + 6f * shear));
                result[i] = strain ? 2f / 3f * v : v;
            }
        }
        private static void ComputeTresca(float[] max, float[] min, float[] result)
        {
            int i = 0;
            if (Vector.IsHardwareAccelerated)
            {
                for (; i <= result.Length - Vector<float>.Count; i += Vector<float>.Count)
                    (new Vector<float>(max, i) - new Vector<float>(min, i)).CopyTo(result, i);
            }
            for (; i < result.Length; i++) result[i] = max[i] - min[i];
        }
        private void ComputeAndAddPrincipalInvariants(float[][] values)
        {
            // https://en.wikipedia.org/wiki/Cubic_function#General_solution_to_the_cubic_equation_with_arbitrary_coefficients
            // https://en.wikiversity.org/wiki/Principal_stresses
            //
            float[] s0 = new float[values[0].Length];
            float[] s1 = new float[values[0].Length];
            float[] s2 = new float[values[0].Length];
            float[] s3 = new float[values[0].Length];
            //
            // Deferred requests typically cover a single increment, with no parallelism across fields.
            int blockSize = _invariantInputs == null ? 16384 : 2048;
            if (s1.Length < 4 * blockSize) ComputePrincipalValues(values, s0, s1, s2, s3, 0, s1.Length);
            else
            {
                Parallel.For(0, (s1.Length - 1) / blockSize + 1, block =>
                {
                    int start = block * blockSize;
                    int end = start + Math.Min(blockSize, s1.Length - start);
                    ComputePrincipalValues(values, s0, s1, s2, s3, start, end);
                });
            }
            //
            if (_invariantInputs == null)
            {
                AddComponent(FOComponentNames.SgnMaxAbsPri, s0, true);
                AddComponent(FOComponentNames.PrincipalMax, s1, true);
                AddComponent(FOComponentNames.PrincipalMid, s2, true);
                AddComponent(FOComponentNames.PrincipalMin, s3, true);
            }
            else
            {
                PublishInvariant(_components[FOComponentNames.SgnMaxAbsPri], s0);
                PublishInvariant(_components[FOComponentNames.PrincipalMax], s1);
                PublishInvariant(_components[FOComponentNames.PrincipalMid], s2);
                PublishInvariant(_components[FOComponentNames.PrincipalMin], s3);
            }
        }
        private static void ComputePrincipalValues(float[][] values, float[] s0, float[] s1, float[] s2, float[] s3,
                                                   int start, int end)
        {
            float s11;
            float s22;
            float s33;
            float s12;
            float s23;
            float s31;
            //
            float sp1, sp2, sp3;
            sp1 = sp2 = sp3 = 0;
            //
            for (int i = start; i < end; i++)
            {
                s11 = values[0][i];
                s22 = values[1][i];
                s33 = values[2][i];
                s12 = values[3][i];
                s23 = values[4][i];
                s31 = values[5][i];
                //
                Tools.GetPrincipalValuesFromMatrix(s11, s22, s33, s12, s23, s31, ref sp1, ref sp2, ref sp3);
                Tools.Sort3_descending(ref sp1, ref sp2, ref sp3);
                //
                s0[i] = Math.Abs(sp1) > Math.Abs(sp3) ? sp1 : sp3;
                s1[i] = sp1;
                s2[i] = sp2;
                s3[i] = sp3;
                //
                if (float.IsNaN(s0[i])) s0[i] = 0;
                if (float.IsNaN(s1[i])) s1[i] = 0;
                if (float.IsNaN(s2[i])) s2[i] = 0;
                if (float.IsNaN(s3[i])) s3[i] = 0;
            }
        }
        //
        public void RemoveNonInvariants()
        {
            MaterializeInvariants();
            HashSet<string> componentNames = new HashSet<string>(_components.Keys);
            //
            if (_dataType == DataTypeEnum.Vector)
            {
                componentNames.Remove(FOComponentNames.All);
            }
            else if (_dataType == DataTypeEnum.Tensor)
            {
                componentNames.Remove(FOComponentNames.Mises);
                componentNames.Remove(FOComponentNames.Tresca);
                componentNames.Remove(FOComponentNames.Equivalent);
                componentNames.Remove(FOComponentNames.SgnMaxAbsPri);
                componentNames.Remove(FOComponentNames.PrincipalMax);
                componentNames.Remove(FOComponentNames.PrincipalMid);
                componentNames.Remove(FOComponentNames.PrincipalMin);
            }
            //
            foreach (string componentName in componentNames) _components.Remove(componentName);
        }
        public void SetComponentValuesToZero()
        {
            MaterializeInvariants();
            foreach (var entr in _components) entr.Value.SetValuesToZero();
        }
        public void SetComponentValuesTo(float value)
        {
            MaterializeInvariants();
            foreach (var entr in _components) entr.Value.SetValuesTo(value);
        }
        public bool ContainsAllNecessaryComponents()
        {
            if (_dataType == DataTypeEnum.Scalar)
            {
                if (_components.Count == 1) return true;
            }
            else if (_dataType == DataTypeEnum.Vector) 
            {
                HashSet<string> componentNames = new HashSet<string>(_components.Keys);
                componentNames.Remove(FOComponentNames.All);
                if (componentNames.Count == 3) return true;
            }
            else if (_dataType == DataTypeEnum.Tensor)
            {
                HashSet<string> componentNames = new HashSet<string>(_components.Keys);
                componentNames.Remove(FOComponentNames.Mises);
                componentNames.Remove(FOComponentNames.Tresca);
                componentNames.Remove(FOComponentNames.Equivalent);
                componentNames.Remove(FOComponentNames.SgnMaxAbsPri);
                componentNames.Remove(FOComponentNames.PrincipalMax);
                componentNames.Remove(FOComponentNames.PrincipalMid);
                componentNames.Remove(FOComponentNames.PrincipalMin);
                if (componentNames.Count == 6) return true;
            }
            return false;
        }
        internal Field CreateComplexOutput(string name, bool extrema, float initialValue = 0)
        {
            MaterializeInvariants();
            // Filter a temporary list of references before allocating any component arrays.
            Field selected = new Field(this, false);
            foreach (var entry in _components) selected.AddComponent(entry.Value);
            if (extrema) selected.RemoveNonInvariants();
            else selected.RemoveInvariants();
            //
            Field result = new Field(this, false);
            result.Name = name;
            foreach (var entry in selected._components)
            {
                FieldComponent source = entry.Value;
                if (!extrema && source.Invariant) result.AddComponent(new FieldComponent(source));
                else result.AddComponent(new FieldComponent(source, initialValue));
            }
            return result;
        }
        internal void UpdateComponentExtrema()
        {
            MaterializeInvariants();
            foreach (var entry in _components) entry.Value.UpdateMaxMin();
        }
        internal static void ComputeComplexExtrema(Field magnitude, Field phase, Field max, Field maxAngle,
                                                   Field min, Field minAngle)
        {
            if (max._components.Count == 0 || magnitude._components.Count == 0) return;
            string[] names = magnitude.GetComponentNames();
            float[][] amplitudes = new float[names.Length][];
            float[][] phases = new float[names.Length][];
            for (int c = 0; c < names.Length; c++)
            {
                amplitudes[c] = magnitude.GetComponentValues(names[c]);
                phases[c] = phase.GetComponentValues(names[c]);
            }
            // Each block owns disjoint output ranges. Reuse its input and invariant buffers for all 361 angles.
            const int blockSize = 512;
            int length = amplitudes[0].Length;
            if (length == 0) return;
            Parallel.For(0, (length - 1) / blockSize + 1, block =>
            {
                int start = block * blockSize;
                int count = Math.Min(blockSize, length - start);
                float[][] inputs = new float[names.Length][];
                Field work = new Field(magnitude, false);
                for (int c = 0; c < names.Length; c++)
                {
                    inputs[c] = new float[count];
                    work.AddComponent(names[c], inputs[c]);
                }
                work.ComputeInvariants();
                float[] all = work.GetComponentValues(FOComponentNames.All);
                float[] equivalent = work.GetComponentValues(FOComponentNames.Equivalent);
                float[] mises = work.GetComponentValues(FOComponentNames.Mises);
                float[] tresca = work.GetComponentValues(FOComponentNames.Tresca);
                float[] signed = work.GetComponentValues(FOComponentNames.SgnMaxAbsPri);
                float[] p1 = work.GetComponentValues(FOComponentNames.PrincipalMax);
                float[] p2 = work.GetComponentValues(FOComponentNames.PrincipalMid);
                float[] p3 = work.GetComponentValues(FOComponentNames.PrincipalMin);
                //
                int outputCount = max._components.Count;
                var outputs = new (float[] Current, float[] Max, float[] MaxAngle, float[] Min, float[] MinAngle)[outputCount];
                int index = 0;
                foreach (var entry in max._components)
                {
                    string name = entry.Key;
                    outputs[index++] = (work.GetComponentValues(name), entry.Value.Values, maxAngle.GetComponentValues(name),
                                        min.GetComponentValues(name), minAngle.GetComponentValues(name));
                }
                for (int angle = 0; angle <= 360; angle++)
                {
                    for (int c = 0; c < inputs.Length; c++)
                    {
                        float[] input = inputs[c];
                        float[] amplitude = amplitudes[c];
                        float[] phaseValues = phases[c];
                        for (int i = 0; i < count; i++)
                            input[i] = Tools.GetComplexRealAtAngleFromMagAndPha(amplitude[start + i], phaseValues[start + i], angle);
                    }
                    if (work._dataType == DataTypeEnum.Vector && inputs.Length == 3) ComputeMagnitude(inputs, all);
                    else if (work._dataType == DataTypeEnum.Tensor && inputs.Length == 6)
                    {
                        ComputeEquivalent(inputs, equivalent ?? mises, equivalent != null);
                        ComputePrincipalValues(inputs, signed, p1, p2, p3, 0, count);
                        if (tresca != null) ComputeTresca(p1, p3, tresca);
                    }
                    // Strict comparisons in ascending angle order retain the smallest angle on ties.
                    foreach (var output in outputs)
                    {
                        for (int i = 0; i < count; i++)
                        {
                            int node = start + i;
                            float value = output.Current[i];
                            if (value > output.Max[node])
                            {
                                output.Max[node] = value;
                                output.MaxAngle[node] = angle;
                            }
                            if (value < output.Min[node])
                            {
                                output.Min[node] = value;
                                output.MinAngle[node] = angle;
                            }
                        }
                    }
                }
            });
            max.UpdateComponentExtrema();
            maxAngle.UpdateComponentExtrema();
            min.UpdateComponentExtrema();
            minAngle.UpdateComponentExtrema();
        }
        public static void FindMax(Field fieldMax, Field fieldAng, Field currentField, float angleDeg)
        {
            fieldMax.MaterializeInvariants();
            fieldAng.MaterializeInvariants();
            currentField.MaterializeInvariants();
            bool update;
            FieldComponent fieldMaxComponent;
            FieldComponent fieldAngComponent;
            FieldComponent currentComponent;
            //
            foreach (var entry in fieldMax._components)
            {
                update = false;
                fieldMaxComponent = entry.Value;
                //
                if (fieldAng._components.TryGetValue(entry.Key, out fieldAngComponent) &&
                    currentField._components.TryGetValue(entry.Key, out currentComponent) &&
                    fieldMaxComponent.Values.Length == fieldAngComponent.Values.Length &&
                    fieldMaxComponent.Values.Length == currentComponent.Values.Length)
                {
                    for (int i = 0; i < fieldMaxComponent.Values.Length; i++)
                    {
                        if (currentComponent.Values[i] > fieldMaxComponent.Values[i])
                        {
                            fieldMaxComponent.Values[i] = currentComponent.Values[i];
                            fieldAngComponent.Values[i] = angleDeg;
                            update = true;
                        }
                    }
                }
                //
                if (update)
                {
                    fieldMaxComponent.UpdateMaxMin();
                    fieldAngComponent.UpdateMaxMin();
                }
            }
        }
        public static void FindMin(Field fieldMin, Field fieldAng, Field currentField, float angleDeg)
        {
            fieldMin.MaterializeInvariants();
            fieldAng.MaterializeInvariants();
            currentField.MaterializeInvariants();
            bool update;
            FieldComponent fieldMinComponent;
            FieldComponent fieldAngComponent;
            FieldComponent currentComponent;
            //
            foreach (var entry in fieldMin._components)
            {
                update = false;
                fieldMinComponent = entry.Value;
                //
                if (fieldAng._components.TryGetValue(entry.Key, out fieldAngComponent) &&
                    currentField._components.TryGetValue(entry.Key, out currentComponent) &&
                    fieldMinComponent.Values.Length == fieldAngComponent.Values.Length &&
                    fieldMinComponent.Values.Length == currentComponent.Values.Length)
                {
                    for (int i = 0; i < fieldMinComponent.Values.Length; i++)
                    {
                        if (currentComponent.Values[i] < fieldMinComponent.Values[i])
                        {
                            fieldMinComponent.Values[i] = currentComponent.Values[i];
                            fieldAngComponent.Values[i] = angleDeg;
                            update = true;
                        }
                    }
                }
                //
                if (update)
                {
                    fieldMinComponent.UpdateMaxMin();
                    fieldAngComponent.UpdateMaxMin();
                }
            }
        }
    }
}

