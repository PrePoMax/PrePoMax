// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Text;

namespace CaeGlobals
{
    // Reads the text of an equation without evaluating it. Two values never follow each other in an equation, so the
    // first value that follows another one starts the unit: 2*9 m/s, a*2 mm, (2+3) 1/K
    public static class EquationText
    {
        // Variables                                                                                                                
        private const string _operators = "=+-*/^%&|<>!?:~";
        private const string _openings = "[{'\"#";
        private const string _closings = "]}'\"#";


        // Methods                                                                                                                  
        public static string AddEqualSign(string text)
        {
            if (text == null) return text;
            //
            text = text.Trim();
            if (text.Length == 0 || text.StartsWith("=") || double.TryParse(text, out _)) return text;
            else return "=" + text;
        }
        public static string RemoveSpaces(string equation)
        {
            equation = equation.Trim();
            StringBuilder sb = new StringBuilder(equation.Length);
            bool space = false;
            int end;
            for (int start = 0; start < equation.Length; start = end)
            {
                end = start + 1;
                char c = equation[start];
                if (char.IsWhiteSpace(c)) space = true;
                else
                {
                    // A space that separates two words is a part of the equation: a>1 and a<5, a*2 mm, a! mm
                    if (space && (sb[sb.Length - 1] == '!' || !IsSeparator(sb[sb.Length - 1])) && !IsSeparator(c) &&
                        c != ')') sb.Append(' ');
                    // The spaces of a name in brackets and of a text are kept
                    if (_openings.IndexOf(c) != -1) end = GetValueEnd(equation, start);
                    sb.Append(equation, start, end - start);
                    space = false;
                }
            }
            return sb.ToString();
        }
        public static void SplitUnit(string equation, out string expression, out string unit)
        {
            expression = equation;
            unit = null;
            //
            int depth;
            int unitStart = GetUnitStart(equation, out depth);
            if (unitStart == -1) return;
            //
            if (depth > 0)
                throw new CaeException("An operator is missing before '" + equation.Substring(unitStart) + "'. " +
                                       "A unit can be used only once, at the end of the equation.");
            //
            expression = equation.Substring(0, unitStart).Trim();
            unit = equation.Substring(unitStart).Trim();
        }
        public static bool IsValueWithUnit(string text, Func<string, bool> isReciprocalUnit)
        {
            int unitStart = GetUnitStart(text, out _);
            if (unitStart != -1) return double.TryParse(text.Substring(0, unitStart), out _);
            // 5 /s is a value with a unit, 5/a is an equation
            int slash = text.IndexOf('/');
            return isReciprocalUnit != null && slash != -1 && double.TryParse(text.Substring(0, slash), out _) &&
                   isReciprocalUnit(text.Substring(slash + 1).Trim());
        }
        public static bool CanContinueWithName(string text, int caretPosition, Type valueType)
        {
            // The equal sign is not needed in a field that takes only numbers. A name is not suggested for a unit
            if (text.Trim().Length == 0) return false;
            if (!text.TrimStart().StartsWith("=") && valueType != typeof(EquationString) && valueType != typeof(double) &&
                valueType != typeof(int)) return false;
            //
            return GetUnitStart(text.Substring(0, caretPosition), out _) == -1;
        }
        private static int GetUnitStart(string equation, out int depth)
        {
            depth = 0;
            char c;
            int end;
            int start = 0;
            bool afterValue = false;
            //
            while (start < equation.Length)
            {
                c = equation[start];
                end = start + 1;
                //
                if (char.IsWhiteSpace(c)) { }
                else if (c == '(')
                {
                    depth++;
                    afterValue = false;
                }
                else if (c == ')')
                {
                    depth--;
                    afterValue = true;
                }
                // The factorial ends a value: a! mm
                else if (c == '!' && afterValue && (end == equation.Length || equation[end] != '=')) { }
                // The percent sign at the end is a unit: 2*5 %
                else if (c == '%' && afterValue && equation.Substring(end).Trim().Length == 0) return start;
                else if (IsSeparator(c)) afterValue = false;
                else
                {
                    end = GetValueEnd(equation, start);
                    if (IsOperatorWord(equation, start, end)) afterValue = false;
                    else if (afterValue) return start;
                    else afterValue = true;
                }
                start = end;
            }
            return -1;
        }
        private static int GetValueEnd(string equation, int start)
        {
            char c = equation[start];
            int end = start + 1;
            //
            int opening = _openings.IndexOf(c);
            if (opening != -1)
            {
                while (end < equation.Length && equation[end] != _closings[opening])
                {
                    // A quote after a backslash is a part of the text
                    if (equation[end] == '\\' && (c == '\'' || c == '"')) end++;
                    end++;
                }
                return Math.Min(end + 1, equation.Length);
            }
            // Hexadecimal, octal and binary numbers: 0x10
            else if (c == '0' && end + 1 < equation.Length &&
                     (("xX".IndexOf(equation[end]) != -1 && char.IsAsciiHexDigit(equation[end + 1])) ||
                      ("oObB".IndexOf(equation[end]) != -1 && char.IsDigit(equation[end + 1]))))
            {
                while (end < equation.Length && char.IsLetterOrDigit(equation[end])) end++;
            }
            else if (char.IsDigit(c) || c == '.')
            {
                while (end < equation.Length && (char.IsDigit(equation[end]) || equation[end] == '.')) end++;
                // Exponent
                if (end < equation.Length && (equation[end] == 'e' || equation[end] == 'E'))
                {
                    int exponent = end + 1;
                    if (exponent < equation.Length && (equation[exponent] == '+' || equation[exponent] == '-')) exponent++;
                    if (exponent < equation.Length && char.IsDigit(equation[exponent]))
                    {
                        end = exponent;
                        while (end < equation.Length && char.IsDigit(equation[end])) end++;
                    }
                }
            }
            else
            {
                while (end < equation.Length && (char.IsLetterOrDigit(equation[end]) || equation[end] == '_' ||
                                                 equation[end] == '.')) end++;
            }
            return end;
        }
        private static bool IsSeparator(char c)
        {
            return c == '(' || c == ',' || _operators.IndexOf(c) != -1;
        }
        private static bool IsOperatorWord(string equation, int start, int end)
        {
            string word = equation.Substring(start, end - start).ToLowerInvariant();
            if (word == "and" || word == "or" || word == "not" || word == "like") return true;
            if (word != "in") return false;
            // Without a list or a text after it, in is the unit inch
            while (end < equation.Length && char.IsWhiteSpace(equation[end])) end++;
            return end < equation.Length && (equation[end] == '(' || equation[end] == '\'' || equation[end] == '"');
        }
    }
}
