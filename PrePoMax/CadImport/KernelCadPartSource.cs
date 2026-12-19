// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using CadKernel;
using CaeGlobals;

namespace PrePoMax
{
    // The parts of a CAD file from the geometry kernel, read and split in one pass by cadn_assembly_import. The C API
    // has no import of a .brep file as one compound yet, so a compound made of parts or by an operation still comes
    // from the processes
    internal class KernelCadPartSource : ICadPartSource
    {
        // Variables                                                                                                                
        private readonly CadVisParameters _visParameters;
        private readonly Action<string> _writeOutput;
        private readonly ICadPartSource _compoundSource;


        // Constructor                                                                                                              
        public KernelCadPartSource(CadVisParameters visParameters, Action<string> writeOutput,
                                   ICadPartSource compoundSource)
        {
            _visParameters = visParameters;
            _writeOutput = writeOutput;
            _compoundSource = compoundSource;
        }


        // Methods                                                                                                                  
        public CadPartData[] ImportAssembly(string assemblyFileName, string splitCommand, int numOfSplitFaces)
        {
            CadFileKindEnum fileKind = GetFileKind(splitCommand);
            CadImportOptions options = new CadImportOptions(fileKind, numOfSplitFaces, fileKind != CadFileKindEnum.Brep,
                                                            true, _visParameters);
            Action<CadLogLevelEnum, string> writeLogMessage = (level, message) =>
            {
                if (_writeOutput != null) _writeOutput(message);
            };
            CadNativeLibrary.LogMessage += writeLogMessage;
            try
            {
                using (CadAssembly assembly = CadAssembly.Import(assemblyFileName, options, null))
                {
                    return assembly.GetParts();
                }
            }
            catch (CadKernelException ex)
            {
                MessageBoxes.ShowError("Splitting the file: '" + assemblyFileName + "' failed." + Environment.NewLine +
                                       "The geometry kernel ended with the status: " + ex.Status + "." +
                                       Environment.NewLine + ex.Message);
                return null;
            }
            finally
            {
                CadNativeLibrary.LogMessage -= writeLogMessage;
            }
        }
        public CadPartData[] ImportCompound(string brepFileName, int numOfSplitFaces)
        {
            return _compoundSource.ImportCompound(brepFileName, numOfSplitFaces);
        }
        private static CadFileKindEnum GetFileKind(string splitCommand)
        {
            if (splitCommand == "STEP_ASSEMBLY_SPLIT_TO_COMPOUNDS") return CadFileKindEnum.Step;
            else if (splitCommand == "IGES_ASSEMBLY_SPLIT_TO_COMPOUNDS") return CadFileKindEnum.Iges;
            else if (splitCommand == "BREP_ASSEMBLY_SPLIT_TO_COMPOUNDS") return CadFileKindEnum.Brep;
            else throw new NotSupportedException();
        }
    }
}
