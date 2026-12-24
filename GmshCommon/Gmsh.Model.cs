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
            // Methods                                                                                                              
            public static void Add(string name)
            {
                int ierr;
                GmshNativeMethods.gmshModelAdd(GmshMarshal.ToNative(name), out ierr);
                GmshMarshal.Check(ierr);
            }
            public static void Remove()
            {
                int ierr;
                GmshNativeMethods.gmshModelRemove(out ierr);
                GmshMarshal.Check(ierr);
            }
            public static string GetCurrent()
            {
                int ierr;
                IntPtr name;
                GmshNativeMethods.gmshModelGetCurrent(out name, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    return GmshMarshal.ToManaged(name);
                }
                finally
                {
                    GmshMarshal.Free(name);
                }
            }
            public static void SetCurrent(string name)
            {
                int ierr;
                GmshNativeMethods.gmshModelSetCurrent(GmshMarshal.ToNative(name), out ierr);
                GmshMarshal.Check(ierr);
            }
            public static void GetEntities(out Tuple<int, int>[] dimTags)
            {
                GetEntities(out dimTags, -1);
            }
            public static void GetEntities(out Tuple<int, int>[] dimTags, int dim)
            {
                int ierr;
                IntPtr dimTagsNative;
                IntPtr dimTagsCount;
                GmshNativeMethods.gmshModelGetEntities(out dimTagsNative, out dimTagsCount, dim, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    dimTags = GmshMarshal.ToDimTags(dimTagsNative, dimTagsCount);
                }
                finally
                {
                    GmshMarshal.Free(dimTagsNative);
                }
            }
            public static void SetEntityName(int dim, int tag, string name)
            {
                int ierr;
                GmshNativeMethods.gmshModelSetEntityName(dim, tag, GmshMarshal.ToNative(name), out ierr);
                GmshMarshal.Check(ierr);
            }
            public static string GetEntityName(int dim, int tag)
            {
                int ierr;
                IntPtr name;
                GmshNativeMethods.gmshModelGetEntityName(dim, tag, out name, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    return GmshMarshal.ToManaged(name);
                }
                finally
                {
                    GmshMarshal.Free(name);
                }
            }
            public static Tuple<int, int>[] GetPhysicalGroups(int dim)
            {
                int ierr;
                IntPtr dimTags;
                IntPtr dimTagsCount;
                GmshNativeMethods.gmshModelGetPhysicalGroups(out dimTags, out dimTagsCount, dim, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    return GmshMarshal.ToDimTags(dimTags, dimTagsCount);
                }
                finally
                {
                    GmshMarshal.Free(dimTags);
                }
            }
            public static int[] GetEntitiesForPhysicalGroup(int dim, int tag)
            {
                int ierr;
                IntPtr tags;
                IntPtr tagsCount;
                GmshNativeMethods.gmshModelGetEntitiesForPhysicalGroup(dim, tag, out tags, out tagsCount, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    return GmshMarshal.ToIntArray(tags, tagsCount);
                }
                finally
                {
                    GmshMarshal.Free(tags);
                }
            }
            public static int AddPhysicalGroup(int dim, int[] tags, string name)
            {
                return AddPhysicalGroup(dim, tags, -1, name);
            }
            public static int AddPhysicalGroup(int dim, int[] tags, int tag, string name)
            {
                int ierr;
                int result = GmshNativeMethods.gmshModelAddPhysicalGroup(dim, tags, (IntPtr)tags.Length, tag,
                                                                         GmshMarshal.ToNative(name), out ierr);
                GmshMarshal.Check(ierr);
                return result;
            }
            public static void RemovePhysicalGroups(Tuple<int, int>[] dimTags)
            {
                int ierr;
                int[] dimTagsNative = GmshMarshal.ToNative(dimTags);
                GmshNativeMethods.gmshModelRemovePhysicalGroups(dimTagsNative, (IntPtr)dimTagsNative.Length, out ierr);
                GmshMarshal.Check(ierr);
            }
            public static void SetPhysicalName(int dim, int tag, string name)
            {
                int ierr;
                GmshNativeMethods.gmshModelSetPhysicalName(dim, tag, GmshMarshal.ToNative(name), out ierr);
                GmshMarshal.Check(ierr);
            }
            public static string GetPhysicalName(int dim, int tag)
            {
                int ierr;
                IntPtr name;
                GmshNativeMethods.gmshModelGetPhysicalName(dim, tag, out name, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    return GmshMarshal.ToManaged(name);
                }
                finally
                {
                    GmshMarshal.Free(name);
                }
            }
            public static void GetBoundary(Tuple<int, int>[] tags, out Tuple<int, int>[] outDimTags, bool combined,
                                           bool oriented, bool recursive)
            {
                int ierr;
                int[] dimTags = GmshMarshal.ToNative(tags);
                IntPtr outDimTagsNative;
                IntPtr outDimTagsCount;
                GmshNativeMethods.gmshModelGetBoundary(dimTags, (IntPtr)dimTags.Length, out outDimTagsNative,
                                                       out outDimTagsCount, combined ? 1 : 0, oriented ? 1 : 0,
                                                       recursive ? 1 : 0, out ierr);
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
            public static void GetAdjacencies(int dim, int tag, out int[] upward, out int[] downward)
            {
                int ierr;
                IntPtr upwardNative;
                IntPtr upwardCount;
                IntPtr downwardNative;
                IntPtr downwardCount;
                GmshNativeMethods.gmshModelGetAdjacencies(dim, tag, out upwardNative, out upwardCount,
                                                          out downwardNative, out downwardCount, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    upward = GmshMarshal.ToIntArray(upwardNative, upwardCount);
                    downward = GmshMarshal.ToIntArray(downwardNative, downwardCount);
                }
                finally
                {
                    GmshMarshal.Free(upwardNative);
                    GmshMarshal.Free(downwardNative);
                }
            }
            public static void GetBoundingBox(int dim, int tag, out double xmin, out double ymin, out double zmin,
                                              out double xmax, out double ymax, out double zmax)
            {
                int ierr;
                GmshNativeMethods.gmshModelGetBoundingBox(dim, tag, out xmin, out ymin, out zmin, out xmax, out ymax,
                                                          out zmax, out ierr);
                GmshMarshal.Check(ierr);
            }
            public static int AddDiscreteEntity(int dim, int tag)
            {
                int ierr;
                int result = GmshNativeMethods.gmshModelAddDiscreteEntity(dim, tag, null, IntPtr.Zero, out ierr);
                GmshMarshal.Check(ierr);
                return result;
            }
            public static void RemoveEntities(Tuple<int, int>[] tags)
            {
                RemoveEntities(tags, false);
            }
            public static void RemoveEntities(Tuple<int, int>[] tags, bool recursive)
            {
                int ierr;
                int[] dimTags = GmshMarshal.ToNative(tags);
                GmshNativeMethods.gmshModelRemoveEntities(dimTags, (IntPtr)dimTags.Length, recursive ? 1 : 0, out ierr);
                GmshMarshal.Check(ierr);
            }
            public static void SetVisibility(Tuple<int, int>[] tags, int value)
            {
                SetVisibility(tags, value, false);
            }
            public static void SetVisibility(Tuple<int, int>[] tags, int value, bool recursive)
            {
                int ierr;
                int[] dimTags = GmshMarshal.ToNative(tags);
                GmshNativeMethods.gmshModelSetVisibility(dimTags, (IntPtr)dimTags.Length, value, recursive ? 1 : 0,
                                                         out ierr);
                GmshMarshal.Check(ierr);
            }
            public static int GetVisibility(int dim, int tag)
            {
                int ierr;
                int value;
                GmshNativeMethods.gmshModelGetVisibility(dim, tag, out value, out ierr);
                GmshMarshal.Check(ierr);
                return value;
            }
            public static string GetType(int dim, int tag)
            {
                int ierr;
                IntPtr entityType;
                GmshNativeMethods.gmshModelGetType(dim, tag, out entityType, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    return GmshMarshal.ToManaged(entityType);
                }
                finally
                {
                    GmshMarshal.Free(entityType);
                }
            }
            public static void GetValue(int dim, int tag, double[] parametricCoord, out double[] coord)
            {
                int ierr;
                IntPtr coordNative;
                IntPtr coordCount;
                GmshNativeMethods.gmshModelGetValue(dim, tag, parametricCoord, (IntPtr)parametricCoord.Length,
                                                    out coordNative, out coordCount, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    coord = GmshMarshal.ToDoubleArray(coordNative, coordCount);
                }
                finally
                {
                    GmshMarshal.Free(coordNative);
                }
            }
            public static void GetDerivative(int dim, int tag, double[] parametricCoord, out double[] derivatives)
            {
                int ierr;
                IntPtr derivativesNative;
                IntPtr derivativesCount;
                GmshNativeMethods.gmshModelGetDerivative(dim, tag, parametricCoord, (IntPtr)parametricCoord.Length,
                                                         out derivativesNative, out derivativesCount, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    derivatives = GmshMarshal.ToDoubleArray(derivativesNative, derivativesCount);
                }
                finally
                {
                    GmshMarshal.Free(derivativesNative);
                }
            }
            public static void GetNormal(int tag, double[] parametricCoord, out double[] normals)
            {
                int ierr;
                IntPtr normalsNative;
                IntPtr normalsCount;
                GmshNativeMethods.gmshModelGetNormal(tag, parametricCoord, (IntPtr)parametricCoord.Length,
                                                     out normalsNative, out normalsCount, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    normals = GmshMarshal.ToDoubleArray(normalsNative, normalsCount);
                }
                finally
                {
                    GmshMarshal.Free(normalsNative);
                }
            }
            public static void GetParametrization(int dim, int tag, double[] coord, out double[] parametricCoord)
            {
                int ierr;
                IntPtr parametricCoordNative;
                IntPtr parametricCoordCount;
                GmshNativeMethods.gmshModelGetParametrization(dim, tag, coord, (IntPtr)coord.Length,
                                                              out parametricCoordNative, out parametricCoordCount,
                                                              out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    parametricCoord = GmshMarshal.ToDoubleArray(parametricCoordNative, parametricCoordCount);
                }
                finally
                {
                    GmshMarshal.Free(parametricCoordNative);
                }
            }
            public static void GetParametrizationBounds(int dim, int tag, out double[] min, out double[] max)
            {
                int ierr;
                IntPtr minNative;
                IntPtr minCount;
                IntPtr maxNative;
                IntPtr maxCount;
                GmshNativeMethods.gmshModelGetParametrizationBounds(dim, tag, out minNative, out minCount,
                                                                    out maxNative, out maxCount, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    min = GmshMarshal.ToDoubleArray(minNative, minCount);
                    max = GmshMarshal.ToDoubleArray(maxNative, maxCount);
                }
                finally
                {
                    GmshMarshal.Free(minNative);
                    GmshMarshal.Free(maxNative);
                }
            }
            public static void ReparametrizeOnSurface(int dim, int tag, double[] parametricCoord, int surfaceTag,
                                                      out double[] surfaceParametricCoord, int which)
            {
                int ierr;
                IntPtr surfaceParametricCoordNative;
                IntPtr surfaceParametricCoordCount;
                GmshNativeMethods.gmshModelReparametrizeOnSurface(dim, tag, parametricCoord,
                                                                  (IntPtr)parametricCoord.Length, surfaceTag,
                                                                  out surfaceParametricCoordNative,
                                                                  out surfaceParametricCoordCount, which, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    surfaceParametricCoord = GmshMarshal.ToDoubleArray(surfaceParametricCoordNative,
                                                                       surfaceParametricCoordCount);
                }
                finally
                {
                    GmshMarshal.Free(surfaceParametricCoordNative);
                }
            }
            public static int IsInside(int dim, int tag, double[] coord, bool parametric)
            {
                int ierr;
                int result = GmshNativeMethods.gmshModelIsInside(dim, tag, coord, (IntPtr)coord.Length,
                                                                 parametric ? 1 : 0, out ierr);
                GmshMarshal.Check(ierr);
                return result;
            }
            public static void GetClosestPoint(int dim, int tag, double[] coord, out double[] closestCoord,
                                               out double[] parametricCoord)
            {
                int ierr;
                IntPtr closestCoordNative;
                IntPtr closestCoordCount;
                IntPtr parametricCoordNative;
                IntPtr parametricCoordCount;
                GmshNativeMethods.gmshModelGetClosestPoint(dim, tag, coord, (IntPtr)coord.Length,
                                                           out closestCoordNative, out closestCoordCount,
                                                           out parametricCoordNative,
                                                           out parametricCoordCount, out ierr);
                try
                {
                    GmshMarshal.Check(ierr);
                    closestCoord = GmshMarshal.ToDoubleArray(closestCoordNative, closestCoordCount);
                    parametricCoord = GmshMarshal.ToDoubleArray(parametricCoordNative, parametricCoordCount);
                }
                finally
                {
                    GmshMarshal.Free(closestCoordNative);
                    GmshMarshal.Free(parametricCoordNative);
                }
            }
        }
    }
}
