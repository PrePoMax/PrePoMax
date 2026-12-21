// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.IO;
using CadKernel;
using CaeMesh;

namespace PrePoMax
{
    // The parts of the package of the geometry kernel worker. The light data of every part is read at once, the texts
    // and the visualization of a part when it is added, so they are held for one part at a time. A text read from the
    // package is qualified, since the worker read it back. Disposing releases the assembly and deletes the package
    internal class CadAssemblyPartList : ICadPartList
    {
        // Variables                                                                                                                
        private readonly CadAssembly _assembly;
        private readonly CadPartInfo[] _infos;
        private readonly string _packageFileName;


        // Properties                                                                                                               
        public int Count { get { return _infos.Length; } }


        // Constructor                                                                                                              
        public CadAssemblyPartList(CadAssembly assembly, string packageFileName)
        {
            _assembly = assembly;
            _packageFileName = packageFileName;
            _infos = assembly.GetPartInfos();
        }


        // Methods                                                                                                                  
        public CadPartInfo GetInfo(int index)
        {
            return _infos[index];
        }
        public CadPartData GetData(int index)
        {
            CadPartData data = _assembly.GetPartAndUnload(index);
            CadShapeCache.MarkQualifiedIfRead(data);
            return data;
        }
        public byte[] GetVisTopologyKey(int index)
        {
            return _assembly.GetVisTopologyKey(index);
        }
        public long GetVisNumOfTriangles(int index)
        {
            return _assembly.GetVisNumOfTriangles(index);
        }
        public void Dispose()
        {
            _assembly.Dispose();
            try
            {
                if (_packageFileName != null && File.Exists(_packageFileName)) File.Delete(_packageFileName);
            }
            catch
            {
            }
        }
    }
}
