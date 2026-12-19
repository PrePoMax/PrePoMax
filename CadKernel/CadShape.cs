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
using System.Threading;

namespace CadKernel
{
    // A shape of the library, read from the text of a .brep. The library lets one thread at a time use a shape, so
    // the calls on one shape are serialized here; different shapes may be used at once. Ids are 1-based, in the
    // order of OCCGeometry::BuildFMap. The batch queries take the points as 3 values per point. Reading a text, the
    // triangulation and the operations are internal: in PrePoMax a shape is made only by CadShapeCache from a
    // qualified text (CaeMesh sees the internals for that), and the rest runs in the worker process
    public sealed class CadShape : IDisposable
    {
        // Variables
        private static long _nextSerialNumber;
        private readonly CadShapeHandle _handle;
        private readonly object _lock = new object();
        private readonly long _serialNumber;


        // Constructor
        internal CadShape(CadShapeHandle handle)
        {
            _handle = handle;
            _serialNumber = Interlocked.Increment(ref _nextSerialNumber);
        }


        // Static methods
        internal static CadShape FromBrepText(string brepText)
        {
            if (brepText == null) throw new ArgumentNullException(nameof(brepText));
            CadNativeLibrary.EnsureLoaded();
            //
            byte[] text = CadMarshal.ToUtf8(brepText);
            CadShapeHandle handle;
            int status = CadNativeMethods.cadn_shape_read_brep_text(text, text.Length - 1, out handle);
            return Create(status, handle);
        }
        internal static CadShape FromBrepFile(string fileName, bool readCompanion)
        {
            if (fileName == null) throw new ArgumentNullException(nameof(fileName));
            CadNativeLibrary.EnsureLoaded();
            //
            CadShapeHandle handle;
            int status = CadNativeMethods.cadn_shape_read_brep_file(CadMarshal.ToUtf8(fileName), readCompanion ? 1 : 0,
                                                                     out handle);
            return Create(status, handle);
        }
        internal static CadShape Create(int status, CadShapeHandle handle)
        {
            if (status != CadNativeMethods.CADN_OK)
            {
                handle.Dispose();
                CadMarshal.Check(status);
            }
            return new CadShape(handle);
        }
        // The minimum distance between an entity of shape a and one of shape b, which may be the same shape
        public static CadDistance GetDistance(CadShape shapeA, CadEntityKindEnum kindA, int idA,
                                              CadShape shapeB, CadEntityKindEnum kindB, int idB)
        {
            if (shapeA == null) throw new ArgumentNullException(nameof(shapeA));
            if (shapeB == null) throw new ArgumentNullException(nameof(shapeB));
            CadNativeMethods.cadn_distance distance = default;
            UseBoth(shapeA, shapeB, () =>
                CadMarshal.Check(CadNativeMethods.cadn_get_distance(shapeA._handle, (int)kindA, idA, shapeB._handle,
                                                                    (int)kindB, idB, out distance)));
            return new CadDistance(distance);
        }
        // BREP_COMPOUND: the general fuse of the shapes as one shape; the .origins file is the side data
        internal static CadResult MakeCompound(CadShape[] shapes)
        {
            return RunOnShapes(shapes, CadNativeMethods.cadn_op_make_compound);
        }
        // BREP_ASSEMBLY: the shapes gathered into one compound without a boolean operation
        internal static CadResult MakeAssembly(CadShape[] shapes)
        {
            return RunOnShapes(shapes, CadNativeMethods.cadn_op_make_assembly);
        }
        private delegate int ShapesOperation(IntPtr[] shapes, int count, out CadResultHandle result);
        private static CadResult RunOnShapes(CadShape[] shapes, ShapesOperation operation)
        {
            if (shapes == null) throw new ArgumentNullException(nameof(shapes));
            CadNativeLibrary.EnsureLoaded();
            CadShape[] ordered = (CadShape[])shapes.Clone();
            Array.Sort(ordered, (a, b) => a._serialNumber.CompareTo(b._serialNumber));
            bool[] locked = new bool[ordered.Length];
            bool[] added = new bool[shapes.Length];
            try
            {
                for (int i = 0; i < ordered.Length; i++)
                {
                    if (i > 0 && ordered[i] == ordered[i - 1]) continue;
                    Monitor.Enter(ordered[i]._lock, ref locked[i]);
                    ordered[i].CheckNotDisposed();
                }
                IntPtr[] handles = new IntPtr[shapes.Length];
                for (int i = 0; i < shapes.Length; i++)
                {
                    shapes[i]._handle.DangerousAddRef(ref added[i]);
                    handles[i] = shapes[i]._handle.DangerousGetHandle();
                }
                CadResultHandle handle;
                int status = operation(handles, handles.Length, out handle);
                return CadResult.Create(status, handle);
            }
            finally
            {
                for (int i = 0; i < shapes.Length; i++)
                {
                    if (added[i]) shapes[i]._handle.DangerousRelease();
                }
                for (int i = ordered.Length - 1; i >= 0; i--)
                {
                    if (locked[i]) Monitor.Exit(ordered[i]._lock);
                }
            }
        }
        private static void UseBoth(CadShape shapeA, CadShape shapeB, Action action)
        {
            if (shapeA == shapeB)
            {
                shapeA.Use(action);
                return;
            }
            CadShape first = shapeA._serialNumber < shapeB._serialNumber ? shapeA : shapeB;
            CadShape second = first == shapeA ? shapeB : shapeA;
            lock (first._lock)
            {
                second.Use(() =>
                {
                    first.CheckNotDisposed();
                    action();
                });
            }
        }


