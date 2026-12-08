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
using System.Text;
using System.Threading.Tasks;
using CaeMesh;
using CaeGlobals;
using System.ComponentModel;
using DynamicTypeDescriptor;

namespace PrePoMax.Forms
{
    [PmxType(10335)]
    public class ViewShellGmsh : ViewGmshSetupItem
    {
        // Variables                                                                                                                
        [PmxKey(0)] private ShellGmsh _shellGmsh;


        // Properties                                                                                                               
        [CategoryAttribute("Mesh settings")]
        [OrderedDisplayName(9, 20, "Boundary layer")]
        [DescriptionAttribute("One row of quads along the edges of the faces meshed free, so that the elements at an " +
                              "edge follow it; the structured faces have such rows already. Holes puts the row along " +
                              "every boundary loop of a face but the outer one and along the edges inside it; All " +
                              "edges puts it along every edge; Irregular sides puts it along the sides between the " +
                              "corners of a face that break the boundary rule - a node at the side not in one " +
                              "element per 90 degrees of its angle, or another node of their elements not in four - " +
                              "and leaves the sides that keep it as they are; it also turns edges of the structured " +
                              "faces until they keep the rule. A face keeps its free mesh where the rows would lower " +
                              "its worst corner below 0.45 and 80 % of the free mesh's. With Irregular sides a face " +
                              "keeps its mesh unless the changed one holds 0.5 and 90 % of its worst corner and, " +
                              "where it adds elements or lowers that corner, leaves fewer nodes off the rule; the " +
                              "output says how many faces were changed and how many keep their mesh.")]
        [Id(9, 3)]
        public GmshBoundaryLayerEnum BoundaryLayer
        {
            get { return _shellGmsh.BoundaryLayer; }
            set { _shellGmsh.BoundaryLayer = value; }
        }


        // Constructors                                                                                                             
        public ViewShellGmsh(ShellGmsh shellGmsh)
        {
            _shellGmsh = shellGmsh;
            SetBase(_shellGmsh);
            //
            _dctd.GetProperty(nameof(AlgorithmMesh3D)).SetIsBrowsable(false);
            //
            _dctd.GetProperty(nameof(OptimizeFirstOrderSolid)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(OptimizeHighOrder)).SetIsBrowsable(false);
            //
            _dctd.GetProperty(nameof(ElementSizeType)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(ElementScaleFactor)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(NumberOfElements)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(NormalizedLayerSizes)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(NumOfElementsPerLayer)).SetIsBrowsable(false);
            //
            UpdateVisibility();
        }


        // Methods                                                                                                                  
        public override MeshSetupItem GetBase()
        {
            return _shellGmsh;
        }
    }
}

