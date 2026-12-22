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
    [PmxType(10398)]
    public class GapConductanceDataPoint : TempDataPoint
    {
        // Variables                                                                                                                
        [PmxKey(2)] private EquationContainer _conductance;
        [PmxKey(3)] private EquationContainer _pressure;


        // Properties                                                                                                               
        [DisplayName("Conductance\n[?]")]
        [TypeConverter(typeof(EquationConverter<StringHeatTransferCoefficientFromConverter>))]
        public EquationString ConductanceEq { get { return _conductance.Equation; } set { _conductance.Equation = value; } }
        //
        [Browsable(false)]
        public EquationContainer Conductance { get { return _conductance; } set { _conductance = value; } }
        //
        [DisplayName("Pressure\n[?]")]
        [TypeConverter(typeof(EquationConverter<StringPressureFromConverter>))]
        public EquationString PressureEq { get { return _pressure.Equation; } set { _pressure.Equation = value; } }
        //
        [Browsable(false)]
        public EquationContainer Pressure { get { return _pressure; } set { _pressure = value; } }


        // Constructors                                                                                                             
        public GapConductanceDataPoint()
            :base(0)
        {
            // must not use FROM converter
            _conductance = new EquationContainer(typeof(StringHeatTransferCoefficientConverter), 0);
            _pressure = new EquationContainer(typeof(StringPressureConverter), 0);
        }
        public GapConductanceDataPoint(EquationContainer conductance, EquationContainer pressure, EquationContainer temperature)
            :base(temperature)
        {
            _conductance = conductance;
            _pressure = pressure;
        }
    }
}


