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
using System.IO;
using CadKernel;
using FileInOut.Input;

namespace PrePoMax
{
    // The parts of a CAD file as the geometry kernel will give them, made by the processes the import runs today:
    // the split of the file, the division of the closed faces and the split to parts of every compound, and the
    // visualization of every other part, all their files read into data and deleted. A part whose visualization
    // process failed comes with no visualization and the status Ok, as its file came with no .vis
    internal class FileCadPartSource : ICadPartSource
    {
        // Variables                                                                                                                
        private const string SplitToPartsCommand = "BREP_ASSEMBLY_SPLIT_TO_PARTS";
        private readonly Controller _controller;


        // Constructor                                                                                                              
        public FileCadPartSource(Controller controller)
        {
            _controller = controller;
        }


        // Methods                                                                                                                  
        public ICadPartList ImportAssembly(string assemblyFileName, string splitCommand, int numOfSplitFaces)
        {
            string[] fileNames = _controller.SplitAssembly(assemblyFileName, splitCommand, numOfSplitFaces);
            if (fileNames == null) return null;
            //
            CadPartFiles partFiles = new CadPartFiles();
            try
            {
                AddPartFiles(partFiles, fileNames, -1, numOfSplitFaces);
                return ReadPartFiles(partFiles);
            }
            finally
            {
                DeleteFiles(partFiles.FilesToDelete);
            }
        }
        public ICadPartList ImportCompound(string brepFileName, int numOfSplitFaces)
        {
            CadPartFiles partFiles = new CadPartFiles();
            try
            {
                AddCompoundPartFiles(partFiles, brepFileName, "compound", -1, numOfSplitFaces);
                return ReadPartFiles(partFiles);
            }
            finally
            {
                DeleteFiles(partFiles.FilesToDelete);
            }
        }
        private void AddPartFiles(CadPartFiles partFiles, string[] fileNames, int parentIndex, int numOfSplitFaces)
        {
            foreach (string fileName in fileNames)
            {
                partFiles.FilesToDelete.Add(fileName);
                partFiles.FilesToDelete.Add(Path.ChangeExtension(fileName, ".colors"));
                string legacyName = GetLegacyName(fileName);
                if (Path.GetFileName(fileName).ToLower().Contains("compound"))
                {
                    AddCompoundPartFiles(partFiles, fileName, legacyName, parentIndex, numOfSplitFaces);
                }
                else
                {
                    CadPartKindEnum kind;
                    if (legacyName.ToLower().Contains("shell"))
                        kind = parentIndex < 0 ? CadPartKindEnum.Shell : CadPartKindEnum.CompoundShell;
                    else kind = parentIndex < 0 ? CadPartKindEnum.Solid : CadPartKindEnum.CompoundSolid;
                    partFiles.Add(fileName, fileName, kind, legacyName, parentIndex);
                }
            }
        }
        // As Controller.ImportBrepCompoundPart: the closed faces of the whole shape are divided and the divided shape
        // is split to its solids and shells
        private void AddCompoundPartFiles(CadPartFiles partFiles, string brepFileName, string legacyName, int parentIndex,
                                          int numOfSplitFaces)
        {
            string dividedBrepFileName = _controller.SplitClosedFacesOfBrep(brepFileName, numOfSplitFaces);
            if (dividedBrepFileName != brepFileName) partFiles.FilesToDelete.Add(dividedBrepFileName);
            int compoundIndex = partFiles.Add(brepFileName, dividedBrepFileName, CadPartKindEnum.Compound, legacyName,
                                              parentIndex);
            //
            string[] subPartFileNames = _controller.SplitAssembly(dividedBrepFileName, SplitToPartsCommand, 1);
            if (subPartFileNames != null) AddPartFiles(partFiles, subPartFileNames, compoundIndex, numOfSplitFaces);
        }
        private ICadPartList ReadPartFiles(CadPartFiles partFiles)
        {
            int numOfParts = partFiles.BrepFileNames.Count;
            List<int> partIndices = new List<int>();
            List<string> visualizationFileNames = new List<string>();
            for (int i = 0; i < numOfParts; i++)
            {
                if (partFiles.Kinds[i] == CadPartKindEnum.Compound) continue;
                partIndices.Add(i);
                visualizationFileNames.Add(partFiles.BrepFileNames[i]);
            }
            CadVisData[] visData = new CadVisData[numOfParts];
            Exception[] readExceptions = _controller.RunVisualizationJobs(visualizationFileNames.ToArray(),
                (index, visFileName) => visData[partIndices[index]] = VisFileReader.ReadVisData(visFileName));
            Exception[] exceptions = new Exception[numOfParts];
            for (int i = 0; i < readExceptions.Length; i++) exceptions[partIndices[i]] = readExceptions[i];
            //
            CadPartData[] parts = new CadPartData[numOfParts];
            for (int i = 0; i < numOfParts; i++)
            {
                string legacyName = partFiles.LegacyNames[i];
                // A file that cannot be read fails its part only, as it did when the part was added from its file
                string brepText = null;
                string companionText = null;
                try
                {
                    brepText = File.ReadAllText(partFiles.TextFileNames[i]);
                    string colorsFileName = Path.ChangeExtension(partFiles.BrepFileNames[i], ".colors");
                    companionText = File.Exists(colorsFileName) ? File.ReadAllText(colorsFileName) : null;
                }
                catch (Exception ex)
                {
                    if (exceptions[i] == null) exceptions[i] = ex;
                }
                CadStatusEnum status = exceptions[i] == null ? CadStatusEnum.Ok : CadStatusEnum.Internal;
                string error = exceptions[i] == null ? null : exceptions[i].Message;
                parts[i] = new CadPartData(partFiles.Kinds[i], GetLegacyNumber(legacyName), legacyName,
                                           partFiles.ParentIndices[i], status, brepText, companionText, visData[i], error);
            }
            return new CadPartArray(parts);
        }
        // The split processes name a file <stem>_<legacy name>.brep, and the stem of a random file name has no '_'
        internal static string GetLegacyName(string fileName)
        {
            string name = Path.GetFileNameWithoutExtension(fileName);
            int index = name.IndexOf('_');
            return index < 0 ? name : name.Substring(index + 1);
        }
        private static int GetLegacyNumber(string legacyName)
        {
            int index = legacyName.LastIndexOf('_');
            int number;
            if (index >= 0 && int.TryParse(legacyName.Substring(index + 1), out number)) return number;
            return 0;
        }
        private static void DeleteFiles(List<string> fileNames)
        {
            foreach (string fileName in fileNames)
            {
                if (File.Exists(fileName)) File.Delete(fileName);
            }
        }
    }
}
