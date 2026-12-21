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

namespace PrePoMax
{
    // Parts held whole in memory, as the file path gathers them from the files of the processes
    internal class CadPartArray : ICadPartList
    {
        // Variables                                                                                                                
        private readonly CadPartData[] _parts;
        private readonly CadPartInfo[] _infos;


        // Properties                                                                                                               
        public int Count { get { return _parts.Length; } }


        // Constructor                                                                                                              
        public CadPartArray(CadPartData[] parts)
        {
            if (parts == null) throw new ArgumentNullException(nameof(parts));
            _parts = parts;
            _infos = new CadPartInfo[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                CadPartData part = parts[i];
                _infos[i] = new CadPartInfo(i, part.Kind, part.Number, part.LegacyName, part.ParentIndex, part.Status,
                                            part.VisData != null, part.Error);
            }
        }


        // Methods                                                                                                                  
        public CadPartInfo GetInfo(int index)
        {
            return _infos[index];
        }
        public CadPartData GetData(int index)
        {
            return _parts[index];
        }
        public byte[] GetVisTopologyKey(int index)
        {
            return null;
        }
        public long GetVisNumOfTriangles(int index)
        {
            return _parts[index]?.VisData != null ? _parts[index].VisData.NumOfTriangles : -1;
        }
        public void Dispose()
        {
        }
    }
}
