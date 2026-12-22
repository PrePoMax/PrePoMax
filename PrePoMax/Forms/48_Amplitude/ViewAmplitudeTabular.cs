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
using CaeModel;

namespace PrePoMax
{
    [PmxType(10414)]
    public class ViewAmplitudeTabular : ViewAmplitude
    {
        // Variables                                                                                                                
        [PmxKey(0)] private AmplitudeTabular _amplitudeTabular;
        [PmxKey(1)] private List<AmplitudeDataPoint> _points;


        // Properties                                                                                                               
        public override string Name { get { return _amplitudeTabular.Name; } set { _amplitudeTabular.Name = value; } }
        public override AmplitudeTimeSpanEnum TimeSpan
        {
            get { return _amplitudeTabular.TimeSpan; }
            set { _amplitudeTabular.TimeSpan = value; }
        }
        public override double ShiftX { get { return _amplitudeTabular.ShiftX; } set { _amplitudeTabular.ShiftX = value; } }
        public override double ShiftY { get { return _amplitudeTabular.ShiftY; } set { _amplitudeTabular.ShiftY = value; } }

        [Browsable(false)]
        public override Amplitude GetBase()
        {
            EquationContainer[][] cells =
                _points.Select(point => new EquationContainer[] { point.Time, point.Amplitude }).ToArray();
            _amplitudeTabular.PropertyEquations.SetTable(_amplitudeTabular, nameof(AmplitudeTabular.TimeAmplitude), cells,
                                                         (row, column) => true);
            //
            return _amplitudeTabular;
        }
        //
        [Browsable(false)]
        public List<AmplitudeDataPoint> DataPoints { get { return _points; } set { _points = value; } }


        // Constructors                                                                                                             
        public ViewAmplitudeTabular(AmplitudeTabular amplitudeTabular)
        {
            _amplitudeTabular = amplitudeTabular;
            //
            _points = new List<AmplitudeDataPoint>();
            EquationContainer[][] cells = _amplitudeTabular.PropertyEquations.GetTable(
                _amplitudeTabular, nameof(AmplitudeTabular.TimeAmplitude),
                typeof(StringDoubleConverter), typeof(StringDoubleConverter));
            foreach (var row in cells) _points.Add(new AmplitudeDataPoint(row[0], row[1]));
            //
            DynamicCustomTypeDescriptor = ProviderInstaller.Install(this);
        }


        // Methods                                                                                                                  
        public override IContainsPropertyEquations GetPropertyEquationsOwner()
        {
            return _amplitudeTabular;
        }
    }
}
