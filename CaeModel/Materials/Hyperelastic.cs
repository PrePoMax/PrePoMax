// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Runtime.Serialization;
using CaeGlobals;
using DynamicTypeDescriptor;

namespace CaeModel
{
    [PmxType(3290)]
    public enum HyperelasticModel
    {
        [StandardValue("NeoHooke", DisplayName = "Neo-Hooke",
                       Description = "The reduced polynomial strain energy of the first order.")]
        NeoHooke,
        [StandardValue("MooneyRivlin", DisplayName = "Mooney-Rivlin",
                       Description = "The polynomial strain energy of the first order.")]
        MooneyRivlin,
        [StandardValue("Yeoh", DisplayName = "Yeoh",
                       Description = "The reduced polynomial strain energy of the third order.")]
        Yeoh,
        [StandardValue("ArrudaBoyce", DisplayName = "Arruda-Boyce",
                       Description = "The eight chain strain energy defined by the shear modulus and the locking " +
                                     "stretch.")]
        ArrudaBoyce,
        [StandardValue("Ogden", DisplayName = "Ogden",
                       Description = "The strain energy in the principal stretches of the order 1 to 3.")]
        Ogden,
        [StandardValue("Polynomial", DisplayName = "Polynomial",
                       Description = "The strain energy in both deviatoric invariants of the order 1 to 3.")]
        Polynomial,
        [StandardValue("ReducedPolynomial", DisplayName = "Reduced polynomial",
                       Description = "The strain energy in the first deviatoric invariant of the order 1 to 3.")]
        ReducedPolynomial
    }

    [PmxType(3291)]
    public class Hyperelastic : MaterialProperty
    {
        // Variables                                                                                                                
        public const string C10 = "C10";
        public const string C01 = "C01";
        public const string C20 = "C20";
        public const string C11 = "C11";
        public const string C02 = "C02";
        public const string C30 = "C30";
        public const string C21 = "C21";
        public const string C12 = "C12";
        public const string C03 = "C03";
        public const string Mu = "Mu";
        public const string LambdaM = "LambdaM";
        public const string Mu1 = "Mu1";
        public const string Alpha1 = "Alpha1";
        public const string Mu2 = "Mu2";
        public const string Alpha2 = "Alpha2";
        public const string Mu3 = "Mu3";
        public const string Alpha3 = "Alpha3";
        public const string D1 = "D1";
        public const string D2 = "D2";
        public const string D3 = "D3";
        public const int MaxOrder = 3;
        public static readonly string[] AllCoefficientNames = new string[] { C10, C01, C20, C11, C02, C30, C21, C12, C03,
                                                                             Mu, LambdaM, Mu1, Alpha1, Mu2, Alpha2,
                                                                             Mu3, Alpha3, D1, D2, D3 };
        [PmxKey(0)] private HyperelasticModel _model;
        [PmxKey(1)] private int _order;
        [PmxKey(2)] private EquationContainer[][] _coefficientsTemp;


        // Properties                                                                                                               
        public HyperelasticModel Model { get { return _model; } }
        public int Order { get { return _order; } }
        public string[] CoefficientNames { get { return GetCoefficientNames(_model, _order); } }
        public int TemperatureId { get { return CoefficientNames.Length; } }
        public EquationContainer[][] CoefficientsTemp
        {
            get { return _coefficientsTemp; }
            set { SetCoefficientsTemp(value); }
        }


        // Constructors                                                                                                             
        public Hyperelastic(HyperelasticModel model, int order, double[][] coefficientsTemp)
        {
            SetModel(model, order);
            SetCoefficientsTemp(coefficientsTemp, false);
        }
        public Hyperelastic(HyperelasticModel model, int order, EquationContainer[][] coefficientsTemp)
        {
            SetModel(model, order);
            SetCoefficientsTemp(coefficientsTemp, false);
        }


