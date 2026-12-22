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
    [PmxType(10401)]
    public class ViewGapConductance : ViewSurfaceInteractionProperty
    {
        // Variables                                                                                                                
        [PmxKey(0)] private CaeModel.GapConductance _gapConductance;
        [PmxKey(1)] private List<GapConductanceDataPoint> _points;


        // Properties                                                                                                               
        [Browsable(false)]
        public override string Name
        {
            get { return "Gap Conductance"; }
        }
        //
        [Browsable(false)]
        public override CaeModel.SurfaceInteractionProperty Base
        {
            get
            {
                // A constant conductance uses only the first cell
                bool tabular = _gapConductance.GapConductanceType == CaeModel.GapConductanceEnum.Tabular;
                EquationContainer[][] cells =
                    _points.Select(point => new EquationContainer[]
                                            { point.Conductance, point.Pressure, point.Temperature }).ToArray();
                _gapConductance.PropertyEquations.SetTable(_gapConductance,
                                                           nameof(CaeModel.GapConductance.ConductnancePressureTemp), cells,
                                                           (row, column) => tabular || (row == 0 && column == 0));
                //
                return _gapConductance;
            }
        }
        //
        [Browsable(false)]
        public List<GapConductanceDataPoint> DataPoints { get { return _points; } set { _points = value; } }
        //
        [CategoryAttribute("Data")]
        [OrderedDisplayName(0, 10, "Type")]
        [DescriptionAttribute("Select the gap conductance type for this surface bahavior.")]
        public CaeModel.GapConductanceEnum GapConductanceType
        {
            get { return _gapConductance.GapConductanceType; }
            set { _gapConductance.GapConductanceType = value; UpdateVisibility(); }
        }
        //
        [CategoryAttribute("Data")]
        [OrderedDisplayName(1, 10, "Conductance")]
        [Description("The conductance is the ratio of the heat flow across the contact location and the temperature difference " +
                     "between the corresponding slave and master surfaces.")]
        [TypeConverter(typeof(EquationConverter<StringHeatTransferCoefficientConverter>))]
        public EquationString Conductance
        {
            get
            {
                if (_points != null && _points.Count > 0) return _points[0].ConductanceEq;
                else return new EquationString("0");
            }
            set
            {
                if (_points != null && _points.Count > 0) _points[0].ConductanceEq = value;
            }
        }


        // Constructors                                                                                                             
        public ViewGapConductance(CaeModel.GapConductance gapConductance)
        {
            _gapConductance = gapConductance;
            //
            _points = new List<GapConductanceDataPoint>();
            EquationContainer[][] cells = _gapConductance.PropertyEquations.GetTable(
                _gapConductance, nameof(CaeModel.GapConductance.ConductnancePressureTemp),
                typeof(StringHeatTransferCoefficientConverter), typeof(StringPressureConverter),
                typeof(StringTemperatureConverter));
            foreach (var row in cells) _points.Add(new GapConductanceDataPoint(row[0], row[1], row[2]));
            //
            base.DynamicCustomTypeDescriptor = ProviderInstaller.Install(this);
            //
            UpdateVisibility();
        }

        private void UpdateVisibility()
        {
            if (_gapConductance.GapConductanceType == CaeModel.GapConductanceEnum.Constant)
            {
                DynamicCustomTypeDescriptor.GetProperty(nameof(Conductance)).SetIsBrowsable(true);
            }
            else if (_gapConductance.GapConductanceType == CaeModel.GapConductanceEnum.Tabular)
            {
                DynamicCustomTypeDescriptor.GetProperty(nameof(Conductance)).SetIsBrowsable(false);
            }
            else throw new NotSupportedException();
        }

    }
}
