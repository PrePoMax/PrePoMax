// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace GmshCommon
{
    public partial class Gmsh
    {
        public partial class Model
        {
            public class OCC
            {
                // Methods                                                                                                          
                public static void Extrude(Tuple<int, int>[] dimTags, double dx, double dy, double dz,
                                           out Tuple<int, int>[] outDimTags, int[] numElements, double[] heights,
                                           bool recombine)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    IntPtr outDimTagsNative;
                    IntPtr outDimTagsCount;
                    GmshNativeMethods.gmshModelOccExtrude(dimTagsNative, (IntPtr)dimTagsNative.Length, dx, dy, dz,
                                                          out outDimTagsNative, out outDimTagsCount, numElements,
                                                          (IntPtr)numElements.Length, heights, (IntPtr)heights.Length,
                                                          recombine ? 1 : 0, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        outDimTags = GmshMarshal.ToDimTags(outDimTagsNative, outDimTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTagsNative);
                    }
                }
                public static void Revolve(Tuple<int, int>[] dimTags, double x, double y, double z, double ax,
                                           double ay, double az, double angle, out Tuple<int, int>[] outDimTags,
                                           int[] numElements, double[] heights, bool recombine)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    IntPtr outDimTagsNative;
                    IntPtr outDimTagsCount;
                    GmshNativeMethods.gmshModelOccRevolve(dimTagsNative, (IntPtr)dimTagsNative.Length, x, y, z, ax, ay,
                                                          az, angle, out outDimTagsNative, out outDimTagsCount,
                                                          numElements, (IntPtr)numElements.Length, heights,
                                                          (IntPtr)heights.Length, recombine ? 1 : 0, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        outDimTags = GmshMarshal.ToDimTags(outDimTagsNative, outDimTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTagsNative);
                    }
                }
                public static void Synchronize()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelOccSynchronize(out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void ImportShapes(string fileName, out Tuple<int, int>[] dimTags, bool highestDimOnly,
                                                string format)
                {
                    int ierr;
                    IntPtr outDimTags;
                    IntPtr outDimTagsCount;
                    GmshNativeMethods.gmshModelOccImportShapes(GmshMarshal.ToNative(fileName), out outDimTags,
                                                               out outDimTagsCount, highestDimOnly ? 1 : 0,
                                                               GmshMarshal.ToNative(format), out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        dimTags = GmshMarshal.ToDimTags(outDimTags, outDimTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTags);
                    }
                }
                public static Tuple<int, int>[] GetEntities(int dim)
                {
                    int ierr;
                    IntPtr outDimTags;
                    IntPtr outDimTagsCount;
                    GmshNativeMethods.gmshModelOccGetEntities(out outDimTags, out outDimTagsCount, dim, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        return GmshMarshal.ToDimTags(outDimTags, outDimTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTags);
                    }
                }
                public static void Remove(Tuple<int, int>[] dimTags)
                {
                    Remove(dimTags, false);
                }
                // The C++/CLI wrapper passed as many (0, 0) pairs as there are entities ahead of the entities, and so
                // does this one
                public static void Remove(Tuple<int, int>[] dimTags, bool recursive)
                {
                    int ierr;
                    int[] entities = GmshMarshal.ToNative(dimTags);
                    int[] dimTagsNative = new int[2 * entities.Length];
                    Array.Copy(entities, 0, dimTagsNative, entities.Length, entities.Length);
                    GmshNativeMethods.gmshModelOccRemove(dimTagsNative, (IntPtr)dimTagsNative.Length, recursive ? 1 : 0,
                                                         out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void RemoveAllDuplicates()
                {
                    int ierr;
                    GmshNativeMethods.gmshModelOccRemoveAllDuplicates(out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void Copy(Tuple<int, int>[] dimTags, out Tuple<int, int>[] outDimTags)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    IntPtr outDimTagsNative;
                    IntPtr outDimTagsCount;
                    GmshNativeMethods.gmshModelOccCopy(dimTagsNative, (IntPtr)dimTagsNative.Length,
                                                       out outDimTagsNative, out outDimTagsCount, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        outDimTags = GmshMarshal.ToDimTags(outDimTagsNative, outDimTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTagsNative);
                    }
                }
                public static void Translate(Tuple<int, int>[] dimTags, double dx, double dy, double dz)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    GmshNativeMethods.gmshModelOccTranslate(dimTagsNative, (IntPtr)dimTagsNative.Length, dx, dy, dz,
                                                            out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static int AddCircleArc(int startTag, int middleTag, int endTag, bool center)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddCircleArc(startTag, middleTag, endTag, -1,
                                                                            center ? 1 : 0, out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static void Defeature(int[] volumeTags, int[] surfaceTags, out Tuple<int, int>[] outDimTags,
                                             bool removeVolume)
                {
                    int ierr;
                    IntPtr outDimTagsNative;
                    IntPtr outDimTagsCount;
                    GmshNativeMethods.gmshModelOccDefeature(volumeTags, (IntPtr)volumeTags.Length, surfaceTags,
                                                            (IntPtr)surfaceTags.Length, out outDimTagsNative,
                                                            out outDimTagsCount, removeVolume ? 1 : 0, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        outDimTags = GmshMarshal.ToDimTags(outDimTagsNative, outDimTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTagsNative);
                    }
                }
                public static void GetDistance(int dim1, int tag1, int dim2, int tag2, out double distance)
                {
                    double x1, y1, z1, x2, y2, z2;
                    GetDistance(dim1, tag1, dim2, tag2, out distance, out x1, out y1, out z1, out x2, out y2, out z2);
                }
                public static void GetDistance(int dim1, int tag1, int dim2, int tag2, out double distance,
                                               out double x1, out double y1, out double z1, out double x2,
                                               out double y2, out double z2)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelOccGetDistance(dim1, tag1, dim2, tag2, out distance, out x1, out y1,
                                                              out z1, out x2, out y2, out z2, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void Fragment(Tuple<int, int>[] objectDimTags, Tuple<int, int>[] toolDimTags,
                                            out Tuple<int, int>[] outDimTags, out Tuple<int, int>[][] outDimTagsMap,
                                            bool removeObject, bool removeTool)
                {
                    Fragment(objectDimTags, toolDimTags, out outDimTags, out outDimTagsMap, -1, removeObject,
                             removeTool);
                }
                public static void Fragment(Tuple<int, int>[] objectDimTags, Tuple<int, int>[] toolDimTags,
                                            out Tuple<int, int>[] outDimTags, out Tuple<int, int>[][] outDimTagsMap,
                                            int tag, bool removeObject, bool removeTool)
                {
                    int ierr;
                    int[] objectDimTagsNative = GmshMarshal.ToNative(objectDimTags);
                    int[] toolDimTagsNative = GmshMarshal.ToNative(toolDimTags);
                    IntPtr outDimTagsNative;
                    IntPtr outDimTagsCount;
                    IntPtr outDimTagsMapNative;
                    IntPtr outDimTagsMapCounts;
                    IntPtr outDimTagsMapCount;
                    GmshNativeMethods.gmshModelOccFragment(objectDimTagsNative, (IntPtr)objectDimTagsNative.Length,
                                                           toolDimTagsNative, (IntPtr)toolDimTagsNative.Length,
                                                           out outDimTagsNative, out outDimTagsCount,
                                                           out outDimTagsMapNative, out outDimTagsMapCounts,
                                                           out outDimTagsMapCount, tag, removeObject ? 1 : 0,
                                                           removeTool ? 1 : 0, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        outDimTags = GmshMarshal.ToDimTags(outDimTagsNative, outDimTagsCount);
                        outDimTagsMap = GmshMarshal.ToDimTagsArrays(outDimTagsMapNative, outDimTagsMapCounts,
                                                                    outDimTagsMapCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTagsNative);
                        GmshMarshal.Free(outDimTagsMapNative, outDimTagsMapCount);
                        GmshMarshal.Free(outDimTagsMapCounts);
                    }
                }
                public static void HealShapes(out Tuple<int, int>[] outDimTags, Tuple<int, int>[] dimTags,
                                              double tolerance, bool fixDegenerate, bool fixSmallEdges,
                                              bool fixSmallFaces, bool sewFaces, bool makeSolids)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    IntPtr outDimTagsNative;
                    IntPtr outDimTagsCount;
                    GmshNativeMethods.gmshModelOccHealShapes(out outDimTagsNative, out outDimTagsCount, dimTagsNative,
                                                             (IntPtr)dimTagsNative.Length, tolerance,
                                                             fixDegenerate ? 1 : 0, fixSmallEdges ? 1 : 0,
                                                             fixSmallFaces ? 1 : 0, sewFaces ? 1 : 0,
                                                             makeSolids ? 1 : 0, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        outDimTags = GmshMarshal.ToDimTags(outDimTagsNative, outDimTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTagsNative);
                    }
                }
                public static void Intersect(Tuple<int, int>[] objectDimTags, Tuple<int, int>[] toolDimTags,
                                             out Tuple<int, int>[] outDimTags, out Tuple<int, int>[][] outDimTagsMap,
                                             int tag, bool removeObject, bool removeTool)
                {
                    int ierr;
                    int[] objectDimTagsNative = GmshMarshal.ToNative(objectDimTags);
                    int[] toolDimTagsNative = GmshMarshal.ToNative(toolDimTags);
                    IntPtr outDimTagsNative;
                    IntPtr outDimTagsCount;
                    IntPtr outDimTagsMapNative;
                    IntPtr outDimTagsMapCounts;
                    IntPtr outDimTagsMapCount;
                    GmshNativeMethods.gmshModelOccIntersect(objectDimTagsNative, (IntPtr)objectDimTagsNative.Length,
                                                            toolDimTagsNative, (IntPtr)toolDimTagsNative.Length,
                                                            out outDimTagsNative, out outDimTagsCount,
                                                            out outDimTagsMapNative, out outDimTagsMapCounts,
                                                            out outDimTagsMapCount, tag, removeObject ? 1 : 0,
                                                            removeTool ? 1 : 0, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        outDimTags = GmshMarshal.ToDimTags(outDimTagsNative, outDimTagsCount);
                        outDimTagsMap = GmshMarshal.ToDimTagsArrays(outDimTagsMapNative, outDimTagsMapCounts,
                                                                    outDimTagsMapCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTagsNative);
                        GmshMarshal.Free(outDimTagsMapNative, outDimTagsMapCount);
                        GmshMarshal.Free(outDimTagsMapCounts);
                    }
                }
                public static void GetMass(int dim, int tag, out double mass)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelOccGetMass(dim, tag, out mass, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void GetCenterOfMass(int dim, int tag, out double x, out double y, out double z)
                {
                    int ierr;
                    GmshNativeMethods.gmshModelOccGetCenterOfMass(dim, tag, out x, out y, out z, out ierr);
                    GmshMarshal.Check(ierr);
                }
                public static void GetEntitiesInBoundingBox(double xMin, double yMin, double zMin, double xMax,
                                                            double yMax, double zMax, out Tuple<int, int>[] outDimTags,
                                                            int dim)
                {
                    int ierr;
                    IntPtr outDimTagsNative;
                    IntPtr outDimTagsCount;
                    GmshNativeMethods.gmshModelOccGetEntitiesInBoundingBox(xMin, yMin, zMin, xMax, yMax, zMax,
                                                                           out outDimTagsNative, out outDimTagsCount,
                                                                           dim, out ierr);
                    try
                    {
                        GmshMarshal.Check(ierr);
                        outDimTags = GmshMarshal.ToDimTags(outDimTagsNative, outDimTagsCount);
                    }
                    finally
                    {
                        GmshMarshal.Free(outDimTagsNative);
                    }
                }
                public static int AddPoint(double x, double y, double z, int tag)
                {
                    return AddPoint(x, y, z, 0.0, tag);
                }
                public static int AddPoint(double x, double y, double z, double meshSize)
                {
                    return AddPoint(x, y, z, meshSize, -1);
                }
                public static int AddPoint(double x, double y, double z)
                {
                    return AddPoint(x, y, z, 0, -1);
                }
                public static int AddPoint(double x, double y, double z, double meshSize, int tag)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddPoint(x, y, z, meshSize, tag, out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddLine(int startTag, int endTag)
                {
                    return AddLine(startTag, endTag, -1);
                }
                public static int AddLine(int startTag, int endTag, int tag)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddLine(startTag, endTag, tag, out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddBSpline(int[] pointTags, int tag, int degree, double[] weights, double[] knots,
                                             int[] multiplicities)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddBSpline(pointTags, (IntPtr)pointTags.Length, tag,
                                                                          degree, weights, (IntPtr)weights.Length,
                                                                          knots, (IntPtr)knots.Length, multiplicities,
                                                                          (IntPtr)multiplicities.Length, out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddBSpline(int[] pointTags, int tag, int degree, double[] weights)
                {
                    return AddBSpline(pointTags, tag, degree, weights, new double[0], new int[0]);
                }
                public static int AddCurveLoop(int[] curveTags)
                {
                    return AddCurveLoop(curveTags, -1);
                }
                public static int AddCurveLoop(int[] curveTags, int tag)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddCurveLoop(curveTags, (IntPtr)curveTags.Length, tag,
                                                                            out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddPlaneSurface(int[] wireTags)
                {
                    return AddPlaneSurface(wireTags, -1);
                }
                public static int AddPlaneSurface(int[] wireTags, int tag)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddPlaneSurface(wireTags, (IntPtr)wireTags.Length, tag,
                                                                               out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddBSplineSurface(int[] pointTags, int numPointsU, int tag, int degreeU, int degreeV,
                                                    double[] weights, double[] knotsU, double[] knotsV,
                                                    int[] multiplicitiesU, int[] multiplicitiesV, int[] wireTags,
                                                    bool wire3d)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddBSplineSurface(pointTags, (IntPtr)pointTags.Length,
                                                                                 numPointsU, tag, degreeU, degreeV,
                                                                                 weights, (IntPtr)weights.Length,
                                                                                 knotsU, (IntPtr)knotsU.Length, knotsV,
                                                                                 (IntPtr)knotsV.Length, multiplicitiesU,
                                                                                 (IntPtr)multiplicitiesU.Length,
                                                                                 multiplicitiesV,
                                                                                 (IntPtr)multiplicitiesV.Length,
                                                                                 wireTags, (IntPtr)wireTags.Length,
                                                                                 wire3d ? 1 : 0, out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddBSplineSurface(int[] pointTags, int numPointsU, int tag, int degreeU, int degreeV,
                                                    double[] weights, int[] wireTags, bool wire3d)
                {
                    return AddBSplineSurface(pointTags, numPointsU, tag, degreeU, degreeV, weights, new double[0],
                                             new double[0], new int[0], new int[0], wireTags, wire3d);
                }
                public static int AddBSplineSurface(int[] pointTags, int numPointsU, int tag, int degreeU, int degreeV,
                                                    double[] weights)
                {
                    return AddBSplineSurface(pointTags, numPointsU, tag, degreeU, degreeV, weights, new double[0],
                                             new double[0], new int[0], new int[0], new int[0], false);
                }
                public static int AddWire(int[] curveTags, int tag, bool checkClosed)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddWire(curveTags, (IntPtr)curveTags.Length, tag,
                                                                       checkClosed ? 1 : 0, out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddSurfaceLoop(int[] surfaceTags)
                {
                    return AddSurfaceLoop(surfaceTags, -1);
                }
                public static int AddSurfaceLoop(int[] surfaceTags, int tag)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddSurfaceLoop(surfaceTags, (IntPtr)surfaceTags.Length,
                                                                              tag, 0, out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static int AddVolume(int[] shellTags)
                {
                    return AddVolume(shellTags, -1);
                }
                public static int AddVolume(int[] shellTags, int tag)
                {
                    int ierr;
                    int result = GmshNativeMethods.gmshModelOccAddVolume(shellTags, (IntPtr)shellTags.Length, tag,
                                                                         out ierr);
                    GmshMarshal.Check(ierr);
                    return result;
                }
                public static void SetSize(Tuple<int, int>[] dimTags, double size)
                {
                    int ierr;
                    int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                    GmshNativeMethods.gmshModelOccMeshSetSize(dimTagsNative, (IntPtr)dimTagsNative.Length, size,
                                                              out ierr);
                    GmshMarshal.Check(ierr);
                }
                //
                public class Mesh
                {
                }
            }
        }
    }
}
