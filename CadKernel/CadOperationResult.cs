// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System.Collections.Generic;

namespace CadKernel
{
    // The answer to a CadOperationRequest: the status and the error, the lines the commands print (forwarded to the
    // output window in order; empty when the processes wrote them themselves), the outputs, the side data that the
    // commands write into side files today, the preview polylines and points, and the history of the entities
    public class CadOperationResult
    {
        // Variables                                                                                                                
        private readonly CadStatusEnum _status;
        private readonly bool _cancelled;
        private readonly string _error;
        private readonly string[] _log;
        private readonly CadLogLevelEnum[] _logLevels;
        private readonly CadOperationOutput[] _outputs;
        private readonly Dictionary<CadOperationArrayEnum, int[]> _arrays;
        private readonly double[][][] _previewPolylines;
        private readonly double[][] _previewPoints;
        private readonly CadOperationHistory[] _history;


        // Properties                                                                                                               
        public CadStatusEnum Status { get { return _status; } }
        public bool Succeeded { get { return _status == CadStatusEnum.Ok; } }
        public bool Cancelled { get { return _cancelled; } }
        public string Error { get { return _error; } }
        public string[] Log { get { return _log; } }
        // The level of each text of Log: Text for what the commands print to stdout, Error for stderr
        public CadLogLevelEnum[] LogLevels { get { return _logLevels; } }
        public CadOperationOutput[] Outputs { get { return _outputs; } }
        public double[][][] PreviewPolylines { get { return _previewPolylines; } }
        public double[][] PreviewPoints { get { return _previewPoints; } }
        public CadOperationHistory[] History { get { return _history; } }


        // Constructors                                                                                                             
        public CadOperationResult(CadStatusEnum status, bool cancelled, string error, string[] log,
                                  CadOperationOutput[] outputs, Dictionary<CadOperationArrayEnum, int[]> arrays,
                                  double[][][] previewPolylines, double[][] previewPoints, CadOperationHistory[] history)
            : this(status, cancelled, error, log, null, outputs, arrays, previewPolylines, previewPoints, history)
        {
        }
        public CadOperationResult(CadStatusEnum status, bool cancelled, string error, string[] log,
                                  CadLogLevelEnum[] logLevels, CadOperationOutput[] outputs,
                                  Dictionary<CadOperationArrayEnum, int[]> arrays, double[][][] previewPolylines,
                                  double[][] previewPoints, CadOperationHistory[] history)
        {
            _status = status;
            _cancelled = cancelled;
            _error = error;
            _log = log ?? new string[0];
            if (logLevels == null || logLevels.Length != _log.Length)
            {
                logLevels = new CadLogLevelEnum[_log.Length];
                for (int i = 0; i < logLevels.Length; i++) logLevels[i] = CadLogLevelEnum.Text;
            }
            _logLevels = logLevels;
            _outputs = outputs ?? new CadOperationOutput[0];
            _arrays = arrays ?? new Dictionary<CadOperationArrayEnum, int[]>();
            _previewPolylines = previewPolylines;
            _previewPoints = previewPoints;
            _history = history ?? new CadOperationHistory[0];
        }


        // Static methods                                                                                                           
        public static CadOperationResult Failed(string error, bool cancelled)
        {
            return new CadOperationResult(cancelled ? CadStatusEnum.Cancelled : CadStatusEnum.OperationFailed, cancelled,
                                          error, null, null, null, null, null, null);
        }


        // Methods                                                                                                                  
        // Null when the operation gave no such array
        public int[] GetArray(CadOperationArrayEnum array)
        {
            int[] values;
            return _arrays.TryGetValue(array, out values) ? values : null;
        }
    }
}
