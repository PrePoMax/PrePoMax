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
            int[] indices;
            PropertyInfo property = GetProperty(ref owner, path, out indices);
            if (property == null || !property.CanRead) return false;
            if (indices.Length == 1) return property.PropertyType == typeof(double[]);
            if (indices.Length == 2) return property.PropertyType == typeof(double[][]);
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
        // The cells of a table property as the data points of a view hold them
        public EquationContainer[][] GetTable(object owner, string name, params Type[] converterTypes)
        {
            double[][] values = (double[][])owner.GetType().GetProperty(name).GetValue(owner);
            EquationContainer[][] cells = new EquationContainer[values.Length][];
            for (int i = 0; i < values.Length; i++)
            {
                cells[i] = new EquationContainer[values[i].Length];
                for (int j = 0; j < values[i].Length; j++)
                {
                    string path = GetCellPath(name, i, j);
                    if (GetEquation(owner, path) != null) cells[i][j] = _equations[path].DeepClone();
                    else cells[i][j] = new EquationContainer(converterTypes[j], values[i][j]);
                }
            }
            return cells;
        }
        // Sets the values of a table property and keeps the equations of the cells the table uses
        public void SetTable(object owner, string name, EquationContainer[][] cells, Func<int, int, bool> isCellUsed)
        {
            foreach (var path in _equations.Keys.Where(key => key.StartsWith(name + "[")).ToArray()) _equations.Remove(path);
            //
            PropertyInfo property = owner.GetType().GetProperty(name);
            double[][] previousValues = (double[][])property.GetValue(owner);
            double[][] values = new double[cells.Length][];
            for (int i = 0; i < cells.Length; i++)
            {
                values[i] = new double[cells[i].Length];
                for (int j = 0; j < cells[i].Length; j++)
                {
                    bool hasPrevious = previousValues != null && i < previousValues.Length && j < previousValues[i].Length;
                    double previous = hasPrevious ? previousValues[i][j] : 0;
                    try
                    {
                        // A number that was only shown keeps all its digits
                        values[i][j] = cells[i][j].Value;
                        if (Math.Abs(values[i][j] - previous) <= 1E-12 * Math.Abs(previous)) values[i][j] = previous;
                    }
                    catch (Exception) when (cells[i][j].IsEquation())
                    {
                        // An equation with a missing parameter keeps the last value, and is reported by the check
                        values[i][j] = previous;
                    }
                    if (isCellUsed(i, j)) SetEquation(GetCellPath(name, i, j), cells[i][j].DeepClone());
                }
            }
            property.SetValue(owner, values);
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
        private static string GetCellPath(string name, int row, int column)
        {
            return name + "[" + row + "][" + column + "]";
        }
        private static bool AreEqual(double value1, double value2)
        {
            // A property that calculates its value, as 180 - angle, returns it with a round-off error
            return value1.Equals(value2) || Math.Abs(value1 - value2) <= 1E-12 * Math.Max(Math.Abs(value2), 1);
        }
        private static double[] GetArray(object value, int[] indices)
        {
            // Null for an item the array no longer has
            double[] array = null;
            if (indices.Length == 1) array = (double[])value;
            else if (value is double[][] table && indices[0] < table.Length) array = table[indices[0]];
            return array != null && indices[indices.Length - 1] < array.Length ? array : null;
        }
        private static PropertyInfo GetProperty(ref object owner, string path, out int[] indices)
        {
            // Point[0] is the first item of an array and TimeAmplitude[2][1] the second value of the third row of a table
            string[] parts = path.Split('[');
            indices = parts.Skip(1).Select(part => int.Parse(part.TrimEnd(']'))).ToArray();
            path = parts[0];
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
            int[] indices;
            PropertyInfo property = GetProperty(ref owner, path, out indices);
            if (property == null) return false;
            //
            object value = property.GetValue(owner);
            if (indices.Length > 0)
            {
                double[] array = GetArray(value, indices);
                if (array == null) return false;
                value = array[indices[indices.Length - 1]];
            }
            object equationValue = GetPropertyValue(equation.Value, property.PropertyType);
            return Equals(value, equationValue) ||
                   (value is double number && equationValue is double equationNumber && AreEqual(number, equationNumber));
        }
        private static void SetValue(object owner, string path, double value)
        {
            int[] indices;
            PropertyInfo property = GetProperty(ref owner, path, out indices);
            if (property == null) return;
            //
            if (indices.Length > 0)
            {
                double[] array = GetArray(property.GetValue(owner), indices);
                if (array != null) array[indices[indices.Length - 1]] = value;
            }
            else property.SetValue(owner, GetPropertyValue(value, property.PropertyType),
                                   BindingFlags.DoNotWrapExceptions, null, null, null);
        }
    }
}
