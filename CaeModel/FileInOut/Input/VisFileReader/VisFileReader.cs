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
using System.Linq;
using System.Text;
using System.Threading.Tasks;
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
        private static string[] spaceSplitter = new string[] { " " };
        private static string[] lineSplitter = new string[] { "\r", "\n" };
        private static string[] allSplitter = new string[] { " ", "\r", "\n" };

        public static FeMesh Read(string fileName)
        {
            if (File.Exists(fileName))
            {
                string data = File.ReadAllText(fileName);
                GeometryMetadata sourceGeometryMetadata = GeometryMetadataReader.Read(data);
                VisMeshBuilder builder = new VisMeshBuilder(sourceGeometryMetadata);
                // Read the vertices first - later the merging of nodes is done
                string[] vertexSplitData = data.Split(new string[] { "Number of visualization vertices: " },
                                                      StringSplitOptions.RemoveEmptyEntries);
                if (vertexSplitData.Length >= 2)
                {
                    string vertexData = vertexSplitData[1];
                    int endVertexData = vertexData.IndexOf("****");
                    vertexData = vertexData.Substring(0, endVertexData);
                    builder.EndVertices(ReadNodes(vertexData, builder, true));
                }
                //
                if (sourceGeometryMetadata != null)
                {
                    string[] faceData = data.Split(new string[] { "Face mesh number: " },
                                                   StringSplitOptions.RemoveEmptyEntries);
                    //
                    for (int i = 1; i < faceData.Length; i++) ReadFace(faceData[i], builder);
                    //
                    return builder.CreateMesh();
                }
            }
            //
            return null;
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
                builder.BeginFace(faceBlock.FaceId);
                //
                for (int i = 0; i < faceBlock.NumOfNodes; i++)
                {
                    node = faceBlock.FirstNode + i;
                    builder.AddFaceNode(i + 1, coordinates[3 * node], coordinates[3 * node + 1], coordinates[3 * node + 2]);
                }
                builder.EndFaceNodes(faceBlock.NumOfNodes);
                //
                builder.BeginTriangles();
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
                    builder.AddPolyline(polyline.EdgeId, visData.PolylineNodes, polyline.FirstIndex, polyline.NumOfIndices);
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
            string[] vertexSplitData = data.Split(new string[] { "Number of visualization vertices: " },
                                                  StringSplitOptions.RemoveEmptyEntries);
            if (vertexSplitData.Length >= 2)
            {
                string vertexData = vertexSplitData[1];
                vertexData = vertexData.Substring(0, vertexData.IndexOf("****"));
                ReadNumberedCoordinates(vertexData, vertexCoordinates);
            }
            //
            List<CadVisFaceBlock> faceBlocks = new List<CadVisFaceBlock>();
            List<double> nodeCoordinates = new List<double>();
            List<int> triangleNodes = new List<int>();
            List<CadVisPolyline> polylines = new List<CadVisPolyline>();
            List<int> polylineNodes = new List<int>();
            string[] faceData = data.Split(new string[] { "Face mesh number: " }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < faceData.Length; i++)
            {
                string[] sections = faceData[i].Split(new string[] { "*", "Number of " },
                                                      StringSplitOptions.RemoveEmptyEntries);
                int faceId = int.Parse(sections[0].Split(allSplitter, StringSplitOptions.RemoveEmptyEntries)[0]);
                int firstNode = nodeCoordinates.Count / 3;
                int firstTriangle = triangleNodes.Count / 3;
                int firstPolyline = polylines.Count;
                int sectionOrder = 0;
                for (int j = 1; j < sections.Length; j++)
                {
                    if (sections[j].StartsWith("nodes"))
                    {
                        sectionOrder = CheckSectionOrder(sectionOrder, 1, faceId);
                        ReadNumberedCoordinates(sections[j], nodeCoordinates);
                    }
                    else if (sections[j].StartsWith("triangles"))
                    {
                        sectionOrder = CheckSectionOrder(sectionOrder, 2, faceId);
                        string[] lines = sections[j].Split(lineSplitter, StringSplitOptions.RemoveEmptyEntries);
                        for (int k = 1; k < lines.Length; k++)
                        {
                            string[] tmp = lines[k].Split(spaceSplitter, StringSplitOptions.RemoveEmptyEntries);
                            if (int.Parse(tmp[0]) != k) throw new FormatException("The triangles of the face " + faceId +
                                                                                  " are not numbered in order.");
                            triangleNodes.Add(int.Parse(tmp[1]));
                            triangleNodes.Add(int.Parse(tmp[2]));
                            triangleNodes.Add(int.Parse(tmp[3]));
                        }
                    }
                    else if (sections[j].StartsWith("edge polylines"))
                    {
                        sectionOrder = CheckSectionOrder(sectionOrder, 3, faceId);
                        string[] lines = sections[j].Split(lineSplitter, StringSplitOptions.RemoveEmptyEntries);
                        for (int k = 1; k < lines.Length; k++)
                        {
                            string line = lines[k].Trim();
                            const string prefix = "Edge polyline:";
                            if (!line.StartsWith(prefix, StringComparison.Ordinal))
                                throw new FormatException("Invalid edge polyline: " + line);
                            string[] tmp = line.Substring(prefix.Length).Split(spaceSplitter,
                                                                               StringSplitOptions.RemoveEmptyEntries);
                            polylines.Add(new CadVisPolyline(int.Parse(tmp[0]), polylineNodes.Count, tmp.Length - 1));
                            for (int l = 1; l < tmp.Length; l++) polylineNodes.Add(int.Parse(tmp[l]));
                        }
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
        private static void ReadNumberedCoordinates(string nodeData, List<double> coordinates)
        {
            string[] data = nodeData.Split(lineSplitter, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 1; i < data.Length; i++)   // skip first row: Number of nodes: 14
            {
                string[] tmp = data[i].Split(spaceSplitter, StringSplitOptions.RemoveEmptyEntries);
                if (int.Parse(tmp[0]) != i) throw new FormatException("The nodes are not numbered in order.");
                coordinates.Add(double.Parse(tmp[1]));
                coordinates.Add(double.Parse(tmp[2]));
                coordinates.Add(double.Parse(tmp[3]));
            }
        }
        private static void ReadFace(string faceData, VisMeshBuilder builder)
        {
            string[] data = faceData.Split(new string[] { "*", "Number of " }, StringSplitOptions.RemoveEmptyEntries);
            //
            string[] tmp = data[0].Split(allSplitter, StringSplitOptions.RemoveEmptyEntries);
            int surfaceId = int.Parse(tmp[0]);
            builder.BeginFace(surfaceId);
            //
            for (int i = 1; i < data.Length; i++)
            {
                if (data[i].StartsWith("nodes"))
                {
                    builder.EndFaceNodes(ReadNodes(data[i], builder, false));
                }
                else if (data[i].StartsWith("triangles"))
                {
                    builder.BeginTriangles();
                    builder.EndTriangles(ReadTriangles(data[i], builder));
                }
                else if (data[i].StartsWith("edge polylines"))
                {
                    builder.BeginPolylines();
                    ReadEdges(data[i], builder);
                    builder.EndPolylines();
                }
            }
            //
            builder.EndFace();
        }
        private static int ReadNodes(string nodeData, VisMeshBuilder builder, bool vertices)
        {
            string[] data = nodeData.Split(lineSplitter, StringSplitOptions.RemoveEmptyEntries);
            string[] tmp;
            int id;
            double x;
            double y;
            double z;
            //
            for (int i = 1; i < data.Length; i++)   // skip first row: Number of nodes: 14
            {
                tmp = data[i].Split(spaceSplitter, StringSplitOptions.RemoveEmptyEntries);
                id = int.Parse(tmp[0]);
                x = double.Parse(tmp[1]);
                y = double.Parse(tmp[2]);
                z = double.Parse(tmp[3]);
                //
                if (vertices) builder.AddVertex(id, x, y, z);
                else builder.AddFaceNode(id, x, y, z);
            }
            //
            return data.Length - 1; // return number of read nodes
        }
        private static int ReadTriangles(string elementData, VisMeshBuilder builder)
        {
            string[] data = elementData.Split(lineSplitter, StringSplitOptions.RemoveEmptyEntries);
            string[] tmp;
            //
            for (int i = 1; i < data.Length; i++)   // skip first row: Number of elements: 23
            {
                tmp = data[i].Split(spaceSplitter, StringSplitOptions.RemoveEmptyEntries);
                builder.AddTriangle(int.Parse(tmp[0]), int.Parse(tmp[1]), int.Parse(tmp[2]), int.Parse(tmp[3]));
            }
            return data.Length - 1; // return number of read elements
        }
        private static void ReadEdges(string elementData, VisMeshBuilder builder)
        {
            string[] data = elementData.Split(lineSplitter, StringSplitOptions.RemoveEmptyEntries);
            string[] splitData;
            int[] nodeIds;
            //
            for (int i = 1; i < data.Length; i++)   // skip first row: Number of edge polylines: 4
            {
                string line = data[i].Trim();
                const string prefix = "Edge polyline:";
                if (!line.StartsWith(prefix, StringComparison.Ordinal))
                    throw new FormatException("Invalid edge polyline: " + line);
                splitData = line.Substring(prefix.Length).Split(spaceSplitter,
                                                                 StringSplitOptions.RemoveEmptyEntries);
                nodeIds = new int[splitData.Length - 1];
                for (int j = 1; j < splitData.Length; j++) nodeIds[j - 1] = int.Parse(splitData[j]);
                builder.AddPolyline(int.Parse(splitData[0]), nodeIds, 0, nodeIds.Length);
            }
        }
    }
}
