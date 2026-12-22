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
    /// The elements of the selected faces: those the mesher makes, quadrilaterals with a pyramid on each of them in a solid,
    /// or triangles only.
    /// </summary>
    [PmxType(2172)]
    public enum SurfaceElementsEnum
    {
        [StandardValue("ByMesher", DisplayName = "As the mesher sets")]
        ByMesher,
        //
        [StandardValue("Pyramids", DisplayName = "Combined to pyramids")]
        Pyramids,
        //
        [StandardValue("Triangles", DisplayName = "Triangles only")]
        Triangles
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
        [PmxKey(2)] private SurfaceElementsEnum _surfaceElements;


        // Properties
        public FaceMeshingTypeEnum Type { get { return _type; } set { _type = value; } }
        public TrianglePatternEnum TrianglePattern { get { return _trianglePattern; } set { _trianglePattern = value; } }
        public SurfaceElementsEnum SurfaceElements { get { return _surfaceElements; } set { _surfaceElements = value; } }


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
            _surfaceElements = faceMeshing._surfaceElements;
        }


        // Methods
        public override void Reset()
        {
            base.Reset();
            //
            _type = FaceMeshingTypeEnum.Transfinite;
            _trianglePattern = TrianglePatternEnum.AlternateLeft;
            _surfaceElements = SurfaceElementsEnum.ByMesher;
        }
    }
}