        // Methods
        public void SetCompanionText(string companionText)
        {
            if (companionText == null) throw new ArgumentNullException(nameof(companionText));
            byte[] text = CadMarshal.ToUtf8(companionText);
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_shape_set_companion_text(_handle, text, text.Length - 1)));
        }
        // The text NetGenMesher.exe writes for the shape, LF line ends
        public string WriteBrepText()
        {
            string text = null;
            Use(() =>
            {
                IntPtr nativeText;
                long length;
                CadMarshal.Check(CadNativeMethods.cadn_shape_write_brep_text(_handle, out nativeText, out length));
                text = CadMarshal.FromUtf8(nativeText, length);
            });
            return text;
        }
        public void WriteBrepFile(string fileName)
        {
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_shape_write_brep_file(_handle, nativeFileName)));
        }
        public void WriteStepFile(string fileName)
        {
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_shape_write_step_file(_handle, nativeFileName)));
        }
        public CadEntityCounts GetEntityCounts()
        {
            CadNativeMethods.cadn_entity_counts counts = default;
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_shape_get_entity_counts(_handle, out counts)));
            return new CadEntityCounts(counts.solids, counts.shells, counts.faces, counts.wires, counts.edges,
                                       counts.vertices);
        }
        // Queries
        public CadSurfaceInfo GetSurface(int faceId)
        {
            CadNativeMethods.cadn_surface_info info = default;
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_face_get_surface(_handle, faceId, out info)));
            return new CadSurfaceInfo(info);
        }
        public CadCurveInfo GetCurve(int edgeId)
        {
            CadNativeMethods.cadn_curve_info info = default;
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_edge_get_curve(_handle, edgeId, out info)));
            return new CadCurveInfo(info);
        }
        // Points and unit normals of a face at the parameter pairs uv; a normal that is not defined is 0 0 0
        public void EvaluateFace(int faceId, double[] uv, out double[] points, out double[] normals,
                                 out bool[] normalDefined)
        {
            int count = GetCount(uv, 2, nameof(uv));
            double[] nativePoints = new double[3 * count];
            double[] nativeNormals = new double[3 * count];
            int[] defined = new int[count];
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_face_evaluate(_handle, faceId, count, uv, nativePoints,
                                                                            nativeNormals, defined)));
            points = nativePoints;
            normals = nativeNormals;
            normalDefined = ToBool(defined);
        }
        public void EvaluateEdge(int edgeId, double[] t, out double[] points, out double[] tangents)
        {
            int count = GetCount(t, 1, nameof(t));
            double[] nativePoints = new double[3 * count];
            double[] nativeTangents = new double[3 * count];
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_edge_evaluate(_handle, edgeId, count, t, nativePoints,
                                                                            nativeTangents)));
            points = nativePoints;
            tangents = nativeTangents;
        }
        // Principal curvatures, the maximum then the minimum, signed by the normal of the face, and their directions
        public void GetFaceCurvatures(int faceId, double[] uv, out double[] curvatures, out double[] directions,
                                      out bool[] defined)
        {
            int count = GetCount(uv, 2, nameof(uv));
            double[] nativeCurvatures = new double[2 * count];
            double[] nativeDirections = new double[6 * count];
            int[] nativeDefined = new int[count];
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_face_get_curvatures(_handle, faceId, count, uv,
                                                                                  nativeCurvatures, nativeDirections,
                                                                                  nativeDefined)));
            curvatures = nativeCurvatures;
            directions = nativeDirections;
            defined = ToBool(nativeDefined);
        }
        // The nearest points of the face bounded by its edges; the parameters are u v per point
        public CadProjection ProjectPointsOnFace(int faceId, double[] points)
        {
            int count = GetCount(points, 3, nameof(points));
            double[] closest = new double[3 * count];
            double[] uv = new double[2 * count];
            double[] distances = new double[count];
            int[] onBoundary = new int[count];
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_face_project_points(_handle, faceId, count, points, closest,
                                                                                  uv, distances, onBoundary)));
            return new CadProjection(closest, uv, distances, ToBool(onBoundary));
        }
        // The nearest points of the edge bounded by its range; the parameter is t per point
        public CadProjection ProjectPointsOnEdge(int edgeId, double[] points)
        {
            int count = GetCount(points, 3, nameof(points));
            double[] closest = new double[3 * count];
            double[] t = new double[count];
            double[] distances = new double[count];
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_edge_project_points(_handle, edgeId, count, points, closest,
                                                                                  t, distances)));
            return new CadProjection(closest, t, distances, null);
        }
        public double[] ProjectPointOnFace(int faceId, double[] point, out double distance)
        {
            CadProjection projection = ProjectPointsOnFace(faceId, CheckPoint(point));
            distance = projection.Distances[0];
            return projection.GetClosest(0);
        }
        public double[] ProjectPointOnEdge(int edgeId, double[] point, out double distance)
        {
            CadProjection projection = ProjectPointsOnEdge(edgeId, CheckPoint(point));
            distance = projection.Distances[0];
            return projection.GetClosest(0);
        }
        public double GetEdgeLength(int edgeId)
        {
            double length = 0;
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_edge_get_length(_handle, edgeId, out length)));
            return length;
        }
        public double GetFaceArea(int faceId)
        {
            double area = 0;
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_face_get_area(_handle, faceId, out area)));
            return area;
        }
        public double GetSolidVolume(int solidId)
        {
            double volume = 0;
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_solid_get_volume(_handle, solidId, out volume)));
            return volume;
        }
        // A tolerance of 0 or less is Precision::Confusion
        public CadPointStateEnum[] ClassifyPoints(int solidId, double[] points, double tolerance)
        {
            int count = GetCount(points, 3, nameof(points));
            int[] states = new int[count];
            Use(() => CadMarshal.Check(CadNativeMethods.cadn_solid_classify_points(_handle, solidId, count, points,
                                                                                    tolerance, states)));
            CadPointStateEnum[] result = new CadPointStateEnum[count];
            for (int i = 0; i < count; i++) result[i] = (CadPointStateEnum)states[i];
            return result;
        }
        // Operations
        internal CadResult Transform(CadTransform transform)
        {
            if (transform == null) throw new ArgumentNullException(nameof(transform));
            CadNativeMethods.cadn_transform nativeTransform = ToNative(transform);
            return RunOperation((out CadResultHandle handle) =>
                CadNativeMethods.cadn_op_transform(_handle, ref nativeTransform, out handle));
        }
        internal CadResult ReverseFaces(int[] faceIds)
        {
            if (faceIds == null) throw new ArgumentNullException(nameof(faceIds));
            return RunOperation((out CadResultHandle handle) =>
                CadNativeMethods.cadn_op_reverse_faces(_handle, faceIds, faceIds.Length, out handle));
        }
        internal CadResult SolidsToShells()
        {
            return RunOperation((out CadResultHandle handle) =>
                CadNativeMethods.cadn_op_solids_to_shells(_handle, out handle));
        }
        internal CadResult ShellsToSolids()
        {
            return RunOperation((out CadResultHandle handle) =>
                CadNativeMethods.cadn_op_shells_to_solids(_handle, out handle));
        }
        // Triangulates a fresh read of the source text of the shape and builds the metadata and the face blocks of
        // the .vis; progress returns true to cancel
        internal CadVis BuildVis(CadVisParameters parameters, Func<CadStageEnum, long, long, bool> progress)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            CadNativeMethods.cadn_vis_parameters nativeParameters = ToNative(parameters);
            CadProgress nativeProgress = new CadProgress(progress);
            CadVis vis = null;
            Use(() =>
            {
                CadVisHandle handle;
                int status = CadNativeMethods.cadn_vis_build(_handle, ref nativeParameters, nativeProgress.Callback,
                                                             IntPtr.Zero, out handle);
                if (status != CadNativeMethods.CADN_OK) handle.Dispose();
                nativeProgress.Check(status);
                vis = new CadVis(handle);
            });
            return vis;
        }
        internal CadVisData BuildVisData(CadVisParameters parameters, Func<CadStageEnum, long, long, bool> progress)
        {
            using (CadVis vis = BuildVis(parameters, progress)) return vis.GetVisData();
        }
        public void Dispose()
        {
            lock (_lock)
            {
                _handle.Dispose();
            }
        }
        private delegate int Operation(out CadResultHandle handle);
        private CadResult RunOperation(Operation operation)
        {
            CadResult result = null;
            Use(() =>
            {
                CadResultHandle handle;
                int status = operation(out handle);
                result = CadResult.Create(status, handle);
            });
            return result;
        }
        private void Use(Action action)
        {
            CadNativeLibrary.CheckNotFaulted();
            lock (_lock)
            {
                CheckNotDisposed();
                action();
            }
        }
        private void CheckNotDisposed()
        {
            if (_handle.IsClosed) throw new ObjectDisposedException(nameof(CadShape));
        }
        private static int GetCount(double[] values, int valuesPerItem, string name)
        {
            if (values == null) throw new ArgumentNullException(name);
            if (values.Length % valuesPerItem != 0)
                throw new ArgumentException("The array has " + values.Length + " values, not a multiple of " +
                                            valuesPerItem + ".", name);
            return values.Length / valuesPerItem;
        }
        private static double[] CheckPoint(double[] point)
        {
            if (point == null || point.Length != 3) throw new ArgumentException("A point has 3 coordinates.");
            return point;
        }
        private static double[] CheckVector(double[] vector, string name)
        {
            if (vector == null || vector.Length != 3) throw new ArgumentException("A vector has 3 components.", name);
            return vector;
        }
        private static bool[] ToBool(int[] values)
        {
            bool[] result = new bool[values.Length];
            for (int i = 0; i < values.Length; i++) result[i] = values[i] != 0;
            return result;
        }
        internal static unsafe CadNativeMethods.cadn_transform ToNative(CadTransform transform)
        {
            double[] point = CheckVector(transform.Point, nameof(transform.Point));
            double[] direction = CheckVector(transform.Direction, nameof(transform.Direction));
            double[] factors = CheckVector(transform.Factors, nameof(transform.Factors));
            CadNativeMethods.cadn_transform nativeTransform = new CadNativeMethods.cadn_transform();
            nativeTransform.struct_size = Marshal.SizeOf<CadNativeMethods.cadn_transform>();
            nativeTransform.type = (int)transform.Type;
            for (int i = 0; i < 3; i++)
            {
                nativeTransform.point[i] = point[i];
                nativeTransform.direction[i] = direction[i];
                nativeTransform.factors[i] = factors[i];
            }
            nativeTransform.angle_deg = transform.AngleDeg;
            nativeTransform.num_of_copies = transform.NumOfCopies;
            return nativeTransform;
        }
        internal static CadNativeMethods.cadn_vis_parameters ToNative(CadVisParameters parameters)
        {
            CadNativeMethods.cadn_vis_parameters nativeParameters = new CadNativeMethods.cadn_vis_parameters();
            nativeParameters.struct_size = Marshal.SizeOf<CadNativeMethods.cadn_vis_parameters>();
            nativeParameters.linear_deflection = parameters.LinearDeflection;
            nativeParameters.relative = parameters.Relative ? 1 : 0;
            nativeParameters.angular_deflection = parameters.AngularDeflection;
            return nativeParameters;
        }
    }
}
