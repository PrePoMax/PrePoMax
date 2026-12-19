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

namespace CaeMesh
{
    /// <summary>
    /// Separate perforated lobes before searching for a lattice. Prefer normal cuts through offset shoulders.
    /// Both halves keep the original CAD edges and reference the same new segment by its two end vertices.
    /// </summary>
    internal static partial class PatchNeckPartition
    {
        // Variables                                                                                                                
        public const int Cut = -1;
        private const int MaxEdges = 256;


        // Methods                                                                                                                  
        public static SubmapFace[] Split(FeMesh mesh, VisualizationData vis, int index, int faceId, double tolerance,
                                         Func<int, int> edgeId, bool windowsOnly = false)
        {
            int n = TransfiniteFaceDetector.GetBoundaryEdgeIds(vis, index).Length;
            // Give ordinary faces their normal mapping first. Only try windows on the remaining faces.
            if (n < 7 || n > MaxEdges || windowsOnly != (n <= PatchPartition.MaxNumOfLoopEdges)) return null;
            double[][][][] loops = PatchFaceDetector.GetPlaneLoops(mesh, vis, index, new Dictionary<int, int[]>(),
                out int[][] edges, out int[][] vertices, out _, out _, MaxEdges);
            if (loops == null || loops.Length < 2) return null;
            for (int i = 0; i < edges.Length; i++) edges[i] = edges[i].Select(edgeId).ToArray();
            List<SubmapFace> regions = new List<SubmapFace>();
            int station = int.MinValue / 2;
            if (!windowsOnly) Divide(faceId, loops, edges, vertices, tolerance, 0, regions, ref station);
            else
            {
                SubmapFace[] pieces = SplitWindow(faceId, loops, edges, vertices, tolerance, ref station);
                if (pieces != null) regions.AddRange(pieces);
            }
            if (regions.Count < 2 || !regions.Any(region => region.EdgeDirections != null)) return null;
            return regions.ToArray();
        }
        private static void Divide(int faceId, double[][][][] loops, int[][] edges, int[][] vertices, double tolerance,
                                   int depth, List<SubmapFace> regions, ref int station, bool fromWeb = false)
        {
            double[][][] rim = loops[0];
            int n = rim.Length;
            double[] angles = PatchFaceDetector.GetLoopAnglesDeg(rim);
            double best = double.MaxValue;
            int first = -1;
            int last = -1;
            if (loops.Length >= 3 && depth < 8)
            {
                for (int i = 0; i < n; i++)
                {
                    if (angles[i] < 225) continue;
                    for (int j = i + 2; j < n && j - i < n - 1; j++)
                    {
                        if (angles[j] < 225) continue;
                        double[] a = rim[i][0];
                        double[] b = rim[j][0];
                        double length = PatchPiece.GetDistance(a, b);
                        if (!(length > 0 && length < best)) continue;
                        double start = Deviation(rim, i, b, angles[i]);
                        double end = Deviation(rim, j, a, angles[j]);
                        double error = start + end;
                        double cost = length * (1 + error / 60);
                        if (!(cost < best) || !Visible(loops, i, j, length)) continue;
                        double[][][] side = Slice(rim, i, j, new double[][] { b, a });
                        double area = PatchFaceDetector.GetSignedArea(side);
                        bool small = Math.Min(area, PatchFaceDetector.GetSignedArea(rim) - area) < 1.5 * length * length;
                        int holes = 0;
                        for (int k = 1; k < loops.Length; k++) if (Contains(side, loops[k][0][0])) holes++;
                        if (holes == 0 || holes == loops.Length - 1)
                        {
                            // A crossbar bounded by two web cuts may have no holes of its own.
                            if (!fromWeb || error > 1E-5) continue;
                            int[] empty = holes == 0 ? Slice(edges[0], i, j, Cut) : Slice(edges[0], j, i, Cut);
                            if (empty.Count(e => e == Cut) < 3) continue;
                        }
                        else if (small) continue;
                        best = cost;
                        first = i;
                        last = j;
                    }
                }
            }
            // After separating a frame the opposite shoulder can lack a matching reflex corner.
            bool projectShoulder = fromWeb && first < 0 && loops.Length >= 3 && depth < 8 && edges[0].Count(e => e == Cut) == 2;
            if (projectShoulder)
            {
                Project(loops, edges, vertices, angles, ref first, ref last);
                rim = loops[0];
            }
            if (first < 0)
            {
                SubmapFace region = Classify(faceId, loops, edges, vertices, tolerance, false, fromWeb);
                SubmapFace[] pieces = region.EdgeDirections == null || depth == 0
                    ? SplitWindow(faceId, loops, edges, vertices, tolerance, ref station) : null;
                if (pieces != null) regions.AddRange(pieces);
                else if (depth > 0) regions.Add(region);
                return;
            }
            // Offset shoulders give a short diagonal. Continue the shoulder onto the opposite straight
            // wall if it separates exactly the same holes without leaving a sliver at the receiving end.
            if (!projectShoulder && (Deviation(rim, first, rim[last][0], angles[first]) > 5 ||
                                     Deviation(rim, last, rim[first][0], angles[last]) > 5))
            {
                SubmapFace[] webs = SplitWeb(faceId, loops, edges, vertices, tolerance, depth, ref station);
                if (webs != null)
                {
                    regions.AddRange(webs);
                    return;
                }
                Project(loops, edges, vertices, angles, ref first, ref last);
                rim = loops[0];
            }
            // Each intact hole belongs to exactly one side of the chord.
            double[][][] left = Slice(rim, first, last, new double[][] { rim[last][0], rim[first][0] });
            for (int s = 0; s < 2; s++)
            {
                int i = s == 0 ? first : last;
                int j = s == 0 ? last : first;
                double[][][] side = s == 0 ? left : Slice(rim, i, j, new[] { rim[j][0], rim[i][0] });
                List<double[][][]> child = new List<double[][][]> { side };
                List<int[]> ids = new List<int[]> { Slice(edges[0], i, j, Cut) };
                List<int[]> nodes = new List<int[]> { Slice(vertices[0], i, j, vertices[0][j]) };
                for (int k = 1; k < loops.Length; k++)
                {
                    if (Contains(left, loops[k][0][0]) != (s == 0)) continue;
                    child.Add(loops[k]);
                    ids.Add(edges[k]);
                    nodes.Add(vertices[k]);
                }
                Divide(faceId, child.ToArray(), ids.ToArray(), nodes.ToArray(), tolerance, depth + 1, regions, ref station, fromWeb);
            }
        }
        private static void Project(double[][][][] loops, int[][] edges, int[][] vertices, double[] angles,
                                    ref int first, ref int last)
        {
            double[][][] rim = loops[0];
            int n = rim.Length;
            // With no prescribed chord, look for a normal that isolates a single perforated pad.
            bool open = first < 0;
            double length = open ? 0 : PatchPiece.GetDistance(rim[first][0], rim[last][0]);
            double best = open ? double.MaxValue : 2.5 * length;
            int edge = -1;
            int start = -1;
            double[][][] selected = null;
            for (int k = 0; k < (open ? n : 2); k++)
            {
                int i = open ? k : k == 0 ? first : last;
                if (open && (angles[i] < 225 || vertices[0][i] < 0)) continue;
                int j = k == 0 ? last : first;
                double[] a = rim[i][0];
                double[][][] old = open ? null : Slice(rim, i, j, new[] { rim[j][0], a });
                for (int e = 0; e < n; e++)
                {
                    int next = (e + 1) % n;
                    if (e == i || next == i || edges[0][e] == Cut || vertices[0][e] < 0 || vertices[0][next] < 0 ||
                        Math.Abs(PatchPiece.GetTurnDeg(rim[e])) > 1E-5) continue;
                    double[] b = rim[e][0];
                    double[] c = rim[next][0];
                    double[] axis = PatchPiece.GetDirection(b, c);
                    double t = (a[0] - b[0]) * axis[0] + (a[1] - b[1]) * axis[1];
                    double span = PatchPiece.GetDistance(b, c);
                    if (open && edges[0][(e + n - 1) % n] != Cut && edges[0][next] != Cut) continue;
                    double[] p = new[] { b[0] + t * axis[0], b[1] + t * axis[1] };
                    double distance = PatchPiece.GetDistance(a, p);
                    if (Math.Min(t, span - t) < 0.2 * (open ? distance : length)) continue;
                    if (!(distance > 0 && distance < best) || Deviation(rim, i, p, angles[i]) > 5) continue;
                    double[][][] split = Insert(rim, e, new[] { p, c });
                    split[e] = new[] { b, p };
                    int anchor = i > e ? i + 1 : i;
                    loops[0] = split;
                    bool clear = Visible(loops, anchor, e + 1, distance);
                    loops[0] = rim;
                    if (!clear) continue;
                    double[][][] side = Slice(split, anchor, e + 1, new[] { p, a });
                    int holes = 0;
                    for (int h = 1; h < loops.Length; h++)
                    {
                        double[] point = loops[h][0][0];
                        bool inside = Contains(side, point);
                        if (inside) holes++;
                        if (!open && Contains(old, point) != inside) clear = false;
                    }
                    if (!clear || open && Math.Min(holes, loops.Length - 1 - holes) != 1) continue;
                    selected = split;
                    start = anchor;
                    edge = e;
                    best = distance;
                }
            }
            if (edge < 0) return;
            // Each source edge may have at most one temporary station. Its negative id survives the
            // renumbering of CAD vertices until the two children are built by GmshPatchRegions.
            loops[0] = selected;
            vertices[0] = Insert(vertices[0], edge, -edges[0][edge] - 1);
            edges[0] = Insert(edges[0], edge, edges[0][edge]);
            first = Math.Min(start, edge + 1);
            last = Math.Max(start, edge + 1);
        }
        private static T[] Insert<T>(T[] items, int after, T value)
        {
            T[] result = new T[items.Length + 1];
            Array.Copy(items, result, after + 1);
            result[after + 1] = value;
            Array.Copy(items, after + 1, result, after + 2, items.Length - after - 1);
            return result;
        }
        private static T[] Slice<T>(T[] loop, int start, int end, T closing)
        {
            T[] result = new T[(end - start + loop.Length) % loop.Length + 1];
            for (int k = 0; k < result.Length - 1; k++) result[k] = loop[(start + k) % loop.Length];
            result[result.Length - 1] = closing;
            return result;
        }
        // Prefer cuts that turn a concave corner into one square and one straight angle.
        private static double Deviation(double[][][] rim, int i, double[] target, double angle)
        {
            double[] a = rim[i][0];
            double[] u = PatchPiece.GetDirection(a, rim[i][1]);
            double[] v = PatchPiece.GetDirection(a, target);
            double alpha = Math.Atan2(u[0] * v[1] - u[1] * v[0], u[0] * v[0] + u[1] * v[1]) * 180 / Math.PI;
            if (alpha < 0) alpha += 360;
            double beta = angle - alpha;
            if (Math.Min(alpha, beta) < 60 || Math.Max(alpha, beta) > 210) return double.PositiveInfinity;
            return Math.Abs(90 - Math.Min(alpha, beta));
        }
        private static bool Contains(double[][][] rim, double[] p)
        {
            bool inside = false;
            foreach (double[][] line in rim)
            {
                for (int k = 1; k < line.Length; k++)
                {
                    double[] a = line[k - 1];
                    double[] b = line[k];
                    if ((a[1] > p[1]) != (b[1] > p[1]) &&
                        p[0] < a[0] + (b[0] - a[0]) * (p[1] - a[1]) / (b[1] - a[1])) inside = !inside;
                }
            }
            return inside;
        }
        private static bool Visible(double[][][][] loops, int i, int j, double length)
        {
            double[] a = loops[0][i][0];
            double[] b = loops[0][j][0];
            return Clear(loops, a, b, length);
        }
        private static bool Clear(double[][][][] loops, double[] a, double[] b, double length)
        {
            double[] u = PatchPiece.GetDirection(a, b);
            double eps = 1E-7 * length;
            foreach (double[][][] loop in loops)
            {
                for (int e = 0; e < loop.Length; e++)
                {
                    double[][] line = loop[e];
                    for (int k = 1; k < line.Length; k++)
                    {
                        double x = line[k - 1][0] - a[0];
                        double y = line[k - 1][1] - a[1];
                        double dx = line[k][0] - a[0];
                        double dy = line[k][1] - a[1];
                        double h = u[0] * y - u[1] * x;
                        double g = u[0] * dy - u[1] * dx;
                        if (Math.Min(h, g) > eps || Math.Max(h, g) < -eps) continue;
                        double t = u[0] * x + u[1] * y;
                        double w = u[0] * dx + u[1] * dy;
                        if (Math.Max(t, w) < -eps || Math.Min(t, w) > length + eps) continue;
                        if (Math.Abs(h - g) <= eps)
                        {
                            if (Math.Max(t, w) <= eps || Math.Min(t, w) >= length - eps) continue;
                            return false;
                        }
                        double crossing = t + (w - t) * h / (h - g);
                        if (crossing > eps && crossing < length - eps) return false;
                    }
                }
            }
            return true;
        }
        // Use the ordinary submap classifier in each region's own frame. Keep the boundary of a region
        // without logical directions so the free mesher can fill just that region.
        private static SubmapFace Classify(int id, double[][][][] loops, int[][] edges, int[][] vertices, double tolerance,
                                           bool rectangle, bool fromWeb = false)
        {
            double[][] frame = new double[][] { new double[3], new[] { 0d, 0, 1 }, new[] { 1d, 0, 0 }, new[] { 0d, 1, 0 } };
            SubmapFace[] holes = new SubmapFace[loops.Length - 1];
            double outerAngle = 0;
            int[] directions = null;
            int[] turns = null;
            double[] outerAngles = PatchFaceDetector.GetLoopAnglesDeg(loops[0]);
            // Several oblique interfaces on one block, or a chamfer on its original rim,
            // can force a whole row to run diagonally. Use the local free mesher on such a block.
            // The projected station can pass very close to a bore. Balancing all opposite sides of such
            // a block can force a single layer of long radial quads across the entire lug.
            // A pad isolated between two web cuts and a shoulder can balance its own rows.
            int cutCount = edges[0].Count(edge => edge == Cut);
            bool webPad = fromWeb && loops.Length == 2 && cutCount == 3;
            bool valid = rectangle || webPad || !vertices[0].Any(vertex => vertex < 0);
            int oblique = 0;
            for (int k = 0; k < outerAngles.Length; k++)
            {
                if (Math.Abs(outerAngles[k] - 90 * Math.Round(outerAngles[k] / 90)) <= 20) continue;
                if (edges[0][k] != Cut && edges[0][(k + outerAngles.Length - 1) % outerAngles.Length] != Cut) valid = false;
                else oblique++;
            }
            // Avoid coupling opposing row counts through a junction of independently sized strips.
            if (oblique > 2 || fromWeb && loops.Length == 1 && cutCount >= 3 && !rectangle) valid = false;
            for (int i = 0; i < loops.Length; i++)
            {
                double[][][] loop = loops[i];
                double[] angles = i == 0 ? outerAngles : PatchFaceDetector.GetLoopAnglesDeg(loop);
                List<double[]>[] lines = loop.Select(line => line.Select(p => new[] { p[0], p[1], 0d }).ToList()).ToArray();
                if (i > 0 && SubmapFaceDetector.IsRoundLoop(angles, lines, frame, tolerance, out bool unequal))
                {
                    holes[i - 1] = new SubmapFace(id, vertices[i], edges[i], new int[loop.Length], angles,
                                                  null, null, true, unequal);
                    continue;
                }
                double[] bends = loop.Select(PatchPiece.GetTurnDeg).ToArray();
                int[][] assignment = SubmapFaceDetector.GetLoopAssignments(angles, bends, i == 0 ? 4 : -4, tolerance)
                                                       .FirstOrDefault();
                if (assignment == null) valid = false;
                double angle = assignment == null ? 0 :
                    SubmapFaceDetector.GetFrameAngle(lines, assignment[0], assignment[1], frame);
                if (double.IsNaN(angle)) valid = false;
                if (i == 0)
                {
                    directions = assignment?[0];
                    turns = assignment?[1];
                    outerAngle = angle;
                }
                else
                {
                    double difference = (angle - outerAngle) * 180 / Math.PI;
                    int rotation = (int)Math.Round(difference / 90);
                    if (Math.Abs(difference - 90 * rotation) > SubmapFaceDetector.MaxHoleTurnDeviationDeg) valid = false;
                    int[] rotated = assignment?[0].Select(dir => (dir + rotation + 8) % 4).ToArray();
                    holes[i - 1] = new SubmapFace(id, vertices[i], edges[i], rotated, angles, assignment?[1]);
                }
            }
            return new SubmapFace(id, vertices[0], edges[0], valid ? directions : null, outerAngles, turns, holes);
        }
    }
}
