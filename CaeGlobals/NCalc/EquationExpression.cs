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

namespace CaeGlobals
{
    public class EquationExpression
    {
        // Variables                                                                                                                
        public const string TooDeepMessage = "The equation is too long or has too many nested parentheses.";
        private ParsedEquation _parsedEquation;
        private IDictionary<string, object> _parameters;
        private Action<string, EquationFunctionArgs> _evaluateFunction;
        private bool _iterateParameters;


        // Properties                                                                                                               
        public string Error { get { return _parsedEquation.Error; } }
        public IDictionary<string, object> Parameters { get { return _parameters; } }


        // Constructors                                                                                                             
        public EquationExpression(ParsedEquation parsedEquation, IDictionary<string, object> parameters,
                                  Action<string, EquationFunctionArgs> evaluateFunction, bool iterateParameters)
        {
            _parsedEquation = parsedEquation;
            _parameters = parameters;
            _evaluateFunction = evaluateFunction;
            _iterateParameters = iterateParameters;
        }


        // Methods                                                                                                                  
        public bool HasErrors()
        {
            return _parsedEquation.Error != null;
        }
        /// <summary>
        /// Returns the value of the equation, or the list of the values for all items of the array parameters
        /// </summary>
        public object Evaluate()
        {
            if (HasErrors()) throw new CaeException(Error);
            //
            EquationEvaluationVisitor visitor = new EquationEvaluationVisitor(_parameters, _evaluateFunction);
            try
            {
                if (_iterateParameters) return EvaluateItems(visitor);
                else return _parsedEquation.Tree.Accept(visitor);
            }
            catch (InsufficientExecutionStackException)
            {
                throw new CaeException(TooDeepMessage);
            }
        }
        private List<object> EvaluateItems(EquationEvaluationVisitor visitor)
        {
            int count = 0;
            string firstName = null;
            IEnumerable items;
            List<KeyValuePair<string, IEnumerator>> enumerators = new List<KeyValuePair<string, IEnumerator>>();
            foreach (KeyValuePair<string, object> entry in _parameters)
            {
                items = entry.Value as IEnumerable;
                if (items == null) continue;
                //
                int itemCount = GetCount(items);
                if (firstName == null)
                {
                    firstName = entry.Key;
                    count = itemCount;
                }
                else if (itemCount != count)
                    throw new CaeException("The array parameters must have the same number of items: '" + firstName + "' has " +
                                           count + " and '" + entry.Key + "' has " + itemCount + ".");
                enumerators.Add(new KeyValuePair<string, IEnumerator>(entry.Key, items.GetEnumerator()));
            }
            //
            List<object> values = new List<object>(count);
            for (int i = 0; i < count; i++)
            {
                foreach (KeyValuePair<string, IEnumerator> entry in enumerators)
                {
                    entry.Value.MoveNext();
                    visitor.SetArrayItem(entry.Key, entry.Value.Current);
                }
                values.Add(_parsedEquation.Tree.Accept(visitor));
            }
            return values;
        }
        private static int GetCount(IEnumerable items)
        {
            if (items is ICollection collection) return collection.Count;
            //
            int count = 0;
            foreach (object item in items) count++;
            return count;
        }
    }
}
