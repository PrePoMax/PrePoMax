// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NCalc;
using NCalc.Visitors;

namespace CaeGlobals
{
    // Evaluates an equation with the rules of NCalc 1.3.8. The rules of later versions give other values: the bit
    // operators have another type and range, a text is added as a number, and more functions and operators are known
    public class EquationEvaluationVisitor : ILogicalExpressionVisitor<object>
    {
        // Variables                                                                                                                
        private static readonly Type[] _comparisonTypes = new Type[] { typeof(long), typeof(double), typeof(bool),
                                                                       typeof(string), typeof(decimal) };
        private IDictionary<string, object> _parameters;
        private Dictionary<string, object> _arrayItems;
        private Action<string, EquationFunctionArgs> _evaluateFunction;


        // Constructors                                                                                                             
        public EquationEvaluationVisitor(IDictionary<string, object> parameters,
                                         Action<string, EquationFunctionArgs> evaluateFunction)
        {
            _parameters = parameters;
            _evaluateFunction = evaluateFunction;
        }


        // Methods                                                                                                                  
        /// <summary>
        /// Sets the item that is used in place of an array parameter, without changing the parameters
        /// </summary>
        public void SetArrayItem(string name, object item)
        {
            if (_arrayItems == null) _arrayItems = new Dictionary<string, object>();
            _arrayItems[name] = item;
        }
        //
        public object Visit(TernaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            if (Convert.ToBoolean(expression.LeftExpression.Accept(this))) return expression.MiddleExpression.Accept(this);
            else return expression.RightExpression.Accept(this);
        }
        public object Visit(BinaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            object left = expression.LeftExpression.Accept(this);
            //
            if (expression.Type == BinaryExpressionType.And)
                return Convert.ToBoolean(left) && Convert.ToBoolean(expression.RightExpression.Accept(this));
            else if (expression.Type == BinaryExpressionType.Or)
                return Convert.ToBoolean(left) || Convert.ToBoolean(expression.RightExpression.Accept(this));
            //
            switch (expression.Type)
            {
                case BinaryExpressionType.BitwiseAnd:
                    return ConvertToBits(left) & ConvertToBits(expression.RightExpression.Accept(this));
                case BinaryExpressionType.BitwiseOr:
                    return ConvertToBits(left) | ConvertToBits(expression.RightExpression.Accept(this));
                case BinaryExpressionType.BitwiseXOr:
                    return ConvertToBits(left) ^ ConvertToBits(expression.RightExpression.Accept(this));
                case BinaryExpressionType.LeftShift:
                    return ConvertToBits(left) << ConvertToBits(expression.RightExpression.Accept(this));
                case BinaryExpressionType.RightShift:
                    return ConvertToBits(left) >> ConvertToBits(expression.RightExpression.Accept(this));
            }
            //
            if (expression.Type == BinaryExpressionType.Div && left == null)
                throw new CaeException("The operator '/' cannot be used on something that has no value.");
            object right = expression.RightExpression.Accept(this);
            switch (expression.Type)
            {
                case BinaryExpressionType.Plus:
                    if (left is string) return string.Concat(left, right);
                    return EquationArithmetic.Calculate('+', left, right);
                case BinaryExpressionType.Minus:
                    return EquationArithmetic.Calculate('-', left, right);
                case BinaryExpressionType.Times:
                    return EquationArithmetic.Calculate('*', left, right);
                case BinaryExpressionType.Div:
                    if (right != null && !IsReal(left) && !IsReal(right)) left = Convert.ToDouble(left);
                    return EquationArithmetic.Calculate('/', left, right);
                case BinaryExpressionType.Modulo:
                    return EquationArithmetic.Calculate('%', left, right);
                case BinaryExpressionType.Equal:
                    return Compare(left, right) == 0;
                case BinaryExpressionType.NotEqual:
                    return Compare(left, right) != 0;
                case BinaryExpressionType.Greater:
                    return Compare(left, right) > 0;
                case BinaryExpressionType.GreaterOrEqual:
                    return Compare(left, right) >= 0;
                case BinaryExpressionType.Lesser:
                    return Compare(left, right) < 0;
                case BinaryExpressionType.LesserOrEqual:
                    return Compare(left, right) <= 0;
                default:
                    throw new NotSupportedException();
            }
        }
        public object Visit(UnaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            object value = expression.Expression.Accept(this);
            //
            switch (expression.Type)
            {
                case UnaryExpressionType.Not:
                    return !Convert.ToBoolean(value);
                case UnaryExpressionType.Negate:
                    return EquationArithmetic.Calculate('-', 0, value);
                case UnaryExpressionType.BitwiseNot:
                    return ~ConvertToBits(value);
                default:
                    throw new NotSupportedException();
            }
        }
        public object Visit(ValueExpression expression)
        {
            return expression.Value;
        }
        public virtual object Visit(Function function)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            string name = function.Identifier.Name.ToLower();
            EquationFunctionArgs args = new EquationFunctionArgs(function.Parameters, this);
            //
            if (_evaluateFunction != null)
            {
                _evaluateFunction(name, args);
                if (args.HasResult) return args.Result;
            }
            //
            switch (name)
            {
                case "acos":
                    CheckCount("Acos", 1, args);
                    return Math.Acos(args.EvaluateToDouble(0));
                case "asin":
                    CheckCount("Asin", 1, args);
                    return Math.Asin(args.EvaluateToDouble(0));
                case "atan":
                    CheckCount("Atan", 1, args);
                    return Math.Atan(args.EvaluateToDouble(0));
                case "ceiling":
                    CheckCount("Ceiling", 1, args);
                    return Math.Ceiling(args.EvaluateToDouble(0));
                case "cos":
                    CheckCount("Cos", 1, args);
                    return Math.Cos(args.EvaluateToDouble(0));
                case "exp":
                    CheckCount("Exp", 1, args);
                    return Math.Exp(args.EvaluateToDouble(0));
                case "floor":
                    CheckCount("Floor", 1, args);
                    return Math.Floor(args.EvaluateToDouble(0));
                case "ieeeremainder":
                    CheckCount("IEEERemainder", 2, args);
                    return Math.IEEERemainder(args.EvaluateToDouble(0), args.EvaluateToDouble(1));
                case "if":
                    CheckCount("If", 3, args);
                    return Convert.ToBoolean(args.Evaluate(0)) ? args.Evaluate(1) : args.Evaluate(2);
                case "in":
                    return IsIn(args);
                case "log":
                    CheckCount("Log", 2, args);
                    return Math.Log(args.EvaluateToDouble(0), args.EvaluateToDouble(1));
                case "log10":
                    CheckCount("Log10", 1, args);
                    return Math.Log10(args.EvaluateToDouble(0));
                case "pow":
                    CheckCount("Pow", 2, args);
                    return Math.Pow(args.EvaluateToDouble(0), args.EvaluateToDouble(1));
                case "round":
                    CheckCount("Round", 2, args);
                    return Math.Round(args.EvaluateToDouble(0), Convert.ToInt16(args.Evaluate(1)), MidpointRounding.ToEven);
                case "sign":
                    CheckCount("Sign", 1, args);
                    return Math.Sign(args.EvaluateToDouble(0));
                case "sin":
                    CheckCount("Sin", 1, args);
                    return Math.Sin(args.EvaluateToDouble(0));
                case "sqrt":
                    CheckCount("Sqrt", 1, args);
                    return Math.Sqrt(args.EvaluateToDouble(0));
                case "tan":
                    CheckCount("Tan", 1, args);
                    return Math.Tan(args.EvaluateToDouble(0));
                case "truncate":
                    CheckCount("Truncate", 1, args);
                    return Math.Truncate(args.EvaluateToDouble(0));
                default:
                    throw new ArgumentException("Function not found", function.Identifier.Name);
            }
        }
        public virtual object Visit(Identifier identifier)
        {
            object value;
            if (_arrayItems != null && _arrayItems.TryGetValue(identifier.Name, out value)) return value;
            else if (_parameters != null && _parameters.TryGetValue(identifier.Name, out value)) return value;
            else throw new ArgumentException("Parameter was not defined", identifier.Name);
        }
        public object Visit(LogicalExpressionList list)
        {
            throw new NotSupportedException();
        }
        //
        private static void CheckCount(string functionName, int count, EquationFunctionArgs args)
        {
            if (args.Count != count)
                throw new ArgumentException(functionName + "() takes exactly " + count + " argument" + (count == 1 ? "" : "s"));
        }
        private static bool IsIn(EquationFunctionArgs args)
        {
            if (args.Count < 2) throw new ArgumentException("In() takes at least 2 arguments");
            //
            object value = args.Evaluate(0);
            for (int i = 1; i < args.Count; i++)
            {
                if (Compare(value, args.Evaluate(i)) == 0) return true;
            }
            return false;
        }
        private static int Compare(object a, object b)
        {
            if (a is double doubleA && b is double doubleB) return doubleA.CompareTo(doubleB);
            //
            if (a == null || b == null) throw new CaeException("Something that has no value cannot be compared.");
            //
            Type type = GetComparisonType(a.GetType(), b.GetType());
            return Comparer.Default.Compare(Convert.ChangeType(a, type), Convert.ChangeType(b, type));
        }
        private static Type GetComparisonType(Type a, Type b)
        {
            foreach (Type type in _comparisonTypes)
            {
                if (a == type || b == type) return type;
            }
            return a;
        }
        private static bool IsReal(object value)
        {
            return value is double || value is float || value is decimal;
        }
        private static int ConvertToBits(object value)
        {
            try
            {
                return Convert.ToUInt16(value);
            }
            catch (OverflowException)
            {
                throw new CaeException("The value " + value + " cannot be used with a bit operator (& | ^ ~ << >>). " +
                                       "Only values from 0 to 65535 can. Use Pow(x, y) for a power.");
            }
        }
    }
}
