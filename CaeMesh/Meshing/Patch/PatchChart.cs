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
using CaeGlobals;

namespace CaeMesh
{
    /// <summary>
    /// A flat chart of a curved face: its triangulation laid in the plane by the least squares conformal map, which keeps
    /// the angles of the triangles as far as the surface lets it, two of its boundary vertices pinned, and scaled to the
    /// area of the face. A chart is kept only when the triangulation is a disc with holes, no triangle turns over in it,
    /// its triangles keep their shape within MaxAngleDistortion and their sizes within MaxScaleRatio. A point of the
    /// triangulation goes to the chart and back by its barycentric coordinates in the triangle it lies in.
    /// </summary>
    public class PatchChart
    {
        // Variables
        public const double MaxAngleDistortion = 1.5;
        public const double MaxScaleRatio = 2.0;
        public const int MaxNumOfTriangles = 40000;
        private const double DegenerateAreaShare = 1E-8;
        private const double SolverTolerance = 1E-11;
        // A corner about ten degrees from square in the tangent plane.
        private const double SurfaceCornerTarget = 0.985;
        private const double StretchedEdgeRatio = 2;
        private const double RelaxedCornerTarget = 0.97;
        private readonly double[][] _xyz;
        private readonly double[][] _uv;
        private readonly int[][] _triangles;
        private readonly Dictionary<Tuple<double, double, double>, int> _vertexIdsByXyz;
        private double _angleDistortion;
        private double _scaleRatio;
        private double[] _gridMin;
        private double _gridCellSize;
        private int _gridNumOfColumns;
        private int _gridNumOfRows;
        private List<int>[] _gridTriangles;
        private double[][] _vertexNormals;


        // Properties
        public double AngleDistortion { get { return _angleDistortion; } }
        public double ScaleRatio { get { return _scaleRatio; } }


        // Constructors
        private PatchChart(double[][] xyz, double[][] uv, int[][] triangles)
        {
            _xyz = xyz;
            _uv = uv;
            _triangles = triangles;
            _vertexIdsByXyz = new Dictionary<Tuple<double, double, double>, int>();
            for (int i = 0; i < xyz.Length; i++) _vertexIdsByXyz[GetKey(xyz[i])] = i;
        }


