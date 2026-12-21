// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Security.Cryptography;

namespace CadKernel
{
    // The visualization the library built for a shape, what BREP_VISUALIZATION writes into a .vis file. Its results
    // are copied into managed arrays at once, so nothing returned refers to native memory
    public sealed class CadVis : IDisposable
    {
        // Variables                                                                                                                
        private readonly CadVisHandle _handle;
        private readonly object _lock = new object();


        // Constructor                                                                                                              
        internal CadVis(CadVisHandle handle)
        {
            _handle = handle;
        }


        // Methods                                                                                                                  
        public string GetGeometryText()
        {
            lock (_lock)
            {
                return Use(ReadGeometryText);
            }
        }
        public CadVisData GetVisData()
        {
            lock (_lock)
            {
                return Use(ReadVisData);
            }
        }
        public void WriteFile(string fileName)
        {
            byte[] nativeFileName = CadMarshal.ToUtf8(fileName);
            lock (_lock)
            {
                Use(vis => { CadMarshal.Check(CadNativeMethods.cadn_vis_write_file(vis, nativeFileName)); return 0; });
            }
        }
        public void Dispose()
        {
            _handle.Dispose();
        }
        private T Use<T>(Func<IntPtr, T> function)
        {
            CadNativeLibrary.CheckNotFaulted();
            if (_handle.IsClosed) throw new ObjectDisposedException(nameof(CadVis));
            bool added = false;
            try
            {
                _handle.DangerousAddRef(ref added);
                return function(_handle.DangerousGetHandle());
            }
            finally
            {
                if (added) _handle.DangerousRelease();
            }
        }
        // Shared with the parts of an assembly, whose visualizations the assembly owns
        internal static string ReadGeometryText(IntPtr vis)
        {
            IntPtr text;
            long length;
            CadMarshal.Check(CadNativeMethods.cadn_vis_get_geometry_text(vis, out text, out length));
            return CadMarshal.FromUtf8(text, length);
        }
        // A SHA-256 of what the visualization is made of apart from its coordinates and its geometry text: the numbers
        // of vertices and nodes, the face blocks, the triangles and the polylines. Two placements of the same shape
        // meshed once have the same one
        internal static unsafe byte[] ComputeTopologyKey(IntPtr vis)
        {
            CadNativeMethods.cadn_vis_triangulation triangulation;
            CadMarshal.Check(CadNativeMethods.cadn_vis_get_triangulation(vis, out triangulation));
            using (IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                AppendNumbers(hash, triangulation.num_of_vertices, triangulation.num_of_nodes, triangulation.num_of_face_blocks,
                              triangulation.num_of_triangles, triangulation.num_of_polylines,
                              triangulation.num_of_polyline_indices);
                CadNativeMethods.cadn_vis_face_block* faceBlocks =
                    (CadNativeMethods.cadn_vis_face_block*)triangulation.face_blocks;
                for (int i = 0; i < triangulation.num_of_face_blocks; i++)
                {
                    AppendNumbers(hash, faceBlocks[i].face_id, faceBlocks[i].num_of_edges, faceBlocks[i].first_node,
                                  faceBlocks[i].num_of_nodes, faceBlocks[i].triangulated, faceBlocks[i].first_triangle,
                                  faceBlocks[i].num_of_triangles, faceBlocks[i].first_polyline,
                                  faceBlocks[i].num_of_polylines);
                }
                CadNativeMethods.cadn_vis_polyline* polylines = (CadNativeMethods.cadn_vis_polyline*)triangulation.polylines;
                for (int i = 0; i < triangulation.num_of_polylines; i++)
                {
                    AppendNumbers(hash, polylines[i].edge_id, polylines[i].first_index, polylines[i].num_of_indices);
                }
                AppendBytes(hash, triangulation.triangle_nodes, 3L * sizeof(int) * triangulation.num_of_triangles);
                AppendBytes(hash, triangulation.polyline_nodes, sizeof(int) * triangulation.num_of_polyline_indices);
                return hash.GetHashAndReset();
            }
        }
        internal static long GetNumOfTriangles(IntPtr vis)
        {
            CadNativeMethods.cadn_vis_triangulation triangulation;
            CadMarshal.Check(CadNativeMethods.cadn_vis_get_triangulation(vis, out triangulation));
            return triangulation.num_of_triangles;
        }
        private static void AppendNumbers(IncrementalHash hash, params long[] numbers)
        {
            byte[] bytes = new byte[sizeof(long) * numbers.Length];
            for (int i = 0; i < numbers.Length; i++)
                BitConverter.TryWriteBytes(new Span<byte>(bytes, sizeof(long) * i, sizeof(long)), numbers[i]);
            hash.AppendData(bytes);
        }
        private static unsafe void AppendBytes(IncrementalHash hash, IntPtr data, long length)
        {
            if (length <= 0) return;
            byte* pointer = (byte*)CadMarshal.CheckPointer(data, "visualization");
            const int chunk = 1 << 30;
            for (long done = 0; done < length; done += chunk)
                hash.AppendData(new ReadOnlySpan<byte>(pointer + done, (int)Math.Min(chunk, length - done)));
        }
        internal static unsafe CadVisData ReadVisData(IntPtr vis)
        {
            string geometryText = ReadGeometryText(vis);
            //
            CadNativeMethods.cadn_vis_triangulation triangulation;
            CadMarshal.Check(CadNativeMethods.cadn_vis_get_triangulation(vis, out triangulation));
            //
            double[] vertexCoordinates = CadMarshal.ToDoubleArray(triangulation.vertex_coordinates,
                                                                  3L * triangulation.num_of_vertices, "vertices");
            double[] nodeCoordinates = CadMarshal.ToDoubleArray(triangulation.node_coordinates,
                                                                3L * triangulation.num_of_nodes, "nodes");
            int[] triangleNodes = CadMarshal.ToIntArray(triangulation.triangle_nodes, 3L * triangulation.num_of_triangles,
                                                        "triangles");
            int[] polylineNodes = CadMarshal.ToIntArray(triangulation.polyline_nodes,
                                                        triangulation.num_of_polyline_indices, "polyline nodes");
            //
            CadVisFaceBlock[] faceBlocks =
                new CadVisFaceBlock[CadMarshal.CheckArrayLength(triangulation.num_of_face_blocks, "face blocks")];
            if (faceBlocks.Length > 0)
            {
                CadNativeMethods.cadn_vis_face_block* nativeFaceBlocks =
                    (CadNativeMethods.cadn_vis_face_block*)CadMarshal.CheckPointer(triangulation.face_blocks, "face blocks");
                for (int i = 0; i < faceBlocks.Length; i++)
                {
                    CadNativeMethods.cadn_vis_face_block faceBlock = nativeFaceBlocks[i];
                    faceBlocks[i] = new CadVisFaceBlock(faceBlock.face_id, faceBlock.num_of_edges,
                                                        faceBlock.triangulated != 0,
                                                        CadMarshal.CheckArrayLength(faceBlock.first_node, "nodes"),
                                                        faceBlock.num_of_nodes,
                                                        CadMarshal.CheckArrayLength(faceBlock.first_triangle, "triangles"),
                                                        faceBlock.num_of_triangles,
                                                        faceBlock.first_polyline, faceBlock.num_of_polylines);
                }
            }
            //
            CadVisPolyline[] polylines =
                new CadVisPolyline[CadMarshal.CheckArrayLength(triangulation.num_of_polylines, "polylines")];
            if (polylines.Length > 0)
            {
                CadNativeMethods.cadn_vis_polyline* nativePolylines =
                    (CadNativeMethods.cadn_vis_polyline*)CadMarshal.CheckPointer(triangulation.polylines, "polylines");
                for (int i = 0; i < polylines.Length; i++)
                {
                    CadNativeMethods.cadn_vis_polyline polyline = nativePolylines[i];
                    polylines[i] = new CadVisPolyline(polyline.edge_id,
                                                      CadMarshal.CheckArrayLength(polyline.first_index, "polyline nodes"),
                                                      polyline.num_of_indices);
                }
            }
            //
            try
            {
                return new CadVisData(geometryText, vertexCoordinates, faceBlocks, nodeCoordinates, triangleNodes,
                                      polylines, polylineNodes, triangulation.num_of_fallback_edges,
                                      triangulation.num_of_faces_without_triangulation);
            }
            catch (ArgumentException ex)
            {
                throw new CadKernelException(CadStatusEnum.Internal, "The geometry kernel returned an inconsistent " +
                                             "triangulation: " + ex.Message, ex);
            }
        }
    }
}
