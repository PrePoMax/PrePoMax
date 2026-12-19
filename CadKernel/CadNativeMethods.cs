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
    // The functions and structures of the cadNative C API (cadNative.h) in the order of the header, so a change of the
    // header is a change of this file alone. A status and an enumeration are an int, a handle an IntPtr, a string in a
    // zero terminated UTF-8 byte array, an int64 a long. The structures are blittable and laid out as the C compiler
    // lays them out on x64; CheckStructureLayouts compares them with the sizes and offsets the header gives
    [SuppressUnmanagedCodeSecurity]
    internal static class CadNativeMethods
    {
        // Variables                                                                                                                
        public const string LibraryName = "cadNative.dll";
        public const int ApiVersion = 1;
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
            public int translate_signals;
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
            public long first_node;
            public int num_of_nodes;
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
        public static extern int cadn_set_log_callback(LogCallback callback, IntPtr userData);
        // Shapes
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_read_brep_text(byte[] text, long length, out CadShapeHandle shape);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_read_brep_file(byte[] fileName, int readCompanion, out CadShapeHandle shape);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_set_companion_text(CadShapeHandle shape, byte[] text, long length);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_write_brep_text(CadShapeHandle shape, byte[] buffer, long capacity,
                                                            out long required);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_release(IntPtr shape);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_shape_get_entity_counts(CadShapeHandle shape, out cadn_entity_counts counts);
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
        public static extern int cadn_assembly_get_part_count(CadAssemblyHandle assembly, out int count);
        [DllImport(LibraryName, CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
        public static extern int cadn_assembly_get_part(CadAssemblyHandle assembly, int index, out cadn_part_info part);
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
            CheckSize<cadn_entity_counts>(24);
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
            CheckOffset<cadn_vis_face_block>("first_node", 8);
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