        // Methods
        /// <summary>
        /// The loops of a curved face in the chart of its triangulation, as PatchFaceDetector.GetPlaneLoops gives those
        /// of a plane face; the frame is that of the plane of the loops, which the chart does not use. Null when the
        /// face has a seam, an edge it meets from both sides, or no chart.
        /// </summary>
        public static double[][][][] GetChartLoops(FeMesh mesh, VisualizationData vis, int faceId,
                                                   Dictionary<int, int[]> edgeIdVertexIds, out int[][] loopsEdgeIds,
                                                   out int[][] loopsVertexIds, out double[][] frame, out bool mirrored,
                                                   out PatchChart chart)
        {
            loopsEdgeIds = null;
            loopsVertexIds = null;
            frame = null;
            mirrored = false;
            chart = null;
            List<int[]> edgeIdLoops;
            List<int[]> vertexIdLoops;
            if (!SubmapFaceDetector.GetBoundaryLoops(vis, TransfiniteFaceDetector.GetBoundaryEdgeIds(vis, faceId),
                                                     edgeIdVertexIds, out edgeIdLoops, out vertexIdLoops)) return null;
            int numOfLoops = edgeIdLoops.Count;
            if (numOfLoops == 0 || !PatchPartition.CanChart(edgeIdLoops.Sum(loop => loop.Length), numOfLoops)) return null;
            int[] loopEdgeIds = edgeIdLoops.SelectMany(loop => loop).ToArray();
            if (loopEdgeIds.Distinct().Count() != loopEdgeIds.Length) return null;
            List<double[]>[][] polylines = new List<double[]>[numOfLoops][];
            for (int l = 0; l < numOfLoops; l++)
            {
                polylines[l] = new List<double[]>[edgeIdLoops[l].Length];
                for (int k = 0; k < polylines[l].Length; k++)
                {
                    polylines[l][k] = TransfiniteFaceDetector.GetEdgePoints(mesh, vis, edgeIdLoops[l][k],
                                                                            vertexIdLoops[l][k]);
                    if (polylines[l][k] == null || polylines[l][k].Count < 2) return null;
                }
            }
            // The triangles of the face on the nodes of the mesh
            Dictionary<int, int> nodeIndices = new Dictionary<int, int>();
            List<double[]> points = new List<double[]>();
            List<int[]> triangles = new List<int[]>();
            foreach (var cellId in vis.CellIdsByFace[faceId])
            {
                int[] cell = vis.Cells[cellId];
                int numOfCorners = cell.Length == 4 || cell.Length == 8 ? 4 : 3;
                if (cell.Length < 3) return null;
                int[] corners = new int[numOfCorners];
                for (int c = 0; c < numOfCorners; c++)
                {
                    if (!nodeIndices.TryGetValue(cell[c], out corners[c]))
                    {
                        corners[c] = points.Count;
                        nodeIndices.Add(cell[c], corners[c]);
                        points.Add(mesh.Nodes[cell[c]].Coor);
                    }
                }
                triangles.Add(new int[] { corners[0], corners[1], corners[2] });
                if (numOfCorners == 4) triangles.Add(new int[] { corners[0], corners[2], corners[3] });
            }
            string reason;
            PatchChart faceChart = Create(points.ToArray(), triangles.ToArray(), out reason);
            if (faceChart == null) return null;
            frame = SubmapFaceDetector.GetPlaneFrame(polylines.SelectMany(loop => loop)
                                                               .SelectMany(polyline => polyline).ToList());
            if (frame == null) return null;
            double[][][][] chartLoops = polylines.Select(loop => loop.Select(polyline =>
                polyline.Select(faceChart.ToPlane).ToArray()).ToArray()).ToArray();
            double[][][][] orderedLoops = PatchFaceDetector.OrderLoops(chartLoops, edgeIdLoops, vertexIdLoops,
                                                                       out loopsEdgeIds, out loopsVertexIds,
                                                                       out mirrored);
            List<List<double[]>> pointLoops = orderedLoops.Select(loop => loop.SelectMany(polyline =>
                polyline.Take(polyline.Length - 1)).ToList()).ToList();
            if (!AreLoopsValid(pointLoops, out reason)) return null;
            chart = faceChart;
            return orderedLoops;
        }
        /// <summary>
        /// The chart of the triangulation, or null with the reason when it is no disc with holes or flattens too
        /// unevenly.
        /// </summary>
        public static PatchChart Create(double[][] points, int[][] triangles, out string reason)
        {
            return Create(points, triangles, DegenerateAreaShare, out reason);
        }
        private static PatchChart Create(double[][] points, int[][] triangles, double threshold, out string reason)
        {
            reason = null;
            if (triangles.Length == 0)
            {
                reason = "the face has no triangles";
                return null;
            }
            if (triangles.Length > MaxNumOfTriangles)
            {
                reason = "the face has more than " + MaxNumOfTriangles + " triangles";
                return null;
            }
            // Only the vertices of the triangles, renumbered
            Dictionary<int, int> newIds = new Dictionary<int, int>();
            List<double[]> xyzList = new List<double[]>();
            int[][] tris = new int[triangles.Length][];
            for (int t = 0; t < triangles.Length; t++)
            {
                tris[t] = new int[3];
                for (int c = 0; c < 3; c++)
                {
                    int newId;
                    if (!newIds.TryGetValue(triangles[t][c], out newId))
                    {
                        newId = xyzList.Count;
                        newIds.Add(triangles[t][c], newId);
                        xyzList.Add(points[triangles[t][c]]);
                    }
                    tris[t][c] = newId;
                }
            }
            double[][] xyz = xyzList.ToArray();
            int numOfVertices = xyz.Length;
            // A disc with holes: every edge in one or two triangles, which run along it in opposite ways, and as many
            // boundary cycles as the Euler characteristic leaves
            Dictionary<long, int> edgeUses = new Dictionary<long, int>();
            Dictionary<int, int> boundaryNext = new Dictionary<int, int>();
            foreach (var tri in tris)
            {
                for (int c = 0; c < 3; c++)
                {
                    int a = tri[c];
                    int b = tri[(c + 1) % 3];
                    if (a == b)
                    {
                        reason = "the triangulation of the face has a collapsed triangle";
                        return null;
                    }
                    long key = (long)a * numOfVertices + b;
                    if (edgeUses.ContainsKey(key))
                    {
                        reason = "the triangles of the face do not turn alike";
                        return null;
                    }
                    edgeUses.Add(key, 1);
                }
            }
            int numOfEdges = 0;
            foreach (var key in edgeUses.Keys)
            {
                int a = (int)(key / numOfVertices);
                int b = (int)(key % numOfVertices);
                long reverse = (long)b * numOfVertices + a;
                if (!edgeUses.ContainsKey(reverse))
                {
                    numOfEdges += 2;
                    if (boundaryNext.ContainsKey(a))
                    {
                        reason = "the boundary of the face touches itself";
                        return null;
                    }
                    boundaryNext.Add(a, b);
                }
                else numOfEdges += 1;
            }
            numOfEdges /= 2;
            List<int[]> cycles = new List<int[]>();
            HashSet<int> visited = new HashSet<int>();
            foreach (var start in boundaryNext.Keys)
            {
                if (visited.Contains(start)) continue;
                List<int> cycle = new List<int>();
                int current = start;
                while (visited.Add(current))
                {
                    cycle.Add(current);
                    if (!boundaryNext.TryGetValue(current, out current))
                    {
                        reason = "the boundary of the face is not closed";
                        return null;
                    }
                }
                if (current != start)
                {
                    reason = "the boundary of the face is not closed";
                    return null;
                }
                cycles.Add(cycle.ToArray());
            }
            if (cycles.Count == 0 || numOfVertices - numOfEdges + tris.Length != 2 - cycles.Count)
            {
                reason = "the face is no disc with holes";
                return null;
            }
            // The local frames of the triangles and their areas
            int numOfTriangles = tris.Length;
            double[][] gradients = new double[numOfTriangles][];
            double[] areas = new double[numOfTriangles];
            double[][][] localPoints = new double[numOfTriangles][][];
            double totalArea = 0;
            for (int t = 0; t < numOfTriangles; t++)
            {
                localPoints[t] = GetLocalPoints(xyz[tris[t][0]], xyz[tris[t][1]], xyz[tris[t][2]]);
                areas[t] = 0.5 * GetCross(localPoints[t]);
                totalArea += areas[t];
            }
            if (!(totalArea > 0))
            {
                reason = "the face has no area";
                return null;
            }
            bool[] solid = new bool[numOfTriangles];
            for (int t = 0; t < numOfTriangles; t++)
            {
                solid[t] = areas[t] > threshold * totalArea;
                if (!solid[t]) continue;
                double[][] p = localPoints[t];
                double d = 2 * areas[t];
                gradients[t] = new double[6];
                for (int k = 0; k < 3; k++)
                {
                    double[] p1 = p[(k + 1) % 3];
                    double[] p2 = p[(k + 2) % 3];
                    gradients[t][2 * k] = (p1[1] - p2[1]) / d;
                    gradients[t][2 * k + 1] = (p2[0] - p1[0]) / d;
                }
            }
            // The pins: two boundary vertices far apart in space
            int[] boundary = cycles.SelectMany(cycle => cycle).ToArray();
            int pinA = boundary.OrderByDescending(i => GetDistance(xyz[i], xyz[boundary[0]])).First();
            int pinB = boundary.OrderByDescending(i => GetDistance(xyz[i], xyz[pinA])).First();
            double pinDistance = GetDistance(xyz[pinA], xyz[pinB]);
            if (pinA == pinB || !(pinDistance > 0))
            {
                reason = "the boundary of the face has no length";
                return null;
            }
            // A start in the plane of the points, turned and scaled onto the pins
            double[][] uv = GetStart(xyz, pinA, pinB, pinDistance);
            // The least squares conformal map: per triangle the Cauchy-Riemann residuals u_x - v_y and u_y + v_x, the
            // square root of its area as weight; the unknowns are u of every vertex, then v
            int numOfUnknowns = 2 * numOfVertices;
            bool[] pinned = new bool[numOfUnknowns];
            pinned[pinA] = pinned[pinA + numOfVertices] = true;
            pinned[pinB] = pinned[pinB + numOfVertices] = true;
            double[] x = new double[numOfUnknowns];
            for (int i = 0; i < numOfVertices; i++)
            {
                x[i] = uv[i][0];
                x[i + numOfVertices] = uv[i][1];
            }
            Dictionary<int, double>[] rows = new Dictionary<int, double>[numOfUnknowns];
            for (int i = 0; i < numOfUnknowns; i++) rows[i] = new Dictionary<int, double>();
            double[] rhs = new double[numOfUnknowns];
            int[] indices = new int[6];
            double[] coefficients = new double[6];
            for (int t = 0; t < numOfTriangles; t++)
            {
                if (!solid[t]) continue;
                double w = Math.Sqrt(areas[t]);
                // Give restored triangles enough weight to keep their two trim vertices separated.
                if (areas[t] <= DegenerateAreaShare * totalArea) w *= 4;
                for (int residual = 0; residual < 2; residual++)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        double gx = gradients[t][2 * k];
                        double gy = gradients[t][2 * k + 1];
                        indices[k] = tris[t][k];
                        indices[k + 3] = tris[t][k] + numOfVertices;
                        coefficients[k] = w * (residual == 0 ? gx : gy);
                        coefficients[k + 3] = w * (residual == 0 ? -gy : gx);
                    }
                    double pinnedValue = 0;
                    for (int j = 0; j < 6; j++)
                    {
                        if (pinned[indices[j]]) pinnedValue += coefficients[j] * x[indices[j]];
                    }
                    for (int i = 0; i < 6; i++)
                    {
                        if (pinned[indices[i]]) continue;
                        rhs[indices[i]] -= coefficients[i] * pinnedValue;
                        Dictionary<int, double> row = rows[indices[i]];
                        for (int j = 0; j < 6; j++)
                        {
                            if (pinned[indices[j]]) continue;
                            double value;
                            row.TryGetValue(indices[j], out value);
                            row[indices[j]] = value + coefficients[i] * coefficients[j];
                        }
                    }
                }
            }
            for (int i = 0; i < numOfUnknowns; i++)
            {
                if (pinned[i]) rows[i][i] = 1;
                else if (rows[i].Count == 0) rows[i][i] = 1;
            }
            if (!SolveConjugateGradients(rows, rhs, pinned, x))
            {
                reason = "the conformal map of the face did not converge";
                return null;
            }
            for (int i = 0; i < numOfVertices; i++) uv[i] = new double[] { x[i], x[i + numOfVertices] };
            // Scaled to the area of the face
            double chartArea = 0;
            for (int t = 0; t < numOfTriangles; t++)
                chartArea += 0.5 * GetCross(new double[][] { uv[tris[t][0]], uv[tris[t][1]], uv[tris[t][2]] });
            if (!(chartArea > 0))
            {
                reason = "the chart of the face turns over";
                return null;
            }
            double scale = Math.Sqrt(totalArea / chartArea);
            for (int i = 0; i < numOfVertices; i++) uv[i] = new double[] { scale * uv[i][0], scale * uv[i][1] };
            // The distortion of the shapes and the sizes of the triangles
            double maxAngleDistortion = 1;
            double minScale = double.MaxValue;
            double maxScale = 0;
            for (int t = 0; t < numOfTriangles; t++)
            {
                if (!solid[t]) continue;
                double[][] chartPoints = new double[][] { uv[tris[t][0]], uv[tris[t][1]], uv[tris[t][2]] };
                if (!(GetCross(chartPoints) > 0))
                {
                    reason = "a triangle of the face turns over in its chart";
                    return null;
                }
                double sigmaMax;
                double sigmaMin;
                GetSingularValues(localPoints[t], chartPoints, out sigmaMax, out sigmaMin);
                if (!(sigmaMin > 0))
                {
                    reason = "a triangle of the face collapses in its chart";
                    return null;
                }
                maxAngleDistortion = Math.Max(maxAngleDistortion, sigmaMax / sigmaMin);
                double triangleScale = Math.Sqrt(sigmaMax * sigmaMin);
                minScale = Math.Min(minScale, triangleScale);
                maxScale = Math.Max(maxScale, triangleScale);
            }
            PatchChart chart = new PatchChart(xyz, uv, tris);
            chart._angleDistortion = maxAngleDistortion;
            chart._scaleRatio = maxScale / minScale;
            if (!(chart._angleDistortion <= MaxAngleDistortion))
            {
                reason = "its chart changes the shape of a triangle by " + chart._angleDistortion.ToString("0.###") +
                         ", above " + MaxAngleDistortion;
                return null;
            }
            if (!(chart._scaleRatio <= MaxScaleRatio))
            {
                reason = "its chart changes the sizes of the triangles by up to " + chart._scaleRatio.ToString("0.###") +
                         ", above " + MaxScaleRatio;
                return null;
            }
            chart.BuildGrid();
            return chart;
        }
        /// <summary>
        /// The chart of the surface from the triangles and quads gmsh meshed on it, turned so that the loops of the face
        /// run with it on their left: the outer loop counterclockwise, the holes clockwise.
        /// </summary>
        public static PatchChart FromGmshSurface(PatchFace face, out string reason)
        {
            return FromGmshSurface(face, false, out reason);
        }
        private static PatchChart FromGmshSurface(PatchFace face, bool includeSlivers, out string reason)
        {
            reason = null;
            int surfaceId = face.FaceId;
            IntPtr[] nodeTags;
            double[] coor;
            GmshCommon.Gmsh.Model.Mesh.GetNodes(out nodeTags, out coor, 2, surfaceId, true, false);
            Dictionary<IntPtr, int> tagIndex = new Dictionary<IntPtr, int>();
            double[][] points = new double[nodeTags.Length][];
            for (int i = 0; i < nodeTags.Length; i++)
            {
                tagIndex[nodeTags[i]] = i;
                points[i] = new double[] { coor[3 * i], coor[3 * i + 1], coor[3 * i + 2] };
            }
            int[] elementTypes;
            IntPtr[][] elementTags;
            IntPtr[][] elementNodeTags;
            GmshCommon.Gmsh.Model.Mesh.GetElements(out elementTypes, out elementTags, out elementNodeTags, 2, surfaceId);
            List<int[]> triangles = new List<int[]>();
            for (int t = 0; t < elementTypes.Length; t++)
            {
                int numOfNodes;
                int numOfCorners;
                if (!GetElementSize(elementTypes[t], out numOfNodes, out numOfCorners))
                {
                    reason = "gmsh meshed it with elements of the type " + elementTypes[t];
                    return null;
                }
                IntPtr[] tags = elementNodeTags[t];
                for (int e = 0; e < tags.Length / numOfNodes; e++)
                {
                    int[] corners = new int[numOfCorners];
                    for (int c = 0; c < numOfCorners; c++)
                    {
                        if (!tagIndex.TryGetValue(tags[e * numOfNodes + c], out corners[c]))
                        {
                            reason = "a node of its mesh is not among its nodes";
                            return null;
                        }
                    }
                    triangles.Add(new int[] { corners[0], corners[1], corners[2] });
                    if (numOfCorners == 4) triangles.Add(new int[] { corners[0], corners[2], corners[3] });
                }
            }
            string chartReason;
            double threshold = includeSlivers ? 1E-12 : DegenerateAreaShare;
            PatchChart chart = Create(points, triangles.ToArray(), threshold, out chartReason);
            if (chart == null)
            {
                reason = "its chart failed: " + chartReason;
                return null;
            }
            // The loops of more than one edge vote for the way the chart turns, by their areas
            double vote = 0;
            List<List<double[]>> loops = new List<List<double[]>>();
            for (int l = 0; l < face.LoopEdgeIds.Length; l++)
            {
                int[] edgeIds = face.LoopEdgeIds[l];
                int[] vertexIds = face.LoopVertexIds[l];
                int n = edgeIds.Length;
                List<double[]> loop = new List<double[]>();
                for (int k = 0; k < n; k++)
                {
                    List<IntPtr> tags;
                    List<double[]> xyz;
                    GmshThreeBlockMesher.GetSideNodes(surfaceId, vertexIds[k], vertexIds[(k + 1) % n],
                                                      new int[] { edgeIds[k] }, out tags, out xyz);
                    loop.AddRange(xyz.Take(xyz.Count - 1).Select(chart.ToPlane));
                }
                loops.Add(loop);
                if (n < 2) continue;
                double area = GetSignedArea(loop);
                vote += l == 0 ? area : -area;
            }
            if (vote < 0)
            {
                chart.Mirror();
                foreach (var loop in loops)
                {
                    for (int i = 0; i < loop.Count; i++) loop[i] = new double[] { loop[i][0], -loop[i][1] };
                }
            }
            // A closed edge runs along its parameter, which may turn against its loop; with holes, triangles that keep
            // their turn do not yet make the chart one to one
            for (int l = 0; l < loops.Count; l++)
            {
                if (face.LoopEdgeIds[l].Length == 1 && (GetSignedArea(loops[l]) > 0) != (l == 0)) loops[l].Reverse();
            }
            string loopReason;
            if (!AreLoopsValid(loops, out loopReason))
            {
                // A tiny trim can leave its two ends independent when the adjacent triangle
                // has negligible area. Rebuild with the triangle and repeat all chart checks.
                if (face.HasSmoothOpenings && !includeSlivers) return FromGmshSurface(face, true, out reason);
                reason = loopReason;
                return null;
            }
            return chart;
        }
        /// <summary>
        /// The point of the chart of a point of the triangulation, exact at its vertices.
        /// </summary>
        public double[] ToPlane(double[] point)
        {
            int vertexId;
            if (_vertexIdsByXyz.TryGetValue(GetKey(point), out vertexId))
                return new double[] { _uv[vertexId][0], _uv[vertexId][1] };
            // The nearest point of the triangulation
            double best = double.MaxValue;
            double[] result = null;
            foreach (var tri in _triangles)
            {
                double[] weights = GetClosestWeights(_xyz[tri[0]], _xyz[tri[1]], _xyz[tri[2]], point);
                double[] closest = Interpolate(tri, weights, _xyz);
                double distance = GetDistance(closest, point);
                if (distance < best)
                {
                    best = distance;
                    result = Interpolate(tri, weights, _uv);
                }
            }
            return result;
        }
        /// <summary>
        /// The point on the triangulation of a point of the chart; a point outside the chart is taken to its nearest
        /// point.
        /// </summary>
        public double[] FromPlane(double[] uv)
        {
            double[] weights;
            int[] tri = FindContainingTriangle(uv, out weights);
            return Interpolate(tri, weights, _xyz);
        }
        /// <summary>
        /// The unit normal of the triangulation at a point of the chart, interpolated between the normals of the
        /// vertices of the triangle it lies in.
        /// </summary>
        public double[] GetNormal(double[] uv)
        {
            if (_vertexNormals == null) _vertexNormals = GetVertexNormals();
            double[] weights;
            int[] tri = FindContainingTriangle(uv, out weights);
            double[] normal = Interpolate(tri, weights, _vertexNormals);
            double length = Math.Sqrt(Dot(normal, normal));
            return length > 0 ? normal.Select(value => value / length).ToArray() : normal;
        }
        /// <summary>
        /// The straight segment of the chart between two points lifted onto the triangulation: its length in space and
        /// the angle the normal of the surface turns through along it, every turn added whichever way it goes, in
        /// degrees.
        /// </summary>
        public void Lift(double[] a, double[] b, out double length, out double turnDeg)
        {
            int numOfSamples = Math.Max(8, Math.Min(4000, (int)Math.Ceiling(4 * GetDistance(a, b) / _gridCellSize)));
            length = 0;
            turnDeg = 0;
            double[] previousPoint = null;
            double[] previousNormal = null;
            for (int i = 0; i <= numOfSamples; i++)
            {
                double t = (double)i / numOfSamples;
                double[] uv = new double[] { a[0] + t * (b[0] - a[0]), a[1] + t * (b[1] - a[1]) };
                double[] point = FromPlane(uv);
                double[] normal = GetNormal(uv);
                if (previousPoint != null)
                {
                    length += GetDistance(previousPoint, point);
                    double cos = Math.Max(-1, Math.Min(1, Dot(previousNormal, normal)));
                    turnDeg += Math.Acos(cos) * 180 / Math.PI;
                }
                previousPoint = point;
                previousNormal = normal;
            }
        }
        /// <summary>
        /// The length in space along a polyline of the chart whose points are vertices of the triangulation, up to the
        /// given length along it in the chart, over its whole length in space.
        /// </summary>
        public double GetArcShare(double[][] chartPolyline, double chartAlong)
        {
            double chartLength = 0;
            double spaceLength = 0;
            double spaceAlong = -1;
            for (int i = 1; i < chartPolyline.Length; i++)
            {
                double chartSegment = GetDistance(chartPolyline[i - 1], chartPolyline[i]);
                double spaceSegment = GetDistance(FromPlane(chartPolyline[i - 1]), FromPlane(chartPolyline[i]));
                if (spaceAlong < 0 && chartLength + chartSegment >= chartAlong)
                {
                    double t = chartSegment > 0 ? (chartAlong - chartLength) / chartSegment : 0;
                    spaceAlong = spaceLength + Math.Max(0, Math.Min(1, t)) * spaceSegment;
                }
                chartLength += chartSegment;
                spaceLength += spaceSegment;
            }
            if (spaceAlong < 0) spaceAlong = spaceLength;
            return spaceLength > 0 ? spaceAlong / spaceLength : 0;
        }
        /// <summary>
        /// Whether the loops of a face in a chart bound it one to one: the outer loop, first, counterclockwise, the
        /// holes clockwise and inside it, and no two loops or parts of one crossing or touching. Every loop is the
        /// closed polygon of its points.
        /// </summary>
        public static bool AreLoopsValid(List<List<double[]>> loops, out string reason)
        {
            reason = null;
            for (int l = 0; l < loops.Count; l++)
            {
                if (loops[l].Count < 3 || (GetSignedArea(loops[l]) > 0) != (l == 0))
                {
                    reason = (l == 0 ? "its outer loop" : "its hole " + l) + " turns the wrong way in its chart";
                    return false;
                }
            }
            for (int l = 1; l < loops.Count; l++)
            {
                if (!IsInside(loops[0], loops[l][0]))
                {
                    reason = "its hole " + l + " lies outside its outer loop in its chart";
                    return false;
                }
            }
            // The segments by their smallest first coordinate, each tested against those that start before it ends
            List<double[][]> segments = new List<double[][]>();
            List<int[]> segmentIds = new List<int[]>();
            for (int l = 0; l < loops.Count; l++)
            {
                int n = loops[l].Count;
                for (int i = 0; i < n; i++)
                {
                    segments.Add(new double[][] { loops[l][i], loops[l][(i + 1) % n] });
                    segmentIds.Add(new int[] { l, i, n });
                }
            }
            int[] order = Enumerable.Range(0, segments.Count)
                                    .OrderBy(s => Math.Min(segments[s][0][0], segments[s][1][0])).ToArray();
            for (int i = 0; i < order.Length; i++)
            {
                double[][] first = segments[order[i]];
                double maxX = Math.Max(first[0][0], first[1][0]);
                for (int j = i + 1; j < order.Length; j++)
                {
                    double[][] second = segments[order[j]];
                    if (Math.Min(second[0][0], second[1][0]) > maxX) break;
                    int[] a = segmentIds[order[i]];
                    int[] b = segmentIds[order[j]];
                    bool adjacent = a[0] == b[0] && ((a[1] + 1) % a[2] == b[1] || (b[1] + 1) % b[2] == a[1]);
                    if (adjacent || !DoSegmentsMeet(first[0], first[1], second[0], second[1])) continue;
                    reason = a[0] == b[0] ? "a loop of it crosses itself in its chart" :
                                            "two of its loops cross in its chart";
                    return false;
                }
            }
            return true;
        }
        private static bool IsInside(List<double[]> polygon, double[] point)
        {
            bool inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                double[] a = polygon[i];
                double[] b = polygon[j];
                if ((a[1] > point[1]) != (b[1] > point[1]) &&
                    point[0] < (b[0] - a[0]) * (point[1] - a[1]) / (b[1] - a[1]) + a[0]) inside = !inside;
            }
            return inside;
        }
        private static bool DoSegmentsMeet(double[] a, double[] b, double[] c, double[] d)
        {
            double d1 = Orient(c, d, a);
            double d2 = Orient(c, d, b);
            double d3 = Orient(a, b, c);
            double d4 = Orient(a, b, d);
            if (((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0))) return true;
            return (d1 == 0 && IsOnSegment(c, d, a)) || (d2 == 0 && IsOnSegment(c, d, b)) ||
                   (d3 == 0 && IsOnSegment(a, b, c)) || (d4 == 0 && IsOnSegment(a, b, d));
        }
        private static double Orient(double[] a, double[] b, double[] c)
        {
            return (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
        }
        private static bool IsOnSegment(double[] a, double[] b, double[] p)
        {
            return Math.Min(a[0], b[0]) <= p[0] && p[0] <= Math.Max(a[0], b[0]) &&
                   Math.Min(a[1], b[1]) <= p[1] && p[1] <= Math.Max(a[1], b[1]);
        }
        private int[] FindContainingTriangle(double[] uv, out double[] weights)
        {
            int column = Math.Max(0, Math.Min(_gridNumOfColumns - 1, (int)((uv[0] - _gridMin[0]) / _gridCellSize)));
            int row = Math.Max(0, Math.Min(_gridNumOfRows - 1, (int)((uv[1] - _gridMin[1]) / _gridCellSize)));
            int[] tri = FindTriangle(_gridTriangles[row * _gridNumOfColumns + column], uv, out weights);
            if (tri == null || weights.Min() < -1E-6) tri = FindTriangle(Enumerable.Range(0, _triangles.Length), uv,
                                                                          out weights);
            return tri;
        }
        private double[][] GetVertexNormals()
        {
            double[][] normals = new double[_xyz.Length][];
            for (int i = 0; i < normals.Length; i++) normals[i] = new double[3];
            foreach (var tri in _triangles)
            {
                double[] a = _xyz[tri[0]];
                double[] b = _xyz[tri[1]];
                double[] c = _xyz[tri[2]];
                double[] u = new double[] { b[0] - a[0], b[1] - a[1], b[2] - a[2] };
                double[] v = new double[] { c[0] - a[0], c[1] - a[1], c[2] - a[2] };
                double[] cross = new double[] { u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2],
                                                u[0] * v[1] - u[1] * v[0] };
                foreach (var vertex in tri)
                {
                    for (int d = 0; d < 3; d++) normals[vertex][d] += cross[d];
                }
            }
            return normals;
        }
        /// <summary>
        /// The inner nodes of the patches, laid in the chart, on the surface: their points in space and their
        /// parameters, with the number of quads that fold and the smallest scaled Jacobian of a quad corner, both
        /// measured in space against the normal of the surface, and the largest angle the normal turns through along
        /// an edge of a quad. Null with the reason when the nodes cannot be placed.
        /// </summary>
        public double[][] MapToSurface(int surfaceId, double[][] points, int numOfBoundaryNodes, int[][] quads, bool smoothInterfaces,
                                       out double[][] innerUv, out int numOfFolded, out double minScaledJacobian,
                                       out double maxCellTurnDeg, out string reason)
        {
            return MapToSurface(surfaceId, points, numOfBoundaryNodes, quads, smoothInterfaces, out innerUv, out numOfFolded,
                                out minScaledJacobian, out maxCellTurnDeg, out reason, false);
        }
        internal double[][] MapToSurface(int surfaceId, double[][] points, int numOfBoundaryNodes, int[][] quads,
                                         bool smoothInterfaces, out double[][] innerUv, out int numOfFolded,
                                         out double minScaledJacobian, out double maxCellTurnDeg, out string reason,
                                         bool smoothOpenings, bool window = false, bool scalloped = false)
        {
            reason = null;
            innerUv = null;
            numOfFolded = 0;
            minScaledJacobian = 0;
            maxCellTurnDeg = 0;
            int numOfNodes = points.Length;
            int numOfInnerNodes = numOfNodes - numOfBoundaryNodes;
            double[][] xyz = new double[numOfNodes][];
            double[][] uv = new double[numOfNodes][];
            List<double[]> boundaryXyz = new List<double[]>();
            for (int n = 0; n < numOfBoundaryNodes; n++)
            {
                xyz[n] = FromPlane(points[n]);
                boundaryXyz.Add(xyz[n]);
            }
            double[][] boundaryUv = GmshThreeBlockMesher.GetParametricCoordinates(surfaceId, boundaryXyz);
            for (int n = 0; n < numOfBoundaryNodes; n++) uv[n] = boundaryUv[n];
            innerUv = new double[numOfInnerNodes][];
            double[][] innerXyz = new double[numOfInnerNodes][];
            if (numOfInnerNodes > 0)
            {
                double[] flat = new double[3 * numOfInnerNodes];
                for (int i = 0; i < numOfInnerNodes; i++)
                {
                    double[] onTriangles = FromPlane(points[numOfBoundaryNodes + i]);
                    for (int d = 0; d < 3; d++) flat[3 * i + d] = onTriangles[d];
                }
                double[] closest;
                GmshCommon.Gmsh.Model.GetClosestPoint(2, surfaceId, flat, out closest, out _);
                if (closest.Length != 3 * numOfInnerNodes)
                {
                    reason = "the nodes of its patches could not be placed on its surface";
                    return null;
                }
                for (int i = 0; i < numOfInnerNodes; i++)
                    innerXyz[i] = new double[] { closest[3 * i], closest[3 * i + 1], closest[3 * i + 2] };
                // The parameters the closest point gives are not those of the point
                innerUv = GmshThreeBlockMesher.GetParametricCoordinates(surfaceId, innerXyz.ToList());
                for (int i = 0; i < numOfInnerNodes; i++)
                {
                    xyz[numOfBoundaryNodes + i] = innerXyz[i];
                    uv[numOfBoundaryNodes + i] = innerUv[i];
                }
            }
            // The chart and the projection both distort angles. Relax the joined lattice in the tangent
            // planes with the CAD boundary fixed, then check folds and curvature on the final coordinates.
            // A transition strip has no shared cuts. Keep its collar aligned with the sweep source.
            if (smoothInterfaces && numOfInnerNodes > 0)
            {
                double[][] boundary = boundaryXyz.ToArray();
                if (GmshQuadSurface.SmoothGrid(surfaceId, boundary, boundaryUv, innerXyz, innerUv, quads, null,
                                               smoothOpenings ? 0.9 : SurfaceCornerTarget))
                {
                    // Maximizing the corner sine alone can pinch a row against a fixed boundary. Retry
                    // from the original projection and accept less stretching only with good angles.
                    double ratio = GetMaxEdgeRatio(boundary, innerXyz, quads);
                    if (smoothOpenings && ratio > Math.Max(2, 1.1 * GetMaxEdgeRatio(boundary,
                                                                                     xyz.Skip(numOfBoundaryNodes).ToArray(), quads)))
                    {
                        innerXyz = xyz.Skip(numOfBoundaryNodes).ToArray();
                        innerUv = uv.Skip(numOfBoundaryNodes).ToArray();
                    }
                    else if (!smoothOpenings && ratio > StretchedEdgeRatio)
                    {
                        double[][] trialXyz = xyz.Skip(numOfBoundaryNodes).ToArray();
                        double[][] trialUv = uv.Skip(numOfBoundaryNodes).ToArray();
                        if (GmshQuadSurface.SmoothGrid(surfaceId, boundary, boundaryUv, trialXyz, trialUv, quads, null,
                                                       RelaxedCornerTarget) && GetMaxEdgeRatio(boundary, trialXyz, quads) < ratio &&
                            GmshQuadSurface.Judge(surfaceId, boundary.Concat(trialXyz).ToArray(),
                                                  boundaryUv.Concat(trialUv).ToArray(), quads, null, out _) >= 0.96)
                        {
                            innerXyz = trialXyz;
                            innerUv = trialUv;
                        }
                    }
                    Array.Copy(innerXyz, 0, xyz, numOfBoundaryNodes, numOfInnerNodes);
                    Array.Copy(innerUv, 0, uv, numOfBoundaryNodes, numOfInnerNodes);
                }
            }
            if (smoothInterfaces && smoothOpenings && numOfInnerNodes > 0)
            {
                ImproveCorners(surfaceId, xyz, uv, quads, numOfBoundaryNodes, false);
                ImproveCorners(surfaceId, xyz, uv, quads, numOfBoundaryNodes, true);
                RestoreShape(surfaceId, xyz, uv, quads, numOfBoundaryNodes);
                if (window) RestoreShape(surfaceId, xyz, uv, quads, numOfBoundaryNodes, true, true);
                if (scalloped) RelaxRecoveredRows(surfaceId, xyz, uv, quads, numOfBoundaryNodes, null, true);
                Array.Copy(xyz, numOfBoundaryNodes, innerXyz, 0, numOfInnerNodes);
                Array.Copy(uv, numOfBoundaryNodes, innerUv, 0, numOfInnerNodes);
            }
            minScaledJacobian = GetSurfaceQuality(surfaceId, xyz, uv, quads, out numOfFolded, out maxCellTurnDeg);
            return innerXyz;
        }
        internal static double GetSurfaceQuality(int surfaceId, double[][] xyz, double[][] uv, int[][] quads,
                                                 out int numOfFolded, out double maxCellTurnDeg)
        {
            numOfFolded = 0;
            maxCellTurnDeg = 0;
            double[][] normals = GmshQuadMesher.GetNormals(surfaceId, uv);
            double sum = 0;
            foreach (var quad in quads)
            {
                for (int c = 0; c < quad.Length; c++) sum += GmshQuadMesher.GetSpaceScaledJacobian(quad, c, xyz, normals, 1);
            }
            double orientation = sum < 0 ? -1 : 1;
            double min = 1;
            foreach (var quad in quads)
            {
                bool folded = false;
                for (int c = 0; c < quad.Length; c++)
                {
                    double scaledJacobian = GmshQuadMesher.GetSpaceScaledJacobian(quad, c, xyz, normals, orientation);
                    folded |= !(scaledJacobian > 0);
                    min = Math.Min(min, scaledJacobian);
                }
                if (folded) numOfFolded++;
                for (int c = 0; c < quad.Length; c++)
                {
                    double[] a = normals[quad[c]];
                    double[] b = normals[quad[(c + 1) % quad.Length]];
                    double length = Math.Sqrt(Dot(a, a) * Dot(b, b));
                    if (!(length > 0)) continue;
                    double cos = Math.Max(-1, Math.Min(1, Dot(a, b) / length));
                    maxCellTurnDeg = Math.Max(maxCellTurnDeg, Math.Acos(cos) * 180 / Math.PI);
                }
            }
            return min;
        }
        // A very short trim can constrain the first few rows more tightly than the corner
        // smoother can reach. Project the length and angle constraints locally, weighting
        // each free vertex by its shortest incident edge squared. CAD vertices never move.
        internal static void RestoreShape(int surfaceId, double[][] xyz, double[][] uv, int[][] cells, int start,
                                          bool grade = false, bool window = false,
                                          List<(int Edge, int[] Nodes, double[] Parameters)> curves = null,
                                          bool recover = false, bool scalloped = false)
        {
            double[][] boundary = xyz.Take(start).ToArray();
            double ratio = GetMaxEdgeRatio(boundary, xyz.Skip(start).ToArray(), cells);
            if (!grade && !(ratio > 3.5)) return;
            double orientation;
            double[][] normals = GmshQuadSurface.GetUnitNormals(surfaceId, xyz, uv, cells, null, out orientation);
            if (normals.Any(n => n == null)) return;
            double before = QuadSmoothing.GetSpaceMinScaledJacobian(xyz, normals, cells, orientation);
            bool untangle = scalloped && recover && before < 0.1;
            if (!grade && !(before > 0)) return;
            double[][] trial = xyz.Select(point => (double[])point.Clone()).ToArray();
            double[] pitch = new double[xyz.Length];
            double target = scalloped ? 3.04 : recover ? 3.17 : curves != null ? 2.95 :
                            window ? 3 : grade ? 2.85 : ratio > 5 ? 3.92 : 3.1;
            double aim = recover ? 1.18 : window ? 1.38 : 1.45;
            double jump = recover ? 1.91 : curves == null ? 1.85 : 1.8;
            const double rate = 0.9;
            double[] ga = new double[3], gc = new double[3];
            List<int>[] incident = new List<int>[xyz.Length];
            for (int i = 0; i < xyz.Length; i++) incident[i] = new List<int>();
            for (int i = 0; i < cells.Length; i++)
                foreach (int node in cells[i]) incident[node].Add(i);
            if (!PatchLineSmoothing.GetBends(xyz.Length, cells, start, incident, false, out var lines)) return;
            var walls = grade ? GetSmoothWalls(xyz, cells, incident, start) :
                                new List<(int Wall, int Inner, double[] Tangent, int A, int B)>();
            // Do not trade away a sound fixed-rim layout for a small improvement in incidence.
            if (curves != null && ratio <= 3.5 && before >= 0.75)
            {
                int skew = 0;
                foreach (var wall in walls)
                {
                    double[] a = xyz[wall.Inner], b = xyz[wall.Wall];
                    double along = 0;
                    for (int k = 0; k < 3; k++) along += wall.Tangent[k] * (a[k] - b[k]);
                    if (Math.Abs(along) > 0.35 * GetDistance(a, b)) skew++;
                }
                if (20 * skew <= walls.Count) return;
            }
            // A station on a free curve has just one degree of freedom. Limit its motion
            // to less than half of either interval, so two neighbours can never swap.
            double[][] axis = new double[start][];
            double[] radius = new double[start];
            double fractionLimit = recover ? 0.49 : 0.45;
            void SetCurveDirections()
            {
                foreach (var curve in curves)
                {
                    int[] row = curve.Nodes;
                    for (int j = 1; j + 1 < row.Length; j++)
                    {
                        int id = row[j];
                        double[] a = boundary[row[j - 1]], b = boundary[row[j + 1]];
                        double span = GetDistance(a, b);
                        if (!(span > 0)) continue;
                        axis[id] = new double[3];
                        for (int k = 0; k < 3; k++) axis[id][k] = (b[k] - a[k]) / span;
                        double prev = GetDistance(boundary[id], a), next = GetDistance(boundary[id], b);
                        radius[id] = fractionLimit * (recover ? Math.Max(prev, next) : Math.Min(prev, next));
                    }
                }
            }
            if (recover)
            {
                // A failed trial must leave the original grading parameters intact.
                curves = curves.Select(c => (c.Edge, c.Nodes, (double[])c.Parameters.Clone())).ToList();
            }
            if (curves != null) SetCurveDirections();
            int iteration = 0;
            int[] changed = new int[xyz.Length];
            void Move(int i, double[] gradient, double factor)
            {
                if (i < start)
                {
                    if (axis[i] == null) return;
                    changed[i] = iteration + 1;
                    double amount = factor * pitch[i] * Dot(axis[i], gradient);
                    double progress = Dot(axis[i], trial[i]) - Dot(axis[i], boundary[i]);
                    amount = Math.Max(-radius[i] - progress, Math.Min(radius[i] - progress, amount));
                    for (int k = 0; k < 3; k++) trial[i][k] += amount * axis[i][k];
                    return;
                }
                changed[i] = iteration + 1;
                double off = Dot(normals[i], gradient);
                for (int k = 0; k < 3; k++)
                    trial[i][k] += factor * pitch[i] * (gradient[k] - off * normals[i][k]);
            }
            void Limit(int a, int b, int c, int d, double u, double v, double max)
            {
                if (u < v)
                {
                    Limit(c, d, a, b, v, u, max);
                    return;
                }
                if (u <= max * v || !(v > 0)) return;
                double den = pitch[a] + pitch[b] + max * max * (pitch[c] + pitch[d]);
                if (!(den > 0)) return;
                double step = (max == jump ? rate * 0.32 : rate) * (u - max * v) / den;
                for (int k = 0; k < 3; k++)
                {
                    ga[k] = (trial[a][k] - trial[b][k]) / u;
                    gc[k] = (trial[c][k] - trial[d][k]) / v;
                }
                Move(a, ga, -step);
                Move(b, ga, step);
                Move(c, gc, max * step);
                Move(d, gc, -max * step);
            }
            for (iteration = 0; iteration < (scalloped ? 756 : recover ? 396 : window ? 264 : 180); iteration++)
            {
                if (untangle)
                {
                    // Unfold the layout first, then tighten the shape and spacing targets.
                    double fraction = Math.Min(1, Math.Max(0, (iteration - 160) / 260.0));
                    target = 3.16 + (1 - fraction) * 9;
                    jump = 1.91 + (1 - fraction) * 18;
                }
                for (int i = start; i < trial.Length; i++) pitch[i] = double.MaxValue;
                if (curves != null)
                    for (int i = 0; i < start; i++) pitch[i] = axis[i] == null ? 0 : double.MaxValue;
                foreach (int[] cell in cells)
                {
                    for (int j = 0; j < 4; j++)
                    {
                        int a = cell[j], b = cell[(j + 1) % 4];
                        double dist = GetDistance(trial[a], trial[b]);
                        pitch[a] = Math.Min(pitch[a], dist * dist);
                        pitch[b] = Math.Min(pitch[b], dist * dist);
                    }
                }
                if (curves != null)
                {
                    for (int i = 0; i < start; i++) pitch[i] *= 0.5;
                    foreach (var curve in curves)
                    {
                        int[] row = curve.Nodes;
                        for (int j = 1; j + 1 < row.Length; j++)
                        {
                            int a = row[j - 1], b = row[j], c = row[j + 1];
                            Limit(a, b, c, b, GetDistance(trial[a], trial[b]), GetDistance(trial[b], trial[c]), jump);
                        }
                    }
                }
                if (curves != null && (recover || ratio > 5))
                {
                    foreach (int[] cell in cells)
                    {
                        for (int j = 0; j < 4; j++)
                        {
                            int a = cell[j], b = cell[(j + 1) % 4];
                            double dist = (recover ? 0.30 : 0.10) * GetDistance(trial[a], trial[b]);
                            if (a >= start) pitch[a] = Math.Max(pitch[a], dist * dist);
                            if (b >= start) pitch[b] = Math.Max(pitch[b], dist * dist);
                        }
                    }
                }
                if (untangle)
                {
                    foreach (int[] cell in cells)
                    {
                        double reach = 0;
                        for (int j = 0; j < 4; j++)
                            reach = Math.Max(reach, GetDistance(trial[cell[j]], trial[cell[(j + 1) % 4]]));
                        foreach (int a in cell)
                            if (a >= start || axis[a] != null) pitch[a] = Math.Max(pitch[a], 0.09 * reach * reach);
                    }
                }
                foreach (var wall in walls)
                {
                    int i = wall.Wall, node = wall.Inner;
                    double along = 0;
                    for (int k = 0; k < 3; k++) along += wall.Tangent[k] * (trial[node][k] - trial[i][k]);
                    double error = Math.Abs(along) - (window ? 0.06 : 0.16) * GetDistance(trial[i], trial[node]);
                    if (error <= 0) continue;
                    double weight = window ? 0.14 * Math.Max(0.08, 1 - iteration / 232.0) :
                                             0.1 * Math.Max(0, 1 - iteration / 165.0);
                    if (curves != null)
                    {
                        weight = recover ? 0.12 * Math.Max(0, 1 - iteration / 132.0) :
                                           0.30 * Math.Max(0.25, 1 - iteration / 360.0);
                        if (axis[i] != null) Move(i, wall.Tangent, 0.45 * weight * Math.Sign(along) * error / pitch[i]);
                    }
                    Move(node, wall.Tangent, -weight * Math.Sign(along) * error / pitch[node]);
                }
                foreach (var line in lines)
                {
                    if (changed[line.A] < iteration && changed[line.B] < iteration && changed[line.C] < iteration) continue;
                    double u = GetDistance(trial[line.A], trial[line.B]), v = GetDistance(trial[line.C], trial[line.B]);
                    Limit(line.A, line.B, line.C, line.B, u, v, jump);
                }
                foreach (int[] cell in cells)
                {
                    if (changed[cell[0]] < iteration && changed[cell[1]] < iteration &&
                        changed[cell[2]] < iteration && changed[cell[3]] < iteration) continue;
                    for (int j = 0; j < 4; j++)
                    {
                        int a = cell[(j + 1) % 4], b = cell[j], c = cell[(j + 3) % 4], d = cell[(j + 2) % 4];
                        double u = GetDistance(trial[a], trial[b]), v = GetDistance(trial[c], trial[b]);
                        if (!(u * v > 0)) return;
                        Limit(a, b, c, b, u, v, target);
                        if (j < 2) Limit(a, b, c, d, u, GetDistance(trial[c], trial[d]), target);
                        // The signed area must exceed aim times the absolute dot product.
                        // Its gradient also works when a trial vertex crosses the adjacent edge.
                        double cross = 0, dot = 0;
                        double[] n = normals[b];
                        for (int k = 0; k < 3; k++)
                        {
                            int l = (k + 1) % 3, m = (k + 2) % 3;
                            double x = trial[a][k] - trial[b][k];
                            dot += x * (trial[c][k] - trial[b][k]);
                            cross += x * ((trial[c][l] - trial[b][l]) * n[m] - (trial[c][m] - trial[b][m]) * n[l]);
                        }
                        double aspect = untangle ? 0.13 + 0.10 * Math.Min(1, iteration / 300.0) : 0;
                        double cosine = untangle ? 0.38 * Math.Min(1, Math.Max(0, (iteration - 160) / 300.0)) : aim;
                        double error = cosine * Math.Abs(dot) + aspect * (u * u + v * v) - orientation * cross;
                        if (error <= 0) continue;
                        double denAngle = 0;
                        for (int k = 0; k < 3; k++)
                        {
                            int l = (k + 1) % 3, m = (k + 2) % 3;
                            ga[k] = orientation * ((trial[c][l] - trial[b][l]) * n[m] - (trial[c][m] - trial[b][m]) * n[l]) -
                                    cosine * Math.Sign(dot) * (trial[c][k] - trial[b][k]) - 2 * aspect * (trial[a][k] - trial[b][k]);
                            gc[k] = orientation * ((trial[a][m] - trial[b][m]) * n[l] - (trial[a][l] - trial[b][l]) * n[m]) -
                                    cosine * Math.Sign(dot) * (trial[a][k] - trial[b][k]) - 2 * aspect * (trial[c][k] - trial[b][k]);
                            if (a >= start || axis[a] != null) denAngle += pitch[a] * ga[k] * ga[k];
                            if (c >= start || axis[c] != null) denAngle += pitch[c] * gc[k] * gc[k];
                            if (b >= start || axis[b] != null) denAngle += pitch[b] * (ga[k] + gc[k]) * (ga[k] + gc[k]);
                        }
                        if (!(denAngle > 0)) continue;
                        double step = rate * error / denAngle;
                        Move(a, ga, step);
                        Move(c, gc, step);
                        for (int k = 0; k < 3; k++) ga[k] += gc[k];
                        Move(b, ga, -step);
                    }
                }
                // Accept only on the actual CAD surface. Reject a projection failure or
                // inversion without changing the last accepted surface parameters.
                if (iteration % 12 != 11) continue;
                if (!grade && GetMaxEdgeRatio(boundary, trial.Skip(start).ToArray(), cells) >= 0.995 * ratio) continue;
                List<int> moved = new List<int>();
                for (int i = start; i < trial.Length; i++)
                    if (GetDistance(trial[i], xyz[i]) > 1E-11) moved.Add(i);
                double[][] trialUv = (double[][])uv.Clone();
                double[][] trialNormals = (double[][])normals.Clone();
                if (GmshQuadSurface.PlaceByParameters(surfaceId, trial, trialUv, trialNormals, moved, xyz).Count > 0) return;
                if (curves != null)
                {
                    // Evaluate a bounded step in curve parameters. A closest-point query alone
                    // could jump to a different part of a returning spline.
                    foreach (var curve in curves)
                    {
                        int[] row = curve.Nodes;
                        double[] values = new double[row.Length - 2];
                        for (int j = 1; j + 1 < row.Length; j++)
                        {
                            int i = row[j];
                            double t = axis[i] == null ? 0 : Dot(axis[i], trial[i]) - Dot(axis[i], boundary[i]);
                            int neighbour = t < 0 ? j - 1 : j + 1;
                            double length = GetDistance(boundary[i], boundary[row[neighbour]]);
                            double fraction = length > 0 ? Math.Min(fractionLimit, Math.Abs(t) / length) : 0;
                            double u = curve.Parameters[j];
                            values[j - 1] = u + fraction * (curve.Parameters[neighbour] - u);
                        }
                        GmshCommon.Gmsh.Model.GetValue(1, curve.Edge, values, out double[] points);
                        if (points.Length != 3 * values.Length) return;
                        for (int j = 1; j + 1 < row.Length; j++)
                        {
                            int i = row[j];
                            for (int k = 0; k < 3; k++) trial[i][k] = points[3 * (j - 1) + k];
                            if (!(GetDistance(trial[i], boundary[i]) <= 1.1 * radius[i] + 1E-10))
                                trial[i] = (double[])xyz[i].Clone();
                        }
                    }
                }
                double after = QuadSmoothing.GetSpaceMinScaledJacobian(trial, trialNormals, cells, orientation);
                double[][] rim = curves == null ? boundary : trial.Take(start).ToArray();
                double result = GetMaxEdgeRatio(rim, trial.Skip(start).ToArray(), cells);
                if (grade)
                {
                    if (window)
                    {
                        // An almost collapsed edge can still have excellent angles. Recover
                        // its length first. The final surface must pass both quality limits.
                        double minimum = curves == null ? 0.765 : ratio > 5 ? 0.50 : ratio > 3.5 ? 0.60 : 0.72;
                        if ((!untangle || iteration >= 132) && (after < Math.Min(before, minimum) ||
                            result > Math.Max(ratio * 1.01, target + 0.3))) continue;
                    }
                    else if (after <= before || result > Math.Max(ratio, target + 0.2)) continue;
                    before = after;
                }
                else if (!(after >= Math.Min(before, 0.70)) || !(result < 0.995 * ratio)) continue;
                ratio = result;
                if (curves != null)
                    for (int i = 0; i < start; i++)
                        if (axis[i] != null) xyz[i] = (double[])trial[i].Clone();
                // One short trim can constrain several consecutive stations. Rebase the
                // movement limits on the accepted row, preserving strict parameter order.
                if (recover && (iteration % 60 == 59 || untangle && iteration < 390 && iteration % 24 == 23))
                {
                    foreach (var curve in curves)
                    {
                        int[] row = curve.Nodes;
                        double[] points = row.SelectMany(i => xyz[i]).ToArray();
                        GmshCommon.Gmsh.Model.GetParametrization(1, curve.Edge, points, out double[] values);
                        if (values.Length != row.Length) return;
                        for (int j = 1; j < row.Length; j++)
                        {
                            double span = curve.Parameters[j] - curve.Parameters[j - 1];
                            if (!((values[j] - values[j - 1]) * span > 0)) return;
                        }
                        Array.Copy(values, curve.Parameters, row.Length);
                        foreach (int id in row) boundary[id] = xyz[id];
                    }
                    SetCurveDirections();
                }
                foreach (int i in moved)
                {
                    xyz[i] = (double[])trial[i].Clone();
                    uv[i] = trialUv[i];
                }
                if (ratio < target + 0.05 && (grade ? iteration >= 107 && after > 0.80 : after > before)) break;
            }
        }


        // First recover the worst angles with small displacements. Then balance wall incidence,
        // edge ratios and row continuity in the tangent planes, keeping the recovered minimum.
        private static void ImproveCorners(int surfaceId, double[][] xyz, double[][] uv, int[][] cells, int start, bool balance)
        {
            double orientation;
            double[][] normals = GmshQuadSurface.GetUnitNormals(surfaceId, xyz, uv, cells, null, out orientation);
            if (normals.Any(n => n == null)) return;
            double before = QuadSmoothing.GetSpaceMinScaledJacobian(xyz, normals, cells, orientation);
            const double targetRatio = 2.3;
            double[][] boundary = xyz.Take(start).ToArray();
            double initial = GetMaxEdgeRatio(boundary, xyz.Skip(start).ToArray(), cells);
            if (!(before > 0) || !balance && before >= 0.84) return;
            double[] longest = new double[xyz.Length];
            double[] radius = Enumerable.Repeat(double.MaxValue, xyz.Length).ToArray();
            foreach (int[] cell in cells)
            {
                for (int j = 0; j < 4; j++)
                {
                    int a = cell[(j + 1) % 4], b = cell[j];
                    double length = GetDistance(xyz[a], xyz[b]);
                    double limit = (a < start || b < start ? 0.04 : 0.10) * length;
                    longest[a] = Math.Max(longest[a], length);
                    longest[b] = Math.Max(longest[b], length);
                    radius[a] = Math.Min(radius[a], limit);
                    radius[b] = Math.Min(radius[b], limit);
                }
            }
            // A movement bound based only on the short edge can trap a nearly collapsed row.
            if (balance)
                for (int i = start; i < xyz.Length; i++) radius[i] = Math.Max(radius[i], 0.25 * longest[i]);
            double[][] trial = xyz.Select(point => (double[])point.Clone()).ToArray();
            double[][] delta = xyz.Select(point => new double[3]).ToArray();
            List<int>[] incident = new List<int>[xyz.Length];
            for (int i = 0; i < xyz.Length; i++) incident[i] = new List<int>();
            for (int i = 0; i < cells.Length; i++)
                foreach (int node in cells[i]) incident[node].Add(i);
            if (!PatchLineSmoothing.GetBends(xyz.Length, cells, start, incident, false, out var lines)) return;
            for (int pass = 0; pass < (balance ? 48 : 12); pass++)
            {
                foreach (int[] cell in cells)
                {
                    for (int j = 0; j < 4; j++)
                    {
                        int a = cell[(j + 1) % 4], b = cell[j], c = cell[(j + 3) % 4];
                        double u = GetDistance(trial[a], trial[b]), v = GetDistance(trial[c], trial[b]);
                        if (!(u * v > 0)) return;
                        double cosine = 0;
                        for (int k = 0; k < 3; k++)
                            cosine += (trial[a][k] - trial[b][k]) * (trial[c][k] - trial[b][k]);
                        cosine /= u * v;
                        // Restore the shorter edge while letting the longer one contract in proportion.
                        if (balance && Math.Max(u, v) > targetRatio * Math.Min(u, v))
                        {
                            int near = u < v ? a : c, far = u < v ? c : a;
                            double shortEdge = Math.Min(u, v), longEdge = Math.Max(u, v);
                            double correction = 0.12 * (longEdge / targetRatio - shortEdge);
                            for (int k = 0; k < 3; k++)
                            {
                                double grow = correction * (trial[near][k] - trial[b][k]) / shortEdge;
                                double shrink = correction * (trial[far][k] - trial[b][k]) / (longEdge * targetRatio);
                                if (near >= start) delta[near][k] += grow;
                                if (far >= start) delta[far][k] -= shrink;
                                if (b >= start) delta[b][k] += shrink - grow;
                            }
                        }
                        bool atEdge = balance && b < start && (a < start) != (c < start);
                        double error = Math.Abs(cosine) - (!balance ? 0.53 : atEdge ? 0.05 : 0.42);
                        if (error <= 0) continue;
                        // Negative gradient of the squared excess cosine, scaled by the local pitch squared.
                        double step = (atEdge ? -0.09 : -0.17) * error * Math.Sign(cosine) * Math.Min(u * u, v * v);
                        for (int k = 0; k < 3; k++)
                        {
                            double x = (trial[a][k] - trial[b][k]) / u, y = (trial[c][k] - trial[b][k]) / v;
                            double first = step * (y - cosine * x) / u;
                            double second = step * (x - cosine * y) / v;
                            if (a >= start) delta[a][k] += first;
                            if (c >= start) delta[c][k] += second;
                            if (b >= start) delta[b][k] -= first + second;
                        }
                    }
                }
                // Opposite edges of a regular node are a continuous row. Straighten their
                // tangents and reduce large changes of pitch without moving any boundary node.
                if (balance)
                {
                    foreach (var line in lines)
                    {
                        int a = line.A, b = line.B, c = line.C;
                        double u = GetDistance(trial[a], trial[b]), v = GetDistance(trial[c], trial[b]);
                        if (!(u * v > 0)) return;
                        double diff = 0.14 * Math.Max(0, Math.Max(u, v) - 1.65 * Math.Min(u, v));
                        double pitch = 0.01 * Math.Min(u, v);
                        for (int k = 0; k < 3; k++)
                        {
                            double x = (trial[a][k] - trial[b][k]) / u, y = (trial[c][k] - trial[b][k]) / v;
                            double bend = pitch * (x + y);
                            double da = (u < v ? diff : -diff / 1.65) * x - bend * 0.5;
                            double dc = (u > v ? diff : -diff / 1.65) * y - bend * 0.5;
                            if (a >= start) delta[a][k] += da;
                            if (c >= start) delta[c][k] += dc;
                            delta[b][k] -= da + dc;
                        }
                    }
                }
                for (int i = start; i < trial.Length; i++)
                {
                    double off = Dot(normals[i], delta[i]);
                    for (int k = 0; k < 3; k++)
                    {
                        trial[i][k] += delta[i][k] - off * normals[i][k];
                        delta[i][k] = 0;
                    }
                    double length = GetDistance(trial[i], xyz[i]);
                    if (length <= radius[i]) continue;
                    for (int k = 0; k < 3; k++) trial[i][k] = xyz[i][k] + radius[i] / length * (trial[i][k] - xyz[i][k]);
                }
            }
            //
            List<int> moved = new List<int>();
            for (int i = start; i < trial.Length; i++)
                if (GetDistance(trial[i], xyz[i]) > 1E-8 * radius[i]) moved.Add(i);
            if (moved.Count == 0) return;
            double limitRatio = Math.Max(2, 1.06 * initial);
            double Jump(double[][] points, int a, int b, int c)
            {
                double u = GetDistance(points[a], points[b]), v = GetDistance(points[c], points[b]);
                return Math.Max(u, v) / Math.Min(u, v);
            }
            int jumps = lines.Count(l => Jump(xyz, l.A, l.B, l.C) > 2);
            // Shorten the correction if the improved angles cost too much stretch or pinch a continuous row.
            for (int attempt = 0; attempt < 4; attempt++)
            {
                if (attempt > 0)
                {
                    foreach (int i in moved)
                        for (int k = 0; k < 3; k++) trial[i][k] = (trial[i][k] + xyz[i][k]) / 2;
                }
                double[][] trialUv = (double[][])uv.Clone();
                double[][] trialNormals = (double[][])normals.Clone();
                if (GmshQuadSurface.PlaceByParameters(surfaceId, trial, trialUv, trialNormals, moved, xyz).Count > 0) return;
                double after = QuadSmoothing.GetSpaceMinScaledJacobian(trial, trialNormals, cells, orientation);
                double ratio = GetMaxEdgeRatio(boundary, trial.Skip(start).ToArray(), cells);
                if (ratio > limitRatio) continue;
                if (!balance)
                {
                    if (!(after > before + 0.002)) continue;
                    if (lines.Any(l => Jump(trial, l.A, l.B, l.C) > Math.Max(2, Jump(xyz, l.A, l.B, l.C)))) continue;
                }
                else if (!(after >= before - 1E-5)) continue;
                if (lines.Count(l => Jump(trial, l.A, l.B, l.C) > 2) > jumps) continue;
                foreach (int i in moved)
                {
                    xyz[i] = trial[i];
                    uv[i] = trialUv[i];
                }
                break;
            }
        }

        private static List<(int Wall, int Inner, double[] Tangent, int A, int B)> GetSmoothWalls(double[][] xyz, int[][] cells,
                                                                                  List<int>[] incident, int start)
        {
            // On a graded rim the two neighbouring segments can have very different lengths.
            // Measure the wall tangent from the bisector of their unit directions.
            List<(int Wall, int Inner, double[] Tangent, int A, int B)> walls = new List<(int, int, double[], int, int)>();
            for (int i = 0; i < start; i++)
            {
                if (incident[i].Count != 2) continue;
                int a = -1, b = -1, inner = -1;
                foreach (int index in incident[i])
                {
                    int[] cell = cells[index];
                    int j = Array.IndexOf(cell, i);
                    int left = cell[(j + 3) % 4], right = cell[(j + 1) % 4];
                    if (left < start) a = left;
                    else inner = left;
                    if (right < start) b = right;
                    else inner = right;
                }
                if (a < 0 || b < 0 || inner < 0) continue;
                double u = GetDistance(xyz[a], xyz[i]), v = GetDistance(xyz[b], xyz[i]);
                if (!(u * v > 0)) continue;
                double[] dir = new double[3];
                for (int k = 0; k < 3; k++) dir[k] = (xyz[a][k] - xyz[i][k]) / u - (xyz[b][k] - xyz[i][k]) / v;
                double norm = Math.Sqrt(Dot(dir, dir));
                if (norm < 1.93) continue;
                for (int k = 0; k < 3; k++) dir[k] /= norm;
                walls.Add((i, inner, dir, a, b));
            }
            return walls;
        }
        //
        internal static void RelaxRecoveredRows(int surface, double[][] xyz, double[][] uv, int[][] cells, int start,
                                                List<(int Edge, int[] Nodes, double[] Parameters)> curves = null,
                                                bool scalloped = false, int stage = 0, bool polish = false)
        {
            double[][] normals = GmshQuadSurface.GetUnitNormals(surface, xyz, uv, cells, null, out double sign);
            if (normals.Any(n => n == null)) return;
            double initial = QuadSmoothing.GetSpaceMinScaledJacobian(xyz, normals, cells, sign);
            if (polish && initial < 0.65) return;
            if (!polish && stage == 0 &&
                (initial < 0.55 || curves == null && (scalloped ? initial <= 0.79 : initial > 0.79))) return;
            List<int>[] incident = new List<int>[xyz.Length];
            for (int i = 0; i < xyz.Length; i++) incident[i] = new List<int>();
            double[] scale = Enumerable.Repeat(double.MaxValue, xyz.Length).ToArray();
            for (int i = 0; i < cells.Length; i++)
            {
                int[] cell = cells[i];
                for (int j = 0; j < 4; j++)
                {
                    int a = cell[j], b = cell[(j + 1) % 4];
                    double h = GetDistance(xyz[a], xyz[b]);
                    if (!(h > 0)) return;
                    scale[a] = Math.Min(scale[a], h);
                    scale[b] = Math.Min(scale[b], h);
                    incident[a].Add(i);
                }
            }
            if (!PatchLineSmoothing.GetBends(xyz.Length, cells, start, incident, false, out var lines)) return;
            double[][] axes = new double[start][];
            if (curves != null)
            {
                foreach (var curve in curves)
                {
                    int[] nodes = curve.Nodes;
                    for (int j = 1; j + 1 < nodes.Length; j++)
                    {
                        double[] a = xyz[nodes[j - 1]], c = xyz[nodes[j + 1]];
                        double span = GetDistance(a, c);
                        if (!(span > 0)) continue;
                        double[] axis = new double[3];
                        for (int k = 0; k < 3; k++) axis[k] = (c[k] - a[k]) / span;
                        axes[nodes[j]] = axis;
                    }
                }
            }
            int begin = curves == null ? start : 0;
            // Protect the tightest webs during the final row smoothing. Let the rest of the
            // mesh straighten without trading the worst corner against the average bend.
            if (scalloped && stage == 0 && initial >= 0.65 && initial < 0.71)
            {
                foreach (int[] cell in cells)
                {
                    bool protect = false;
                    double min = double.MaxValue, max = 0;
                    for (int j = 0; j < 4; j++)
                    {
                        int a = cell[(j + 3) % 4], b = cell[j], c = cell[(j + 1) % 4];
                        double u = GetDistance(xyz[a], xyz[b]), w = GetDistance(xyz[b], xyz[c]);
                        double h = 0;
                        for (int k = 0; k < 3; k++) h += (xyz[a][k] - xyz[b][k]) * (xyz[c][k] - xyz[b][k]);
                        if (Math.Abs(h) > 0.705 * u * w) protect = true;
                        min = Math.Min(min, u);
                        max = Math.Max(max, u);
                    }
                    if (protect || max > 3.32 * min)
                        foreach (int a in cell) scale[a] = 0;
                }
            }
            // Work in tangent planes, or along the free curve tangent. Scale each displacement
            // by the shortest incident edge to handle fine bands and ordinary rows together.
            double[][] x = (double[][])xyz.Clone();
            double[][] d = xyz.Select(p => new double[3]).ToArray();
            double[][] g = xyz.Select(p => new double[3]).ToArray();
            double[][] v = xyz.Select(p => new double[3]).ToArray();
            for (int i = begin; i < xyz.Length; i++) x[i] = (double[])xyz[i].Clone();
            double energy = 0;
            bool derivative = false;
            // Protect the current worst corner as well as an absolute angle threshold.
            double weightScale = stage < 3 ? 0.1 : stage < 6 ? 1 : stage < 9 ? 8 : stage < 12 ? 32 : 120;
            bool repair = stage > 0;
            // On a recovered face with fixed edges, straightening the rows alone can
            // concentrate skew into a few corners. Keep the final fit above its initial
            // minimum and spread the correction across neighbouring rows.
            bool fixedRim = !polish && !repair && curves == null && !scalloped;
            double ceiling = 0.639;
            if (fixedRim)
                ceiling = Math.Min(ceiling, Math.Max(0.50, Math.Sqrt(Math.Max(0, 1 - initial * initial)) - 0.05));
            if (curves != null || scalloped)
            {
                double skew = Math.Sqrt(Math.Max(0, 1 - initial * initial));
                ceiling = Math.Min(ceiling, scalloped ? Math.Max(0.43, skew - 0.045) : Math.Max(0.57, skew - 0.012));
            }
            if (polish)
                ceiling = Math.Min(0.594, Math.Max(0.34, Math.Sqrt(Math.Max(0, 1 - initial * initial)) - 0.034));
            // Accumulate the energy and half its derivative. Use log ratios for scale
            // invariance, and a tighter bound for consecutive intervals of a regular row.
            void Ratio(int a, int b, int c, int e, double u, double w, double limit, double weight)
            {
                if (!(u > 0 && w > 0) || double.IsInfinity(u) || double.IsInfinity(w))
                {
                    energy = double.PositiveInfinity;
                    return;
                }
                if (Math.Max(u, w) <= limit * Math.Min(u, w)) return;
                double excess = u > w ? Math.Log(u / (limit * w)) : Math.Log(limit * u / w);
                energy += weight * excess * excess;
                if (!derivative) return;
                double p = weight * excess / (u * u), q = weight * excess / (w * w);
                for (int k = 0; k < 3; k++)
                {
                    double left = p * (x[a][k] - x[b][k]), right = q * (x[c][k] - x[e][k]);
                    g[a][k] += left;
                    g[b][k] -= left;
                    g[c][k] -= right;
                    g[e][k] += right;
                }
            }
            void Angle(int a, int b, int c, bool bend, double targetCosine = 0)
            {
                double u = GetDistance(x[a], x[b]), w = GetDistance(x[c], x[b]);
                // Use signed sine for folded corners. The scaled determinant also penalizes a long,
                // thin rectangle where both directions are perpendicular but the pitch is mismatched.
                if (repair && !bend)
                {
                    Ratio(a, b, c, b, u, w, 2.96, 42);
                    double det = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        int l = (k + 1) % 3, m = (k + 2) % 3;
                        det += (x[a][k] - x[b][k]) * ((x[c][l] - x[b][l]) * normals[b][m] - (x[c][m] - x[b][m]) * normals[b][l]);
                    }
                    double denom = u * u + w * w;
                    if (!(u > 0 && w > 0))
                    {
                        energy = double.PositiveInfinity;
                        return;
                    }
                    double sine = sign * det / (u * w);
                    double quality = sign * det / denom;
                    double deficit = Math.Max(0, 0.261 - quality);
                    double skew = Math.Max(0, 0.795 - sine);
                    double extreme = Math.Max(0, 0.666 - sine);
                    energy += 400 * deficit * deficit + 200 * skew * skew + 7600 * weightScale * extreme * extreme;
                    Ratio(a, b, c, b, u, w, 3.406, 1940 * weightScale);
                    if (!derivative) return;
                    double gradient = -400 * deficit / denom;
                    double angle = -(200 * skew + 7600 * weightScale * extreme) / (u * w);
                    for (int k = 0; k < 3; k++)
                    {
                        int l = (k + 1) % 3, m = (k + 2) % 3;
                        double left = sign * ((x[c][l] - x[b][l]) * normals[b][m] - (x[c][m] - x[b][m]) * normals[b][l]);
                        double right = sign * ((x[a][m] - x[b][m]) * normals[b][l] - (x[a][l] - x[b][l]) * normals[b][m]);
                        left = (gradient + angle) * left - (x[a][k] - x[b][k]) * (2 * gradient * quality + angle * sine * w/u);
                        right = (gradient + angle) * right - (x[c][k] - x[b][k]) * (2 * gradient * quality + angle * sine * u/w);
                        g[a][k] += left;
                        g[b][k] -= left + right;
                        g[c][k] += right;
                    }
                    return;
                }
                if (polish)
                    Ratio(a, b, c, b, u, w, bend ? 1.74 : 2.92, bend ? 28 : 92);
                else Ratio(a, b, c, b, u, w, bend ? (fixedRim ? 1.73 : 1.83) : 3.04, bend ? 6 : 48);
                double h = 0;
                for (int k = 0; k < 3; k++) h += (x[a][k] - x[b][k]) * (x[c][k] - x[b][k]);
                h /= u * w;
                if (double.IsNaN(h) || double.IsInfinity(h))
                {
                    energy = double.PositiveInfinity;
                    return;
                }
                double p;
                if (bend)
                {
                    double bendError = polish ? Math.Max(0, targetCosine + h) : scalloped ? Math.Max(0, 0.919 + h) : 0;
                    double penalty = polish ? 14 : 1.35;
                    energy += (scalloped ? 0.045 : 0.055) * (1 + h) + penalty * bendError * bendError;
                    p = (scalloped ? 0.0225 : 0.0275) + penalty * bendError;
                }
                else
                {
                    // Recover the common skew as well as the worst cell. A steeper
                    // penalty protects angles near the minimum acceptable corner sine.
                    double abs = Math.Abs(h);
                    double mid = Math.Max(0, abs - 0.40), high = Math.Max(0, abs - (polish ? 0.548 : 0.57));
                    double peak = Math.Max(0, abs - ceiling);
                    energy += 0.014 * h * h + 0.10 * mid * mid + (polish ? 17 : 3) * high * high + 72 * peak * peak;
                    p = 0.014 * h + Math.Sign(h) * (0.10 * mid + (polish ? 17 : 3) * high + 72 * peak);
                }
                if (!derivative) return;
                for (int k = 0; k < 3; k++)
                {
                    double m = (x[a][k] - x[b][k]) / u, n = (x[c][k] - x[b][k]) / w;
                    double left = (n - h * m) * p / u, right = (m - h * n) * p / w;
                    g[a][k] += left;
                    g[b][k] -= left + right;
                    g[c][k] += right;
                }
            }
            var rim = GetSmoothWalls(xyz, cells, incident, start);
            double[] allowed = polish ? GetRowTurns(xyz, cells, start, incident, lines) : null;
            if (polish && allowed == null) return;
            double Evaluate(bool gradient)
            {
                derivative = gradient;
                energy = 0;
                if (gradient)
                    foreach (double[] a in g) Array.Clear(a, 0, 3);
                foreach (int[] q in cells)
                {
                    for (int j = 0; j < 4; j++) Angle(q[(j + 1) % 4], q[j], q[(j + 3) % 4], false);
                    for (int j = 0; j < 2; j++)
                    {
                        int a = q[j], b = q[j + 1], c = q[j + 2], e = q[(j + 3) % 4];
                        Ratio(a, b, c, e, GetDistance(x[a], x[b]), GetDistance(x[c], x[e]),
                              repair ? 3.406 : polish ? 2.92 : 3.04, repair ? 1940 * weightScale : polish ? 92 : 48);
                    }
                }
                for (int j = 0; j < lines.Count; j++)
                {
                    var line = lines[j];
                    Angle(line.A, line.B, line.C, true, polish ? allowed[j] : 0);
                }
                foreach (var wall in rim)
                {
                    int i = wall.Inner, b = wall.Wall;
                    if (curves != null)
                    {
                        int a = wall.A, c = wall.B;
                        Ratio(a, b, b, c, GetDistance(x[a], x[b]), GetDistance(x[b], x[c]), 1.86, 2.5);
                    }
                    double[] dir = wall.Tangent;
                    double u = GetDistance(x[i], x[b]);
                    double h = (Dot(dir, x[i]) - Dot(dir, x[b])) / u;
                    if (double.IsNaN(h) || double.IsInfinity(h)) return double.PositiveInfinity;
                    double excess = Math.Max(0, Math.Abs(h) - (polish ? 0.071 : fixedRim ? 0.09 : 0.16));
                    double strict = polish ? 19.0 : fixedRim ? 2 : 1.4;
                    energy += 0.28 * h * h + strict * excess * excess;
                    double weight = (0.28 * h + strict * Math.Sign(h) * excess) / u;
                    for (int k = 0; k < 3 && gradient; k++)
                    {
                        double value = weight * (dir[k] - h * (x[i][k] - x[b][k]) / u);
                        g[i][k] += value;
                        g[b][k] -= value;
                    }
                }
                return energy;
            }
            // Nonlinear conjugate gradients with backtracking and restart on a non-descent direction.
            double previous = 0;
            for (int iter = 0; iter < (polish ? 64 : 96); iter++)
            {
                double old = Evaluate(true);
                double norm = 0, change = 0;
                for (int i = begin; i < xyz.Length; i++)
                {
                    if (i < start)
                    {
                        double[] axis = axes[i];
                        if (axis == null) continue;
                        double tangent = Dot(g[i], axis);
                        for (int k = 0; k < 3; k++) g[i][k] = tangent * axis[k];
                    }
                    double off = i < start ? 0 : Dot(g[i], normals[i]);
                    for (int k = 0; k < 3; k++) g[i][k] = (g[i][k] - off * normals[i][k]) * scale[i];
                    norm += Dot(g[i], g[i]);
                    change += Dot(g[i], v[i]);
                }
                if (!(norm > 1E-14) || double.IsInfinity(norm)) break;
                double beta = previous > 0 ? Math.Min(1.5, Math.Max(0, (norm - change) / previous)) : 0;
                previous = norm;
                double descent = 0;
                for (int i = begin; i < xyz.Length; i++) descent += Dot(g[i], d[i]);
                if (descent * beta >= norm) beta = 0;
                double limit = 0;
                for (int i = begin; i < xyz.Length; i++)
                {
                    if (i < start && axes[i] == null) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        v[i][k] = g[i][k];
                        d[i][k] = beta * d[i][k] - g[i][k];
                    }
                    limit = Math.Max(limit, Dot(d[i], d[i]));
                }
                double step = Math.Min(1, 0.35 / Math.Sqrt(limit)), offset = step;
                bool accepted = false;
                for (int check = 0; ; check++)
                {
                    for (int i = begin; i < xyz.Length; i++)
                        for (int k = 0; k < 3; k++) x[i][k] += offset * scale[i] * d[i][k];
                    if (Evaluate(false) < old)
                    {
                        accepted = true;
                        break;
                    }
                    if (check >= 24)
                    {
                        for (int i = begin; i < xyz.Length; i++)
                            for (int k = 0; k < 3; k++) x[i][k] -= step * scale[i] * d[i][k];
                        break;
                    }
                    step *= 0.5;
                    offset = -step;
                }
                if (!accepted) break;
            }
            if (polish) LimitRowSteps(xyz, x, cells, normals, start, initial, sign, lines, rim);
            List<int> moved = Enumerable.Range(start, xyz.Length - start).Where(i => scale[i] > 0 && x[i] != xyz[i]).ToList();
            if (polish && moved.Count == 0) return;
            double baseline = polish ? GetSurfaceQuality(surface, xyz, uv, cells, out _, out _) : 0;
            double ratioLimit = 3.5;
            if (polish)
            {
                double old = GetMaxEdgeRatio(xyz.Take(start).ToArray(), xyz.Skip(start).ToArray(), cells);
                ratioLimit = Math.Min(ratioLimit, 1.08 * old);
            }
            double[][] optimum = x;
            double[][] trialUv = null;
            bool Project(double step)
            {
                if (curves != null || polish)
                {
                    x = xyz.Select(point => (double[])point.Clone()).ToArray();
                    for (int i = 0; i < x.Length; i++)
                        for (int k = 0; k < 3; k++) x[i][k] += step * (optimum[i][k] - xyz[i][k]);
                }
                trialUv = (double[][])uv.Clone();
                double[][] trialNormals = (double[][])normals.Clone();
                if (GmshQuadSurface.PlaceByParameters(surface, x, trialUv, trialNormals, moved, xyz).Count > 0) return false;
                if (curves != null)
                {
                    foreach (var curve in curves)
                    {
                        int[] row = curve.Nodes;
                        double[] values = new double[row.Length - 2];
                        for (int j = 1; j + 1 < row.Length; j++)
                        {
                            int i = row[j];
                            double t = axes[i] == null ? 0 : Dot(axes[i], x[i]) - Dot(axes[i], xyz[i]);
                            int other = t < 0 ? j - 1 : j + 1;
                            double length = GetDistance(xyz[i], xyz[row[other]]);
                            double fraction = length > 0 ? Math.Min(0.44, Math.Abs(t) / length) : 0;
                            double u = curve.Parameters[j];
                            values[j - 1] = u + fraction * (curve.Parameters[other] - u);
                        }
                        GmshCommon.Gmsh.Model.GetValue(1, curve.Edge, values, out double[] points);
                        if (points.Length != 3 * values.Length) return false;
                        for (int j = 1; j + 1 < row.Length; j++)
                            for (int k = 0; k < 3; k++) x[row[j]][k] = points[3 * (j - 1) + k];
                    }
                    double[][] surfaceUv = GmshThreeBlockMesher.GetParametricCoordinates(surface, x.Take(start).ToList());
                    Array.Copy(surfaceUv, trialUv, start);
                }
                double after = QuadSmoothing.GetSpaceMinScaledJacobian(x, trialNormals, cells, sign);
                double loss = polish ? 1E-10 : curves == null ? 0 : 0.008;
                if (repair)
                {
                    return after >= Math.Min(0.65, initial - 0.05);
                }
                if (!(after >= initial - loss)) return false;
                if (polish && !ImprovesRows(xyz, x, lines, allowed)) return false;
                if (polish)
                {
                    for (int i = start; i < x.Length; i++)
                        if (optimum[i] == xyz[i]) x[i] = xyz[i];
                    if (!LimitRowSteps(xyz, x, cells, normals, start, initial, sign, lines, rim, trialNormals)) return false;
                    double quality = GetSurfaceQuality(surface, x, trialUv, cells, out int folds, out double turn);
                    double rate = GmshCommon.Gmsh.Option.GetNumber("Mesh.MeshSizeFromCurvature");
                    if (folds > 0 || !(quality >= baseline) || rate > 0 && turn > 1.5 * 360 / rate) return false;
                    double[] inside = trialUv.Skip(start).SelectMany(p => p).ToArray();
                    if (GmshCommon.Gmsh.Model.IsInside(2, surface, inside, true) != x.Length - start) return false;
                }
                if (GetMaxEdgeRatio(x.Take(start).ToArray(), x.Skip(start).ToArray(), cells) > ratioLimit) return false;
                return true;
            }
            if (!Project(1) && (curves == null && !polish || !Project(0.5) && !Project(0.25))) return;
            Array.Copy(x, begin, xyz, begin, xyz.Length - begin);
            Array.Copy(trialUv, begin, uv, begin, xyz.Length - begin);
        }
        private static bool ImprovesRows(double[][] before, double[][] after, List<(int A, int B, int C)> lines,
                                         double[] allowed)
        {
            // Judge the projected mesh. Local backtracking can leave a new spacing jump
            // on the next row even if it removed the original kink.
            double Energy(double[][] points, out int jumps)
            {
                double sum = 0;
                jumps = 0;
                for (int i = 0; i < lines.Count; i++)
                {
                    var line = lines[i];
                    double[] a = points[line.A], b = points[line.B], c = points[line.C];
                    double u = GetDistance(a, b), w = GetDistance(c, b);
                    if (!(u * w > 0)) return double.PositiveInfinity;
                    if (Math.Max(u, w) > 2 * Math.Min(u, w)) jumps++;
                    double turn = 0;
                    for (int j = 0; j < 3; j++) turn += (a[j] - b[j]) * (c[j] - b[j]);
                    double excess = Math.Max(0, allowed[i] + turn / (u * w));
                    sum += excess * excess;
                }
                return sum;
            }
            double old = Energy(before, out int previous), current = Energy(after, out int next);
            return current < 0.95 * old && next <= previous;
        }
        private static double[] GetRowTurns(double[][] xyz, int[][] cells, int start, List<int>[] incident,
                                            List<(int A, int B, int C)> lines)
        {
            // In the first row the run parallel to a curved wall is supposed to turn.
            // Keep the normal run straight, but allow the other one to follow the rim.
            double[] turns = new double[xyz.Length];
            for (int i = 0; i < start; i++)
            {
                if (incident[i].Count != 2) continue;
                int[] q = cells[incident[i][0]], r = cells[incident[i][1]];
                int j = Array.IndexOf(q, i), k = Array.IndexOf(r, i);
                int a = q[(j + 1) % 4], b = r[(k + 1) % 4];
                int inner = a >= start ? a : b;
                if (a >= start) a = q[(j + 3) % 4];
                if (b >= start) b = r[(k + 3) % 4];
                if (inner < start || a >= start || b >= start || a == b || Array.IndexOf(r, inner) < 0) continue;
                double u = GetDistance(xyz[a], xyz[i]), w = GetDistance(xyz[b], xyz[i]);
                double h = 0;
                for (int l = 0; l < 3; l++) h += (xyz[a][l] - xyz[i][l]) * (xyz[i][l] - xyz[b][l]);
                if (u * w > 0) turns[inner] = Math.Acos(Math.Min(1, Math.Max(0.5, h / (u * w))));
            }
            double[] allowed = new double[lines.Count];
            int bent = 0;
            for (int j = 0; j < lines.Count; j++)
            {
                var line = lines[j];
                double arc = line.A >= start && line.C >= start ? turns[line.B] : 0;
                allowed[j] = Math.Cos(0.226 + 0.67 * arc);
                double u = GetDistance(xyz[line.A], xyz[line.B]), w = GetDistance(xyz[line.C], xyz[line.B]);
                double h = 0;
                for (int l = 0; l < 3; l++) h += (xyz[line.A][l] - xyz[line.B][l]) * (xyz[line.B][l] - xyz[line.C][l]);
                if (h < Math.Cos(0.42 + arc) * u * w) bent++;
            }
            return bent < Math.Max(4, lines.Count / 35) ? null : allowed;
        }
        private static bool LimitRowSteps(double[][] xyz, double[][] x, int[][] cells, double[][] normals, int start,
                                          double initial, double sign, List<(int A, int B, int C)> lines,
                                          List<(int Wall, int Inner, double[] Tangent, int A, int B)> rim,
                                          double[][] projected = null)
        {
            // Shorten the step locally when straightening a row would pinch a corner
            // elsewhere. A poor cell in one ligament must not freeze the entire surface.
            bool[] limitStep = new bool[xyz.Length];
            for (int pass = 0; pass < 12; pass++)
            {
                bool changed = false;
                foreach (var wall in rim)
                {
                    int i = wall.Inner, b = wall.Wall;
                    double before = 0, after = 0;
                    for (int k = 0; k < 3; k++)
                    {
                        before += wall.Tangent[k] * (xyz[i][k] - xyz[b][k]);
                        after += wall.Tangent[k] * (x[i][k] - x[b][k]);
                    }
                    double original = Math.Abs(before) / GetDistance(xyz[b], xyz[i]);
                    double limit = Math.Max(0.10, original + 0.008) + (projected == null ? 0 : 0.009);
                    if (Math.Abs(after) <= limit * GetDistance(x[b], x[i])) continue;
                    limitStep[i] = true;
                }
                foreach (var line in lines)
                {
                    double u = GetDistance(x[line.A], x[line.B]), w = GetDistance(x[line.C], x[line.B]);
                    if (Math.Max(u, w) < (projected == null ? 1.982 : 2) * Math.Min(u, w)) continue;
                    double m = GetDistance(xyz[line.A], xyz[line.B]), n = GetDistance(xyz[line.C], xyz[line.B]);
                    if (Math.Max(u, w) * Math.Min(m, n) <= Math.Max(m, n) * Math.Min(u, w)) continue;
                    limitStep[line.A] = limitStep[line.B] = limitStep[line.C] = true;
                }
                foreach (int[] q in cells)
                {
                    double lo = double.MaxValue, hi = 0;
                    for (int j = 0; j < 4; j++)
                    {
                        double len = GetDistance(x[q[j]], x[q[(j + 1) % 4]]);
                        lo = Math.Min(lo, len);
                        hi = Math.Max(hi, len);
                    }
                    if (projected == null && hi > 3.12 * lo)
                    {
                        foreach (int k in q) limitStep[k] = true;
                    }
                    for (int j = 0; j < 4; j++)
                    {
                        double quality = GmshQuadMesher.GetSpaceScaledJacobian(q, j, x, projected ?? normals, sign);
                        if (quality >= Math.Max(0.806, initial + 0.006)) continue;
                        double old = GmshQuadMesher.GetSpaceScaledJacobian(q, j, xyz, normals, sign);
                        if (projected != null && quality >= Math.Min(0.8, old - 0.04)) continue;
                        if (quality >= old + 0.0004 ||
                            quality >= Math.Max(initial + 0.006, Math.Min(0.805, old - 0.034))) continue;
                        for (int k = 0; k < 4; k++)
                        {
                            int i = q[k];
                            if (i < start || x[i] == xyz[i]) continue;
                            limitStep[i] = true;
                        }
                        break;
                    }
                }
                for (int i = start; i < x.Length; i++)
                {
                    if (!limitStep[i] || x[i] == xyz[i]) continue;
                    if (projected != null) return false;
                    changed = true;
                    if (pass >= 5) x[i] = xyz[i];
                    else
                        for (int j = 0; j < 3; j++) x[i][j] = (x[i][j] + xyz[i][j]) / 2;
                    limitStep[i] = false;
                }
                if (!changed) break;
            }
            return true;
        }
        //
        internal static double GetMaxEdgeRatio(double[][] boundary, double[][] inner, int[][] quads)
        {
            double[][] xyz = boundary.Concat(inner).ToArray();
            double ratio = 1;
            foreach (int[] quad in quads)
            {
                double shortest = double.MaxValue;
                double longest = 0;
                for (int i = 0; i < quad.Length; i++)
                {
                    double length = GetDistance(xyz[quad[i]], xyz[quad[(i + 1) % quad.Length]]);
                    shortest = Math.Min(shortest, length);
                    longest = Math.Max(longest, length);
                }
                if (!(shortest > 0)) return double.PositiveInfinity;
                ratio = Math.Max(ratio, longest / shortest);
            }
            return ratio;
        }
        private void Mirror()
        {
            for (int i = 0; i < _uv.Length; i++) _uv[i] = new double[] { _uv[i][0], -_uv[i][1] };
            for (int t = 0; t < _triangles.Length; t++)
                _triangles[t] = new int[] { _triangles[t][0], _triangles[t][2], _triangles[t][1] };
            BuildGrid();
        }
        private void BuildGrid()
        {
            double[] min = new double[] { double.MaxValue, double.MaxValue };
            double[] max = new double[] { double.MinValue, double.MinValue };
            foreach (var point in _uv)
            {
                for (int d = 0; d < 2; d++)
                {
                    min[d] = Math.Min(min[d], point[d]);
                    max[d] = Math.Max(max[d], point[d]);
                }
            }
            double width = Math.Max(max[0] - min[0], 1E-12);
            double height = Math.Max(max[1] - min[1], 1E-12);
            int numOfCells = Math.Max(1, _triangles.Length / 2);
            _gridCellSize = Math.Sqrt(width * height / numOfCells);
            _gridNumOfColumns = Math.Max(1, Math.Min(1000, (int)Math.Ceiling(width / _gridCellSize)));
            _gridNumOfRows = Math.Max(1, Math.Min(1000, (int)Math.Ceiling(height / _gridCellSize)));
            _gridCellSize = Math.Max(width / _gridNumOfColumns, height / _gridNumOfRows);
            _gridMin = min;
            _gridTriangles = new List<int>[_gridNumOfColumns * _gridNumOfRows];
            for (int i = 0; i < _gridTriangles.Length; i++) _gridTriangles[i] = new List<int>();
            for (int t = 0; t < _triangles.Length; t++)
            {
                double[] a = _uv[_triangles[t][0]];
                double[] b = _uv[_triangles[t][1]];
                double[] c = _uv[_triangles[t][2]];
                int c0 = GetCell(Math.Min(a[0], Math.Min(b[0], c[0])), min[0], _gridNumOfColumns);
                int c1 = GetCell(Math.Max(a[0], Math.Max(b[0], c[0])), min[0], _gridNumOfColumns);
                int r0 = GetCell(Math.Min(a[1], Math.Min(b[1], c[1])), min[1], _gridNumOfRows);
                int r1 = GetCell(Math.Max(a[1], Math.Max(b[1], c[1])), min[1], _gridNumOfRows);
                for (int r = r0; r <= r1; r++)
                {
                    for (int col = c0; col <= c1; col++) _gridTriangles[r * _gridNumOfColumns + col].Add(t);
                }
            }
        }
        private int GetCell(double value, double min, int numOfCells)
        {
            return Math.Max(0, Math.Min(numOfCells - 1, (int)((value - min) / _gridCellSize)));
        }
        /// <summary>
        /// Of the triangles, the one the point lies in, or else the one it lies nearest to, with the barycentric
        /// coordinates of the point in it.
        /// </summary>
        private int[] FindTriangle(IEnumerable<int> triangleIds, double[] uv, out double[] weights)
        {
            weights = null;
            int[] best = null;
            double bestMin = double.MinValue;
            foreach (var t in triangleIds)
            {
                int[] tri = _triangles[t];
                double[] w = GetBarycentric(_uv[tri[0]], _uv[tri[1]], _uv[tri[2]], uv);
                if (w == null) continue;
                double minWeight = Math.Min(w[0], Math.Min(w[1], w[2]));
                if (minWeight > bestMin)
                {
                    bestMin = minWeight;
                    best = tri;
                    weights = w;
                    if (minWeight >= 0) break;
                }
            }
            if (best != null && bestMin < 0)
            {
                // Outside every triangle: the nearest point of the nearest triangle
                weights = GetClosestWeights(_uv[best[0]], _uv[best[1]], _uv[best[2]], uv);
            }
            return best;
        }
        private static double[] Interpolate(int[] tri, double[] weights, double[][] values)
        {
            int dimension = values[tri[0]].Length;
            double[] result = new double[dimension];
            for (int k = 0; k < 3; k++)
            {
                for (int d = 0; d < dimension; d++) result[d] += weights[k] * values[tri[k]][d];
            }
            return result;
        }
        private static double[] GetBarycentric(double[] a, double[] b, double[] c, double[] p)
        {
            double det = (b[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (b[1] - a[1]);
            if (det == 0) return null;
            double wb = ((p[0] - a[0]) * (c[1] - a[1]) - (c[0] - a[0]) * (p[1] - a[1])) / det;
            double wc = ((b[0] - a[0]) * (p[1] - a[1]) - (p[0] - a[0]) * (b[1] - a[1])) / det;
            return new double[] { 1 - wb - wc, wb, wc };
        }
        /// <summary>
        /// The barycentric coordinates of the point of the triangle nearest to the point, in any dimension.
        /// </summary>
        private static double[] GetClosestWeights(double[] a, double[] b, double[] c, double[] p)
        {
            int dimension = a.Length;
            double[] ab = new double[dimension];
            double[] ac = new double[dimension];
            double[] ap = new double[dimension];
            for (int d = 0; d < dimension; d++)
            {
                ab[d] = b[d] - a[d];
                ac[d] = c[d] - a[d];
                ap[d] = p[d] - a[d];
            }
            double d1 = Dot(ab, ap);
            double d2 = Dot(ac, ap);
            if (d1 <= 0 && d2 <= 0) return new double[] { 1, 0, 0 };
            double[] bp = new double[dimension];
            for (int d = 0; d < dimension; d++) bp[d] = p[d] - b[d];
            double d3 = Dot(ab, bp);
            double d4 = Dot(ac, bp);
            if (d3 >= 0 && d4 <= d3) return new double[] { 0, 1, 0 };
            double vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                double v = d1 / (d1 - d3);
                return new double[] { 1 - v, v, 0 };
            }
            double[] cp = new double[dimension];
            for (int d = 0; d < dimension; d++) cp[d] = p[d] - c[d];
            double d5 = Dot(ab, cp);
            double d6 = Dot(ac, cp);
            if (d6 >= 0 && d5 <= d6) return new double[] { 0, 0, 1 };
            double vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                double w = d2 / (d2 - d6);
                return new double[] { 1 - w, 0, w };
            }
            double va = d3 * d6 - d5 * d4;
            if (va <= 0 && (d4 - d3) >= 0 && (d5 - d6) >= 0)
            {
                double w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
                return new double[] { 0, 1 - w, w };
            }
            double denominator = va + vb + vc;
            if (!(Math.Abs(denominator) > 0)) return new double[] { 1, 0, 0 };
            double vv = vb / denominator;
            double ww = vc / denominator;
            return new double[] { 1 - vv - ww, vv, ww };
        }
        private static double Dot(double[] a, double[] b)
        {
            double sum = 0;
            for (int d = 0; d < a.Length; d++) sum += a[d] * b[d];
            return sum;
        }
        /// <summary>
        /// The points of the triangle in a frame of its plane, the first at the origin and the second on the first axis.
        /// </summary>
        private static double[][] GetLocalPoints(double[] p0, double[] p1, double[] p2)
        {
            double[] e1 = new double[] { p1[0] - p0[0], p1[1] - p0[1], p1[2] - p0[2] };
            double[] f = new double[] { p2[0] - p0[0], p2[1] - p0[1], p2[2] - p0[2] };
            double length = Math.Sqrt(Dot(e1, e1));
            if (!(length > 0)) return new double[][] { new double[2], new double[2], new double[2] };
            for (int d = 0; d < 3; d++) e1[d] /= length;
            double along = Dot(f, e1);
            double[] across = new double[] { f[0] - along * e1[0], f[1] - along * e1[1], f[2] - along * e1[2] };
            double height = Math.Sqrt(Dot(across, across));
            return new double[][] { new double[] { 0, 0 }, new double[] { length, 0 }, new double[] { along, height } };
        }
        private static double GetCross(double[][] p)
        {
            return (p[1][0] - p[0][0]) * (p[2][1] - p[0][1]) - (p[2][0] - p[0][0]) * (p[1][1] - p[0][1]);
        }
        /// <summary>
        /// The singular values of the linear map that takes the local points of a triangle to its points in the chart.
        /// </summary>
        private static void GetSingularValues(double[][] local, double[][] chart, out double sigmaMax,
                                              out double sigmaMin)
        {
            double a11 = local[1][0] - local[0][0];
            double a21 = local[1][1] - local[0][1];
            double a12 = local[2][0] - local[0][0];
            double a22 = local[2][1] - local[0][1];
            double det = a11 * a22 - a12 * a21;
            double b11 = chart[1][0] - chart[0][0];
            double b21 = chart[1][1] - chart[0][1];
            double b12 = chart[2][0] - chart[0][0];
            double b22 = chart[2][1] - chart[0][1];
            // J = B A^-1
            double i11 = a22 / det;
            double i12 = -a12 / det;
            double i21 = -a21 / det;
            double i22 = a11 / det;
            double j11 = b11 * i11 + b12 * i21;
            double j12 = b11 * i12 + b12 * i22;
            double j21 = b21 * i11 + b22 * i21;
            double j22 = b21 * i12 + b22 * i22;
            double e = 0.5 * (j11 + j22);
            double f = 0.5 * (j11 - j22);
            double g = 0.5 * (j21 + j12);
            double h = 0.5 * (j21 - j12);
            double q = Math.Sqrt(e * e + h * h);
            double r = Math.Sqrt(f * f + g * g);
            sigmaMax = q + r;
            sigmaMin = Math.Abs(q - r);
        }
        /// <summary>
        /// The points projected on the plane of their two widest principal directions, turned and scaled so that the
        /// first pin lies at the origin and the second on the first axis at the given distance.
        /// </summary>
        private static double[][] GetStart(double[][] xyz, int pinA, int pinB, double pinDistance)
        {
            double[][] frame = SubmapFaceDetector.GetPlaneFrame(xyz.ToList());
            double[][] uv = new double[xyz.Length][];
            for (int i = 0; i < xyz.Length; i++)
            {
                uv[i] = frame == null ? new double[] { xyz[i][0], xyz[i][1] } :
                                        SubmapFaceDetector.ToPlane(frame, xyz[i]);
            }
            double dx = uv[pinB][0] - uv[pinA][0];
            double dy = uv[pinB][1] - uv[pinA][1];
            double length2 = dx * dx + dy * dy;
            if (!(length2 > 0)) return uv.Select(p => new double[] { 0.0, 0.0 }).ToArray();
            // z' = (z - zA) * d / (zB - zA), in complex numbers
            double cr = pinDistance * dx / length2;
            double ci = -pinDistance * dy / length2;
            double[] origin = uv[pinA];
            double[][] start = new double[xyz.Length][];
            for (int i = 0; i < xyz.Length; i++)
            {
                double x = uv[i][0] - origin[0];
                double y = uv[i][1] - origin[1];
                start[i] = new double[] { x * cr - y * ci, x * ci + y * cr };
            }
            start[pinA] = new double[] { 0, 0 };
            start[pinB] = new double[] { pinDistance, 0 };
            return start;
        }
        /// <summary>
        /// Solves the symmetric positive definite system by conjugate gradients preconditioned by its diagonal, the
        /// pinned unknowns kept; x holds the start and the solution.
        /// </summary>
        private static bool SolveConjugateGradients(Dictionary<int, double>[] rows, double[] rhs, bool[] pinned,
                                                    double[] x)
        {
            int n = rhs.Length;
            int[][] columns = rows.Select(row => row.Keys.ToArray()).ToArray();
            double[][] values = rows.Select(row => row.Values.ToArray()).ToArray();
            double[] diagonal = new double[n];
            for (int i = 0; i < n; i++)
            {
                double value;
                diagonal[i] = rows[i].TryGetValue(i, out value) && value > 0 ? value : 1;
            }
            Func<double[], double[]> multiply = vector =>
            {
                double[] result = new double[n];
                for (int i = 0; i < n; i++)
                {
                    if (pinned[i]) continue;
                    double sum = 0;
                    int[] cols = columns[i];
                    double[] vals = values[i];
                    for (int k = 0; k < cols.Length; k++) sum += vals[k] * vector[cols[k]];
                    result[i] = sum;
                }
                return result;
            };
            double[] free = new double[n];
            for (int i = 0; i < n; i++) free[i] = pinned[i] ? 0 : x[i];
            double[] ax = multiply(free);
            double[] r = new double[n];
            double rhsNorm = 0;
            for (int i = 0; i < n; i++)
            {
                if (pinned[i]) continue;
                r[i] = rhs[i] - ax[i];
                rhsNorm += rhs[i] * rhs[i];
            }
            rhsNorm = Math.Sqrt(rhsNorm);
            if (!(rhsNorm > 0)) rhsNorm = 1;
            double[] z = new double[n];
            for (int i = 0; i < n; i++) z[i] = pinned[i] ? 0 : r[i] / diagonal[i];
            double[] p = (double[])z.Clone();
            double rz = Dot(r, z);
            int maxIterations = Math.Max(1000, 4 * n);
            for (int iteration = 0; iteration < maxIterations; iteration++)
            {
                if (Math.Sqrt(Dot(r, r)) <= SolverTolerance * rhsNorm) break;
                double[] ap = multiply(p);
                double pap = Dot(p, ap);
                if (!(pap > 0)) return false;
                double alpha = rz / pap;
                for (int i = 0; i < n; i++)
                {
                    if (pinned[i]) continue;
                    free[i] += alpha * p[i];
                    r[i] -= alpha * ap[i];
                }
                for (int i = 0; i < n; i++) z[i] = pinned[i] ? 0 : r[i] / diagonal[i];
                double rzNew = Dot(r, z);
                double beta = rzNew / rz;
                rz = rzNew;
                for (int i = 0; i < n; i++) p[i] = pinned[i] ? 0 : z[i] + beta * p[i];
            }
            for (int i = 0; i < n; i++)
            {
                if (!pinned[i]) x[i] = free[i];
            }
            return Math.Sqrt(Dot(r, r)) <= 1E-6 * rhsNorm;
        }
        private static bool GetElementSize(int elementType, out int numOfNodes, out int numOfCorners)
        {
            switch (elementType)
            {
                case 2: numOfNodes = 3; numOfCorners = 3; return true;
                case 3: numOfNodes = 4; numOfCorners = 4; return true;
                case 9: numOfNodes = 6; numOfCorners = 3; return true;
                case 10: numOfNodes = 9; numOfCorners = 4; return true;
                case 16: numOfNodes = 8; numOfCorners = 4; return true;
                default: numOfNodes = 0; numOfCorners = 0; return false;
            }
        }
        private static Tuple<double, double, double> GetKey(double[] point)
        {
            return new Tuple<double, double, double>(point[0], point[1], point[2]);
        }
        private static double GetDistance(double[] a, double[] b)
        {
            double sum = 0;
            for (int d = 0; d < a.Length; d++) sum += (b[d] - a[d]) * (b[d] - a[d]);
            return Math.Sqrt(sum);
        }
        private static double GetSignedArea(List<double[]> polygon)
        {
            double area = 0;
            for (int i = 0; i < polygon.Count; i++)
            {
                double[] a = polygon[i];
                double[] b = polygon[(i + 1) % polygon.Count];
                area += a[0] * b[1] - b[0] * a[1];
            }
            return 0.5 * area;
        }
    }
}
