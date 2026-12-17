// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Runtime.InteropServices;

namespace GmshCommon
{
    public partial class Gmsh
    {
        public partial class Model
        {
            public partial class Mesh
            {
                // Variables                                                                                                        
                private static GmshNativeMethods.SizeCallbackNative _sizeCallbackNative;


                // Methods                                                                                                          
                public static void Generate(int dim)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshGenerate(dim, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetSizeCallback(SizeCallback callback)
                {
                    if (callback == null) throw new ArgumentNullException(nameof(callback));
                    //
                    int ierr;
                    _sizeCallbackNative = (dim, tag, x, y, z, lc, data) => callback(dim, tag, x, y, z, lc);
                    GmshNativeMethods.gmshModelMeshSetSizeCallback(_sizeCallbackNative, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void RemoveSizeCallback()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshRemoveSizeCallback(out ierr);
                    GmshMarshal.Check(ierr);
                    _sizeCallbackNative = null;
                }
                public static void Optimize(string method, bool force, int niter, Tuple<int, int>[] dimTags)
                {
                    int ierr;
                    byte[] methodNative = GmshMarshal.ToNative(method);
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    GmshNativeMethods.gmshModelMeshOptimize(methodNative, force ? 1 : 0, niter, dimTagsNative,
                                                            (IntPtr)dimTagsNative.Length, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void AffineTransform(double[] affineTransform, int[][] dimTags)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshAffineTransform(affineTransform, (IntPtr)affineTransform.Length,
                                                                   null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void Clear()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshClear(null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void Clear(Tuple<int, int>[] dimTags)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    GmshNativeMethods.gmshModelMeshClear(dimTagsNative, (IntPtr)dimTagsNative.Length, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void AddNodes(int dim, int tag, IntPtr[] nodeTags, double[] coordinates)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshAddNodes(dim, tag, nodeTags, (IntPtr)nodeTags.Length, coordinates,
                                                            (IntPtr)coordinates.Length, null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void AddNodes(int dim, int tag, IntPtr[] nodeTags, double[] coordinates,
                                            double[] parametricCoordinates)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshAddNodes(dim, tag, nodeTags, (IntPtr)nodeTags.Length, coordinates,
                                                            (IntPtr)coordinates.Length, parametricCoordinates,
                                                            (IntPtr)parametricCoordinates.Length, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void AddFaces(int faceType, IntPtr[] faceTags, IntPtr[] faceNodes)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshAddFaces(faceType, faceTags, (IntPtr)faceTags.Length, faceNodes,
                                                            (IntPtr)faceNodes.Length, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void AddElements(int dim, int tag, int[] elementTypes, IntPtr[][] elementTags,
                                               IntPtr[][] nodeTags)
                {
                    int ierr;
                    int elementTypesCount = elementTypes.Length;
                    IntPtr[] elementTagsPointers;
                    IntPtr[] elementTagsCounts;
                    IntPtr[] nodeTagsPointers;
                    IntPtr[] nodeTagsCounts;
                    GCHandle[] elementTagsHandles = null;
                    GCHandle[] nodeTagsHandles = null;
                    try
                    {
                        elementTagsHandles = GmshMarshal.Pin(elementTags, out elementTagsPointers,
                                                             out elementTagsCounts);
                        nodeTagsHandles = GmshMarshal.Pin(nodeTags, out nodeTagsPointers, out nodeTagsCounts);
                        GmshNativeMethods.gmshModelMeshAddElements(dim, tag, elementTypes, (IntPtr)elementTypesCount,
                                                                   elementTagsPointers, elementTagsCounts,
                                                                   (IntPtr)elementTags.Length, nodeTagsPointers,
                                                                   nodeTagsCounts, (IntPtr)nodeTags.Length, out ierr);
                    }
                    finally
                    {
                        GmshMarshal.Unpin(elementTagsHandles);
                        GmshMarshal.Unpin(nodeTagsHandles);
                    }
                    GmshMarshal.Check(ierr);
                }
                public static void ClassifySurfaces(double angle, bool boundary, bool forReparametrization,
                                                    double curveAngle, bool exportDiscrete)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshClassifySurfaces(angle, boundary ? 1 : 0,
                                                                    forReparametrization ? 1 : 0, curveAngle,
                                                                    exportDiscrete ? 1 : 0, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void CreateGeometry()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshCreateGeometry(null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void CreateTopology()
                {
                    CreateTopology(true, true);
                }
                public static void CreateTopology(bool makeSimplyConnected, bool exportDiscrete)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshCreateTopology(makeSimplyConnected ? 1 : 0, exportDiscrete ? 1 : 0,
                                                                  out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void GetIntegrationPoints(int elementType, string integrationType,
                                                        out double[] localCoord, out double[] weights)
                {
                    int ierr;
                    IntPtr localCoordNative;
                    IntPtr localCoordCount;
                    IntPtr weightsNative;
                    IntPtr weightsCount;
                    GmshNativeMethods.gmshModelMeshGetIntegrationPoints(elementType,
                                                                        GmshMarshal.ToNative(integrationType),
                                                                        out localCoordNative, out localCoordCount,
                                                                        out weightsNative, out weightsCount, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        localCoord = GmshMarshal.ToDoubleArray(localCoordNative, localCoordCount);
                        weights = GmshMarshal.ToDoubleArray(weightsNative, weightsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(localCoordNative);
                        GmshMarshal.Free(weightsNative);
                    }
                }
                public static void GetElementTypes(out int[] types, int dim)
                {
                    GetElementTypes(out types, dim, -1);
                }
                public static void GetElementTypes(out int[] types)
                {
                    GetElementTypes(out types, -1, -1);
                }
                public static void GetElementTypes(out int[] types, int dim, int tag)
                {
                    int ierr;
                    IntPtr typesNative;
                    IntPtr typesCount;
                    GmshNativeMethods.gmshModelMeshGetElementTypes(out typesNative, out typesCount, dim, tag, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        types = GmshMarshal.ToIntArray(typesNative, typesCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(typesNative);
                    }
                }
                public static void GetNodes(out IntPtr[] nodeTags, out double[] coord, int dim, int tag,
                                            bool includeBoundary, bool returnParametricCoord)
                {
                    int ierr;
                    IntPtr nodeTagsNative;
                    IntPtr nodeTagsCount;
                    IntPtr coordNative;
                    IntPtr coordCount;
                    IntPtr parametricCoordNative;
                    IntPtr parametricCoordCount;
                    GmshNativeMethods.gmshModelMeshGetNodes(out nodeTagsNative, out nodeTagsCount, out coordNative,
                                                            out coordCount, out parametricCoordNative,
                                                            out parametricCoordCount, dim, tag, includeBoundary ? 1 : 0,
                                                            returnParametricCoord ? 1 : 0, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        coord = GmshMarshal.ToDoubleArray(coordNative, coordCount);
                        nodeTags = GmshMarshal.ToIntPtrArray(nodeTagsNative, nodeTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(nodeTagsNative);
                        GmshMarshal.Free(coordNative);
                        GmshMarshal.Free(parametricCoordNative);
                    }
                }
                public static void GetCurveNodes(int tag, out IntPtr[] nodeTags, out double[] coord,
                                                 out double[] parameters)
                {
                    int ierr;
                    IntPtr nodeTagsNative;
                    IntPtr nodeTagsCount;
                    IntPtr coordNative;
                    IntPtr coordCount;
                    IntPtr parametersNative;
                    IntPtr parametersCount;
                    GmshNativeMethods.gmshModelMeshGetNodes(out nodeTagsNative, out nodeTagsCount, out coordNative,
                                                            out coordCount, out parametersNative, out parametersCount,
                                                            1, tag, 0, 1, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        nodeTags = GmshMarshal.ToIntPtrArray(nodeTagsNative, nodeTagsCount);
                        coord = GmshMarshal.ToDoubleArray(coordNative, coordCount);
                        parameters = GmshMarshal.ToDoubleArray(parametersNative, parametersCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(nodeTagsNative);
                        GmshMarshal.Free(coordNative);
                        GmshMarshal.Free(parametersNative);
                    }
                }
                public static void GetElement(IntPtr elementTag, int elementType, out IntPtr[] nodeTags, out int dim,
                                              out int tag)
                {
                    int ierr;
                    IntPtr nodeTagsNative;
                    IntPtr nodeTagsCount;
                    GmshNativeMethods.gmshModelMeshGetElement(elementTag, out elementType, out nodeTagsNative,
                                                              out nodeTagsCount, out dim, out tag, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        nodeTags = GmshMarshal.ToIntPtrArray(nodeTagsNative, nodeTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(nodeTagsNative);
                    }
                }
                public static void SetNode(IntPtr nodeTag, double[] coord, double[] parametricCoord)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetNode(nodeTag, coord, (IntPtr)coord.Length, parametricCoord,
                                                           (IntPtr)parametricCoord.Length, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static string GetElementProperties(int elementType, out int dim, out int order, out int numNodes,
                                                          out double[] localNodeCoords, out int numPrimaryNodes)
                {
                    int ierr;
                    IntPtr elementName;
                    IntPtr localNodeCoordsNative;
                    IntPtr localNodeCoordsCount;
                    GmshNativeMethods.gmshModelMeshGetElementProperties(elementType, out elementName, out dim,
                                                                        out order, out numNodes,
                                                                        out localNodeCoordsNative,
                                                                        out localNodeCoordsCount, out numPrimaryNodes,
                                                                        out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        localNodeCoords = GmshMarshal.ToDoubleArray(localNodeCoordsNative, localNodeCoordsCount);
                        return GmshMarshal.ToManaged(elementName);
                    }
                    finally
                    {
                        GmshMarshal.Free(elementName);
                        GmshMarshal.Free(localNodeCoordsNative);
                    }
                }
                public static void GetMaxNodeTag(out IntPtr maxTag)
                {
                    int ierr;
                    IntPtr maxTagNative;
                    GmshNativeMethods.gmshModelMeshGetMaxNodeTag(out maxTagNative, out ierr);
                    GmshMarshal.Check(ierr);
                    maxTag = new IntPtr((int)maxTagNative.ToInt64());
                }
                public static void GetMaxElementTag(out IntPtr maxTag)
                {
                    int ierr;
                    IntPtr maxTagNative;
                    GmshNativeMethods.gmshModelMeshGetMaxElementTag(out maxTagNative, out ierr);
                    GmshMarshal.Check(ierr);
                    maxTag = new IntPtr((int)maxTagNative.ToInt64());
                }
                public static void GetElementQualities(IntPtr[] elementTags, out double[] elementsQuality,
                                                       string qualityName)
                {
                    int ierr;
                    IntPtr elementsQualityNative;
                    IntPtr elementsQualityCount;
                    int elementTagsCount = elementTags.Length;
                    GmshNativeMethods.gmshModelMeshGetElementQualities(elementTags, (IntPtr)elementTagsCount,
                                                                       out elementsQualityNative,
                                                                       out elementsQualityCount,
                                                                       GmshMarshal.ToNative(qualityName), IntPtr.Zero,
                                                                       (IntPtr)1, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        elementsQuality = GmshMarshal.ToDoubleArray(elementsQualityNative, elementsQualityCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(elementsQualityNative);
                    }
                }
                public static void GetElements(out int[] elementTypes, out IntPtr[][] elementTags,
                                               out IntPtr[][] nodeTags, int dim, int tag)
                {
                    int ierr;
                    IntPtr elementTypesNative;
                    IntPtr elementTypesCount;
                    IntPtr elementTagsNative;
                    IntPtr elementTagsCounts;
                    IntPtr elementTagsCount;
                    IntPtr nodeTagsNative;
                    IntPtr nodeTagsCounts;
                    IntPtr nodeTagsCount;
                    GmshNativeMethods.gmshModelMeshGetElements(out elementTypesNative, out elementTypesCount,
                                                               out elementTagsNative, out elementTagsCounts,
                                                               out elementTagsCount, out nodeTagsNative,
                                                               out nodeTagsCounts, out nodeTagsCount, dim, tag,
                                                               out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        elementTypes = GmshMarshal.ToIntArray(elementTypesNative, elementTypesCount);
                        elementTags = GmshMarshal.ToIntPtrArrays(elementTagsNative, elementTagsCounts,
                                                                 elementTagsCount);
                        nodeTags = GmshMarshal.ToIntPtrArrays(nodeTagsNative, nodeTagsCounts, nodeTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(elementTypesNative);
                        GmshMarshal.Free(elementTagsNative, elementTagsCount);
                        GmshMarshal.Free(elementTagsCounts);
                        GmshMarshal.Free(nodeTagsNative, nodeTagsCount);
                        GmshMarshal.Free(nodeTagsCounts);
                    }
                    //
                    for (int i = 0; i < nodeTags.Length; ++i)
                    {
                        for (int j = 0; j < nodeTags[i].Length; ++j)
                        {
                            if (nodeTags[i][j] == IntPtr.Zero)
                                Console.WriteLine("Bad index found in node tags: 0 (i " + i + ", j " + j + ")");
                        }
                    }
                    //
                    if (elementTags.Length < 1) elementTags = new IntPtr[1][];
                    if (nodeTags.Length < 1) nodeTags = new IntPtr[1][];
                }
                public static void RemoveDuplicateNodes(Tuple<int, int>[] tags)
                {
                    int ierr;
                    int[] dimTags = GmshMarshal.ToNative(tags);
                    GmshNativeMethods.gmshModelMeshRemoveDuplicateNodes(dimTags, (IntPtr)dimTags.Length, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void RemoveDuplicateNodes()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshRemoveDuplicateNodes(null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void Embed(int dim, int[] tags, int inDim, int inTag)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshEmbed(dim, tags, (IntPtr)tags.Length, inDim, inTag, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void RemoveConstraints(Tuple<int, int>[] dimTags)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    GmshNativeMethods.gmshModelMeshRemoveConstraints(dimTagsNative, (IntPtr)dimTagsNative.Length,
                                                                     out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void RemoveDuplicateElements()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshRemoveDuplicateElements(null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void RemoveElements(int dim, int tag)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshRemoveElements(dim, tag, null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void CreateFaces()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshCreateFaces(null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void GetAllFaces(int dim, out IntPtr[] faceTags, out IntPtr[] faceNodes)
                {
                    int ierr;
                    IntPtr faceTagsNative;
                    IntPtr faceTagsCount;
                    IntPtr faceNodesNative;
                    IntPtr faceNodesCount;
                    GmshNativeMethods.gmshModelMeshGetAllFaces(dim, out faceTagsNative, out faceTagsCount,
                                                               out faceNodesNative, out faceNodesCount, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        faceTags = GmshMarshal.ToIntPtrArray(faceTagsNative, faceTagsCount);
                        faceNodes = GmshMarshal.ToIntPtrArray(faceNodesNative, faceNodesCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(faceTagsNative);
                        GmshMarshal.Free(faceNodesNative);
                    }
                }
                public static void GetJacobians(int elementType, int tag, double[] localCoord, out double[] jacobians,
                                                out double[] determinants, out double[] coord)
                {
                    int ierr;
                    IntPtr jacobiansNative;
                    IntPtr jacobiansCount;
                    IntPtr determinantsNative;
                    IntPtr determinantsCount;
                    IntPtr coordNative;
                    IntPtr coordCount;
                    GmshNativeMethods.gmshModelMeshGetJacobians(elementType, localCoord, (IntPtr)localCoord.Length,
                                                                out jacobiansNative, out jacobiansCount,
                                                                out determinantsNative, out determinantsCount,
                                                                out coordNative, out coordCount, tag, IntPtr.Zero,
                                                                (IntPtr)1, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        jacobians = GmshMarshal.ToDoubleArray(jacobiansNative, jacobiansCount);
                        determinants = GmshMarshal.ToDoubleArray(determinantsNative, determinantsCount);
                        coord = GmshMarshal.ToDoubleArray(coordNative, coordCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(jacobiansNative);
                        GmshMarshal.Free(determinantsNative);
                        GmshMarshal.Free(coordNative);
                    }
                }
                public static void Recombine()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshRecombine(out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void Refine()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshRefine(out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetRecombine(int dim, int tag)
                {
                    SetRecombine(dim, tag, 45.0);
                }
                public static void SetRecombine(int dim, int tag, double angle)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetRecombine(dim, tag, angle, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetAlgorithm(int dim, int tag, int val)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetAlgorithm(dim, tag, val, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetSizeFromBoundary(int dim, int tag, int val)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetSizeFromBoundary(dim, tag, val, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetCompound(int dim, int[] tags)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetCompound(dim, tags, (IntPtr)tags.Length, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetTransfiniteCurve(int tag, int numNodes)
                {
                    SetTransfiniteCurve(tag, numNodes, "Progression", 1.0);
                }
                public static void SetTransfiniteCurve(int tag, int numNodes, string meshType, double coef)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetTransfiniteCurve(tag, numNodes, GmshMarshal.ToNative(meshType),
                                                                       coef, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetTransfiniteSurface(int tag)
                {
                    SetTransfiniteSurface(tag, "Left", new int[0]);
                }
                public static void SetTransfiniteSurface(int tag, string arrangement)
                {
                    SetTransfiniteSurface(tag, arrangement, new int[0]);
                }
                public static void SetTransfiniteSurface(int tag, string arrangement, int[] cornerTags)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetTransfiniteSurface(tag, GmshMarshal.ToNative(arrangement),
                                                                         cornerTags, (IntPtr)cornerTags.Length,
                                                                         out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetTransfiniteVolume(int tag)
                {
                    SetTransfiniteVolume(tag, new int[0]);
                }
                public static void SetTransfiniteVolume(int tag, int[] cornerTags)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetTransfiniteVolume(tag, cornerTags, (IntPtr)cornerTags.Length,
                                                                        out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetTransfiniteAutomatic()
                {
                    SetTransfiniteAutomatic(new Tuple<int, int>[0], 2.35, true);
                }
                public static void SetTransfiniteAutomatic(double cornerAngle)
                {
                    SetTransfiniteAutomatic(new Tuple<int, int>[0], cornerAngle, true);
                }
                public static void SetTransfiniteAutomatic(double cornerAngle, bool recombine)
                {
                    SetTransfiniteAutomatic(new Tuple<int, int>[0], cornerAngle, recombine);
                }
                public static void SetTransfiniteAutomatic(Tuple<int, int>[] dimTags, double cornerAngle,
                                                           bool recombine)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    GmshNativeMethods.gmshModelMeshSetTransfiniteAutomatic(dimTagsNative, (IntPtr)dimTagsNative.Length,
                                                                           cornerAngle, recombine ? 1 : 0, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetSmoothing(int dim, int tag, int val)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetSmoothing(dim, tag, val, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetOutwardOrientation(int tag)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetOutwardOrientation(tag, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void SetOrder(int order)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshSetOrder(order, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void RenumberElements()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelMeshRenumberElements(null, IntPtr.Zero, null, IntPtr.Zero, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void GetSizes(Tuple<int, int>[] dimTags, out double[] sizes)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    IntPtr sizesNative;
                    IntPtr sizesCount;
                    GmshNativeMethods.gmshModelMeshGetSizes(dimTagsNative, (IntPtr)dimTagsNative.Length,
                                                            out sizesNative, out sizesCount, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        sizes = GmshMarshal.ToDoubleArray(sizesNative, sizesCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(sizesNative);
                    }
                }
            }
        }
    }
}
