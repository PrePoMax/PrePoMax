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
using System.Security;

namespace GmshCommon
{
    // The functions of the Gmsh C API (gmshc.h) the wrapper calls, in the order of the header. A size_t is an IntPtr,
    // a string is a zero terminated byte array and every array the API returns is an IntPtr released with gmshFree
    [SuppressUnmanagedCodeSecurity]
    internal static class GmshNativeMethods
    {
        // Variables                                                                                                                
        public const string LibraryName = "gmsh-4.13.dll";


        // Callbacks                                                                                                                
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate double SizeCallbackNative(int dim, int tag, double x, double y, double z, double lc,
                                                  IntPtr data);


        // Constructors                                                                                                             
        static GmshNativeMethods()
        {
            GmshNativeLibrary.EnsureLoaded();
        }


        // Methods                                                                                                                  
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshFree(IntPtr p);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshInitialize(int argc, IntPtr argv, int readConfigFiles, int run, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshIsInitialized(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshFinalize(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshOpen(byte[] fileName, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshMerge(byte[] fileName, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshWrite(byte[] fileName, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshClear(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshOptionSetNumber(byte[] name, double value, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshOptionGetNumber(byte[] name, out double value, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshOptionSetString(byte[] name, byte[] value, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshOptionGetString(byte[] name, out IntPtr value, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelAdd(byte[] name, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelRemove(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetCurrent(out IntPtr name, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelSetCurrent(byte[] name, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetEntities(out IntPtr dimTags, out IntPtr dimTags_n, int dim, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelSetEntityName(int dim, int tag, byte[] name, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetEntityName(int dim, int tag, out IntPtr name, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetPhysicalGroups(out IntPtr dimTags, out IntPtr dimTags_n, int dim,
                                                             out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetEntitiesForPhysicalGroup(int dim, int tag, out IntPtr tags,
                                                                       out IntPtr tags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelAddPhysicalGroup(int dim, int[] tags, IntPtr tags_n, int tag, byte[] name,
                                                           out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelRemovePhysicalGroups(int[] dimTags, IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelSetPhysicalName(int dim, int tag, byte[] name, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetPhysicalName(int dim, int tag, out IntPtr name, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetBoundary(int[] dimTags, IntPtr dimTags_n, out IntPtr outDimTags,
                                                       out IntPtr outDimTags_n, int combined, int oriented,
                                                       int recursive, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetAdjacencies(int dim, int tag, out IntPtr upward, out IntPtr upward_n,
                                                          out IntPtr downward, out IntPtr downward_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetBoundingBox(int dim, int tag, out double xmin, out double ymin,
                                                          out double zmin, out double xmax, out double ymax,
                                                          out double zmax, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelAddDiscreteEntity(int dim, int tag, int[] boundary, IntPtr boundary_n,
                                                            out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelRemoveEntities(int[] dimTags, IntPtr dimTags_n, int recursive, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetType(int dim, int tag, out IntPtr entityType, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetValue(int dim, int tag, double[] parametricCoord,
                                                    IntPtr parametricCoord_n, out IntPtr coord, out IntPtr coord_n,
                                                    out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetDerivative(int dim, int tag, double[] parametricCoord,
                                                         IntPtr parametricCoord_n, out IntPtr derivatives,
                                                         out IntPtr derivatives_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetNormal(int tag, double[] parametricCoord, IntPtr parametricCoord_n,
                                                     out IntPtr normals, out IntPtr normals_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetParametrization(int dim, int tag, double[] coord, IntPtr coord_n,
                                                              out IntPtr parametricCoord, out IntPtr parametricCoord_n,
                                                              out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetParametrizationBounds(int dim, int tag, out IntPtr min, out IntPtr min_n,
                                                                    out IntPtr max, out IntPtr max_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelIsInside(int dim, int tag, double[] coord, IntPtr coord_n, int parametric,
                                                   out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetClosestPoint(int dim, int tag, double[] coord, IntPtr coord_n,
                                                           out IntPtr closestCoord, out IntPtr closestCoord_n,
                                                           out IntPtr parametricCoord, out IntPtr parametricCoord_n,
                                                           out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelReparametrizeOnSurface(int dim, int tag, double[] parametricCoord,
                                                                  IntPtr parametricCoord_n, int surfaceTag,
                                                                  out IntPtr surfaceParametricCoord,
                                                                  out IntPtr surfaceParametricCoord_n, int which,
                                                                  out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelSetVisibility(int[] dimTags, IntPtr dimTags_n, int value, int recursive,
                                                         out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGetVisibility(int dim, int tag, out int value, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGenerate(int dim, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshOptimize(byte[] method, int force, int niter, int[] dimTags,
                                                        IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshRecombine(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshRefine(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetOrder(int order, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshClear(int[] dimTags, IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshRemoveElements(int dim, int tag, IntPtr[] elementTags,
                                                              IntPtr elementTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshAffineTransform(double[] affineTransform, IntPtr affineTransform_n,
                                                               int[] dimTags, IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetNodes(out IntPtr nodeTags, out IntPtr nodeTags_n, out IntPtr coord,
                                                        out IntPtr coord_n, out IntPtr parametricCoord,
                                                        out IntPtr parametricCoord_n, int dim, int tag,
                                                        int includeBoundary, int returnParametricCoord, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetNode(IntPtr nodeTag, out IntPtr coord, out IntPtr coord_n,
                                                       out IntPtr parametricCoord, out IntPtr parametricCoord_n,
                                                       out int dim, out int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetNode(IntPtr nodeTag, double[] coord, IntPtr coord_n,
                                                       double[] parametricCoord, IntPtr parametricCoord_n,
                                                       out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetMaxNodeTag(out IntPtr maxTag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshAddNodes(int dim, int tag, IntPtr[] nodeTags, IntPtr nodeTags_n,
                                                        double[] coord, IntPtr coord_n, double[] parametricCoord,
                                                        IntPtr parametricCoord_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetElements(out IntPtr elementTypes, out IntPtr elementTypes_n,
                                                           out IntPtr elementTags, out IntPtr elementTags_n,
                                                           out IntPtr elementTags_nn, out IntPtr nodeTags,
                                                           out IntPtr nodeTags_n, out IntPtr nodeTags_nn, int dim,
                                                           int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetElement(IntPtr elementTag, out int elementType, out IntPtr nodeTags,
                                                          out IntPtr nodeTags_n, out int dim, out int tag,
                                                          out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetElementTypes(out IntPtr elementTypes, out IntPtr elementTypes_n,
                                                               int dim, int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetElementProperties(int elementType, out IntPtr elementName,
                                                                    out int dim, out int order, out int numNodes,
                                                                    out IntPtr localNodeCoord,
                                                                    out IntPtr localNodeCoord_n,
                                                                    out int numPrimaryNodes, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetMaxElementTag(out IntPtr maxTag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetElementQualities(IntPtr[] elementTags, IntPtr elementTags_n,
                                                                   out IntPtr elementsQuality,
                                                                   out IntPtr elementsQuality_n, byte[] qualityName,
                                                                   IntPtr task, IntPtr numTasks, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshAddElements(int dim, int tag, int[] elementTypes, IntPtr elementTypes_n,
                                                           IntPtr[] elementTags, IntPtr[] elementTags_n,
                                                           IntPtr elementTags_nn, IntPtr[] nodeTags,
                                                           IntPtr[] nodeTags_n, IntPtr nodeTags_nn, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetIntegrationPoints(int elementType, byte[] integrationType,
                                                                    out IntPtr localCoord, out IntPtr localCoord_n,
                                                                    out IntPtr weights, out IntPtr weights_n,
                                                                    out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetJacobians(int elementType, double[] localCoord, IntPtr localCoord_n,
                                                            out IntPtr jacobians, out IntPtr jacobians_n,
                                                            out IntPtr determinants, out IntPtr determinants_n,
                                                            out IntPtr coord, out IntPtr coord_n, int tag, IntPtr task,
                                                            IntPtr numTasks, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshCreateFaces(int[] dimTags, IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetAllFaces(int faceType, out IntPtr faceTags, out IntPtr faceTags_n,
                                                           out IntPtr faceNodes, out IntPtr faceNodes_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshAddFaces(int faceType, IntPtr[] faceTags, IntPtr faceTags_n,
                                                        IntPtr[] faceNodes, IntPtr faceNodes_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshGetSizes(int[] dimTags, IntPtr dimTags_n, out IntPtr sizes,
                                                        out IntPtr sizes_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetSizeCallback(SizeCallbackNative callback, IntPtr callback_data,
                                                               out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshRemoveSizeCallback(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetTransfiniteCurve(int tag, int numNodes, byte[] meshType, double coef,
                                                                   out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetTransfiniteSurface(int tag, byte[] arrangement, int[] cornerTags,
                                                                     IntPtr cornerTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetTransfiniteVolume(int tag, int[] cornerTags, IntPtr cornerTags_n,
                                                                    out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetTransfiniteAutomatic(int[] dimTags, IntPtr dimTags_n,
                                                                       double cornerAngle, int recombine, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetRecombine(int dim, int tag, double angle, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetSmoothing(int dim, int tag, int val, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetAlgorithm(int dim, int tag, int val, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetSizeFromBoundary(int dim, int tag, int val, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetCompound(int dim, int[] tags, IntPtr tags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshSetOutwardOrientation(int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshRemoveConstraints(int[] dimTags, IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshEmbed(int dim, int[] tags, IntPtr tags_n, int inDim, int inTag,
                                                     out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshRenumberElements(IntPtr[] oldTags, IntPtr oldTags_n, IntPtr[] newTags,
                                                                IntPtr newTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshRemoveDuplicateNodes(int[] dimTags, IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshRemoveDuplicateElements(int[] dimTags, IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshClassifySurfaces(double angle, int boundary, int forReparametrization,
                                                                double curveAngle, int exportDiscrete, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshCreateGeometry(int[] dimTags, IntPtr dimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelMeshCreateTopology(int makeSimplyConnected, int exportDiscrete,
                                                              out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelGeoAddSurfaceLoop(int[] surfaceTags, IntPtr surfaceTags_n, int tag,
                                                            out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelGeoAddVolume(int[] shellTags, IntPtr shellTags_n, int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelGeoSynchronize(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddPoint(double x, double y, double z, double meshSize, int tag,
                                                      out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddLine(int startTag, int endTag, int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddCircleArc(int startTag, int middleTag, int endTag, int tag, int center,
                                                          out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddBSpline(int[] pointTags, IntPtr pointTags_n, int tag, int degree,
                                                        double[] weights, IntPtr weights_n, double[] knots,
                                                        IntPtr knots_n, int[] multiplicities, IntPtr multiplicities_n,
                                                        out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddWire(int[] curveTags, IntPtr curveTags_n, int tag, int checkClosed,
                                                     out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddCurveLoop(int[] curveTags, IntPtr curveTags_n, int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddPlaneSurface(int[] wireTags, IntPtr wireTags_n, int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddBSplineSurface(int[] pointTags, IntPtr pointTags_n, int numPointsU,
                                                               int tag, int degreeU, int degreeV, double[] weights,
                                                               IntPtr weights_n, double[] knotsU, IntPtr knotsU_n,
                                                               double[] knotsV, IntPtr knotsV_n, int[] multiplicitiesU,
                                                               IntPtr multiplicitiesU_n, int[] multiplicitiesV,
                                                               IntPtr multiplicitiesV_n, int[] wireTags,
                                                               IntPtr wireTags_n, int wire3D, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddSurfaceLoop(int[] surfaceTags, IntPtr surfaceTags_n, int tag,
                                                            int sewing, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int gmshModelOccAddVolume(int[] shellTags, IntPtr shellTags_n, int tag, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccExtrude(int[] dimTags, IntPtr dimTags_n, double dx, double dy, double dz,
                                                      out IntPtr outDimTags, out IntPtr outDimTags_n, int[] numElements,
                                                      IntPtr numElements_n, double[] heights, IntPtr heights_n,
                                                      int recombine, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccRevolve(int[] dimTags, IntPtr dimTags_n, double x, double y, double z,
                                                      double ax, double ay, double az, double angle,
                                                      out IntPtr outDimTags, out IntPtr outDimTags_n, int[] numElements,
                                                      IntPtr numElements_n, double[] heights, IntPtr heights_n,
                                                      int recombine, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccDefeature(int[] volumeTags, IntPtr volumeTags_n, int[] surfaceTags,
                                                        IntPtr surfaceTags_n, out IntPtr outDimTags,
                                                        out IntPtr outDimTags_n, int removeVolume, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccGetDistance(int dim1, int tag1, int dim2, int tag2, out double distance,
                                                          out double x1, out double y1, out double z1, out double x2,
                                                          out double y2, out double z2, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccIntersect(int[] objectDimTags, IntPtr objectDimTags_n, int[] toolDimTags,
                                                        IntPtr toolDimTags_n, out IntPtr outDimTags,
                                                        out IntPtr outDimTags_n, out IntPtr outDimTagsMap,
                                                        out IntPtr outDimTagsMap_n, out IntPtr outDimTagsMap_nn,
                                                        int tag, int removeObject, int removeTool, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccFragment(int[] objectDimTags, IntPtr objectDimTags_n, int[] toolDimTags,
                                                       IntPtr toolDimTags_n, out IntPtr outDimTags,
                                                       out IntPtr outDimTags_n, out IntPtr outDimTagsMap,
                                                       out IntPtr outDimTagsMap_n, out IntPtr outDimTagsMap_nn, int tag,
                                                       int removeObject, int removeTool, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccTranslate(int[] dimTags, IntPtr dimTags_n, double dx, double dy,
                                                        double dz, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccCopy(int[] dimTags, IntPtr dimTags_n, out IntPtr outDimTags,
                                                   out IntPtr outDimTags_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccRemove(int[] dimTags, IntPtr dimTags_n, int recursive, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccRemoveAllDuplicates(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccHealShapes(out IntPtr outDimTags, out IntPtr outDimTags_n, int[] dimTags,
                                                         IntPtr dimTags_n, double tolerance, int fixDegenerated,
                                                         int fixSmallEdges, int fixSmallFaces, int sewFaces,
                                                         int makeSolids, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccImportShapes(byte[] fileName, out IntPtr outDimTags,
                                                           out IntPtr outDimTags_n, int highestDimOnly, byte[] format,
                                                           out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccGetEntities(out IntPtr dimTags, out IntPtr dimTags_n, int dim,
                                                          out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccGetEntitiesInBoundingBox(double xmin, double ymin, double zmin,
                                                                       double xmax, double ymax, double zmax,
                                                                       out IntPtr dimTags, out IntPtr dimTags_n,
                                                                       int dim, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccGetMass(int dim, int tag, out double mass, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccGetCenterOfMass(int dim, int tag, out double x, out double y,
                                                              out double z, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccSynchronize(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshModelOccMeshSetSize(int[] dimTags, IntPtr dimTags_n, double size, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshLoggerWrite(byte[] message, byte[] level, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshLoggerStart(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshLoggerGet(out IntPtr log, out IntPtr log_n, out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshLoggerStop(out int ierr);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern void gmshLoggerGetLastError(out IntPtr error, out int ierr);
    }
}
