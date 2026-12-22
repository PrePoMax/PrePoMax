// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace CaeGlobals
{
    // NCalc reads ^ as a bit operator with a low precedence and ** as a power, but not a minus after it: 2**-a is an
    // error and 10**-3**2 is 10**((-3)**2). The equation gets the operator ** and parentheses: 2^-a is 2**(-a)
    public static class EquationPower
    {
        // Variables                                                                                                                
        private static readonly Regex _tokens =
            new Regex(@"\[[^\]]*\]|\{[^}]*\}|'[^']*'|""[^""]*""|(\d+\.?\d*|\.\d+)([eE][+-]?\d+)?|\w+|\s+|\*\*|!=|.",
                      RegexOptions.Compiled | RegexOptions.Singleline);
        private static readonly Regex _operand = new Regex(@"^([\w\[\{'"".]|!$)", RegexOptions.Compiled);
        private static readonly Regex _operatorWord = new Regex("^(and|or|not|in|like)$",
                                                                RegexOptions.Compiled | RegexOptions.IgnoreCase);


        // Methods                                                                                                                  
        public static string Convert(string expression)
        {
            if (!expression.Contains('^') && !expression.Contains("**")) return expression;
            //
            int depth = 0;
            bool afterPower = false;
            string token;
            StringBuilder sb = new StringBuilder();
            // The depths of the parentheses that were added and are still open
            Stack<int> addedDepths = new Stack<int>();
            //
            foreach (Match match in _tokens.Matches(expression))
            {
                token = match.Value;
                if (string.IsNullOrWhiteSpace(token)) sb.Append(token);
                else if (token == "^" || token == "**")
                {
                    sb.Append("**");
                    afterPower = true;
                }
                else if (token == "-" && afterPower)
                {
                    sb.Append("(-");
                    addedDepths.Push(depth);
                    afterPower = false;
                }
                else
                {
                    // The power ends at the next operator, comma or parenthesis
                    if (token != "(" && (!_operand.IsMatch(token) || _operatorWord.IsMatch(token)))
                        AppendParentheses(sb, addedDepths, depth);
                    //
                    if (token == "(") depth++;
                    else if (token == ")") depth--;
                    sb.Append(token);
                    afterPower = false;
                }
            }
            AppendParentheses(sb, addedDepths, depth);
            //
            return sb.ToString();
        }
        private static void AppendParentheses(StringBuilder sb, Stack<int> addedDepths, int depth)
        {
            while (addedDepths.Count > 0 && addedDepths.Peek() == depth)
            {
                addedDepths.Pop();
                sb.Append(')');
            }
        }
    }
}
