// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Runtime.CompilerServices;
using NCalc;
using NCalc.Visitors;

namespace CaeGlobals
{
    // NCalc keeps a number written without a decimal point as an Int32 or an Int64, so integer arithmetic silently
    // overflows, 210000*20000 = -94967296. Visiting a parsed equation turns every such number into a double, and refuses
    // the operators that work on the bits of a number
    public class IntegerToDoubleVisitor : ILogicalExpressionVisitor<object>
    {
        // Methods                                                                                                                  
        public object Visit(TernaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            expression.LeftExpression.Accept(this);
            expression.MiddleExpression.Accept(this);
            expression.RightExpression.Accept(this);
            return null;
        }
        public object Visit(BinaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            if (expression.Type == BinaryExpressionType.BitwiseAnd) ThrowBitOperator("&", "Use && for a logical and.");
            else if (expression.Type == BinaryExpressionType.BitwiseOr) ThrowBitOperator("|", "Use || for a logical or.");
            else if (expression.Type == BinaryExpressionType.LeftShift) ThrowBitOperator("<<", "Use * and ^.");
            else if (expression.Type == BinaryExpressionType.RightShift) ThrowBitOperator(">>", "Use / and ^.");
            //
            expression.LeftExpression.Accept(this);
            expression.RightExpression.Accept(this);
            return null;
        }
        public object Visit(UnaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            if (expression.Type == UnaryExpressionType.BitwiseNot) ThrowBitOperator("~", "Use ! for a logical not.");
            //
            expression.Expression.Accept(this);
            return null;
        }
        public object Visit(ValueExpression expression)
        {
            if (expression.Value is int || expression.Value is long)
            {
                expression.Value = Convert.ToDouble(expression.Value);
                expression.Type = NCalc.ValueType.Float;
            }
            return null;
        }
        public object Visit(Function function)
        {
            return function.Parameters.Accept(this);
        }
        public object Visit(Identifier identifier)
        {
            return null;
        }
        public object Visit(LogicalExpressionList list)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            foreach (LogicalExpression expression in list) expression.Accept(this);
            return null;
        }
        private static void ThrowBitOperator(string bitOperator, string advice)
        {
            throw new CaeException("The operator " + bitOperator + " cannot be used in an equation. " + advice);
        }
    }
}
