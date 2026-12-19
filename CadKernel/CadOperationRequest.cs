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
        // The keys of the other parameters of the worker (cad_native_operations.h, CADN_KEY_*); CadOperationPackage
        // sends every key of this list and refuses any other. Ids are integers, the ids after the file names of the
        // command; face groups the integers the commands take: the number of groups, then per group the solid number,
        // the number of face ids and the ids
        public const string IdsKey = "ids";
        public const string FaceGroupsKey = "face_groups";
        public const string OffsetKey = "offset";
        public const string RepairOptionsKey = "repair_options";
        public const string ToleranceKey = "tolerance";
        public const string NumOfSplitFacesKey = "num_of_split_faces";
        public const string TwoPointsFaceKey = "two_points_face";
        public const string TwoPointsKey = "two_points";
        public const string SplitToolDefinitionKey = "split_tool_definition";
        public const string ToolTypeKey = "tool_type";
        public const string SplitTargetKey = "split_target";
        public const string FuzzyValueKey = "fuzzy_value";
        public const string ToolOffsetKey = "tool_offset";
        public const string ExtentKey = "extent";
        public const string PlaneOriginKey = "plane_origin";
        public const string PlaneNormalKey = "plane_normal";
        public const string Point1Key = "point_1";
        public const string Point2Key = "point_2";
        public const string ExtrusionOffsetKey = "extrusion_offset";
        public const string ExtrusionVectorKey = "extrusion_vector";
        public const string SplitSolidIdsKey = "split_solid_ids";
        public const string ToolFaceGroupsKey = "tool_face_groups";
        public const string ToolEdgeGroupsKey = "tool_edge_groups";
        public const string TargetFaceGroupsKey = "target_face_groups";
        public const string OutputNameKey = "output_name";
        public const string DividedNameKey = "divided_name";
        public const string TargetFileKey = "target_file";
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
        private string _failureError;
        private CadImportFormEnum _secondaryImportForm;
        private bool _countBodies;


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
        // The error of a result whose command failed (it ended with exit code 1) as the processes report it today; null
        // for the text of the source, "The command <command> ended with the status Failed for part '<job name>'."
        public string FailureError { get { return _failureError; } set { _failureError = value; } }
        // What is made of the outputs that are not results: the pieces a deletion of faces leaves and the files of the
        // solids a deletion of faces of a compound opened
        public CadImportFormEnum SecondaryImportForm
        {
            get { return _secondaryImportForm; }
            set { _secondaryImportForm = value; }
        }
        // The solids and the shells of each result are counted, as a replace of a split part counts them; the forms
        // BySolidCount and SurfaceReplace count them always
        public bool CountBodies { get { return _countBodies; } set { _countBodies = value; } }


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
            _failureError = null;
            _secondaryImportForm = CadImportFormEnum.None;
            _countBodies = false;
        }


        // Methods                                                                                                                  
        public void AddInput(CadOperationInputRoleEnum role, int key, string brepText)
        {
            if (brepText == null) throw new ArgumentNullException(nameof(brepText));
            _inputs.Add(new CadOperationInput(role, key, brepText));
        }
        // name: the file the command would read the text from (CadOperationInput.Name)
        public void AddInput(CadOperationInputRoleEnum role, int key, string brepText, string name)
        {
            if (brepText == null) throw new ArgumentNullException(nameof(brepText));
            _inputs.Add(new CadOperationInput(role, key, brepText, name));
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
