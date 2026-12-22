// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using CaeGlobals;
using DynamicTypeDescriptor;

namespace CaeMesh
{
    [PmxType(2157)]
    public enum FaceMeshingTypeEnum
    {
        [StandardValue("Transfinite", DisplayName = "Transfinite")]
        Transfinite,
        //
        [StandardValue("Free", DisplayName = "Free")]
        Free
    }

    /// <summary>
    /// The way the diagonals of the triangles of a transfinite face run, by the names gmsh gives them.
    /// </summary>
    [PmxType(2158)]
    public enum TrianglePatternEnum
    {
        [StandardValue("AlternateLeft", DisplayName = "Alternate left")]
        AlternateLeft,
        //
        [StandardValue("AlternateRight", DisplayName = "Alternate right")]
        AlternateRight,
        //
        [StandardValue("Left", DisplayName = "Left")]
        Left,
        //
        [StandardValue("Right", DisplayName = "Right")]
        Right
    }

    /// <summary>
    /// The elements that stand on the selected faces: those of the part settings, pyramids on the triangles combined to
    /// quadrilaterals, or tetrahedra on the triangles. A shell has only the triangles of the last one.
    /// </summary>
    [PmxType(2172)]
    public enum VolumeElementsEnum
    {
        [StandardValue("PartSettings", DisplayName = "Use part settings")]
        PartSettings,
        //
        [StandardValue("Pyramids", DisplayName = "Pyramids")]
        Pyramids,
        //
        [StandardValue("Tetrahedra", DisplayName = "Tetrahedra")]
        Tetrahedra
    }

    /// <summary>
    /// Whether the selected faces are meshed by a structured grid or free, whatever the settings of the item that meshes
    /// their part. A face that cannot be meshed as asked refuses the meshing.
    /// </summary>
    [PmxType(2159)]
    public class FaceMeshing : MeshSetupItem
    {
        // Variables
        [PmxKey(0)] private FaceMeshingTypeEnum _type;
        [PmxKey(1)] private TrianglePatternEnum _trianglePattern;
        [PmxKey(2)] private VolumeElementsEnum _volumeElements;


        // Properties
        public FaceMeshingTypeEnum Type { get { return _type; } set { _type = value; } }
        public TrianglePatternEnum TrianglePattern { get { return _trianglePattern; } set { _trianglePattern = value; } }
        public VolumeElementsEnum VolumeElements { get { return _volumeElements; } set { _volumeElements = value; } }


        // Constructors
        public FaceMeshing(string name)
            : base(name)
        {
            Reset();
        }
        public FaceMeshing(FaceMeshing faceMeshing)
            : this("tmpName")
        {
            CopyFrom(faceMeshing);
            //
            _type = faceMeshing._type;
            _trianglePattern = faceMeshing._trianglePattern;
            _volumeElements = faceMeshing._volumeElements;
        }


        // Methods
        public override void Reset()
        {
            base.Reset();
            //
            _type = FaceMeshingTypeEnum.Transfinite;
            _trianglePattern = TrianglePatternEnum.AlternateLeft;
            _volumeElements = VolumeElementsEnum.PartSettings;
        }
    }
}