        // Static methods                                                                                                           
        public static bool HasOrder(HyperelasticModel model)
        {
            return model == HyperelasticModel.Ogden ||
                   model == HyperelasticModel.Polynomial ||
                   model == HyperelasticModel.ReducedPolynomial;
        }
        public static string[] GetCoefficientNames(HyperelasticModel model, int order)
        {
            if (!HasOrder(model)) order = 1;
            if (order < 1 || order > MaxOrder)
                throw new CaeException("The order of the hyperelastic strain energy must be 1, 2 or 3.");
            //
            switch (model)
            {
                case HyperelasticModel.NeoHooke:
                    return new string[] { C10, D1 };
                case HyperelasticModel.MooneyRivlin:
                    return new string[] { C10, C01, D1 };
                case HyperelasticModel.Yeoh:
                    return new string[] { C10, C20, C30, D1, D2, D3 };
                case HyperelasticModel.ArrudaBoyce:
                    return new string[] { Mu, LambdaM, D1 };
                case HyperelasticModel.Ogden:
                    if (order == 1) return new string[] { Mu1, Alpha1, D1 };
                    if (order == 2) return new string[] { Mu1, Alpha1, Mu2, Alpha2, D1, D2 };
                    return new string[] { Mu1, Alpha1, Mu2, Alpha2, Mu3, Alpha3, D1, D2, D3 };
                case HyperelasticModel.Polynomial:
                    if (order == 1) return new string[] { C10, C01, D1 };
                    if (order == 2) return new string[] { C10, C01, C20, C11, C02, D1, D2 };
                    return new string[] { C10, C01, C20, C11, C02, C30, C21, C12, C03, D1, D2, D3 };
                case HyperelasticModel.ReducedPolynomial:
                    if (order == 1) return new string[] { C10, D1 };
                    if (order == 2) return new string[] { C10, C20, D1, D2 };
                    return new string[] { C10, C20, C30, D1, D2, D3 };
                default:
                    throw new NotSupportedException();
            }
        }
        public static bool IsCompressibility(string coefficientName)
        {
            return coefficientName == D1 || coefficientName == D2 || coefficientName == D3;
        }
        public static bool IsDimensionless(string coefficientName)
        {
            return coefficientName == LambdaM || coefficientName == Alpha1 || coefficientName == Alpha2 ||
                   coefficientName == Alpha3;
        }
        public static Type GetConverterType(string coefficientName)
        {
            if (IsCompressibility(coefficientName)) return typeof(StringCompressibilityConverter);
            else if (IsDimensionless(coefficientName)) return typeof(StringDoubleConverter);
            else return typeof(StringPressureConverter);
        }
        public static string GetDisplayName(string coefficientName)
        {
            switch (coefficientName)
            {
                case Mu: return "μ";
                case LambdaM: return "λm";
                case Mu1: return "μ1";
                case Alpha1: return "α1";
                case Mu2: return "μ2";
                case Alpha2: return "α2";
                case Mu3: return "μ3";
                case Alpha3: return "α3";
                default: return coefficientName;
            }
        }
        public static string GetKeywordName(HyperelasticModel model)
        {
            switch (model)
            {
                case HyperelasticModel.NeoHooke: return "Neo Hooke";
                case HyperelasticModel.MooneyRivlin: return "Mooney-Rivlin";
                case HyperelasticModel.Yeoh: return "Yeoh";
                case HyperelasticModel.ArrudaBoyce: return "Arruda-Boyce";
                case HyperelasticModel.Ogden: return "Ogden";
                case HyperelasticModel.Polynomial: return "Polynomial";
                case HyperelasticModel.ReducedPolynomial: return "Reduced Polynomial";
                default: throw new NotSupportedException();
            }
        }
        public static EquationContainer CreateContainer(string coefficientName, double value)
        {
            return new EquationContainer(GetConverterType(coefficientName), value);
        }


