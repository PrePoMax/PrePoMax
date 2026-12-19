// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using CadKernel;
using CaeMesh;

namespace PrePoMax
{
    // A face, an edge or a vertex of a geometry part as the geometry kernel numbers it: the part whose CAD text holds
    // it, the kind and the 1-based id in the order of OCCGeometry::BuildFMap. ItemId is the 0-based id PrePoMax uses
    internal class CadEntityReference
    {
        // Variables                                                                                                                
        private readonly GeometryPart _part;
        private readonly CadEntityKindEnum _kind;
        private readonly int _kernelId;
        private readonly int _itemId;


        // Properties                                                                                                               
        public GeometryPart Part { get { return _part; } }
        public CadEntityKindEnum Kind { get { return _kind; } }
        public int KernelId { get { return _kernelId; } }
        public int ItemId { get { return _itemId; } }


        // Constructor                                                                                                              
        public CadEntityReference(GeometryPart part, CadEntityKindEnum kind, int kernelId, int itemId)
        {
            _part = part;
            _kind = kind;
            _kernelId = kernelId;
            _itemId = itemId;
        }
    }
}
