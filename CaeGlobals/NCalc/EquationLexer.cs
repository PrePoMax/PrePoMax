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

namespace CaeGlobals
{
    // Splits an equation into the tokens NCalc 1.3.8 knew, because the stored equations were written for it.
    // A character that starts no token is skipped, and so is the beginning of a token that is not finished:
    // @a is a, 5.+1 is +1 and e-a is a
    public class EquationLexer
    {
        // Variables                                                                                                                
        private string _equation;
        private int _position;


        // Constructors                                                                                                             
        public EquationLexer(string equation)
        {
            _equation = equation;
        }


        // Methods                                                                                                                  
        public List<EquationToken> GetTokens()
        {
            EquationToken token;
            List<EquationToken> tokens = new List<EquationToken>();
            //
            _position = 0;
            while (_position < _equation.Length)
            {
                token = ReadToken();
                if (token != null) tokens.Add(token);
            }
            return tokens;
        }
        private EquationToken ReadToken()
        {
            char c = _equation[_position];
            //
            if (IsLetter(c)) return ReadWord();
            else if (IsDigit(c) || c == '.') return ReadNumber();
            else if (c == '\'') return ReadString();
            else if (c == '#') return ReadDate();
            else if (c == '[') return ReadBracketedName();
            else return ReadOperator();
        }
        private EquationToken ReadWord()
        {
            int start = _position;
            // An exponent without a number in front of it: e+5 is no token of an equation, e+ is skipped
            char next = GetCharacter(_position + 1);
            if (IsExponent(_equation[_position]) && (next == '+' || next == '-'))
            {
                _position += 2;
                if (!SkipDigits()) return null;
                throw new CaeException("The number '" + _equation.Substring(start, _position - start) +
                                       "' has no digits in front of the exponent.");
            }
            //
            while (_position < _equation.Length && (IsLetter(_equation[_position]) || IsDigit(_equation[_position])))
                _position++;
            //
            string word = _equation.Substring(start, _position - start);
            if (word == "and") return new EquationToken(EquationTokenTypeEnum.BinaryOperator, "&&", null, start);
            else if (word == "or") return new EquationToken(EquationTokenTypeEnum.BinaryOperator, "||", null, start);
            else if (word == "not") return new EquationToken(EquationTokenTypeEnum.UnaryOperator, "!", null, start);
            else if (word == "true") return new EquationToken(EquationTokenTypeEnum.Value, word, true, start);
            else if (word == "false") return new EquationToken(EquationTokenTypeEnum.Value, word, false, start);
            else return new EquationToken(EquationTokenTypeEnum.Name, word, null, start);
        }
        private EquationToken ReadNumber()
        {
            int start = _position;
            bool isInteger = true;
            //
            SkipDigits();
            if (GetCharacter(_position) == '.')
            {
                isInteger = false;
                _position++;
                if (!SkipDigits()) return null;
            }
            if (IsExponent(GetCharacter(_position)))
            {
                isInteger = false;
                _position++;
                if (GetCharacter(_position) == '+' || GetCharacter(_position) == '-') _position++;
                if (!SkipDigits()) return null;
            }
            //
            string text = _equation.Substring(start, _position - start);
            double value = isInteger ? GetIntegerValue(text) : double.Parse(text, NumberStyles.Float,
                                                                           CultureInfo.InvariantCulture);
            return new EquationToken(EquationTokenTypeEnum.Value, text, value, start);
        }
        // An integer is a double, so that 1/2 is 0.5 and 210000*20000 does not overflow. An integer above the range
        // of an Int32 keeps the digits of a Single, as it always did: 2147483648 is 2147483600
        private static double GetIntegerValue(string text)
        {
            int int32;
            long int64;
            if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int32)) return int32;
            else if (long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int64))
                return double.Parse(((float)int64).ToString("R", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            else throw new CaeException("The integer number '" + text + "' is too large. Write it with a decimal point.");
        }
        private EquationToken ReadString()
        {
            char c;
            int start = _position;
            StringBuilder value = new StringBuilder();
            //
            _position++;
            while (_position < _equation.Length)
            {
                c = _equation[_position++];
                if (c == '\'') return new EquationToken(EquationTokenTypeEnum.Value, _equation.Substring(start, _position - start),
                                                        value.ToString(), start);
                else if (c < ' ') return null;
                else if (c != '\\') value.Append(c);
                else if (!ReadEscapeSequence(value)) return null;
            }
            return null;
        }
        private bool ReadEscapeSequence(StringBuilder value)
        {
            if (_position >= _equation.Length) return false;
            //
            char c = _equation[_position++];
            if (c == 'n') value.Append('\n');
            else if (c == 'r') value.Append('\r');
            else if (c == 't') value.Append('\t');
            else if (c == '\'' || c == '\\') value.Append(c);
            else if (c == 'u')
            {
                int start = _position;
                while (_position < start + 4)
                {
                    if (_position >= _equation.Length) return false;
                    if (!Uri.IsHexDigit(_equation[_position++])) return false;
                }
                value.Append((char)int.Parse(_equation.Substring(start, 4), NumberStyles.HexNumber,
                                             CultureInfo.InvariantCulture));
            }
            else return false;
            //
            return true;
        }
        private EquationToken ReadDate()
        {
            int start = _position;
            string text = ReadEnclosedText('#');
            if (text == null) return null;
            //
            DateTime date;
            if (!DateTime.TryParse(text, out date)) throw new CaeException("The date '" + text + "' is not valid.");
            return new EquationToken(EquationTokenTypeEnum.Value, "#" + text + "#", date, start);
        }
        private EquationToken ReadBracketedName()
        {
            int start = _position;
            string text = ReadEnclosedText(']');
            if (text == null) return null;
            //
            return new EquationToken(EquationTokenTypeEnum.Name, text, null, start);
        }
        private string ReadEnclosedText(char end)
        {
            int start = _position + 1;
            int endPosition = _equation.IndexOf(end, start);
            if (endPosition < 0)
            {
                _position = _equation.Length;
                return null;
            }
            _position = endPosition + 1;
            return _equation.Substring(start, endPosition - start);
        }
        private EquationToken ReadOperator()
        {
            int start = _position;
            char c = _equation[_position++];
            char next = GetCharacter(_position);
            //
            switch (c)
            {
                case '(':
                    return new EquationToken(EquationTokenTypeEnum.LeftParenthesis, "(", null, start);
                case ')':
                    return new EquationToken(EquationTokenTypeEnum.RightParenthesis, ")", null, start);
                case ',':
                    return new EquationToken(EquationTokenTypeEnum.Comma, ",", null, start);
                case '?':
                    return new EquationToken(EquationTokenTypeEnum.QuestionMark, "?", null, start);
                case ':':
                    return new EquationToken(EquationTokenTypeEnum.Colon, ":", null, start);
                case '-':
                    return new EquationToken(EquationTokenTypeEnum.Minus, "-", null, start);
                case '~':
                    return new EquationToken(EquationTokenTypeEnum.UnaryOperator, "~", null, start);
                case '!':
                    if (next == '=') return GetTwoCharacterOperator("!=", start);
                    return new EquationToken(EquationTokenTypeEnum.UnaryOperator, "!", null, start);
                case '+':
                case '*':
                case '/':
                case '%':
                case '^':
                    return new EquationToken(EquationTokenTypeEnum.BinaryOperator, c.ToString(), null, start);
                case '&':
                    if (next == '&') return GetTwoCharacterOperator("&&", start);
                    return new EquationToken(EquationTokenTypeEnum.BinaryOperator, "&", null, start);
                case '|':
                    if (next == '|') return GetTwoCharacterOperator("||", start);
                    return new EquationToken(EquationTokenTypeEnum.BinaryOperator, "|", null, start);
                case '=':
                    if (next == '=') return GetTwoCharacterOperator("==", start);
                    return new EquationToken(EquationTokenTypeEnum.BinaryOperator, "==", null, start);
                case '<':
                    if (next == '<') return GetTwoCharacterOperator("<<", start);
                    else if (next == '=') return GetTwoCharacterOperator("<=", start);
                    else if (next == '>') return GetTwoCharacterOperator("!=", start);
                    return new EquationToken(EquationTokenTypeEnum.BinaryOperator, "<", null, start);
                case '>':
                    if (next == '>') return GetTwoCharacterOperator(">>", start);
                    else if (next == '=') return GetTwoCharacterOperator(">=", start);
                    return new EquationToken(EquationTokenTypeEnum.BinaryOperator, ">", null, start);
                default:
                    return null;
            }
        }
        private EquationToken GetTwoCharacterOperator(string text, int start)
        {
            _position++;
            return new EquationToken(EquationTokenTypeEnum.BinaryOperator, text, null, start);
        }
        private char GetCharacter(int position)
        {
            return position < _equation.Length ? _equation[position] : '\0';
        }
        private bool SkipDigits()
        {
            int start = _position;
            while (_position < _equation.Length && IsDigit(_equation[_position])) _position++;
            return _position > start;
        }
        private static bool IsLetter(char c)
        {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';
        }
        private static bool IsDigit(char c)
        {
            return c >= '0' && c <= '9';
        }
        private static bool IsExponent(char c)
        {
            return c == 'e' || c == 'E';
        }
    }
}
