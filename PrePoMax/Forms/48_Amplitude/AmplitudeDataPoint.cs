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
    [PmxType(10412)]
    public class AmplitudeDataPoint
    {
        // Variables                                                                                                                
        [PmxKey(2)] private EquationContainer _time;
        [PmxKey(3)] private EquationContainer _amplitude;


        // Properties                                                                                                               
        [DisplayName("Time [?]\nFrequency [?]")]
        [TypeConverter(typeof(EquationConverter<StringDoubleConverter>))]
        public EquationString TimeEq { get { return _time.Equation; } set { _time.Equation = value; } }
        //
        [Browsable(false)]
        public EquationContainer Time { get { return _time; } set { _time = value; } }
        //
        [DisplayName("Amplitude\n[?]")]
        [TypeConverter(typeof(EquationConverter<StringDoubleConverter>))]
        public EquationString AmplitudeEq { get { return _amplitude.Equation; } set { _amplitude.Equation = value; } }
        //
        [Browsable(false)]
        public EquationContainer Amplitude { get { return _amplitude; } set { _amplitude = value; } }


        // Constructors                                                                                                             
        public AmplitudeDataPoint()
        {
            _time = new EquationContainer(typeof(StringDoubleConverter), 0);
            _amplitude = new EquationContainer(typeof(StringDoubleConverter), 0);
        }
        public AmplitudeDataPoint(EquationContainer time, EquationContainer amplitude)
        {
            _time = time;
            _amplitude = amplitude;
        }
    }
}