        // Methods                                                                                                                  
        [OnDeserialized]
        private void RestoreEquationCallbacks(StreamingContext context)
        {
            SetCoefficientsTemp(_coefficientsTemp, false);
        }
        private void SetModel(HyperelasticModel model, int order)
        {
            if (!HasOrder(model)) order = 1;
            GetCoefficientNames(model, order);
            //
            _model = model;
            _order = order;
        }
        private void SetCoefficientsTemp(double[][] value, bool checkEquation = true)
        {
            string[] names = CoefficientNames;
            CheckDataSize(value == null ? null : Array.ConvertAll(value, row => row == null ? -1 : row.Length),
                          names.Length + 1);
            EquationContainer[][] coefficientsTemp = new EquationContainer[value.Length][];
            //
            for (int i = 0; i < value.Length; i++)
            {
                coefficientsTemp[i] = new EquationContainer[names.Length + 1];
                for (int j = 0; j < names.Length; j++) coefficientsTemp[i][j] = CreateContainer(names[j], value[i][j]);
                coefficientsTemp[i][names.Length] =
                    new EquationContainer(typeof(StringTemperatureConverter), value[i][names.Length]);
            }
            SetCoefficientsTemp(coefficientsTemp, checkEquation);
        }
        private void SetCoefficientsTemp(EquationContainer[][] value, bool checkEquation = true)
        {
            string[] names = CoefficientNames;
            CheckDataSize(value == null ? null : Array.ConvertAll(value, row => row == null ? -1 : row.Length),
                          names.Length + 1);
            //
            Func<double, double>[] checkValues = new Func<double, double>[names.Length + 1];
            for (int i = 0; i < names.Length; i++)
            {
                if (IsCompressibility(names[i])) checkValues[i] = CheckNonNegative;
                else checkValues[i] = CheckFinite;
            }
            checkValues[names.Length] = CheckFinite;
            EquationContainer.SetAndCheck(ref _coefficientsTemp, value, checkValues, checkEquation);
        }
        private void CheckDataSize(int[] rowLengths, int numberOfValues)
        {
            if (rowLengths == null || rowLengths.Length == 0)
                throw new CaeException("At least one hyperelastic data point must be defined.");
            //
            for (int i = 0; i < rowLengths.Length; i++)
            {
                if (rowLengths[i] != numberOfValues)
                    throw new CaeException("Each " + GetKeywordName(_model).ToLower() + " hyperelastic data point " +
                                           "must contain " + numberOfValues + " values: " +
                                           string.Join(", ", CoefficientNames) + " and the temperature.");
            }
        }
        private double CheckFinite(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) throw new CaeException("The value must be finite.");
            else return value;
        }
        private double CheckNonNegative(double value)
        {
            CheckFinite(value);
            if (value < 0) throw new CaeException("The compressibility must not be negative.");
            else return value;
        }
        public double GetValue(int rowId, string coefficientName)
        {
            int id = Array.IndexOf(CoefficientNames, coefficientName);
            if (id < 0) return 0;
            else return _coefficientsTemp[rowId][id].Value;
        }
        public double GetInitialShearModulus(int rowId)
        {
            switch (_model)
            {
                case HyperelasticModel.NeoHooke:
                case HyperelasticModel.Yeoh:
                case HyperelasticModel.ReducedPolynomial:
                    return 2 * GetValue(rowId, C10);
                case HyperelasticModel.MooneyRivlin:
                case HyperelasticModel.Polynomial:
                    return 2 * (GetValue(rowId, C10) + GetValue(rowId, C01));
                case HyperelasticModel.ArrudaBoyce:
                    return GetValue(rowId, Mu);
                case HyperelasticModel.Ogden:
                    return GetValue(rowId, Mu1) + GetValue(rowId, Mu2) + GetValue(rowId, Mu3);
                default:
                    throw new NotSupportedException();
            }
        }
        // A zero compressibility is replaced by the solver with the one of an initial Poisson's ratio of 0.475
        public double GetInitialPoissonsRatio(int rowId)
        {
            double d1 = GetValue(rowId, D1);
            double shearModulus = GetInitialShearModulus(rowId);
            if (d1 <= 0 || shearModulus <= 0) return 0.475;
            //
            double bulkModulus = 2 / d1;
            return (3 * bulkModulus - 2 * shearModulus) / (2 * (3 * bulkModulus + shearModulus));
        }
        public double GetInitialYoungsModulus(int rowId)
        {
            return 2 * GetInitialShearModulus(rowId) * (1 + GetInitialPoissonsRatio(rowId));
        }
        private void CheckDataPoint(int rowId)
        {
            string dataPoint = _coefficientsTemp.Length == 1 ? "The hyperelastic material" :
                                                               "Hyperelastic data point " + (rowId + 1);
            if (GetInitialShearModulus(rowId) <= 0)
                throw new CaeException(dataPoint + " must have an initial shear modulus larger than 0.");
            //
            if (_model == HyperelasticModel.ArrudaBoyce && GetValue(rowId, LambdaM) <= 1)
                throw new CaeException(dataPoint + " must have a locking stretch larger than 1.");
            //
            if (_model == HyperelasticModel.Ogden)
            {
                string[] alphas = new string[] { Alpha1, Alpha2, Alpha3 };
                for (int i = 0; i < _order; i++)
                {
                    if (GetValue(rowId, alphas[i]) == 0)
                        throw new CaeException(dataPoint + " must have nonzero exponents α.");
                }
            }
        }
        public void CheckTemperatures()
        {
            int temperatureId = TemperatureId;
            for (int i = 1; i < _coefficientsTemp.Length; i++)
            {
                if (_coefficientsTemp[i][temperatureId].Value <= _coefficientsTemp[i - 1][temperatureId].Value)
                    throw new CaeException("Hyperelastic temperatures must be strictly increasing.");
            }
        }
        // IContainsEquations
        public override void CheckEquations()
        {
            for (int i = 0; i < _coefficientsTemp.Length; i++)
            {
                for (int j = 0; j < _coefficientsTemp[i].Length; j++) _coefficientsTemp[i][j].CheckEquation();
                CheckDataPoint(i);
            }
            CheckTemperatures();
        }
    }
}
