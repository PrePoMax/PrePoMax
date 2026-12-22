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
using System.ComponentModel;
using DynamicTypeDescriptor;
using CaeGlobals;

namespace PrePoMax
{
    [PmxType(10399)]
    public class PressureOverclosureDataPoint
    {
        // Variables                                                                                                                
        [PmxKey(2)] private EquationContainer _pressure;
        [PmxKey(3)] private EquationContainer _overclosure;


        // Properties                                                                                                               
        [DisplayName("Overclosure\n[?]")]
        [TypeConverter(typeof(EquationConverter<StringLengthFromConverter>))]
        public EquationString OverclosureEq { get { return _overclosure.Equation; } set { _overclosure.Equation = value; } }
        //
        [Browsable(false)]
        public EquationContainer Overclosure { get { return _overclosure; } set { _overclosure = value; } }
        //
        [DisplayName("Pressure\n[?]")]
        [TypeConverter(typeof(EquationConverter<StringPressureFromConverter>))]
        public EquationString PressureEq { get { return _pressure.Equation; } set { _pressure.Equation = value; } }
        //
        [Browsable(false)]
        public EquationContainer Pressure { get { return _pressure; } set { _pressure = value; } }


        // Constructors                                                                                                             
        public PressureOverclosureDataPoint()
        {
            _pressure = new EquationContainer(typeof(StringPressureConverter), 0); // must not use FROM converter
            _overclosure = new EquationContainer(typeof(StringLengthConverter), 0);
        }
        public PressureOverclosureDataPoint(EquationContainer pressure, EquationContainer overclosure)
        {
            _pressure = pressure;
            _overclosure = overclosure;
        }
    }

}


