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
        private readonly bool _backSide;
        private readonly bool _mapped;


        // Properties                                                                                                               
        public GeometryPart Part { get { return _part; } }
        public CadEntityKindEnum Kind { get { return _kind; } }
        public int KernelId { get { return _kernelId; } }
        public int ItemId { get { return _itemId; } }
        // The back of a shell face, whose normal is the face's reversed
        public bool BackSide { get { return _backSide; } }
        // The kernel id was read from a map or the metadata, not guessed from the place of the item
        public bool Mapped { get { return _mapped; } }


        // Constructor                                                                                                              
        public CadEntityReference(GeometryPart part, CadEntityKindEnum kind, int kernelId, int itemId, bool backSide,
                                  bool mapped)
        {
            _part = part;
            _kind = kind;
            _kernelId = kernelId;
            _itemId = itemId;
            _backSide = backSide;
            _mapped = mapped;
        }
    }
}
