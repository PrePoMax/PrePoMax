// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.IO;
using System.Text.RegularExpressions;
using CadKernel;
using CaeMesh;
using CaeGlobals;
using CaeModel;

namespace FileInOut.Input
{
    static public class VisFileReader
    {
        private const string VertexMarker = "Number of visualization vertices: ";
        private const string FaceMarker = "Face mesh number: ";


        // Methods
        public static FeMesh Read(string fileName)
        {
            if (!File.Exists(fileName)) return null;
            string data = File.ReadAllText(fileName);
            GeometryMetadata metadata = GeometryMetadataReader.Read(data);
            VisMeshBuilder builder = new VisMeshBuilder(metadata);
            ReadOnlySpan<char> vertices = GetVertices(data);
            if (!vertices.IsEmpty) builder.EndVertices(ReadNodes(vertices, builder, true, null));
            if (metadata == null) return null;
            //
            ReadOnlySpan<char> text = data;
            bool first = true;
            foreach (Range range in text.Split(FaceMarker))
            {
                if (text[range].IsEmpty) continue;
                if (first) first = false;
                else ReadFace(text[range], builder);
            }
            return builder.CreateMesh();
        }
        // The same mesh from what the geometry kernel returns for a shape instead of the text of its .vis file
        public static FeMesh ReadFromVisData(CadVisData visData)
        {
            VisMeshTemplate template;
            return ReadFromVisData(visData, false, out template);
        }
        // With the template the visualization of another placement of the same shape is copied from
        public static FeMesh ReadFromVisData(CadVisData visData, out VisMeshTemplate template)
        {
            return ReadFromVisData(visData, true, out template);
        }
        // Copied from the template of another placement of the same shape when this visualization is one, else read
        public static FeMesh ReadFromVisData(CadVisData visData, VisMeshTemplate template)
        {
            if (visData == null) throw new ArgumentNullException(nameof(visData));
            //
            if (template != null)
            {
                GeometryMetadata geometryMetadata = GeometryMetadataReader.ReadGeometryText(visData.GeometryText);
                if (geometryMetadata != null)
                {
                    FeMesh mesh = template.CreateMesh(geometryMetadata, GetMetadataSignature(geometryMetadata, visData),
                                                      GetNodeCoordinates(visData));
                    if (mesh != null) return mesh;
                }
            }
            return ReadFromVisData(visData);
        }
        private static FeMesh ReadFromVisData(CadVisData visData, bool createTemplate, out VisMeshTemplate template)
        {
            if (visData == null) throw new ArgumentNullException(nameof(visData));
            //
            template = null;
            GeometryMetadata sourceGeometryMetadata = GeometryMetadataReader.ReadGeometryText(visData.GeometryText);
            VisMeshBuilder builder = new VisMeshBuilder(sourceGeometryMetadata, visData.NumOfVertices + visData.NumOfNodes,
                                                        visData.NumOfTriangles + visData.PolylineNodes.Length);
            //
            double[] coordinates = visData.VertexCoordinates;
            for (int i = 0; i < visData.NumOfVertices; i++)
            {
                builder.AddVertex(i + 1, coordinates[3 * i], coordinates[3 * i + 1], coordinates[3 * i + 2]);
            }
            builder.EndVertices(visData.NumOfVertices);
            //
            if (sourceGeometryMetadata == null) return null;
            //
            int node;
            int triangle;
            CadVisPolyline polyline;
            coordinates = visData.NodeCoordinates;
            int[] triangleNodes = visData.TriangleNodes;
            foreach (CadVisFaceBlock faceBlock in visData.FaceBlocks)
            {
                builder.BeginFace(faceBlock.FaceId, faceBlock.NumOfNodes);
                //
                for (int i = 0; i < faceBlock.NumOfNodes; i++)
                {
                    node = faceBlock.FirstNode + i;
                    builder.AddFaceNode(i + 1, coordinates[3 * node], coordinates[3 * node + 1], coordinates[3 * node + 2]);
                }
                builder.EndFaceNodes(faceBlock.NumOfNodes);
                //
                builder.BeginTriangles(faceBlock.NumOfTriangles);
                for (int i = 0; i < faceBlock.NumOfTriangles; i++)
                {
                    triangle = faceBlock.FirstTriangle + i;
                    builder.AddTriangle(i + 1, triangleNodes[3 * triangle], triangleNodes[3 * triangle + 1],
                                        triangleNodes[3 * triangle + 2]);
                }
                builder.EndTriangles(faceBlock.NumOfTriangles);
                //
                builder.BeginPolylines();
                for (int i = 0; i < faceBlock.NumOfPolylines; i++)
                {
                    polyline = visData.Polylines[faceBlock.FirstPolyline + i];
                    builder.AddPolyline(polyline.EdgeId, visData.PolylineNodes.AsSpan(polyline.FirstIndex, polyline.NumOfIndices));
                }
                builder.EndPolylines();
                //
                builder.EndFace();
            }
            //
            if (!createTemplate) return builder.CreateMesh();
            //
            Dictionary<string, Dictionary<int, int>> partLocalFaceIdSourceFaceId;
            Dictionary<string, Dictionary<int, int>> partLocalEdgeIdSourceEdgeId;
            FeMesh visualizationMesh = builder.CreateVisualizationMesh(out partLocalFaceIdSourceFaceId,
                                                                       out partLocalEdgeIdSourceEdgeId);
            double[] nodeCoordinates = GetNodeCoordinates(visData);
            FeMesh templateMesh = visualizationMesh.CopyWithNodeCoordinates(nodeCoordinates);
            if (templateMesh != null)
            {
                template = new VisMeshTemplate(templateMesh, partLocalFaceIdSourceFaceId, partLocalEdgeIdSourceEdgeId,
                                               GetMetadataSignature(sourceGeometryMetadata, visData), nodeCoordinates,
                                               builder.MergeTolerance);
            }
            VisMeshBuilder.ApplyGeometryMetadata(visualizationMesh, sourceGeometryMetadata, partLocalFaceIdSourceFaceId,
                                                 partLocalEdgeIdSourceEdgeId);
            return visualizationMesh;
        }
        // The coordinates of the nodes by the ids the mesh builder gives them: the vertices first, then the nodes of
        // the face blocks in their order
        private static double[] GetNodeCoordinates(CadVisData visData)
        {
            double[] coordinates = new double[3 * (visData.NumOfVertices + visData.NumOfNodes + 1)];
            Array.Copy(visData.VertexCoordinates, 0, coordinates, 3, 3 * visData.NumOfVertices);
            int offset = visData.NumOfVertices;
            foreach (CadVisFaceBlock faceBlock in visData.FaceBlocks)
            {
                Array.Copy(visData.NodeCoordinates, 3 * faceBlock.FirstNode, coordinates, 3 * (offset + 1),
                           3 * faceBlock.NumOfNodes);
                offset += faceBlock.NumOfNodes;
            }
            return coordinates;
        }
        // What the mesh builder reads from the geometry metadata: the orientation and type of the face of every face
        // block, the type and orientation of the edge of every polyline, and whether there are solids, shells and
        // faces; null when an entity is missing
        private static string GetMetadataSignature(GeometryMetadata geometryMetadata, CadVisData visData)
        {
            StringBuilder signature = new StringBuilder();
            string[] values;
            foreach (CadVisFaceBlock faceBlock in visData.FaceBlocks)
            {
                GeometryMetadataEntity face = geometryMetadata.GetEntity("face", faceBlock.FaceId);
                if (face == null) return null;
                signature.Append('F').Append(faceBlock.FaceId);
                if (face.TryGetText("orientation", out values)) signature.Append(' ').Append(string.Join(" ", values));
                signature.Append('|');
                if (face.TryGetCanonicalText("type", out values)) signature.Append(string.Join(" ", values));
                signature.Append('\n');
                for (int i = 0; i < faceBlock.NumOfPolylines; i++)
                {
                    int edgeId = visData.Polylines[faceBlock.FirstPolyline + i].EdgeId;
                    GeometryMetadataEntity edge = geometryMetadata.GetEntity("edge", edgeId);
                    if (edge == null) return null;
                    signature.Append('E').Append(edgeId);
                    if (edge.TryGetText("orientation", out values)) signature.Append(' ').Append(string.Join(" ", values));
                    signature.Append('|');
                    if (edge.TryGetCanonicalText("type", out values)) signature.Append(string.Join(" ", values));
                    signature.Append('\n');
                }
            }
            signature.Append(geometryMetadata.GetEntities("solid").Length > 0 ? 'S' : 's');
            signature.Append(geometryMetadata.GetEntities("shell").Length > 0 ? 'H' : 'h');
            signature.Append(geometryMetadata.GetEntities("face").Length > 0 ? 'F' : 'f');
            return signature.ToString();
        }
        // The text of a .vis file as the geometry kernel returns it; it serves to compare the two ways to the mesh
        public static CadVisData ReadVisData(string fileName)
        {
            string data = File.ReadAllText(fileName);
            Match visualization = Regex.Match(data, @"^\*+\r?\nVisualization\r?$", RegexOptions.Multiline);
            string geometryText = visualization.Success ? data.Substring(0, visualization.Index) : data;
            //
            List<double> vertexCoordinates = new List<double>();
            ReadOnlySpan<char> vertices = GetVertices(data);
            if (!vertices.IsEmpty) ReadNodes(vertices, null, true, vertexCoordinates);
            //
            List<CadVisFaceBlock> faceBlocks = new List<CadVisFaceBlock>();
            List<double> nodeCoordinates = new List<double>();
            List<int> triangleNodes = new List<int>();
            List<CadVisPolyline> polylines = new List<CadVisPolyline>();
            List<int> polylineNodes = new List<int>();
            ReadOnlySpan<char> text = data;
            bool first = true;
            foreach (Range range in text.Split(FaceMarker))
            {
                ReadOnlySpan<char> face = text[range];
                if (face.IsEmpty) continue;
                if (first)
                {
                    first = false;
                    continue;
                }
                int faceId = ReadFaceId(ref face);
                int firstNode = nodeCoordinates.Count / 3;
                int firstTriangle = triangleNodes.Count / 3;
                int firstPolyline = polylines.Count;
                int sectionOrder = 0;
                while (TryReadSection(ref face, out ReadOnlySpan<char> section))
                {
                    if (section.StartsWith("nodes", StringComparison.CurrentCulture))
                    {
                        sectionOrder = CheckSectionOrder(sectionOrder, 1, faceId);
                        ReadNodes(section, null, false, nodeCoordinates);
                    }
                    else if (section.StartsWith("triangles", StringComparison.CurrentCulture))
                    {
                        sectionOrder = CheckSectionOrder(sectionOrder, 2, faceId);
                        ReadTriangles(section, null, faceId, triangleNodes);
                    }
                    else if (section.StartsWith("edge polylines", StringComparison.CurrentCulture))
                    {
                        sectionOrder = CheckSectionOrder(sectionOrder, 3, faceId);
                        ReadEdges(section, null, polylines, polylineNodes);
                    }
                }
                faceBlocks.Add(new CadVisFaceBlock(faceId, firstNode, nodeCoordinates.Count / 3 - firstNode,
                                                   firstTriangle, triangleNodes.Count / 3 - firstTriangle,
                                                   firstPolyline, polylines.Count - firstPolyline));
            }
            //
            return new CadVisData(geometryText, vertexCoordinates.ToArray(), faceBlocks.ToArray(), nodeCoordinates.ToArray(),
                                  triangleNodes.ToArray(), polylines.ToArray(), polylineNodes.ToArray(), 0, 0);
        }
        private static int CheckSectionOrder(int previousSection, int section, int faceId)
        {
            if (section <= previousSection)
                throw new FormatException("The sections of the face " + faceId + " are not in the order nodes, " +
                                          "triangles, edge polylines.");
            return section;
        }
        private static ReadOnlySpan<char> GetVertices(ReadOnlySpan<char> text)
        {
            int index = text.IndexOf(VertexMarker, StringComparison.Ordinal);
            if (index < 0) return default;
            text = text.Slice(index + VertexMarker.Length);
            return text.Slice(0, text.IndexOf("****", StringComparison.Ordinal));
        }
        private static int ReadFaceId(ref ReadOnlySpan<char> face)
        {
            if (!TryReadSection(ref face, out ReadOnlySpan<char> header)) throw new IndexOutOfRangeException();
            header = header.TrimStart(" \r\n");
            int end = header.IndexOfAny(' ', '\r', '\n');
            return int.Parse(end < 0 ? header : header.Slice(0, end));
        }
        private static bool TryReadSection(ref ReadOnlySpan<char> face, out ReadOnlySpan<char> section)
        {
            const string marker = "Number of ";
            while (!face.IsEmpty)
            {
                face = face.TrimStart('*');
                if (!face.StartsWith(marker, StringComparison.Ordinal)) break;
                face = face.Slice(marker.Length);
            }
            int end = face.IndexOf('*');
            section = end < 0 ? face : face.Slice(0, end);
            int next = section.IndexOf(marker, StringComparison.Ordinal);
            if (next >= 0) section = section.Slice(0, next);
            face = face.Slice(section.Length);
            return !section.IsEmpty;
        }
        private static void ReadFace(ReadOnlySpan<char> face, VisMeshBuilder builder)
        {
            int faceId = ReadFaceId(ref face);
            builder.BeginFace(faceId);
            while (TryReadSection(ref face, out ReadOnlySpan<char> section))
            {
                if (section.StartsWith("nodes", StringComparison.CurrentCulture))
                    builder.EndFaceNodes(ReadNodes(section, builder, false, null));
                else if (section.StartsWith("triangles", StringComparison.CurrentCulture))
                {
                    builder.BeginTriangles(section.Count('\n'));
                    builder.EndTriangles(ReadTriangles(section, builder, faceId, null));
                }
                else if (section.StartsWith("edge polylines", StringComparison.CurrentCulture))
                {
                    builder.BeginPolylines();
                    ReadEdges(section, builder, null, new List<int>());
                    builder.EndPolylines();
                }
            }
            builder.EndFace();
        }
        private static ReadOnlySpan<char> NextValue(ref ReadOnlySpan<char> line)
        {
            line = line.TrimStart(' ');
            if (line.IsEmpty) throw new IndexOutOfRangeException();
            int end = line.IndexOf(' ');
            if (end < 0) end = line.Length;
            ReadOnlySpan<char> value = line.Slice(0, end);
            line = line.Slice(end);
            return value;
        }
        // Array input must be numbered consecutively. Direct mesh import uses the ids supplied by the file.
        private static int ReadNodes(ReadOnlySpan<char> section, VisMeshBuilder builder, bool vertices, List<double> coordinates)
        {
            // Size from actual rows, not a possibly incorrect count in the file header.
            int rows = section.Count('\n');
            if (builder == null) coordinates.EnsureCapacity(coordinates.Count + 3 * rows);
            else builder.ReserveNodes(rows, vertices);
            int count = -1;
            foreach (Range range in section.SplitAny("\r\n"))
            {
                ReadOnlySpan<char> line = section[range];
                if (line.IsEmpty) continue;
                count++;
                if (count == 0) continue;
                int id = int.Parse(NextValue(ref line));
                if (builder == null && id != count) throw new FormatException("The nodes are not numbered in order.");
                double x = double.Parse(NextValue(ref line));
                double y = double.Parse(NextValue(ref line));
                double z = double.Parse(NextValue(ref line));
                if (builder == null)
                {
                    coordinates.Add(x);
                    coordinates.Add(y);
                    coordinates.Add(z);
                }
                else if (vertices) builder.AddVertex(id, x, y, z);
                else builder.AddFaceNode(id, x, y, z);
            }
            return count;
        }
        private static int ReadTriangles(ReadOnlySpan<char> section, VisMeshBuilder builder, int faceId, List<int> triangleNodes)
        {
            if (builder == null) triangleNodes.EnsureCapacity(triangleNodes.Count + 3 * section.Count('\n'));
            int count = -1;
            foreach (Range range in section.SplitAny("\r\n"))
            {
                ReadOnlySpan<char> line = section[range];
                if (line.IsEmpty) continue;
                count++;
                if (count == 0) continue;
                int id = int.Parse(NextValue(ref line));
                if (builder == null && id != count)
                    throw new FormatException("The triangles of the face " + faceId + " are not numbered in order.");
                int n1 = int.Parse(NextValue(ref line));
                int n2 = int.Parse(NextValue(ref line));
                int n3 = int.Parse(NextValue(ref line));
                if (builder != null) builder.AddTriangle(id, n1, n2, n3);
                else
                {
                    triangleNodes.Add(n1);
                    triangleNodes.Add(n2);
                    triangleNodes.Add(n3);
                }
            }
            return count;
        }
        private static void ReadEdges(ReadOnlySpan<char> section, VisMeshBuilder builder, List<CadVisPolyline> polylines,
                                      List<int> nodeIds)
        {
            const string prefix = "Edge polyline:";
            bool header = true;
            foreach (Range range in section.SplitAny("\r\n"))
            {
                ReadOnlySpan<char> line = section[range];
                if (line.IsEmpty) continue;
                if (header)
                {
                    header = false;
                    continue;
                }
                line = line.Trim();
                if (!line.StartsWith(prefix, StringComparison.Ordinal))
                    throw new FormatException("Invalid edge polyline: " + line.ToString());
                line = line.Slice(prefix.Length);
                int edgeId = int.Parse(NextValue(ref line));
                int start = nodeIds.Count;
                while (!line.IsEmpty) nodeIds.Add(int.Parse(NextValue(ref line)));
                if (builder == null) polylines.Add(new CadVisPolyline(edgeId, start, nodeIds.Count - start));
                else
                {
                    builder.AddPolyline(edgeId, CollectionsMarshal.AsSpan(nodeIds));
                    nodeIds.Clear();
                }
            }
        }
    }
}
