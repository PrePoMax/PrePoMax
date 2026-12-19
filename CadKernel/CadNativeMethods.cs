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

namespace CadKernel
{
    // The functions and structures of the cadNative C API (cad_native.h) in the order of the header, so a change of the
    // header is a change of this file alone. A status and an enumeration are an int, a handle a SafeHandle or an
    // IntPtr, a string in a zero terminated UTF-8 byte array, an int64 a long. The structures are blittable and laid
    // out as the C compiler lays them out on x64; CheckStructureLayouts compares them with the sizes and offsets the
    // header gives
    [SuppressUnmanagedCodeSecurity]
    internal static class CadNativeMethods
    {
        // Variables
        public const string LibraryName = "cadNative.dll";
        public const int ApiVersion = 2;
        //
        public const int CADN_OK = 0;
        public const int CADN_ERROR_INVALID_ARGUMENT = 1;
        public const int CADN_ERROR_INVALID_HANDLE = 2;
        public const int CADN_ERROR_BUFFER_TOO_SMALL = 3;
        public const int CADN_ERROR_NOT_FOUND = 4;
        public const int CADN_ERROR_OCCT = 5;
        public const int CADN_ERROR_INTERNAL = 6;
        public const int CADN_ERROR_CANCELLED = 7;
        public const int CADN_ERROR_FILE = 8;
        public const int CADN_ERROR_ACCESS_VIOLATION = 9;
        public const int CADN_ERROR_NOT_IMPLEMENTED = 10;
        public const int CADN_ERROR_OPERATION_FAILED = 11;


        // Callbacks
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate void LogCallback(IntPtr userData, int level, IntPtr message);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
        public delegate int ProgressCallback(IntPtr userData, int stage, long done, long total);


