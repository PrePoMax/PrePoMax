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
using System.Globalization;

namespace CaeGlobals
{
    internal static class ParsedUnit<T> where T : struct, Enum
    {
        // Variables                                                                                                                
        [ThreadStatic] private static Dictionary<string, T> _units;
        [ThreadStatic] private static CultureInfo _culture;


        // Static methods                                                                                                           
        public static T Get(string abbreviation, Func<string, T> parse)
        {
            if (string.IsNullOrEmpty(abbreviation) || abbreviation.Length > 64) return parse(abbreviation);
            CultureInfo culture = CultureInfo.CurrentCulture;
            if (_units == null || !ReferenceEquals(_culture, culture))
            {
                _units = new Dictionary<string, T>(StringComparer.Ordinal);
                _culture = culture;
            }
            if (_units.TryGetValue(abbreviation, out T unit)) return unit;
            unit = parse(abbreviation);
            if (_units.Count >= 16) _units.Clear();
            _units[abbreviation] = unit;
            return unit;
        }
    }
}
