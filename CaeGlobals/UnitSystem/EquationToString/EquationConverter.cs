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
using System.ComponentModel;
using System.Globalization;

namespace CaeGlobals
{
    // Shows and reads an EquationString with the units and the words of the string converter of the field
    public class EquationConverter<T> : TypeConverter where T : TypeConverter, new()
    {
        // Variables                                                                                                                
        private readonly T _stringConverter = new T();


        // Methods                                                                                                                  
        public override bool GetStandardValuesSupported(ITypeDescriptorContext context)
        {
            return _stringConverter.GetStandardValuesSupported(context);
        }
        public override bool GetStandardValuesExclusive(ITypeDescriptorContext context)
        {
            return _stringConverter.GetStandardValuesExclusive(context);
        }
        public override StandardValuesCollection GetStandardValues(ITypeDescriptorContext context)
        {
            // The string converters read the initial value in the constructor
            T stringConverter = new T();
            StandardValuesCollection values = stringConverter.GetStandardValues(context);
            if (values == null) return null;
            //
            List<EquationString> equations = new List<EquationString>();
            foreach (var value in values)
                equations.Add(new EquationString((string)stringConverter.ConvertTo(context, null, value, typeof(string))));
            return new StandardValuesCollection(equations);
        }
        public override bool CanConvertFrom(ITypeDescriptorContext context, Type sourceType)
        {
            return _stringConverter.CanConvertFrom(context, sourceType);
        }
        public override object ConvertFrom(ITypeDescriptorContext context, CultureInfo culture, object value)
        {
            return EquationToString.ConvertFromStringToEquationString(context, culture, value, _stringConverter.ConvertFrom);
        }
        public override object ConvertTo(ITypeDescriptorContext context, CultureInfo culture, object value, Type destinationType)
        {
            return EquationToString.ConvertToStringFromEquationString(context, culture, value, destinationType,
                                                                      _stringConverter.ConvertFrom, _stringConverter.ConvertTo);
        }
    }
}
