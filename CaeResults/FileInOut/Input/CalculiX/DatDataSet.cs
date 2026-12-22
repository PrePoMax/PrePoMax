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
using System.Threading.Tasks;

namespace CaeResults
{
    struct DatDataSet
    {
        public int StepId;
        public int IncrementId;
        public double Time;
        public bool Mode;
        public string FieldName;
        public string SetName;
        public string BaseSetName;
        public string[] ComponentNames;
        public bool[] Locals;
        // Standard blocks have one value per component. Irregular rows retain their individual lengths.
        public double[] PackedValues;
        public double[][] Values;

        public ReadOnlySpan<double> GetRow(int index)
        {
            if (PackedValues == null) return Values[index];
            int width = ComponentNames.Length;
            return PackedValues.AsSpan(index * width, width);
        }
        public (string Field, string Set, int Step, int Increment, long TimeBits) GetKey()
        {
            long timeBits = BitConverter.DoubleToInt64Bits(double.IsNaN(Time) ? double.NaN : Time);
            return (FieldName, SetName, StepId, IncrementId, timeBits);
        }
        public string GetKeyText()
        {
            return FieldName + "_" + SetName + "_" + StepId + "_" + IncrementId + "_" + Time;
        }
    }
}
