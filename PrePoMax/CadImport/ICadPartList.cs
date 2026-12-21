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
    // The parts of an imported CAD file: what is light about each part at once, its texts and visualization when the
    // part is added. Disposing releases what the list holds
    internal interface ICadPartList : IDisposable
    {
        // Properties                                                                                                               
        int Count { get; }


        // Methods                                                                                                                  
        CadPartInfo GetInfo(int index);
        // May be called from several threads at once
        CadPartData GetData(int index);
        // Equal for parts whose visualizations differ only in their coordinates and geometry texts; null when unknown
        byte[] GetVisTopologyKey(int index);
        // The number of triangles of the visualization, which tells how long building its mesh takes; -1 when unknown
        long GetVisNumOfTriangles(int index);
    }
}
