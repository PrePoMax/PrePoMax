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
using CaeMesh;

namespace FileInOut.Input
{
    // The mesh of a visualization before its parts are given their geometry metadata, kept so that the visualization
    // of another placement of the same shape - the same face blocks, triangles and polylines, the same face and edge
    // types and orientations, and nodes placed by a rigid motion - is copied from it instead of being built again.
    // It is only read, so the copies may be made on several threads at once
    public class VisMeshTemplate
    {
        // Variables                                                                                                                
        private readonly FeMesh _mesh;
        private readonly Dictionary<string, Dictionary<int, int>> _partLocalFaceIdSourceFaceId;
        private readonly Dictionary<string, Dictionary<int, int>> _partLocalEdgeIdSourceEdgeId;
        private readonly string _metadataSignature;
        private readonly double[] _nodeCoordinates;
        private readonly double _tolerance;


        // Constructor                                                                                                              
        internal VisMeshTemplate(FeMesh mesh, Dictionary<string, Dictionary<int, int>> partLocalFaceIdSourceFaceId,
                                 Dictionary<string, Dictionary<int, int>> partLocalEdgeIdSourceEdgeId,
                                 string metadataSignature, double[] nodeCoordinates, double tolerance)
        {
            _mesh = mesh;
            _partLocalFaceIdSourceFaceId = partLocalFaceIdSourceFaceId;
            _partLocalEdgeIdSourceEdgeId = partLocalEdgeIdSourceEdgeId;
            _metadataSignature = metadataSignature;
            _nodeCoordinates = nodeCoordinates;
            _tolerance = tolerance;
        }


