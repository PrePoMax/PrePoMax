// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System.Collections.Generic;
using CadKernel;

namespace PrePoMax
{
    // The files the split processes wrote for the parts of a CAD file, gathered by FileCadPartSource: the file of each
    // part, the file of the text it keeps (the divided shape for a compound) and every file to delete afterwards
    internal class CadPartFiles
    {
        // Variables                                                                                                                
        private readonly List<string> _brepFileNames;
        private readonly List<string> _textFileNames;
        private readonly List<CadPartKindEnum> _kinds;
        private readonly List<string> _legacyNames;
        private readonly List<int> _parentIndices;
        private readonly List<string> _filesToDelete;


        // Properties                                                                                                               
        public List<string> BrepFileNames { get { return _brepFileNames; } }
        public List<string> TextFileNames { get { return _textFileNames; } }
        public List<CadPartKindEnum> Kinds { get { return _kinds; } }
        public List<string> LegacyNames { get { return _legacyNames; } }
        public List<int> ParentIndices { get { return _parentIndices; } }
        public List<string> FilesToDelete { get { return _filesToDelete; } }


        // Constructor                                                                                                              
        public CadPartFiles()
        {
            _brepFileNames = new List<string>();
            _textFileNames = new List<string>();
            _kinds = new List<CadPartKindEnum>();
            _legacyNames = new List<string>();
            _parentIndices = new List<int>();
            _filesToDelete = new List<string>();
        }


        // Methods                                                                                                                  
        public int Add(string brepFileName, string textFileName, CadPartKindEnum kind, string legacyName, int parentIndex)
        {
            _brepFileNames.Add(brepFileName);
            _textFileNames.Add(textFileName);
            _kinds.Add(kind);
            _legacyNames.Add(legacyName);
            _parentIndices.Add(parentIndex);
            return _brepFileNames.Count - 1;
        }
    }
}
