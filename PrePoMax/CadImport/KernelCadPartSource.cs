// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Diagnostics;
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
    // here and deleted when the import is done. The package is a format of our own, validated by the library, so it is
    // read in process, and the texts in it count as qualified, since the worker read each of them back. When the worker fails or its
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
        public ICadPartList ImportAssembly(string assemblyFileName, string splitCommand, int numOfSplitFaces)
        {
            string inputArgument = GetFileKindName(splitCommand) + " \"" + assemblyFileName.ToUTF8() + "\"";
            bool cancelled;
            ICadPartList parts = ImportPackage(ImportPackageCommand, inputArgument, assemblyFileName, numOfSplitFaces,
                                                out cancelled);
            if (parts != null || cancelled) return parts;
            return _fallbackSource.ImportAssembly(assemblyFileName, splitCommand, numOfSplitFaces);
        }
        public ICadPartList ImportCompound(string brepFileName, int numOfSplitFaces)
        {
            string inputArgument = "\"" + brepFileName.ToUTF8() + "\"";
            bool cancelled;
            ICadPartList parts = ImportPackage(CompoundPackageCommand, inputArgument, brepFileName, numOfSplitFaces,
                                                out cancelled);
            if (parts != null) return parts;
            if (cancelled) throw new CaeException("The import of the compound " + brepFileName + " was stopped.");
            return _fallbackSource.ImportCompound(brepFileName, numOfSplitFaces);
        }
        // <command> <input> <out package> <numSplitFaces> <linear> <relative> <angular> <threads>. The worker runs only
        // when the library that reads its package is loaded. A worker that was cancelled or timed out is not followed
        // by the processes, which would wait as long again: the user is told as the split process tells it (stopped)
        private ICadPartList ImportPackage(string command, string inputArgument, string fileName, int numOfSplitFaces,
                                           out bool cancelled)
        {
            cancelled = false;
            try
            {
                CadNativeLibrary.EnsureLoaded();
            }
            catch (CadKernelException ex)
            {
                WriteFallback(fileName, "the geometry kernel library cannot be used: " + ex.Message);
                return null;
            }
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
                Stopwatch watch = Stopwatch.StartNew();
                JobStatus jobStatus = _controller.RunCadWorker("CadImport", argument);
                double workerSeconds = watch.Elapsed.TotalSeconds;
                if (jobStatus == JobStatus.Killed || jobStatus == JobStatus.TimedOut)
                {
                    cancelled = true;
                    DeleteFile(packageFileName);
                    MessageBoxes.ShowError("Splitting the file: '" + fileName + "' failed." + Environment.NewLine +
                                           "The geometry kernel worker ended with the status: " + jobStatus + "." +
                                           Environment.NewLine + "See the output window for the details.");
                    return null;
                }
                if (jobStatus != JobStatus.OK)
                {
                    WriteFallback(fileName, "the geometry kernel worker ended with the status " + jobStatus);
                    DeleteFile(packageFileName);
                    return null;
                }
                if (!File.Exists(packageFileName))
                {
                    WriteFallback(fileName, "the geometry kernel worker wrote no package");
                    return null;
                }
                watch.Restart();
                ICadPartList parts = OpenPackage(packageFileName, fileName);
                if (parts != null && _writeOutput != null)
                    _writeOutput("The geometry kernel worker imported " + parts.Count +
                                 (parts.Count == 1 ? " part in " : " parts in ") +
                                 workerSeconds.ToString("F2", CultureInfo.InvariantCulture) + " s; the package was read in " +
                                 watch.Elapsed.TotalSeconds.ToString("F2", CultureInfo.InvariantCulture) + " s." +
                                 Environment.NewLine);
                return parts;
            }
            catch (Exception ex)
            {
                WriteFallback(fileName, "the package of the geometry kernel worker could not be read: " + ex.Message);
                DeleteFile(packageFileName);
                return null;
            }
        }
        // The package is read lazily, a part when it is added, so the block of every part is read and checked here,
        // before any part is added: a damaged block makes the whole import fall back, and a part of the model is never
        // left without its siblings. The package stays until the part list is disposed
        internal ICadPartList OpenPackage(string packageFileName, string fileName)
        {
            CadAssembly assembly = null;
            try
            {
                assembly = CadAssembly.ReadPackage(packageFileName);
                string damagedPart = assembly.VerifyParts();
                if (damagedPart == null) return new CadAssemblyPartList(assembly, packageFileName);
                //
                assembly.Dispose();
                DeleteFile(packageFileName);
                WriteFallback(fileName, "a part of the package of the geometry kernel worker is damaged, " + damagedPart);
                return null;
            }
            catch (Exception ex)
            {
                assembly?.Dispose();
                DeleteFile(packageFileName);
                WriteFallback(fileName, "the package of the geometry kernel worker could not be read: " + ex.Message);
                return null;
            }
        }
        private static void DeleteFile(string fileName)
        {
            try
            {
                if (File.Exists(fileName)) File.Delete(fileName);
            }
            catch
            {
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
