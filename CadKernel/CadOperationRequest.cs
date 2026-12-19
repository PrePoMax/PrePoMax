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

namespace CadKernel
{
    // One geometry operation and what follows it, as one call: the operation on its input texts with typed parameters,
    // then the follow-up that today's chain of processes makes of each output - the division of the closed faces
    // (DivideAfter, 0 for none), the import form, the counts of the bodies of the inputs - with the split count
    // NumOfAutomaticSplitFaces as it is read when the command runs, which a Regenerate sets per command. The factory
    // methods of a group of operations are in a file of their own (CadOperationRequest.Group1.cs, ...)
    public partial class CadOperationRequest
    {
        // Variables                                                                                                                
        public const string FaceIdsKey = "face_ids";
        public const string TransformDefinitionKey = "transform_definition";
        public const string TransformKey = "transform";
        //
        private readonly CadOperationKindEnum _kind;
        private readonly string _jobName;
        private readonly List<CadOperationInput> _inputs;
        private readonly List<CadOperationParameter> _parameters;
        private int _divideAfter;
        private CadImportFormEnum _importForm;
        private bool _countInputBodies;
        private bool _preview;
        private CadVisParameters _visParameters;
        private int _numOfAutomaticSplitFaces;
        private int _numOfVisualizationAttempts;
        private CadTransform _transform;
        private bool _inputIsCompound;


        // Properties                                                                                                               
        public CadOperationKindEnum Kind { get { return _kind; } }
        // The name the jobs of the operation run under, the name of the part
        public string JobName { get { return _jobName; } }
        public IReadOnlyList<CadOperationInput> Inputs { get { return _inputs; } }
        public IReadOnlyList<CadOperationParameter> Parameters { get { return _parameters; } }
        public int DivideAfter { get { return _divideAfter; } set { _divideAfter = value; } }
        public CadImportFormEnum ImportForm { get { return _importForm; } set { _importForm = value; } }
        public bool CountInputBodies { get { return _countInputBodies; } set { _countInputBodies = value; } }
        public bool Preview { get { return _preview; } set { _preview = value; } }
        public CadVisParameters VisParameters { get { return _visParameters; } set { _visParameters = value; } }
        public int NumOfAutomaticSplitFaces
        {
            get { return _numOfAutomaticSplitFaces; }
            set { _numOfAutomaticSplitFaces = value; }
        }
        // How often the visualization of a part is tried, as the replace of a part's geometry tries it five times;
        // the worker makes it once
        public int NumOfVisualizationAttempts
        {
            get { return _numOfVisualizationAttempts; }
            set { _numOfVisualizationAttempts = Math.Max(1, value); }
        }
        public CadTransform Transform { get { return _transform; } }
        // The replace of a split surface imports a compound for a compound input and a part for any other
        public bool InputIsCompound { get { return _inputIsCompound; } set { _inputIsCompound = value; } }


        // Constructor                                                                                                              
        public CadOperationRequest(CadOperationKindEnum kind, string jobName, CadImportFormEnum importForm,
                                   int numOfAutomaticSplitFaces, CadVisParameters visParameters)
        {
            _kind = kind;
            _jobName = jobName;
            _inputs = new List<CadOperationInput>();
            _parameters = new List<CadOperationParameter>();
            _divideAfter = 0;
            _importForm = importForm;
            _countInputBodies = false;
            _preview = false;
            _visParameters = visParameters;
            _numOfAutomaticSplitFaces = Math.Max(1, numOfAutomaticSplitFaces);
            _numOfVisualizationAttempts = 1;
            _transform = null;
        }


        // Methods                                                                                                                  
        public void AddInput(CadOperationInputRoleEnum role, int key, string brepText)
        {
            if (brepText == null) throw new ArgumentNullException(nameof(brepText));
            _inputs.Add(new CadOperationInput(role, key, brepText));
        }
        public void SetInts(string key, int[] values)
        {
            Set(new CadOperationParameter(key, values ?? new int[0]));
        }
        public void SetReals(string key, double[] values)
        {
            Set(new CadOperationParameter(key, values ?? new double[0]));
        }
        public void SetText(string key, string text)
        {
            Set(new CadOperationParameter(key, text ?? ""));
        }
        public CadOperationParameter GetParameter(string key)
        {
            foreach (CadOperationParameter parameter in _parameters)
            {
                if (parameter.Key == key) return parameter;
            }
            return null;
        }
        private void Set(CadOperationParameter parameter)
        {
            _parameters.RemoveAll(existing => existing.Key == parameter.Key);
            _parameters.Add(parameter);
        }
    }
}