        // Methods                                                                                                                  
        // The mesh of the placement whose metadata and nodes are given, or null when it is no placement of this one
        internal FeMesh CreateMesh(GeometryMetadata geometryMetadata, string metadataSignature, double[] nodeCoordinates)
        {
            if (metadataSignature == null || metadataSignature != _metadataSignature ||
                nodeCoordinates.Length != _nodeCoordinates.Length || !IsRigidlyPlaced(nodeCoordinates)) return null;
            //
            FeMesh mesh = _mesh.CopyWithNodeCoordinates(nodeCoordinates);
            if (mesh == null) return null;
            //
            VisMeshBuilder.ApplyGeometryMetadata(mesh, geometryMetadata, _partLocalFaceIdSourceFaceId,
                                                 _partLocalEdgeIdSourceEdgeId);
            return mesh;
        }
        // The motion is found from three nodes far apart, which give the same frame in both placements, and every
        // node must lie where it moves this one's node to
        private bool IsRigidlyPlaced(double[] nodeCoordinates)
        {
            int numOfNodes = _nodeCoordinates.Length / 3;
            if (numOfNodes < 4) return false;
            int first = 1;
            int second = -1;
            int third = -1;
            double max = 0;
            double distance;
            for (int i = 2; i < numOfNodes; i++)
            {
                distance = SquaredDistance(_nodeCoordinates, first, i);
                if (distance > max)
                {
                    max = distance;
                    second = i;
                }
            }
            if (second < 0) return false;
            double[] axis = Difference(_nodeCoordinates, first, second);
            if (!Normalize(axis)) return false;
            max = 0;
            double x;
            double y;
            double z;
            double cx;
            double cy;
            double cz;
            for (int i = 1; i < numOfNodes; i++)
            {
                x = _nodeCoordinates[3 * i] - _nodeCoordinates[3 * first];
                y = _nodeCoordinates[3 * i + 1] - _nodeCoordinates[3 * first + 1];
                z = _nodeCoordinates[3 * i + 2] - _nodeCoordinates[3 * first + 2];
                cx = axis[1] * z - axis[2] * y;
                cy = axis[2] * x - axis[0] * z;
                cz = axis[0] * y - axis[1] * x;
                distance = cx * cx + cy * cy + cz * cz;
                if (distance > max)
                {
                    max = distance;
                    third = i;
                }
            }
            if (third < 0 || Math.Sqrt(max) <= 1E-6 * Math.Sqrt(SquaredDistance(_nodeCoordinates, first, second)))
                return false;
            //
            double[][] frame = GetFrame(_nodeCoordinates, first, second, third);
            double[][] placedFrame = GetFrame(nodeCoordinates, first, second, third);
            if (frame == null || placedFrame == null) return false;
            double[,] rotation = new double[3, 3];
            for (int i = 0; i < 3; i++)
            {
                for (int j = 0; j < 3; j++)
                {
                    rotation[i, j] = placedFrame[0][i] * frame[0][j] + placedFrame[1][i] * frame[1][j] +
                                     placedFrame[2][i] * frame[2][j];
                }
            }
            double[] origin = new double[] { _nodeCoordinates[3 * first], _nodeCoordinates[3 * first + 1],
                                             _nodeCoordinates[3 * first + 2] };
            double[] placedOrigin = new double[] { nodeCoordinates[3 * first], nodeCoordinates[3 * first + 1],
                                                   nodeCoordinates[3 * first + 2] };
            double squaredTolerance = _tolerance * _tolerance;
            double dx;
            double dy;
            double dz;
            for (int i = 1; i < numOfNodes; i++)
            {
                x = _nodeCoordinates[3 * i] - origin[0];
                y = _nodeCoordinates[3 * i + 1] - origin[1];
                z = _nodeCoordinates[3 * i + 2] - origin[2];
                dx = rotation[0, 0] * x + rotation[0, 1] * y + rotation[0, 2] * z + placedOrigin[0] - nodeCoordinates[3 * i];
                dy = rotation[1, 0] * x + rotation[1, 1] * y + rotation[1, 2] * z + placedOrigin[1] - nodeCoordinates[3 * i + 1];
                dz = rotation[2, 0] * x + rotation[2, 1] * y + rotation[2, 2] * z + placedOrigin[2] - nodeCoordinates[3 * i + 2];
                if (dx * dx + dy * dy + dz * dz > squaredTolerance) return false;
            }
            return true;
        }
        private static double[][] GetFrame(double[] coordinates, int first, int second, int third)
        {
            double[] e1 = Difference(coordinates, first, second);
            double[] e2 = Difference(coordinates, first, third);
            if (!Normalize(e1)) return null;
            double dot = e1[0] * e2[0] + e1[1] * e2[1] + e1[2] * e2[2];
            for (int i = 0; i < 3; i++) e2[i] -= dot * e1[i];
            if (!Normalize(e2)) return null;
            return new double[][] { e1, e2, Cross(e1, e2) };
        }
        private static double[] Difference(double[] coordinates, int from, int to)
        {
            return new double[] { coordinates[3 * to] - coordinates[3 * from],
                                  coordinates[3 * to + 1] - coordinates[3 * from + 1],
                                  coordinates[3 * to + 2] - coordinates[3 * from + 2] };
        }
        private static double SquaredDistance(double[] coordinates, int from, int to)
        {
            double dx = coordinates[3 * to] - coordinates[3 * from];
            double dy = coordinates[3 * to + 1] - coordinates[3 * from + 1];
            double dz = coordinates[3 * to + 2] - coordinates[3 * from + 2];
            return dx * dx + dy * dy + dz * dz;
        }
        private static double SquaredLength(double[] vector)
        {
            return vector[0] * vector[0] + vector[1] * vector[1] + vector[2] * vector[2];
        }
        private static double[] Cross(double[] a, double[] b)
        {
            return new double[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        }
        private static bool Normalize(double[] vector)
        {
            double length = Math.Sqrt(SquaredLength(vector));
            if (length == 0 || double.IsNaN(length) || double.IsInfinity(length)) return false;
            for (int i = 0; i < 3; i++) vector[i] /= length;
            return true;
        }
    }
}
