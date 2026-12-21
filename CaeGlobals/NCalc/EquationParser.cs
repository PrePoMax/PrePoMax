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
using System.Text;
using NCalc;
using NCalc.Exceptions;

namespace CaeGlobals
{
    // NCalc reads the structure of an equation - the operators, their precedence, the parentheses and the functions.
    // The names and the values are given to it as numbered names and are put back into the tree by EquationTreeBuilder,
    // so that a name or a number means what it meant for NCalc 1.3.8. What 1.3.8 refused is refused before that
    public class EquationParser
    {
        // Variables                                                                                                                
        private const int _maxTextLength = 30;
        private string _equation;
        private List<EquationToken> _tokens;


        // Constructors                                                                                                             
        private EquationParser(string equation)
        {
            _equation = equation;
        }


        // Methods                                                                                                                  
        public static ParsedEquation Parse(string equation)
        {
            try
            {
                return new ParsedEquation(new EquationParser(equation).GetTree());
            }
            catch (Exception ex)
            {
                return new ParsedEquation(ex.Message);
            }
        }
        private LogicalExpression GetTree()
        {
            _tokens = new EquationLexer(_equation).GetTokens();
            CheckTokens();
            //
            try
            {
                LogicalExpression tree = LogicalExpressionParser.Parse(GetNumberedText(), null, CultureInfo.InvariantCulture);
                return tree.Accept(new EquationTreeBuilder(_tokens));
            }
            catch (Exception ex) when (ex is NCalcParserException || ex is InsufficientExecutionStackException)
            {
                // The tokens are in a valid order, so NCalc gives up only on the depth of the equation
                throw new CaeException(EquationExpression.TooDeepMessage);
            }
        }
        private string GetNumberedText()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < _tokens.Count; i++)
            {
                if (_tokens[i].Type == EquationTokenTypeEnum.Name || _tokens[i].Type == EquationTokenTypeEnum.Value)
                    sb.Append(EquationTreeBuilder.GetNumberedName(i));
                else sb.Append(' ').Append(_tokens[i].Text).Append(' ');
            }
            return sb.ToString();
        }
        private void CheckTokens()
        {
            bool operandExpected = true;
            bool unaryOperator = false;
            EquationToken token;
            EquationScope scope = new EquationScope(null, false);
            //
            for (int i = 0; i < _tokens.Count; i++)
            {
                token = _tokens[i];
                if (operandExpected)
                {
                    switch (token.Type)
                    {
                        case EquationTokenTypeEnum.Value:
                            operandExpected = false;
                            break;
                        case EquationTokenTypeEnum.Name:
                            operandExpected = false;
                            if (IsType(i + 1, EquationTokenTypeEnum.LeftParenthesis))
                            {
                                i++;
                                if (IsType(i + 1, EquationTokenTypeEnum.RightParenthesis)) i++;
                                else
                                {
                                    scope = new EquationScope(scope, true);
                                    operandExpected = true;
                                }
                            }
                            break;
                        case EquationTokenTypeEnum.LeftParenthesis:
                            scope = new EquationScope(scope, false);
                            break;
                        case EquationTokenTypeEnum.Minus:
                        case EquationTokenTypeEnum.UnaryOperator:
                            if (unaryOperator) throw GetUnexpectedTokenException(i);
                            break;
                        default:
                            throw GetUnexpectedTokenException(i);
                    }
                    unaryOperator = token.Type == EquationTokenTypeEnum.Minus ||
                                    token.Type == EquationTokenTypeEnum.UnaryOperator;
                }
                else
                {
                    switch (token.Type)
                    {
                        case EquationTokenTypeEnum.BinaryOperator:
                        case EquationTokenTypeEnum.Minus:
                            operandExpected = true;
                            break;
                        case EquationTokenTypeEnum.QuestionMark:
                            if (scope.HasQuestionMark) throw GetUnexpectedTokenException(i);
                            scope.HasQuestionMark = true;
                            operandExpected = true;
                            break;
                        case EquationTokenTypeEnum.Colon:
                            if (!scope.IsColonExpected) throw GetUnexpectedTokenException(i);
                            scope.HasColon = true;
                            operandExpected = true;
                            break;
                        case EquationTokenTypeEnum.Comma:
                            if (!scope.IsFunction || scope.IsColonExpected) throw GetUnexpectedTokenException(i);
                            scope.HasQuestionMark = false;
                            scope.HasColon = false;
                            operandExpected = true;
                            break;
                        case EquationTokenTypeEnum.RightParenthesis:
                            if (scope.Parent == null || scope.IsColonExpected) throw GetUnexpectedTokenException(i);
                            scope = scope.Parent;
                            break;
                        default:
                            throw GetUnexpectedTokenException(i);
                    }
                }
            }
            //
            if (_tokens.Count == 0) throw new CaeException("The equation has no content.");
            else if (operandExpected) throw GetUnexpectedEndException("a value, a parameter or a function");
            else if (scope.IsColonExpected) throw GetUnexpectedEndException("':'");
            else if (scope.Parent != null) throw GetUnexpectedEndException("')'");
        }
        private bool IsType(int index, EquationTokenTypeEnum type)
        {
            return index < _tokens.Count && _tokens[index].Type == type;
        }
        private CaeException GetUnexpectedTokenException(int index)
        {
            int start = _tokens[index].Position;
            int end = index + 1 < _tokens.Count ? _tokens[index + 1].Position : _equation.Length;
            string text = _equation.Substring(start, end - start).Trim();
            if (text.Length > _maxTextLength) text = text.Substring(0, _maxTextLength) + "...";
            //
            return new CaeException("Unexpected '" + text + "' " + GetPlace(start) + ".");
        }
        private CaeException GetUnexpectedEndException(string expected)
        {
            return new CaeException("The equation is not finished: " + expected + " is missing " +
                                    GetPlace(_equation.Length) + ".");
        }
        private string GetPlace(int position)
        {
            string text = _equation.Substring(0, position).Trim();
            if (text.Length == 0) return "at the start of the equation";
            //
            if (text.Length > _maxTextLength) text = "..." + text.Substring(text.Length - _maxTextLength);
            return "after '" + text + "'";
        }
    }
}
