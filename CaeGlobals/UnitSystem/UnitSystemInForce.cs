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


namespace CaeGlobals
{
    // The string converters hold their units in static fields, so a value stored with its unit is read in the units last
    // put in force. A scope puts the units of the data it evaluates in force until it is disposed, whatever unit system
    // the current view sets meanwhile; the innermost open scope wins, and with none open the unit system set last by
    // UnitSystem.SetConverterUnits is in force. The unit system is asked for each time the units are written, so a model
    // replaced inside the scope brings its own units
    public sealed class UnitSystemInForce : IDisposable
    {
        // Variables                                                                                                                
        private static readonly object _lock = new object();
        private static readonly List<UnitSystemInForce> _openScopes = new List<UnitSystemInForce>();
        private static UnitSystem _defaultUnitSystem;
        private readonly Func<UnitSystem> _getUnitSystem;


        // Constructor                                                                                                              
        public UnitSystemInForce(Func<UnitSystem> getUnitSystem)
        {
            _getUnitSystem = getUnitSystem;
            UnitSystem.WaitForUnitTypesInitialization();
            lock (_lock)
            {
                _openScopes.Add(this);
                WriteUnitsInForce();
            }
        }


        // Static methods                                                                                                           
        internal static void SetDefaultUnitSystem(UnitSystem unitSystem)
        {
            lock (_lock)
            {
                _defaultUnitSystem = unitSystem;
                WriteUnitsInForce();
            }
        }
        private static void WriteUnitsInForce()
        {
            for (int i = _openScopes.Count - 1; i >= 0; i--)
            {
                UnitSystem unitSystem = _openScopes[i]._getUnitSystem();
                if (unitSystem != null)
                {
                    unitSystem.WriteConverterUnits();
                    return;
                }
            }
            if (_defaultUnitSystem != null) _defaultUnitSystem.WriteConverterUnits();
        }


        // Methods                                                                                                                  
        public void Dispose()
        {
            lock (_lock)
            {
                if (_openScopes.Remove(this)) WriteUnitsInForce();
            }
        }
    }
}
