// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace CaeGlobals
{
    // The arithmetic of NCalc 1.3.8: two numbers are combined in the type C# would choose for them, a text is read as
    // a decimal number, and a combination that is not known gives no value instead of an error
    public static class EquationArithmetic
    {
        // Methods                                                                                                                  
        public static object Calculate(char operation, object a, object b)
        {
            if (a is double doubleA && b is double doubleB) return CalculateDouble(operation, doubleA, doubleB);
            //
            if (a == null || b == null)
                throw new CaeException("The operator '" + operation + "' cannot be used on something that has no value.");
            //
            a = ConvertFromText(a);
            b = ConvertFromText(b);
            TypeCode typeA = Type.GetTypeCode(a.GetType());
            TypeCode typeB = Type.GetTypeCode(b.GetType());
            //
            if (typeA == TypeCode.Boolean || typeB == TypeCode.Boolean)
                return CalculateBoolean(operation, typeA, typeB);
            else if (typeB == TypeCode.Byte && operation != '+') return null;
            else if (!IsNumber(typeA) || !IsNumber(typeB)) return null;
            //
            bool isRealA = typeA == TypeCode.Single || typeA == TypeCode.Double;
            bool isRealB = typeB == TypeCode.Single || typeB == TypeCode.Double;
            if (typeA == TypeCode.Decimal || typeB == TypeCode.Decimal)
            {
                if (isRealA || isRealB) throw GetNotAllowedException(operation, typeA, typeB);
                return CalculateDecimal(operation, Convert.ToDecimal(a), Convert.ToDecimal(b));
            }
            else if (typeA == TypeCode.Double || typeB == TypeCode.Double)
                return CalculateDouble(operation, Convert.ToDouble(a), Convert.ToDouble(b));
            else if (isRealA || isRealB)
                return CalculateSingle(operation, Convert.ToSingle(a), Convert.ToSingle(b));
            else if (typeA == TypeCode.UInt64 || typeB == TypeCode.UInt64)
            {
                if (IsSigned(typeA) || IsSigned(typeB)) throw GetNotAllowedException(operation, typeA, typeB);
                return CalculateUInt64(operation, Convert.ToUInt64(a), Convert.ToUInt64(b));
            }
            else if (typeA == TypeCode.Int64 || typeB == TypeCode.Int64)
                return CalculateInt64(operation, Convert.ToInt64(a), Convert.ToInt64(b));
            else if (typeA == TypeCode.UInt32 || typeB == TypeCode.UInt32)
            {
                if (IsSigned(typeA) || IsSigned(typeB))
                    return CalculateInt64(operation, Convert.ToInt64(a), Convert.ToInt64(b));
                return CalculateUInt32(operation, Convert.ToUInt32(a), Convert.ToUInt32(b));
            }
            else return CalculateInt32(operation, Convert.ToInt32(a), Convert.ToInt32(b));
        }
        private static object ConvertFromText(object value)
        {
            if (value is string || value is char) return decimal.Parse(value.ToString());
            return value;
        }
        private static bool IsNumber(TypeCode type)
        {
            return type >= TypeCode.SByte && type <= TypeCode.Decimal;
        }
        private static bool IsSigned(TypeCode type)
        {
            return type == TypeCode.SByte || type == TypeCode.Int16 || type == TypeCode.Int32 || type == TypeCode.Int64;
        }
        private static object CalculateBoolean(char operation, TypeCode typeA, TypeCode typeB)
        {
            if ((typeA == TypeCode.Boolean || IsNumber(typeA)) && (typeB == TypeCode.Boolean || IsNumber(typeB)))
            {
                if (operation == '+' || operation == '-' || typeA != TypeCode.Boolean)
                    throw GetNotAllowedException(operation, typeA, typeB);
            }
            return null;
        }
        private static CaeException GetNotAllowedException(char operation, TypeCode typeA, TypeCode typeB)
        {
            return new CaeException("The operator '" + operation + "' cannot be used on the types " + typeA + " and " +
                                    typeB + ".");
        }
        //
        private static object CalculateDouble(char operation, double a, double b)
        {
            switch (operation)
            {
                case '+': return a + b;
                case '-': return a - b;
                case '*': return a * b;
                case '/': return a / b;
                case '%': return a % b;
                default: throw new NotSupportedException();
            }
        }
        private static object CalculateSingle(char operation, float a, float b)
        {
            switch (operation)
            {
                case '+': return a + b;
                case '-': return a - b;
                case '*': return a * b;
                case '/': return a / b;
                case '%': return a % b;
                default: throw new NotSupportedException();
            }
        }
        private static object CalculateDecimal(char operation, decimal a, decimal b)
        {
            switch (operation)
            {
                case '+': return a + b;
                case '-': return a - b;
                case '*': return a * b;
                case '/': return a / b;
                case '%': return a % b;
                default: throw new NotSupportedException();
            }
        }
        private static object CalculateInt32(char operation, int a, int b)
        {
            switch (operation)
            {
                case '+': return a + b;
                case '-': return a - b;
                case '*': return a * b;
                case '/': return a / b;
                case '%': return a % b;
                default: throw new NotSupportedException();
            }
        }
        private static object CalculateUInt32(char operation, uint a, uint b)
        {
            switch (operation)
            {
                case '+': return a + b;
                case '-': return a - b;
                case '*': return a * b;
                case '/': return a / b;
                case '%': return a % b;
                default: throw new NotSupportedException();
            }
        }
        private static object CalculateInt64(char operation, long a, long b)
        {
            switch (operation)
            {
                case '+': return a + b;
                case '-': return a - b;
                case '*': return a * b;
                case '/': return a / b;
                case '%': return a % b;
                default: throw new NotSupportedException();
            }
        }
        private static object CalculateUInt64(char operation, ulong a, ulong b)
        {
            switch (operation)
            {
                case '+': return a + b;
                case '-': return a - b;
                case '*': return a * b;
                case '/': return a / b;
                case '%': return a % b;
                default: throw new NotSupportedException();
            }
        }
    }
}