        // Structures
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_init_options
        {
            public int struct_size;
            public int num_of_threads;
            public int reserved;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_entity_counts
        {
            public int solids;
            public int shells;
            public int faces;
            public int wires;
            public int edges;
            public int vertices;
        }
        [StructLayout(LayoutKind.Sequential)]
        public unsafe struct cadn_surface_info
        {
            public int type;
            public int reversed;
            public int u_periodic;
            public int v_periodic;
            public double u_min;
            public double u_max;
            public double v_min;
            public double v_max;
            public double u_period;
            public double v_period;
            public fixed double location[3];
            public fixed double axis[3];
            public fixed double x_direction[3];
            public double radius;
            public double minor_radius;
            public double semi_angle;
        }
        [StructLayout(LayoutKind.Sequential)]
        public unsafe struct cadn_curve_info
        {
            public int type;
            public int reversed;
            public int periodic;
            public int closed;
            public int degenerated;
            public int reserved;
            public double t_min;
            public double t_max;
            public double period;
            public fixed double location[3];
            public fixed double direction[3];
            public fixed double x_direction[3];
            public double radius;
            public double minor_radius;
        }
        [StructLayout(LayoutKind.Sequential)]
        public unsafe struct cadn_distance
        {
            public double distance;
            public fixed double point_a[3];
            public fixed double point_b[3];
            public int num_of_solutions;
            public int inner_solution;
        }
        [StructLayout(LayoutKind.Sequential)]
        public unsafe struct cadn_transform
        {
            public int struct_size;
            public int type;
            public fixed double point[3];
            public fixed double direction[3];
            public double angle_deg;
            public fixed double factors[3];
            public int num_of_copies;
            public int reserved;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_vis_parameters
        {
            public int struct_size;
            public double linear_deflection;
            public int relative;
            public double angular_deflection;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_vis_entity
        {
            public int kind;
            public int id;
            public int first_property;
            public int num_of_properties;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_vis_property
        {
            public int name;
            public int is_text;
            public int first_value;
            public int num_of_values;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_vis_metadata
        {
            public int format_version;
            public int coordinate_system;
            public int length_unit;
            public int num_of_entities;
            public IntPtr entities;
            public int num_of_properties;
            public IntPtr properties;
            public int num_of_numbers;
            public IntPtr numbers;
            public int num_of_text_values;
            public IntPtr text_values;
            public long strings_length;
            public IntPtr strings;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_vis_face_block
        {
            public int face_id;
            public int num_of_edges;
            public long first_node;
            public int num_of_nodes;
            public int triangulated;
            public long first_triangle;
            public int num_of_triangles;
            public int first_polyline;
            public int num_of_polylines;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_vis_polyline
        {
            public int edge_id;
            public long first_index;
            public int num_of_indices;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_vis_triangulation
        {
            public int num_of_vertices;
            public IntPtr vertex_coordinates;
            public int num_of_face_blocks;
            public IntPtr face_blocks;
            public long num_of_nodes;
            public IntPtr node_coordinates;
            public long num_of_triangles;
            public IntPtr triangle_nodes;
            public int num_of_polylines;
            public IntPtr polylines;
            public long num_of_polyline_indices;
            public IntPtr polyline_nodes;
            public int num_of_fallback_edges;
            public int num_of_faces_without_triangulation;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_import_options
        {
            public int struct_size;
            public int file_kind;
            public int num_of_split_faces;
            public int close_shells;
            public int build_visualization;
            public cadn_vis_parameters vis;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_part_summary
        {
            public int kind;
            public int number;
            public int parent;
            public int status;
            public IntPtr legacy_name;
            public IntPtr error;
            public long brep_text_length;
            public long companion_text_length;
            public int has_vis;
            public int loaded;
        }
        [StructLayout(LayoutKind.Sequential)]
        public struct cadn_part_info
        {
            public int kind;
            public int number;
            public int parent;
            public int status;
            public IntPtr legacy_name;
            public IntPtr brep_text;
            public long brep_text_length;
            public IntPtr companion_text;
            public long companion_text_length;
            public IntPtr vis;
            public IntPtr error;
        }


        // Methods
        // Library
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_get_api_version();
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_get_occt_version(byte[] buffer, int capacity, out int required);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_init(ref cadn_init_options options);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_get_last_error(byte[] buffer, int capacity, out int required);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_get_fault_count(out long count);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_set_log_callback(LogCallback callback, IntPtr userData);
        // Shapes
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_read_brep_text(byte[] text, long length, out CadShapeHandle shape);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_read_brep_file(byte[] fileName, int readCompanion, out CadShapeHandle shape);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_set_companion_text(CadShapeHandle shape, byte[] text, long length);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_write_brep_text(CadShapeHandle shape, out IntPtr text, out long length);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_release(IntPtr shape);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_get_entity_counts(CadShapeHandle shape, out cadn_entity_counts counts);
        // Queries
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_face_get_surface(CadShapeHandle shape, int faceId, out cadn_surface_info info);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_edge_get_curve(CadShapeHandle shape, int edgeId, out cadn_curve_info info);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_face_evaluate(CadShapeHandle shape, int faceId, int count, double[] uv,
                                                    double[] points, double[] normals, int[] normalDefined);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_edge_evaluate(CadShapeHandle shape, int edgeId, int count, double[] t,
                                                    double[] points, double[] tangents);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_face_get_curvatures(CadShapeHandle shape, int faceId, int count, double[] uv,
                                                          double[] curvatures, double[] directions, int[] defined);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_face_project_points(CadShapeHandle shape, int faceId, int count, double[] points,
                                                          double[] closest, double[] uv, double[] distances,
                                                          int[] onBoundary);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_edge_project_points(CadShapeHandle shape, int edgeId, int count, double[] points,
                                                          double[] closest, double[] t, double[] distances);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_edge_get_length(CadShapeHandle shape, int edgeId, out double length);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_face_get_area(CadShapeHandle shape, int faceId, out double area);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_solid_get_volume(CadShapeHandle shape, int solidId, out double volume);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_get_distance(CadShapeHandle shapeA, int kindA, int idA, CadShapeHandle shapeB,
                                                   int kindB, int idB, out cadn_distance distance);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_solid_classify_points(CadShapeHandle shape, int solidId, int count, double[] points,
                                                            double tolerance, int[] states);
        // Operations
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_op_transform(CadShapeHandle shape, ref cadn_transform transform,
                                                   out CadResultHandle result);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_op_reverse_faces(CadShapeHandle shape, int[] faceIds, int count,
                                                       out CadResultHandle result);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_op_solids_to_shells(CadShapeHandle shape, out CadResultHandle result);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_op_shells_to_solids(CadShapeHandle shape, out CadResultHandle result);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_op_make_compound(IntPtr[] shapes, int count, out CadResultHandle result);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_op_make_assembly(IntPtr[] shapes, int count, out CadResultHandle result);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_write_step_file(CadShapeHandle shape, byte[] fileName);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_write_brep_file(CadShapeHandle shape, byte[] fileName);
        // Results
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_result_get_shape_count(CadResultHandle result, out int count);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_result_take_shape(CadResultHandle result, int index, out CadShapeHandle shape);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_result_get_array(CadResultHandle result, int array, out IntPtr values,
                                                       out long count);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_result_release(IntPtr result);
        // Visualization
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_vis_build(CadShapeHandle shape, ref cadn_vis_parameters parameters,
                                                ProgressCallback progress, IntPtr userData, out CadVisHandle vis);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_vis_release(IntPtr vis);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_vis_get_geometry_text(IntPtr vis, out IntPtr text, out long length);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_vis_write_file(IntPtr vis, byte[] fileName);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_vis_get_metadata(IntPtr vis, out cadn_vis_metadata metadata);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_vis_get_triangulation(IntPtr vis, out cadn_vis_triangulation triangulation);
        // Assembly import
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_import(byte[] fileName, ref cadn_import_options options,
                                                      ProgressCallback progress, IntPtr userData,
                                                      out CadAssemblyHandle assembly);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_import_compound_text(byte[] text, long length,
                                                                    ref cadn_import_options options,
                                                                    ProgressCallback progress, IntPtr userData,
                                                                    out CadAssemblyHandle assembly);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_import_compound_file(byte[] fileName, ref cadn_import_options options,
                                                                    ProgressCallback progress, IntPtr userData,
                                                                    out CadAssemblyHandle assembly);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_import_part_file(byte[] fileName, int readCompanion,
                                                                ref cadn_import_options options,
                                                                ProgressCallback progress, IntPtr userData,
                                                                out CadAssemblyHandle assembly);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_get_part_count(CadAssemblyHandle assembly, out int count);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_get_part(CadAssemblyHandle assembly, int index, out cadn_part_info part);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_get_part_summary(CadAssemblyHandle assembly, int index,
                                                                out cadn_part_summary summary);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_load_part(CadAssemblyHandle assembly, int index);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_unload_part(CadAssemblyHandle assembly, int index);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_write_package(CadAssemblyHandle assembly, byte[] fileName);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_read_package(byte[] fileName, out CadAssemblyHandle assembly);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_release(IntPtr assembly);
        // Layout
        public static void CheckStructureLayouts()
        {
            CheckSize<cadn_init_options>(12);
            CheckOffset<cadn_init_options>("reserved", 8);
            CheckSize<cadn_entity_counts>(24);
            CheckSize<cadn_surface_info>(160);
            CheckOffset<cadn_surface_info>("u_min", 16);
            CheckOffset<cadn_surface_info>("location", 64);
            CheckOffset<cadn_surface_info>("axis", 88);
            CheckOffset<cadn_surface_info>("x_direction", 112);
            CheckOffset<cadn_surface_info>("radius", 136);
            CheckOffset<cadn_surface_info>("semi_angle", 152);
            CheckSize<cadn_curve_info>(136);
            CheckOffset<cadn_curve_info>("t_min", 24);
            CheckOffset<cadn_curve_info>("location", 48);
            CheckOffset<cadn_curve_info>("direction", 72);
            CheckOffset<cadn_curve_info>("x_direction", 96);
            CheckOffset<cadn_curve_info>("radius", 120);
            CheckSize<cadn_distance>(64);
            CheckOffset<cadn_distance>("point_a", 8);
            CheckOffset<cadn_distance>("point_b", 32);
            CheckOffset<cadn_distance>("num_of_solutions", 56);
            CheckSize<cadn_transform>(96);
            CheckOffset<cadn_transform>("point", 8);
            CheckOffset<cadn_transform>("direction", 32);
            CheckOffset<cadn_transform>("angle_deg", 56);
            CheckOffset<cadn_transform>("factors", 64);
            CheckOffset<cadn_transform>("num_of_copies", 88);
            CheckSize<cadn_vis_parameters>(32);
            CheckOffset<cadn_vis_parameters>("linear_deflection", 8);
            CheckOffset<cadn_vis_parameters>("angular_deflection", 24);
            CheckSize<cadn_vis_entity>(16);
            CheckSize<cadn_vis_property>(16);
            CheckSize<cadn_vis_metadata>(88);
            CheckOffset<cadn_vis_metadata>("entities", 16);
            CheckOffset<cadn_vis_metadata>("strings_length", 72);
            CheckOffset<cadn_vis_metadata>("strings", 80);
            CheckSize<cadn_vis_face_block>(48);
            CheckOffset<cadn_vis_face_block>("num_of_edges", 4);
            CheckOffset<cadn_vis_face_block>("first_node", 8);
            CheckOffset<cadn_vis_face_block>("triangulated", 20);
            CheckOffset<cadn_vis_face_block>("first_triangle", 24);
            CheckOffset<cadn_vis_face_block>("first_polyline", 36);
            CheckSize<cadn_vis_polyline>(24);
            CheckOffset<cadn_vis_polyline>("first_index", 8);
            CheckSize<cadn_vis_triangulation>(104);
            CheckOffset<cadn_vis_triangulation>("num_of_nodes", 32);
            CheckOffset<cadn_vis_triangulation>("polyline_nodes", 88);
            CheckOffset<cadn_vis_triangulation>("num_of_faces_without_triangulation", 100);
            CheckSize<cadn_import_options>(56);
            CheckOffset<cadn_import_options>("vis", 24);
            CheckSize<cadn_part_summary>(56);
            CheckOffset<cadn_part_summary>("legacy_name", 16);
            CheckOffset<cadn_part_summary>("error", 24);
            CheckOffset<cadn_part_summary>("brep_text_length", 32);
            CheckOffset<cadn_part_summary>("companion_text_length", 40);
            CheckOffset<cadn_part_summary>("has_vis", 48);
            CheckOffset<cadn_part_summary>("loaded", 52);
            CheckSize<cadn_part_info>(72);
            CheckOffset<cadn_part_info>("legacy_name", 16);
            CheckOffset<cadn_part_info>("error", 64);
        }
        private static void CheckSize<T>(int size) where T : struct
        {
            int actual = Marshal.SizeOf<T>();
            if (actual != size)
                throw new CadKernelException(CadStatusEnum.Internal, "The structure " + typeof(T).Name + " has " +
                                             actual + " bytes, the header " + size + ".");
        }
        private static void CheckOffset<T>(string fieldName, int offset) where T : struct
        {
            int actual = (int)Marshal.OffsetOf<T>(fieldName);
            if (actual != offset)
                throw new CadKernelException(CadStatusEnum.Internal, "The field " + typeof(T).Name + "." + fieldName +
                                             " is at " + actual + ", in the header at " + offset + ".");
        }
    }
}
