// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.

using CaeMesh;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace FileInOut.Input
{
    internal static class GeometryMetadataReader
    {
        // Variables
        private static readonly string[] _entityLabels = new string[] { "Solid", "Shell", "Face", "Edge", "Vertex" };
        private static readonly string[] _entityKinds = new string[] { "solid", "shell", "face", "edge", "vertex" };


        // Methods
        public static GeometryMetadata Read(string data)
        {
            return Read(data, false);
        }
        // The text from "VIS file format" to the visualization section, which ends after the last entity
        public static GeometryMetadata ReadGeometryText(string geometryText)
        {
            return Read(geometryText, true);
        }
        // The lines are read as spans of the text, so only the property names and values are made into strings
        private static GeometryMetadata Read(string data, bool addEntityAtEnd)
        {
            if (String.IsNullOrEmpty(data)) return null;
            int version = 0;
            string coordinateSystem = null;
            string lengthUnit = null;
            GeometryMetadataEntity current = null;
            string currentLabel = null;
            List<GeometryMetadataEntity> entities = new List<GeometryMetadataEntity>();
            Dictionary<string, string> propertyNames = new Dictionary<string, string>();
            Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> propertyNameLookup =
                propertyNames.GetAlternateLookup<ReadOnlySpan<char>>();
            bool inGeometry = false;
            int lineEnd;
            ReadOnlySpan<char> text = data.AsSpan();
            for (int lineStart = 0; lineStart < text.Length; lineStart = lineEnd + 1)
            {
                lineEnd = text.Slice(lineStart).IndexOfAny('\r', '\n');
                lineEnd = lineEnd < 0 ? text.Length : lineStart + lineEnd;
                ReadOnlySpan<char> line = text.Slice(lineStart, lineEnd - lineStart).Trim();
                if (line.Length == 0) continue;
                //
                if (line.StartsWith("VIS file format:", StringComparison.Ordinal))
                {
                    ReadOnlySpan<char> value = line.Slice("VIS file format:".Length).Trim();
                    Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out version);
                }
                else if (line.StartsWith("Coordinate system:", StringComparison.Ordinal))
                    coordinateSystem = line.Slice("Coordinate system:".Length).Trim().ToString();
                else if (line.StartsWith("Length unit:", StringComparison.Ordinal))
                    lengthUnit = line.Slice("Length unit:".Length).Trim().ToString();
                else if (line.SequenceEqual("Geometry")) inGeometry = true;
                else if (line.SequenceEqual("Visualization"))
                {
                    if (current != null) entities.Add(current);
                    current = null;
                    break;
                }
                else if (inGeometry)
                {
                    string kind;
                    string label;
                    int id;
                    if (TryReadEntityHeader(line, out kind, out label, out id))
                    {
                        if (current != null) entities.Add(current);
                        current = new GeometryMetadataEntity(kind, id);
                        currentLabel = label;
                    }
                    else if (current != null && line.Length > currentLabel.Length && line[currentLabel.Length] == ' ' &&
                             line.StartsWith(currentLabel, StringComparison.Ordinal))
                    {
                        int colon = line.IndexOf(':');
                        if (colon < 0) continue;
                        ReadOnlySpan<char> nameText = line.Slice(currentLabel.Length + 1,
                                                                 colon - currentLabel.Length - 1).Trim();
                        string propertyName;
                        if (!propertyNameLookup.TryGetValue(nameText, out propertyName))
                        {
                            propertyName = nameText.ToString();
                            propertyNames.Add(propertyName, propertyName);
                        }
                        current.Properties[propertyName] = ReadProperty(line.Slice(colon + 1).Trim());
                    }
                }
            }
            if (addEntityAtEnd && current != null) entities.Add(current);
            if (version != 2 || entities.Count == 0) return null;
            //
            GeometryMetadata metadata = new GeometryMetadata(version, coordinateSystem, lengthUnit);
            foreach (GeometryMetadataEntity entity in entities) metadata.AddEntity(entity);
            return metadata;
        }
        // The values split at spaces and tabs: numbers when every one of them is a number, else texts
        private static GeometryMetadataProperty ReadProperty(ReadOnlySpan<char> valueText)
        {
            int count = 0;
            for (int i = 0; i < valueText.Length; i++)
            {
                if (valueText[i] != ' ' && valueText[i] != '\t' &&
                    (i == 0 || valueText[i - 1] == ' ' || valueText[i - 1] == '\t')) count++;
            }
            //
            int start;
            int end = 0;
            double[] numbers = new double[count];
            for (int i = 0; i < count; i++)
            {
                start = end;
                while (valueText[start] == ' ' || valueText[start] == '\t') start++;
                end = start;
                while (end < valueText.Length && valueText[end] != ' ' && valueText[end] != '\t') end++;
                if (!Double.TryParse(valueText.Slice(start, end - start), NumberStyles.Float,
                                     CultureInfo.InvariantCulture, out numbers[i]))
                {
                    string[] values = valueText.ToString().Split(new char[] { ' ', '\t' },
                                                                 StringSplitOptions.RemoveEmptyEntries);
                    return new GeometryMetadataProperty(values);
                }
            }
            return new GeometryMetadataProperty(numbers);
        }
        private static bool TryReadEntityHeader(ReadOnlySpan<char> line, out string kind, out string label, out int id)
        {
            for (int i = 0; i < _entityLabels.Length; i++)
            {
                string oneLabel = _entityLabels[i];
                if (line.Length < oneLabel.Length + 8 || !line.StartsWith(oneLabel, StringComparison.Ordinal) ||
                    !line.Slice(oneLabel.Length).StartsWith(" number:", StringComparison.Ordinal)) continue;
                ReadOnlySpan<char> value = line.Slice(oneLabel.Length + 8).Trim();
                if (Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out id))
                {
                    kind = _entityKinds[i];
                    label = oneLabel;
                    return true;
                }
            }
            kind = null;
            label = null;
            id = 0;
            return false;
        }
        public static GeometryMetadata CreatePartMetadata(GeometryMetadata source,
                                                           Dictionary<int, int> localFaceIdSourceFaceId,
                                                           Dictionary<int, int> localEdgeIdSourceEdgeId)
        {
            if (source == null) return null;
            Dictionary<int, int> sourceFaceIdLocalFaceId = InvertAndMakeOneBased(localFaceIdSourceFaceId);
            Dictionary<int, int> sourceEdgeIdLocalEdgeId = InvertAndMakeOneBased(localEdgeIdSourceEdgeId);
            GeometryMetadata part = new GeometryMetadata(source.FormatVersion, source.CoordinateSystem,
                                                         source.LengthUnit);
            // Faces and edges use the same 1-based IDs exposed by the selection and Python APIs.
            AddMappedEntities(source, part, "face", localFaceIdSourceFaceId, sourceEdgeIdLocalEdgeId,
                              "edge_ids");
            AddMappedEntities(source, part, "edge", localEdgeIdSourceEdgeId, sourceFaceIdLocalFaceId,
                              "face_ids");
            // OCC vertex IDs cannot be mapped reliably to the merged visualization nodes. Preserve their
            // provenance explicitly instead of presenting them as selectable part vertex IDs.
            foreach (GeometryMetadataEntity edge in part.GetEntities("edge"))
            {
                GeometryMetadataProperty vertexIds;
                if (edge.Properties.TryGetValue("vertex_ids", out vertexIds))
                {
                    edge.Properties.Remove("vertex_ids");
                    edge.Properties["source_vertex_ids"] = vertexIds;
                }
            }
            // Shells and solids are retained when they contain at least one face of this part.
            Dictionary<int, int> sourceShellIdLocalShellId =
                AddContainers(source, part, "shell", sourceFaceIdLocalFaceId, null);
            AddContainers(source, part, "solid", sourceFaceIdLocalFaceId, sourceShellIdLocalShellId);
            return part.IsEmpty ? null : part;
        }
        public static void ApplyCanonicalMeasurements(BasePart part)
        {
            GeometryMetadata metadata = part?.GeometryMetadata;
            VisualizationData visualization = part?.Visualization;
            if (metadata == null || visualization == null) return;
            //
            GeometryMetadataEntity[] faces = metadata.GetEntities("face");
            GeometryMetadataEntity[] edges = metadata.GetEntities("edge");
            if (visualization.FaceAreas != null)
            {
                foreach (GeometryMetadataEntity face in faces)
                {
                    double[] values;
                    int index = face.Id - 1;
                    if (index >= 0 && index < visualization.FaceAreas.Length &&
                        face.TryGetCanonicalNumbers("area", out values) && values.Length == 1)
                        visualization.FaceAreas[index] = values[0];
                }
            }
            if (visualization.EdgeLengths != null)
            {
                foreach (GeometryMetadataEntity edge in edges)
                {
                    double[] values;
                    int index = edge.Id - 1;
                    if (index >= 0 && index < visualization.EdgeLengths.Length &&
                        edge.TryGetCanonicalNumbers("length", out values) && values.Length == 1)
                        visualization.EdgeLengths[index] = values[0];
                }
            }
            ApplyBoundingBox(part, faces.Length > 0 ? faces : edges);
            //
            GeometryMetadataEntity[] solids = metadata.GetEntities("solid");
            if (solids.Length > 0) ApplySolidMassProperties(part, solids);
            else ApplyShellMassProperties(part, metadata.GetEntities("shell"));
        }
        /// <summary>
        /// The color of the part from the colors its solids, shells or faces were given in the CAD file, taken from
        /// the first of these levels that has any. Where they differ, the color covering the largest volume or area
        /// wins. The components are between 0 and 1, an optional fourth one is the opacity.
        /// </summary>
        public static System.Drawing.Color? GetCADColor(GeometryMetadata metadata)
        {
            if (metadata == null) return null;
            //
            System.Drawing.Color? color = GetDominantColor(metadata.GetEntities("solid"), "volume");
            if (color == null) color = GetDominantColor(metadata.GetEntities("shell"), "area");
            if (color == null) color = GetDominantColor(metadata.GetEntities("face"), "area");
            return color;
        }
        private static System.Drawing.Color? GetDominantColor(GeometryMetadataEntity[] entities, string sizeName)
        {
            Dictionary<int, double> argbSize = new Dictionary<int, double>();
            foreach (GeometryMetadataEntity entity in entities)
            {
                System.Drawing.Color color;
                if (!TryGetColor(entity, out color)) continue;
                //
                double[] values;
                double size = 1;
                if (entity.TryGetCanonicalNumbers(sizeName, out values) && values.Length == 1 && values[0] > 0)
                    size = values[0];
                //
                double sum;
                argbSize.TryGetValue(color.ToArgb(), out sum);
                argbSize[color.ToArgb()] = sum + size;
            }
            if (argbSize.Count == 0) return null;
            return System.Drawing.Color.FromArgb(argbSize.OrderByDescending(entry => entry.Value).First().Key);
        }
        private static bool TryGetColor(GeometryMetadataEntity entity, out System.Drawing.Color color)
        {
            color = System.Drawing.Color.Empty;
            double[] values;
            if (!entity.TryGetNumbers("color", out values) || (values.Length != 3 && values.Length != 4) ||
                values.Any(value => Double.IsNaN(value) || value < 0 || value > 1)) return false;
            //
            int alpha = values.Length == 4 ? ToColorComponent(values[3]) : 255;
            color = System.Drawing.Color.FromArgb(alpha, ToColorComponent(values[0]), ToColorComponent(values[1]),
                                                  ToColorComponent(values[2]));
            return true;
        }
        private static int ToColorComponent(double value)
        {
            return (int)Math.Round(255 * value, MidpointRounding.AwayFromZero);
        }
        private static bool TryParseNumbers(string[] values, out double[] numbers)
        {
            numbers = new double[values.Length];
            for (int i = 0; i < values.Length; i++)
            {
                if (!Double.TryParse(values[i], NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
                {
                    numbers = null;
                    return false;
                }
            }
            return true;
        }
        private static void ApplyBoundingBox(BasePart part, GeometryMetadataEntity[] entities)
        {
            double[] bounds = null;
            foreach (GeometryMetadataEntity entity in entities)
            {
                double[] oneBounds;
                if (!entity.TryGetNumbers("bounding_box", out oneBounds) || oneBounds.Length != 6 ||
                    oneBounds.Any(value => Double.IsNaN(value) || Double.IsInfinity(value)) ||
                    oneBounds[0] > oneBounds[1] || oneBounds[2] > oneBounds[3] ||
                    oneBounds[4] > oneBounds[5]) continue;
                if (bounds == null) bounds = oneBounds.ToArray();
                else
                {
                    bounds[0] = Math.Min(bounds[0], oneBounds[0]);
                    bounds[1] = Math.Max(bounds[1], oneBounds[1]);
                    bounds[2] = Math.Min(bounds[2], oneBounds[2]);
                    bounds[3] = Math.Max(bounds[3], oneBounds[3]);
                    bounds[4] = Math.Min(bounds[4], oneBounds[4]);
                    bounds[5] = Math.Max(bounds[5], oneBounds[5]);
                }
            }
            if (bounds != null) part.BoundingBox = new BoundingBox(bounds);
        }
        private static Dictionary<int, int> InvertAndMakeOneBased(Dictionary<int, int> localIdSourceId)
        {
            Dictionary<int, int> sourceIdLocalId = new Dictionary<int, int>();
            if (localIdSourceId == null) return sourceIdLocalId;
            foreach (var entry in localIdSourceId) sourceIdLocalId[entry.Value] = entry.Key + 1;
            return sourceIdLocalId;
        }
        private static void AddMappedEntities(GeometryMetadata source, GeometryMetadata part, string kind,
                                              Dictionary<int, int> localIdSourceId,
                                              Dictionary<int, int> linkedSourceIdLocalId,
                                              string linkedPropertyName)
        {
            if (localIdSourceId == null) return;
            foreach (var entry in localIdSourceId.OrderBy(item => item.Key))
            {
                GeometryMetadataEntity sourceEntity = source.GetEntity(kind, entry.Value);
                if (sourceEntity == null) continue;
                GeometryMetadataEntity localEntity = CopyWithId(sourceEntity, entry.Key + 1);
                localEntity.Properties["source_id"] =
                    new GeometryMetadataProperty(new double[] { sourceEntity.Id });
                RemapIds(localEntity, linkedPropertyName, linkedSourceIdLocalId);
                part.AddEntity(localEntity);
            }
        }
        private static Dictionary<int, int> AddContainers(GeometryMetadata source, GeometryMetadata part,
                                                           string kind,
                                                           Dictionary<int, int> sourceFaceIdLocalFaceId,
                                                           Dictionary<int, int> sourceShellIdLocalShellId)
        {
            Dictionary<int, int> sourceIdLocalId = new Dictionary<int, int>();
            foreach (GeometryMetadataEntity sourceEntity in source.GetEntities(kind))
            {
                double[] faceIds;
                if (!sourceEntity.TryGetNumbers("face_ids", out faceIds) ||
                    !faceIds.Any(id => sourceFaceIdLocalFaceId.ContainsKey((int)id))) continue;
                int localId = sourceIdLocalId.Count + 1;
                sourceIdLocalId.Add(sourceEntity.Id, localId);
                GeometryMetadataEntity localEntity = CopyWithId(sourceEntity, localId);
                localEntity.Properties["source_id"] =
                    new GeometryMetadataProperty(new double[] { sourceEntity.Id });
                RemapIds(localEntity, "face_ids", sourceFaceIdLocalFaceId);
                if (sourceShellIdLocalShellId != null)
                    RemapIds(localEntity, "shell_ids", sourceShellIdLocalShellId);
                part.AddEntity(localEntity);
            }
            return sourceIdLocalId;
        }
        private static GeometryMetadataEntity CopyWithId(GeometryMetadataEntity source, int id)
        {
            GeometryMetadataEntity copy = new GeometryMetadataEntity(source.Kind, id);
            foreach (var entry in source.Properties) copy.Properties.Add(entry.Key, entry.Value.DeepCopy());
            return copy;
        }
        private static void RemapIds(GeometryMetadataEntity entity, string propertyName,
                                     Dictionary<int, int> sourceIdLocalId)
        {
            double[] sourceIds;
            if (sourceIdLocalId == null || !entity.TryGetNumbers(propertyName, out sourceIds)) return;
            double[] localIds = sourceIds.Where(id => sourceIdLocalId.ContainsKey((int)id))
                                         .Select(id => (double)sourceIdLocalId[(int)id]).ToArray();
            entity.Properties[propertyName] = new GeometryMetadataProperty(localIds);
        }
        private static void ApplySolidMassProperties(BasePart part, GeometryMetadataEntity[] solids)
        {
            List<PartMassProperties> bodies = new List<PartMassProperties>();
            foreach (GeometryMetadataEntity solid in solids)
            {
                double[] oneVolume;
                double[] center;
                double[] inertia;
                if (!solid.TryGetCanonicalNumbers("volume", out oneVolume) || oneVolume.Length != 1 ||
                    !solid.TryGetCanonicalNumbers("center_of_mass", out center) || center.Length != 3) continue;
                PartMassProperties body = new PartMassProperties(false);
                body.Volume = oneVolume[0];
                body.CenterOfMass = center;
                double[] oneArea;
                if (solid.TryGetCanonicalNumbers("surface_area", out oneArea) && oneArea.Length == 1) body.Area = oneArea[0];
                if (solid.TryGetCanonicalNumbers("inertia_at_center_of_mass", out inertia) && inertia.Length == 9)
                {
                    body.InertiaMatrixCG = new double[3][];
                    for (int row = 0; row < 3; row++) body.InertiaMatrixCG[row] = inertia.Skip(3 * row).Take(3).ToArray();
                }
                bodies.Add(body);
            }
            PartMassProperties properties = PartMassProperties.Combine(bodies);
            if (properties.Volume <= 0) return;
            //
            part.MassProperties = properties;
        }
        private static void ApplyShellMassProperties(BasePart part, GeometryMetadataEntity[] shells)
        {
            double area = 0;
            double[] firstMoment = new double[3];
            foreach (GeometryMetadataEntity shell in shells)
            {
                double[] oneArea;
                double[] centroid;
                if (!shell.TryGetCanonicalNumbers("area", out oneArea) || oneArea.Length != 1 ||
                    !shell.TryGetCanonicalNumbers("centroid", out centroid) || centroid.Length != 3) continue;
                area += oneArea[0];
                for (int i = 0; i < 3; i++) firstMoment[i] += oneArea[0] * centroid[i];
            }
            if (area <= 0) return;
            //
            PartMassProperties properties = part.MassProperties;
            properties.Area = area;
            properties.CenterOfMass = firstMoment.Select(value => value / area).ToArray();
            part.MassProperties = properties;
        }
    }
}
