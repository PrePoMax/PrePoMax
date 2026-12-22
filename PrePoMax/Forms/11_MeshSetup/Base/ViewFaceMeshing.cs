// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.ComponentModel;
using CaeGlobals;
using CaeMesh;
using DynamicTypeDescriptor;

namespace PrePoMax.Forms
{
    [PmxType(10559)]
    public class ViewFaceMeshing : ViewMeshSetupItem
    {
        // Variables
        [PmxKey(0)] private FaceMeshing _faceMeshing;


        // Properties
        [CategoryAttribute("Data")]
        [OrderedDisplayName(0, 10, "Name")]
        [DescriptionAttribute("Name of the mesh setup item.")]
        [Id(1, 1)]
        public override string Name { get { return _faceMeshing.Name; } set { _faceMeshing.Name = value; } }
        //
        [CategoryAttribute("Region")]
        [OrderedDisplayName(0, 10, "Region type")]
        [DescriptionAttribute("Select the region type for the creation of the mesh setup item.")]
        [Id(1, 2)]
        public override string RegionType { get { return _regionType; } set { _regionType = value; } }
        //
        [CategoryAttribute("Surface mesh")]
        [OrderedDisplayName(0, 10, "Type")]
        [DescriptionAttribute("Select how the surfaces are meshed, whatever the settings of the mesher: Transfinite is a " +
                              "structured grid on a surface with 3 or 4 sides, Free a mesh without any structured grid. " +
                              "Opposite sides of a transfinite surface get the same number of elements, so a local mesh " +
                              "size on one side is carried to the other.")]
        [Id(1, 3)]
        public FaceMeshingTypeEnum Type
        {
            get { return _faceMeshing.Type; }
            set
            {
                _faceMeshing.Type = value;
                if (value == FaceMeshingTypeEnum.Free && _faceMeshing.VolumeElements == VolumeElementsEnum.Pyramids)
                    _faceMeshing.VolumeElements = VolumeElementsEnum.PartSettings;
                UpdateVisibility();
            }
        }
        //
        [CategoryAttribute("Surface mesh")]
        [OrderedDisplayName(1, 10, "Triangle pattern")]
        [DescriptionAttribute("Select how the diagonals of the triangles run over the grid. Left and right depend on the " +
                              "order of the corners of the surface: use the other one to turn the diagonals. " +
                              "Quadrilaterals are not changed.")]
        [Id(2, 3)]
        public TrianglePatternEnum TrianglePattern
        {
            get { return _faceMeshing.TrianglePattern; }
            set { _faceMeshing.TrianglePattern = value; }
        }
        //
        [CategoryAttribute("Surface mesh")]
        [OrderedDisplayName(2, 10, "Elements")]
        [DescriptionAttribute("Select the elements that stand on the surfaces. Use part settings keeps the elements" +
                              " the mesh setup item of the part makes. Pyramids combines the triangles of the " +
                              "surfaces to quadrilaterals with a pyramid on each of them, on solid parts meshed by " +
                              "the Netgen or the Tetrahedral gmsh item, and on the tetrahedral cells of a swept " +
                              "compound. Tetrahedra keeps the triangles and the tetrahedra on them; a " +
                              "quad-dominated Netgen shell gets triangles on the surfaces.")]
        [Id(3, 3)]
        public VolumeElementsEnum VolumeElements
        {
            get { return _faceMeshing.VolumeElements; }
            set { _faceMeshing.VolumeElements = value; UpdateVisibility(); }
        }


        // Constructors
        public ViewFaceMeshing(FaceMeshing faceMeshing)
        {
            _faceMeshing = faceMeshing;                                     // 1 command
            _dctd = ProviderInstaller.Install(this);                        // 2 command
            InitializeRegion();                                             // 3 command
            //
            UpdateVisibility();
        }


        // Methods
        public override MeshSetupItem GetBase()
        {
            return _faceMeshing;
        }
        public void UpdateVisibility()
        {
            bool transfinite = _faceMeshing.Type == FaceMeshingTypeEnum.Transfinite;
            _dctd.GetProperty(nameof(TrianglePattern)).SetIsBrowsable(transfinite &&
                                                                        VolumeElements != VolumeElementsEnum.Pyramids);
            foreach (var value in _dctd.GetProperty(nameof(VolumeElements)).StatandardValues)
                if (Equals(value.Value, VolumeElementsEnum.Pyramids)) value.Visible = transfinite;
        }
    }
}
