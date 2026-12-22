// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using UnitsNet;
using UnitsNet.Units;
using NCalc;
using NCalc.Exceptions;
using NCalc.Factories;
using NCalc.Handlers;
using NCalc.Visitors;
using System.Text.RegularExpressions;
using System.Reflection;


namespace CaeGlobals
{
    public static class MyNCalc
    {
        // Variables                                                                                                                
        public static OrderedDictionary<string, object> _existingParameters = null;
        // The parameter count grows with the model - a parameter is registered for every face of every
        // part - and an equation is evaluated once per symbol draw, so nothing that is derived from the
        // parameters may be rebuilt per evaluation. These three are, and they are dropped together
        // whenever the parameters are replaced or a name is added
        private static List<string> _sortedDottedParameterNames = null;
        private static Dictionary<string, string> _bracketedEquations = null;
        private static Dictionary<string, object> _ncalcParameters = null;
        [ThreadStatic] private static bool _equalSignRequired;
        public static OrderedDictionary<string, object> ExistingParameters
        {
            get { return _existingParameters; }
            set { _existingParameters = value; ClearParameterCaches(); }
        }
        public static Func<int, int, double> Dist;
        public static Func<int, int, double> DistX;
        public static Func<int, int, double> DistY;
        public static Func<int, int, double> DistZ;
        private const int _maxNumberOfLogicalExpressions = 10000;
        private static readonly ConcurrentDictionary<string, LogicalExpression> _logicalExpressions =
            new ConcurrentDictionary<string, LogicalExpression>();
        private static readonly ExpressionConfiguration _configuration =
            ExpressionConfiguration.FromOptions(ExpressionOptions.IgnoreCaseAtBuiltInFunctions);
        private static readonly ExpressionConfiguration _arrayConfiguration =
            ExpressionConfiguration.FromOptions(ExpressionOptions.IgnoreCaseAtBuiltInFunctions |
                                                ExpressionOptions.IterateParameters);
        private static readonly Dictionary<string, ExpressionFunction> _functions =
            new Dictionary<string, ExpressionFunction>(StringComparer.OrdinalIgnoreCase)
            {
                { "Dist", args => GetDistance("Dist", Dist, args) },
                { "DistX", args => GetDistance("DistX", DistX, args) },
                { "DistY", args => GetDistance("DistY", DistY, args) },
                { "DistZ", args => GetDistance("DistZ", DistZ, args) }
            };


