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
    [PmxType(10338)]
    public class ViewTransfiniteMesh : ViewGmshSetupItem
    {
        // Variables                                                                                                                
        [PmxKey(0)] private TransfiniteMesh _transfiniteMesh;


        // Properties                                                                                                               
        [CategoryAttribute("Mesh settings")]
        [OrderedDisplayName(1, 10, "Recombine")]
        [DescriptionAttribute("Apply recombination of triangles into quads.")]
        [Id(1, 4)]
        public bool Recombine
        {
            get { return AlgorithmRecombine != GmshAlgorithmRecombineEnum.None; }
            set
            {
                if (value) _transfiniteMesh.AlgorithmRecombine = GmshAlgorithmRecombineEnum.Simple;
                else _transfiniteMesh.AlgorithmRecombine = GmshAlgorithmRecombineEnum.None;
            }
        }


        // Constructors                                                                                                             
        public ViewTransfiniteMesh(TransfiniteMesh transfiniteMesh)
        {
            _transfiniteMesh = transfiniteMesh;
            SetBase(_transfiniteMesh);
            //
            _dctd.RenameBooleanPropertyToYesNo(nameof(Recombine));
            //
            _dctd.GetProperty(nameof(AlgorithmMesh2D)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(AlgorithmMesh3D)).SetIsBrowsable(false);
            //
            _dctd.GetProperty(nameof(AlgorithmRecombine)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(RecombineMinQuality)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(TransfiniteFourSided)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(TransfiniteSubmapped)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(TransfiniteMinAngleDeg)).SetIsBrowsable(false);
            //
            _dctd.GetProperty(nameof(OptimizeFirstOrderShell)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(OptimizeFirstOrderSolid)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(OptimizeHighOrder)).SetIsBrowsable(false);
            //
            _dctd.GetProperty(nameof(ElementSizeType)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(ElementScaleFactor)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(NumberOfElements)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(NormalizedLayerSizes)).SetIsBrowsable(false);
            _dctd.GetProperty(nameof(NumOfElementsPerLayer)).SetIsBrowsable(false);
            //
            CustomPropertyDescriptor threeSided = _dctd.GetProperty(nameof(TransfiniteThreeSided));
            threeSided.SetDescription("Select how the 3-sided model faces are meshed with a structured grid: Polar collapses " +
                                      "one corner, with triangles there and arcs around it as a revolution about it would " +
                                      "make; Mapped meshes three blocks of quads around one inner node.");
            foreach (StandardValueAttribute standardValue in threeSided.StatandardValues)
            {
                if (standardValue.Value.Equals(TransfiniteThreeSidedEnum.No)) standardValue.Visible = false;
            }
            //
            UpdateVisibility();
        }


        // Methods                                                                                                                  
        public override MeshSetupItem GetBase()
        {
            return _transfiniteMesh;
        }
    }
}

