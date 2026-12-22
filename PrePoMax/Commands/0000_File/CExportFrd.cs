// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using CaeGlobals;
using PrePoMax.Python.Journal;

namespace PrePoMax.Commands
{
    [PmxType(10560)]
    class CExportFrd : PostprocessCommand, IExportFileCommand
    {
        // Variables                                                                                                                
        [PmxKey(0)] private string _fileName;
        [PmxKey(1)] private string _resultName;


        // Properties                                                                                                               
        public string FileName { get { return _fileName; } set { _fileName = value; } }


        // Constructor                                                                                                              
        public CExportFrd(string fileName, string resultName)
            :base("Export results to FRD file")
        {
            _fileName = Tools.GetLocalPath(fileName);
            _resultName = resultName;
        }


        // Methods                                                                                                                  
        public override bool Execute(Controller receiver)
        {
            receiver.ExportFrd(Tools.GetGlobalPath(_fileName), _resultName);
            return true;
        }
        public override void ToPython(PythonJournalWriter writer)
        {
            writer.Statement(writer.Call("pmx", "export_frd", writer.OutputPath(Tools.GetGlobalPath(_fileName)),
                                         "result_name=" + PythonValueFormatter.Path(_resultName)));
            writer.CountEmittedCommand();
        }
        public override string GetCommandString()
        {
            return base.GetCommandString() + _fileName;
        }
    }
}