        // Methods                                                                                                                  
        static public double ConvertFromString(string valueString, Func<string, double> ConvertToCurrentUnits)
        {
            double valueDouble;
            valueString = valueString.Trim();
            //
            if (valueString.Length == 0 || valueString == "=") return 0;   // empty string -> 0
            if (!double.TryParse(valueString, out valueDouble))
            {
                // An equation can be entered without the equal sign
                if (!valueString.StartsWith("="))
                {
                    if (_equalSignRequired) return ConvertToCurrentUnits(valueString);
                    return ConvertWithEqualSign(ref valueString, x => ConvertFromString(x, ConvertToCurrentUnits));
                }
                else
                {
                    string unit;
                    valueString = valueString.Substring(1, valueString.Length - 1);
                    valueString = AddBracketsToSpecialParameterNames(valueString);
                    EquationText.SplitUnit(valueString, out valueString, out unit);
                    //List<string> parameters = GetParameters(valueString);
                    Expression e = GetExpression(valueString);
                    valueDouble = ConvertToDouble(Evaluate(e));
                    //
                    if (unit != null) valueDouble = ConvertUnit(valueDouble, unit, ConvertToCurrentUnits);
                }
            }
            //
            return valueDouble;
        }
        static private double ConvertUnit(double value, string unit, Func<string, double> ConvertToCurrentUnits)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return value;
            //
            string error = "'" + unit + "' is not a valid unit. A unit can be used only once, at the end of the equation.";
            if (ConvertToCurrentUnits == null) throw new CaeException(error);
            //
            try
            {
                return ConvertToCurrentUnits(value.ToString("R") + " " + unit);
            }
            catch (Exception ex)
            {
                throw new CaeException(error + Environment.NewLine + ex.Message);
            }
        }
        /// <summary>
        /// Converts the text of a field. A text the field does not take as a value, a value with a unit or one of its
        /// words is an equation, and gets the equal sign that marks it as one.
        /// </summary>
        static public T ConvertWithEqualSign<T>(ref string text, Func<string, T> convert)
        {
            if (text.TrimStart().StartsWith("=")) return convert(text);
            //
            bool equalSignRequired = _equalSignRequired;
            try
            {
                _equalSignRequired = true;
                return convert(text);
            }
            catch
            {
            }
            finally
            {
                _equalSignRequired = equalSignRequired;
            }
            //
            text = "=" + text.Trim();
            return convert(text);
        }
        static public double SolveEquation(string valueString)
        {
            double valueDouble;
            valueString = valueString.Trim();
            //
            if (valueString.Length == 0 || valueString == "=") return 0;   // empty string -> 0
            if (!double.TryParse(valueString, out valueDouble))
            {
                if (valueString.StartsWith("="))
                {
                    valueString = valueString.Substring(1, valueString.Length - 1);
                    valueString = AddBracketsToSpecialParameterNames(valueString);
                    Expression e = GetExpression(valueString);
                    valueDouble = ConvertToDouble(Evaluate(e));
                }
                else throw new CaeException("Equation error:" + Environment.NewLine + "Equation must start with = sign.");
            }
            //
            return valueDouble;
        }
        static public double[] SolveArrayEquation(string equation)
        {
            double[] values;
            string scalarEquation = equation;
            equation = equation.Trim();
            //
            if (equation.Length == 0 || equation == "=")
                throw new CaeException("Equation error:" + Environment.NewLine + "Equation cannot be evaluated.");
            //
            if (equation.StartsWith("="))
            {
                equation = equation.Substring(1, equation.Length - 1);
                equation = AddBracketsToSpecialParameterNames(equation);
                //
                Expression e = GetArrayExpression(equation);
                object result = Evaluate(e);
                if (result is List<object> list)
                {
                    // Array equation
                    if (list.Count > 0)
                    {
                        values = new double[list.Count];
                        for (int i = 0; i < values.Length; i++) values[i] = ConvertToDouble(list[i]);
                    }
                    // Scalar equation
                    else values = new double[] { ConvertFromString(scalarEquation, null) };
                }
                else values = new double[] { ConvertToDouble(result) };
            }
            else throw new CaeException("Equation error:" + Environment.NewLine + "Equation must start with = sign.");
            //
            return values;
        }
        static public bool HasErrors(string equation, out HashSet<string> parameterNames)
        {
            parameterNames = null;
            try
            {
                double valueDouble;
                //
                equation = equation.Trim();
                //
                if (equation.Length == 0 || equation == "=") return false;
                if (!double.TryParse(equation, out valueDouble))
                {
                    if (equation.StartsWith("="))
                    {
                        equation = equation.Substring(1, equation.Length - 1);
                        equation = AddBracketsToSpecialParameterNames(equation);
                        parameterNames = GetParameters(equation);
                        //
                        ConvertToDouble(Evaluate(GetExpression(equation)));
                    }
                }
                //
                return false;
            }
            catch
            {
                return true;
            }
        }
        //
        static public Expression GetExpression(string expression)
        {
            return new Expression(GetLogicalExpression(expression), _configuration,
                                  new ExpressionContext(GetNCalcParameters(), null, _functions), CultureInfo.InvariantCulture);
        }
        static public Expression GetArrayExpression(string expression)
        {
            // IterateParameters writes the current value of each enumerated parameter back into
            // Parameters, so this must not be given the shared dictionary
            Dictionary<string, object> parameters = new Dictionary<string, object>(GetNCalcParameters());
            return new Expression(GetLogicalExpression(expression), _arrayConfiguration,
                                  new ExpressionContext(parameters, null, _functions), CultureInfo.InvariantCulture);
        }
        static private LogicalExpression GetLogicalExpression(string expression)
        {
            // A parsed equation depends only on its text. The cache of NCalc cannot be used, since the integers of
            // a parsed equation are changed
            LogicalExpression logicalExpression;
            if (_logicalExpressions.TryGetValue(expression, out logicalExpression)) return logicalExpression;
            //
            try
            {
                logicalExpression = ParseExpression(expression);
                logicalExpression.Accept(new IntegerToDoubleVisitor());
            }
            catch (Exception ex)
            {
                throw new CaeException("Equation error:" + Environment.NewLine + ex.Message);
            }
            //
            if (_logicalExpressions.Count >= _maxNumberOfLogicalExpressions) _logicalExpressions.Clear();
            _logicalExpressions[expression] = logicalExpression;
            return logicalExpression;
        }
        static private LogicalExpression ParseExpression(string expression)
        {
            string powerExpression = EquationPower.Convert(expression);
            try
            {
                return LogicalExpressionFactory.Create(powerExpression, _configuration.Parsing, CultureInfo.InvariantCulture);
            }
            catch when (powerExpression != expression)
            {
                // The position in the error must be the position in the equation of the user
                LogicalExpressionFactory.Create(expression, _configuration.Parsing, CultureInfo.InvariantCulture);
                throw;
            }
        }
        static private object Evaluate(Expression e)
        {
            try
            {
                return e.Evaluate();
            }
            catch (NCalcEvaluationException ex) when (ex.InnerException is InvalidCastException)
            {
                // NCalc hides the reason in the inner exception
                throw new CaeException("Equation error:" + Environment.NewLine + ex.InnerException.Message);
            }
            catch (InvalidOperationException ex)
            {
                // The message of NCalc gives only the operation and the types: True * 2: Boolean, Double
                throw new CaeException("Equation error:" + Environment.NewLine + "The operator cannot be used on these values: " +
                                       ex.Message);
            }
        }
        static private double ConvertToDouble(object value)
        {
            if (value == null) throw new CaeException("Equation error:" + Environment.NewLine + "The equation has no value.");
            //
            TypeCode typeCode = Convert.GetTypeCode(value);
            // Adding a zero turns -0 into 0
            if (typeCode == TypeCode.Boolean || (typeCode >= TypeCode.SByte && typeCode <= TypeCode.Decimal))
                return Convert.ToDouble(value) + 0.0;
            // A list: (1,2)
            if (typeCode == TypeCode.Object)
                throw new CaeException("Equation error:" + Environment.NewLine + "The value of the equation is not a number.");
            //
            double valueDouble;
            double.TryParse(value.ToString(), out valueDouble);
            return valueDouble;
        }
        /// <summary>
        /// Sets the value of a single parameter. Writing to ExistingParameters directly leaves the
        /// prepared parameters of the expressions holding the previous value
        /// </summary>
        static public void SetParameterValue(string name, object value)
        {
            if (_existingParameters == null) return;
            //
            bool newName = !_existingParameters.ContainsKey(name);
            _existingParameters[name] = value;
            // A name that already exists cannot change how an equation is rewritten or which
            // parameters an expression is given, so only its value is carried over
            if (newName) ClearParameterCaches();
            else if (_ncalcParameters != null) _ncalcParameters[name] = value;
        }
        static private void ClearParameterCaches()
        {
            _sortedDottedParameterNames = null;
            _bracketedEquations = null;
            _ncalcParameters = null;
        }
        static private Dictionary<string, object> GetNCalcParameters()
        {
            PrepareParameterCaches();
            return _ncalcParameters;
        }
        static private void PrepareParameterCaches()
        {
            if (_ncalcParameters != null) return;
            //
            _sortedDottedParameterNames = new List<string>();
            _ncalcParameters = new Dictionary<string, object>();
            _bracketedEquations = new Dictionary<string, string>();
            //
            if (_existingParameters != null)
            {
                foreach (var entry in _existingParameters)
                {
                    if (entry.Key.Contains('.')) _sortedDottedParameterNames.Add(entry.Key);
                    _ncalcParameters[entry.Key] = entry.Value;
                }
                // Longest first, so that a name that contains a shorter one is replaced before it
                _sortedDottedParameterNames.Sort((first, second) => second.Length.CompareTo(first.Length));
            }
            // The constants are added last so that they cannot be overwritten by a parameter
            _ncalcParameters["pi"] = Math.PI;
            _ncalcParameters["Pi"] = Math.PI;
        }
        static public HashSet<string> GetParameters(string expression)
        {
            try
            {
                return new HashSet<string>(GetLogicalExpression(expression).Accept(new ParameterExtractionVisitor()));
            }
            catch
            {
                return new HashSet<string>();
            }
        }
        //
        static public string AddBracketsToSpecialParameterNames(string expr)
        {
            PrepareParameterCaches();
            // The rewriting depends on the equation and on the parameter names, and both are stable
            // between the evaluations of one drawn model
            string bracketedExpr;
            if (_bracketedEquations.TryGetValue(expr, out bracketedExpr)) return bracketedExpr;
            //
            bracketedExpr = GetExprWithBracketedParameterNames(expr);
            _bracketedEquations[expr] = bracketedExpr;
            return bracketedExpr;
        }
        static private string GetExprWithBracketedParameterNames(string expr)
        {
            // Step 1: Replace each parameter with a unique placeholder
            int count = 0;
            string placeholder;
            string bracketedParam;
            Dictionary<string, string> placeholders = new Dictionary<string, string>();
            //
            foreach (var param in _sortedDottedParameterNames)
            {
                // Create a unique placeholder
                placeholder = $"@{count++}@";
                bracketedParam = $"[{param}]";
                // Replace all instances of the parameter with the placeholder
                if (expr.Contains(bracketedParam))
                {
                    expr = expr.Replace(bracketedParam, placeholder);
                    // Store the mapping between placeholder and actual parameter
                    placeholders[placeholder] = param;
                }
                else if (expr.Contains(param))
                {
                    expr = expr.Replace(param, placeholder);
                    // Store the mapping between placeholder and actual parameter
                    placeholders[placeholder] = param;
                }
            }
            // Step 2: Replace the placeholders with the bracketed parameter names
            string bracketed;
            foreach (var entry in placeholders)
            {
                bracketed = $"[{entry.Value}]";
                expr = expr.Replace(entry.Key, bracketed);
            }
            //
            return expr;
        }
        static public string[] GetReservedParameterNames()
        {
            return new string[] { "Pi", "pi", "x", "y", "z" };
        }
        //
        static public string[] GetFunctionConstants()
        {
            return new string[] { "Pi" };
        }
        static public string[] GetFunctionSnippets()
        {
            return new string[] { "Abs(^)",
                                  "Acos(^)",
                                  "Asin(^)",
                                  "Atan(^)",
                                  "Ceiling(^)",
                                  "Cos(^)",
                                  "Dist(^, )",
                                  "DistX(^, )",
                                  "DistY(^, )",
                                  "DistZ(^, )",
                                  "Exp(^)",
                                  "Floor(^)",
                                  "IEEERemainder(^, )",
                                  "Ln(^)",
                                  "Log(^, )",
                                  "Log10(^)",
                                  "Max(^, )",
                                  "Min(^, )",
                                  "Pow(^, )",
                                  "Round(^, )",
                                  "Sign(^)",
                                  "Sin(^)",
                                  "Sqrt(^)",
                                  "Tan(^)",
                                  "Truncate(^)",
                                  "If(^, , )" };
        }
        // User functions
        private static object GetDistance(string name, Func<int, int, double> distance, FunctionData args)
        {
            if (args.Count != 2)
                throw new ArgumentException(name + "() requires two parameters: " + name + "(NodeId1, NodeId2).");
            int id1 = Convert.ToInt32(args.Evaluate(0));
            int id2 = Convert.ToInt32(args.Evaluate(1));
            //
            if (distance != null) return distance(id1, id2);
            else return double.NaN;
        }
    }
}
