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
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Threading.Tasks;
using CaeGlobals;
using DynamicTypeDescriptor;
using GmshCommon;

namespace CaeMesh
{
    [PmxType(2122)]
    public class TransfiniteMesh : GmshSetupItem
    {
        // Variables                                                                                                                
        [PmxKey(0)] private bool _allowPyramidElements;              // ISerializable


        // Properties                                                                                                               
        public bool AllowPyramidElements { get { return _allowPyramidElements; } }


        // Constructors                                                                                                             
        public TransfiniteMesh(string name)
            : base(name)
        {
            Reset();
        }
        public TransfiniteMesh(TransfiniteMesh transfiniteMesh)
            : base("tmpName")
        {
            CopyFrom(transfiniteMesh);
        }
        public TransfiniteMesh(SerializationInfo info, StreamingContext context)
            : base(info, context)
        {
            foreach (SerializationEntry entry in info)
            {
                switch (entry.Name)
                {
                    case "_allowPyramidElements":
                        _allowPyramidElements = (bool)entry.Value; break;
                    default:
                        break;
                }
            }
            //
            ReplaceFreeThreeSided();
        }


        // Methods                                                                                                                  
        public override void Reset()
        {
            base.Reset();
            AlgorithmRecombine = GmshAlgorithmRecombineEnum.Simple;
            _allowPyramidElements = false;
        }
        public void CopyFrom(TransfiniteMesh transfiniteMesh)
        {
            base.CopyFrom(transfiniteMesh);
            _allowPyramidElements = transfiniteMesh._allowPyramidElements;
        }
        [OnDeserialized]
        private void OnDeserialized(StreamingContext context)
        {
            ReplaceFreeThreeSided();
        }
        private void ReplaceFreeThreeSided()
        {
            // Compatibility for version v3.0.3: No left every volume of the item to tetrahedra
            if (!IsTransfiniteThreeSided) TransfiniteThreeSided = TransfiniteThreeSidedEnum.Mapped;
        }
    }
}
