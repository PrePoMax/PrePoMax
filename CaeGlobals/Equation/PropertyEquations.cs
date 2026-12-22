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
        [PmxKey(1)] private bool _checkFailed;


        // Properties                                                                                                               
        public int Count { get { return _equations.Count; } }
        public bool CheckFailed { get { return _checkFailed; } set { _checkFailed = value; } }


        // Constructors                                                                                                             
        public PropertyEquations()
        {
            _equations = new OrderedDictionary<string, EquationContainer>("Property equations");
        }


        // Methods                                                                                                                  
        public static bool IsEquationProperty(object owner, string path)
        {
            int index;
            PropertyInfo property = GetProperty(ref owner, path, out index);
            if (property == null || !property.CanRead) return false;
            if (index >= 0) return property.PropertyType == typeof(double[]);
            return property.CanWrite && (property.PropertyType == typeof(double) || property.PropertyType == typeof(int));
        }
        public static object GetPropertyValue(double value, Type propertyType)
        {
            if (propertyType == typeof(int)) return (int)Math.Round(value, MidpointRounding.AwayFromZero);
            else return value;
        }
        public EquationString GetEquation(object owner, string path)
        {
            EquationContainer equation;
            return _equations.TryGetValue(path, out equation) && !IsChanged(owner, path, equation) ? equation.Equation : null;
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
                if (IsChanged(owner, path, _equations[path])) _equations.Remove(path);
            }
        }
        //
        private static bool IsChanged(object owner, string path, EquationContainer equation)
        {
            try
            {
                return !IsValueOfEquation(owner, path, equation);
            }
            catch
            {
                // An equation with a missing parameter is kept, and reported by the check
                return false;
            }
        }
        private static PropertyInfo GetProperty(ref object owner, string path, out int index)
        {
            // Point[0] is the first item of an array
            index = -1;
            if (path.EndsWith("]"))
            {
                int start = path.LastIndexOf('[');
                index = int.Parse(path.Substring(start + 1, path.Length - start - 2));
                path = path.Substring(0, start);
            }
            //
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
            int index;
            PropertyInfo property = GetProperty(ref owner, path, out index);
            if (property == null) return false;
            //
            object value = property.GetValue(owner);
            if (index >= 0) value = ((double[])value)[index];
            object equationValue = GetPropertyValue(equation.Value, property.PropertyType);
            if (Equals(value, equationValue)) return true;
            // A property that calculates its value, as 180 - angle, returns it with a round-off error
            return value is double number && equationValue is double equationNumber &&
                   Math.Abs(number - equationNumber) <= 1E-12 * Math.Max(Math.Abs(equationNumber), 1);
        }
        private static void SetValue(object owner, string path, double value)
        {
            int index;
            PropertyInfo property = GetProperty(ref owner, path, out index);
            if (property == null) return;
            //
            if (index >= 0) ((double[])property.GetValue(owner))[index] = value;
            else property.SetValue(owner, GetPropertyValue(value, property.PropertyType),
                                   BindingFlags.DoNotWrapExceptions, null, null, null);
        }
    }
}
