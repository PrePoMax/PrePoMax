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
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using CaeMesh;
using CaeGlobals;
using System.Security.Cryptography;

namespace CaeResults
{
    [PmxType(5013)]
    public class FieldComponent : NamedClass
    {
        // Variables                                                                                                                
        [PmxKey(0)] public bool Invariant;                  // add to binary writer/reader
        [PmxKey(1)] public float[] Values;                  // add to binary writer/reader
        [PmxKey(2)] public IDValuePair Max;
        [PmxKey(3)] public IDValuePair Min;

        // Constructor                                                                                                              
        public FieldComponent(string name, float[] values, bool invariant = false)
            : base()
        {
            _checkName = false;
            Name = name;
            //
            Values = values;
            //
            Invariant = invariant;
            //
            UpdateMaxMin();
        }
        internal FieldComponent(FieldComponent component, float initialValue)
            : base(component)
        {
            Invariant = component.Invariant;
            Values = new float[component.Values.Length];
            if (initialValue != 0) Array.Fill(Values, initialValue);
            Max = Min = new IDValuePair { Id = 0, Value = initialValue };
        }
        public FieldComponent(FieldComponent component)
            : base(component)
        {
            if (component.Values != null) Values = component.Values.ToArray();
            Invariant = component.Invariant;
            Max = component.Max;
            Min = component.Min;
        }

        
        // Static methods                                                                                                           
        public static void WriteToBinaryWriter(FieldComponent component, System.IO.BinaryWriter bw)
        {
            bw.Write(component.Name);
            bw.Write(component.Invariant);
            bw.Write(component.Values.Length);
            if (BitConverter.IsLittleEndian && component.Values.Length <= int.MaxValue / sizeof(float))
                bw.Write(MemoryMarshal.AsBytes(component.Values.AsSpan()));
            else
            {
                foreach (float value in component.Values) bw.Write(value);
            }
        }
        public static FieldComponent ReadFromBinaryReader(System.IO.BinaryReader br, int version)
        {
            string name = br.ReadString();
            bool invariant = br.ReadBoolean();
            int numValues = br.ReadInt32();
            //
            ReadWrite.CheckRemainingBytes(br, 4L * numValues);
            float[] values = new float[numValues];
            if (!ReadWrite.TryCopyFromMemoryStream(br, values, 4L * numValues))
            {
                for (int i = 0; i < numValues; i++) values[i] = br.ReadSingle();
            }
            //
            return new FieldComponent(name, values, invariant);
        }
        public void UpdateMaxMin()
        {
            if (Values != null)
            {
                Max = new IDValuePair { Id = 0, Value = Values[0] };
                Min = new IDValuePair { Id = 0, Value = Values[0] };
                //
                // Skip blocks that cannot improve either extremum. Scan candidates in order to keep first ties.
                int width = Vector.IsHardwareAccelerated ? Vector<float>.Count : 1;
                for (int start = 0; start < Values.Length;)
                {
                    int count = Math.Min(width, Values.Length - start);
                    if (Vector.IsHardwareAccelerated && count == width)
                    {
                        Vector<float> block = new Vector<float>(Values, start);
                        if (!Vector.GreaterThanAny(block, new Vector<float>(Max.Value)) &&
                            !Vector.LessThanAny(block, new Vector<float>(Min.Value)))
                        {
                            start += width;
                            continue;
                        }
                    }
                    int end = start + count;
                    for (; start < end; start++)
                    {
                        if (Values[start] > Max.Value)
                        {
                            Max.Value = Values[start];
                            Max.Id = start;
                        }
                        else if (Values[start] < Min.Value)
                        {
                            Min.Value = Values[start];
                            Min.Id = start;
                        }
                    }
                }
            }
        }
        public void SetValuesToZero()
        {
            for (int i = 0; i < Values.Length; i++) Values[i] = 0;
        }
        public void SetValuesTo(float value)
        {
            for (int i = 0; i < Values.Length; i++) Values[i] = value;
        }

    }
}
