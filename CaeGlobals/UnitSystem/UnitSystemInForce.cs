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
        private static UnitSystem _appliedSystem;
        private static UnitSystemType _appliedType;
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
            UnitSystem current = null;
            for (int i = _openScopes.Count - 1; i >= 0 && current == null; i--) current = _openScopes[i]._getUnitSystem();
            if (current == null) current = _defaultUnitSystem;
            if (current == null) return;
            // Resolve every scope again, even on a hit. Deserialization can change the type on the same instance.
            if (current.UnitSystemType == _appliedType && current.HasSameConverterUnits(_appliedSystem)) return;
            _appliedSystem = null;
            current.WriteConverterUnits();
            _appliedType = current.UnitSystemType;
            _appliedSystem = current;
        }


        // Methods                                                                                                                  
        public void Dispose()
        {
            lock (_lock)
            {
                int last = _openScopes.Count - 1;
                if (last >= 0 && ReferenceEquals(_openScopes[last], this)) _openScopes.RemoveAt(last);
                else if (!_openScopes.Remove(this)) return;
                WriteUnitsInForce();
            }
        }
    }
}
