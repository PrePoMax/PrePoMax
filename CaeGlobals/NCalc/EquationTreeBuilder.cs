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
using System.Runtime.CompilerServices;
using NCalc;
using NCalc.Visitors;

namespace CaeGlobals
{
    public class EquationTreeBuilder : ILogicalExpressionVisitor<LogicalExpression>
    {
        // Variables                                                                                                                
        private const string _numberedNamePrefix = "n";
        private List<EquationToken> _tokens;


        // Constructors                                                                                                             
        public EquationTreeBuilder(List<EquationToken> tokens)
        {
            _tokens = tokens;
        }


        // Methods                                                                                                                  
        public static string GetNumberedName(int tokenIndex)
        {
            return _numberedNamePrefix + tokenIndex.ToString(CultureInfo.InvariantCulture);
        }
        private EquationToken GetToken(Identifier identifier)
        {
            return _tokens[int.Parse(identifier.Name.Substring(_numberedNamePrefix.Length), CultureInfo.InvariantCulture)];
        }
        //
        public LogicalExpression Visit(TernaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            expression.LeftExpression = expression.LeftExpression.Accept(this);
            expression.MiddleExpression = expression.MiddleExpression.Accept(this);
            expression.RightExpression = expression.RightExpression.Accept(this);
            return expression;
        }
        public LogicalExpression Visit(BinaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            expression.LeftExpression = expression.LeftExpression.Accept(this);
            expression.RightExpression = expression.RightExpression.Accept(this);
            return expression;
        }
        public LogicalExpression Visit(UnaryExpression expression)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            expression.Expression = expression.Expression.Accept(this);
            return expression;
        }
        public LogicalExpression Visit(Function function)
        {
            RuntimeHelpers.EnsureSufficientExecutionStack();
            function.Identifier.Name = GetToken(function.Identifier).Text;
            Span<LogicalExpression> parameters = function.Parameters.AsSpan();
            for (int i = 0; i < parameters.Length; i++) parameters[i] = parameters[i].Accept(this);
            return function;
        }
        public LogicalExpression Visit(Identifier identifier)
        {
            EquationToken token = GetToken(identifier);
            if (token.Type == EquationTokenTypeEnum.Value) return new ValueExpression(token.Value);
            //
            identifier.Name = token.Text;
            return identifier;
        }
        public LogicalExpression Visit(ValueExpression expression)
        {
            throw new NotSupportedException();
        }
        public LogicalExpression Visit(LogicalExpressionList list)
        {
            throw new NotSupportedException();
        }
    }
}
