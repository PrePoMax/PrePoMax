// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Globalization;
using System.IO;
using CadKernel;
using CaeGlobals;
using CaeJob;
using CaeMesh;

namespace PrePoMax
{
    // The parts of a CAD file from the geometry kernel. Reading a foreign file can crash OpenCASCADE, so it is read in
    // the worker process: NetGenMesher.exe imports the file in one pass and answers with one package, which is read
    // here and deleted. The package is a format of our own, validated by the library, so it is read in process, and
    // the texts in it count as qualified, since the worker read each of them back. When the worker fails or its
    // package cannot be read, this import falls back to the file path and says so in the output window
    internal class KernelCadPartSource : ICadPartSource
    {
        // Variables                                                                                                                
        private const string ImportPackageCommand = "CAD_IMPORT_PACKAGE";
        private const string CompoundPackageCommand = "CAD_COMPOUND_PACKAGE";
        private const string PackageExtension = ".pmxcadpk";
        private readonly Controller _controller;
        private readonly CadVisParameters _visParameters;
        private readonly Action<string> _writeOutput;
        private readonly ICadPartSource _fallbackSource;


        // Constructor                                                                                                              
        public KernelCadPartSource(Controller controller, CadVisParameters visParameters, Action<string> writeOutput,
                                   ICadPartSource fallbackSource)
        {
            _controller = controller;
            _visParameters = visParameters;
            _writeOutput = writeOutput;
            _fallbackSource = fallbackSource;
        }


        // Methods                                                                                                                  
        public CadPartData[] ImportAssembly(string assemblyFileName, string splitCommand, int numOfSplitFaces)
        {
            string inputArgument = GetFileKindName(splitCommand) + " \"" + assemblyFileName.ToUTF8() + "\"";
            bool cancelled;
            CadPartData[] parts = ImportPackage(ImportPackageCommand, inputArgument, assemblyFileName, numOfSplitFaces,
                                                out cancelled);
            if (parts != null || cancelled) return parts;
            return _fallbackSource.ImportAssembly(assemblyFileName, splitCommand, numOfSplitFaces);
        }
        public CadPartData[] ImportCompound(string brepFileName, int numOfSplitFaces)
        {
            string inputArgument = "\"" + brepFileName.ToUTF8() + "\"";
            bool cancelled;
            CadPartData[] parts = ImportPackage(CompoundPackageCommand, inputArgument, brepFileName, numOfSplitFaces,
                                                out cancelled);
            if (parts != null) return parts;
            if (cancelled) throw new CaeException("The import of the compound " + brepFileName + " was cancelled.");
            return _fallbackSource.ImportCompound(brepFileName, numOfSplitFaces);
        }
        // <command> <input> <out package> <numSplitFaces> <linear> <relative> <angular> <threads>
        private CadPartData[] ImportPackage(string command, string inputArgument, string fileName, int numOfSplitFaces,
                                            out bool cancelled)
        {
            cancelled = false;
            string packageFileName = _controller.GetCadWorkerFileName(PackageExtension);
            if (packageFileName == null)
            {
                WriteFallback(fileName, "there is no work directory");
                return null;
            }
            try
            {
                string argument = command + " " + inputArgument + " \"" + packageFileName.ToUTF8() + "\" " +
                                  Math.Max(numOfSplitFaces, 1) + " " +
                                  _visParameters.LinearDeflection.ToString("R", CultureInfo.InvariantCulture) + " " +
                                  (_visParameters.Relative ? 1 : 0) + " " +
                                  _visParameters.AngularDeflection.ToString("R", CultureInfo.InvariantCulture) + " " +
                                  Math.Max(1, Environment.ProcessorCount);
                JobStatus jobStatus = _controller.RunCadWorker("CadImport", argument);
                if (jobStatus == JobStatus.Killed)
                {
                    cancelled = true;
                    return null;
                }
                if (jobStatus != JobStatus.OK)
                {
                    WriteFallback(fileName, "the geometry kernel worker ended with the status " + jobStatus);
                    return null;
                }
                if (!File.Exists(packageFileName))
                {
                    WriteFallback(fileName, "the geometry kernel worker wrote no package");
                    return null;
                }
                CadPartData[] parts;
                using (CadAssembly assembly = CadAssembly.ReadPackage(packageFileName)) parts = assembly.GetParts();
                foreach (CadPartData part in parts)
                {
                    if (!part.Failed && part.BrepText != null) CadShapeCache.MarkQualified(part.BrepText);
                }
                return parts;
            }
            catch (Exception ex)
            {
                WriteFallback(fileName, "the package of the geometry kernel worker could not be read: " + ex.Message);
                return null;
            }
            finally
            {
                try
                {
                    if (File.Exists(packageFileName)) File.Delete(packageFileName);
                }
                catch
                {
                }
            }
        }
        private void WriteFallback(string fileName, string reason)
        {
            if (_writeOutput == null) return;
            _writeOutput("The geometry kernel did not import the file " + fileName + ": " + reason + "." +
                         Environment.NewLine + "The file is imported by the split processes instead." +
                         Environment.NewLine);
        }
        private static string GetFileKindName(string splitCommand)
        {
            if (splitCommand == "STEP_ASSEMBLY_SPLIT_TO_COMPOUNDS") return "STEP";
            else if (splitCommand == "IGES_ASSEMBLY_SPLIT_TO_COMPOUNDS") return "IGES";
            else if (splitCommand == "BREP_ASSEMBLY_SPLIT_TO_COMPOUNDS") return "BREP";
            else throw new NotSupportedException();
        }
    }
}
