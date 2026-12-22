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
using System.Reflection;

namespace CaeGlobals
{
    // The equations of the double and int properties of an object. The properties keep the values, so the code that uses
    // them does not know about the equations, and CheckEquations sets them again when the parameters change
    [PmxType(1035)]
    public class PropertyEquations
    {
        // Variables                                                                                                                
        [PmxKey(0)] private OrderedDictionary<string, EquationContainer> _equations;


        // Properties                                                                                                               
        public int Count { get { return _equations.Count; } }


        // Constructors                                                                                                             
        public PropertyEquations()
        {
            _equations = new OrderedDictionary<string, EquationContainer>("Property equations");
        }


        // Methods                                                                                                                  
        public static bool IsEquationProperty(object owner, string path)
        {
            PropertyInfo property = GetProperty(ref owner, path);
            return property != null && property.CanRead && property.CanWrite &&
                   (property.PropertyType == typeof(double) || property.PropertyType == typeof(int));
        }
        public static object GetPropertyValue(double value, Type propertyType)
        {
            if (propertyType == typeof(int)) return (int)Math.Round(value, MidpointRounding.AwayFromZero);
            else return value;
        }
        public EquationString GetEquation(string path)
        {
            EquationContainer equation;
            return _equations.TryGetValue(path, out equation) ? equation.Equation : null;
        }
        public void SetEquation(string path, EquationContainer equation)
        {
            _equations.Remove(path);
            if (equation.IsEquation()) _equations.Add(path, equation);
        }
        public void CheckEquations(object owner)
        {
            // A property can limit the others, as the time period does the time increments, so the values are set until
            // none of them changes
            bool changed = _equations.Count > 0;
            for (int i = 0; i <= _equations.Count && changed; i++)
            {
                changed = false;
                foreach (var entry in _equations)
                {
                    entry.Value.CheckEquation();
                    if (!IsValueOfEquation(owner, entry.Key, entry.Value))
                    {
                        SetValue(owner, entry.Key, entry.Value.Value);
                        changed = true;
                    }
                }
            }
            if (changed) RemoveChangedEquations(owner);
        }
        // Removes the equations of the properties that got another value after the equation was set
        public void RemoveChangedEquations(object owner)
        {
            foreach (var path in _equations.Keys.ToArray())
            {
                try
                {
                    if (!IsValueOfEquation(owner, path, _equations[path])) _equations.Remove(path);
                }
                catch
                {
                    // An equation with a missing parameter is kept, and reported by the check
                }
            }
        }
        //
        private static PropertyInfo GetProperty(ref object owner, string path)
        {
            PropertyInfo property = null;
            string[] names = path.Split('.');
            for (int i = 0; i < names.Length; i++)
            {
                if (i > 0) owner = property.GetValue(owner);
                if (owner == null) return null;
                property = owner.GetType().GetProperty(names[i]);
                if (property == null) return null;
            }
            return property;
        }
        private static bool IsValueOfEquation(object owner, string path, EquationContainer equation)
        {
            PropertyInfo property = GetProperty(ref owner, path);
            return property != null && Equals(property.GetValue(owner), GetPropertyValue(equation.Value, property.PropertyType));
        }
        private static void SetValue(object owner, string path, double value)
        {
            PropertyInfo property = GetProperty(ref owner, path);
            if (property != null) property.SetValue(owner, GetPropertyValue(value, property.PropertyType),
                                                    BindingFlags.DoNotWrapExceptions, null, null, null);
        }
    }
}
