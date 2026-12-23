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
    internal static partial class PatchNeckPartition
    {
        // Static methods                                                                                                           
        // Search the extensions of straight window sides in the plane of the face. Work with
        // parallel cuts as a set. A lone connection opens a loop but does not produce two patches.
        private static SubmapFace[] SplitWindow(int id, double[][][][] loops, int[][] edges, int[][] vertices,
                                                double tolerance, ref int station)
        {
            double[][][] rim = loops[0];
            double[] corners = PatchFaceDetector.GetLoopAnglesDeg(rim);
            // Preserve a regular neck partition unless inclined sides prevent ordinary mapping.
            if (vertices[0].Any(vertex => vertex < 0) &&
                !corners.Any(angle => Math.Abs(angle - Math.Round(angle / 90) * 90) > 20)) return null;
            double best = 0;
            SubmapFace[] result = null;
            for (int h = 1; h < loops.Length; h++)
            {
                double[][][] window = loops[h];
                if (window.Length < 4) continue;
                double[] angles = PatchFaceDetector.GetLoopAnglesDeg(window);
                var axes = new List<double[]>();
                for (int j = 0; j < window.Length; j++)
                {
                    if (Math.Abs(PatchPiece.GetTurnDeg(window[j])) > 1E-5) continue;
                    double[] axis = PatchPiece.GetDirection(window[j][0], window[j].Last());
                    if (axes.Any(u => Parallel(axis, u))) continue;
                    axes.Add(axis);
                    var cuts = FindCuts(loops, edges[0], vertices[0], corners, h, angles, axis);
                    if (cuts.Count < 2) continue;
                    int candidate = station;
                    var pieces = WindowPieces(id, loops, edges, vertices, h, cuts, tolerance, ref candidate, out double score);
                    if (pieces == null || score <= best) continue;
                    best = score;
                    result = pieces;
                }
            }
            if (result != null) station -= result.Length;
            return result;
        }
        // The narrow path around an opening can run in two directions at the same corner.
        // Cut each adjoining web instead of projecting a shoulder through the entire pad.
        private static SubmapFace[] SplitWeb(int id, double[][][][] loops, int[][] edges, int[][] vertices,
                                             double tolerance, int depth, ref int station)
        {
            double[][][] rim = loops[0];
            double[] corners = PatchFaceDetector.GetLoopAnglesDeg(rim);
            for (int h = 1; h < loops.Length; h++)
            {
                double[][][] window = loops[h];
                if (window.Length < 4) continue;
                double[] angles = PatchFaceDetector.GetLoopAnglesDeg(window);
                for (int e = 0; e < window.Length; e++)
                {
                    int end = (e + 1) % window.Length;
                    if (Math.Abs(angles[e] - 270) > 5 || Math.Abs(angles[end] - 270) > 5 ||
                        Math.Abs(PatchPiece.GetTurnDeg(window[e])) > 1E-5) continue;
                    double[] a = window[e][0], b = window[end][0];
                    double span = PatchPiece.GetDistance(a, b);
                    double[] axis = PatchPiece.GetDirection(a, b);
                    // The window runs clockwise. A positive normal points into the material.
                    var cuts = new List<(int Corner, int Edge, double T, double[] Point)>();
                    double[][][] side = window;
                    int[] ids = edges[h], nodes = vertices[h];
                    int inserted = 0;
                    for (int j = 0; j < 2; j++)
                    {
                        double[] p = j == 0 ? a : b;
                        int sign = j == 0 ? 1 : -1;
                        int across = -1, along = -1;
                        double width = span / 3;
                        for (int i = 0; i < rim.Length; i++)
                        {
                            if (corners[i] < 225 || vertices[0][i] < 0) continue;
                            double[] q = rim[i][0];
                            double x = q[0] - p[0], y = q[1] - p[1];
                            double d = -sign * (axis[0] * x + axis[1] * y);
                            if (d <= 0 || d >= width || Math.Abs(axis[0] * y - axis[1] * x) > ParallelSine * d ||
                                Deviation(rim, i, p, corners[i]) > 5 || !Clear(loops, p, q, d)) continue;
                            across = i;
                            width = d;
                        }
                        if (across < 0) break;
                        double best = double.MaxValue;
                        double[] landing = null;
                        for (int i = 0; i < rim.Length; i++)
                        {
                            if (corners[i] < 225 || vertices[0][i] < 0 || i == across) continue;
                            double[] q = rim[i][0];
                            double x = q[0] - p[0], y = q[1] - p[1];
                            double t = axis[0] * x + axis[1] * y;
                            double gap = axis[0] * y - axis[1] * x;
                            if (!(gap > 0 && gap < span / 3 && sign * t >= -0.3 * gap &&
                                  Math.Abs(t) <= Math.Min(1.5 * width, 0.4 * span))) continue;
                            double[] foot = Math.Abs(t) <= 0.3 * gap ? p :
                                new[] { p[0] + t * axis[0], p[1] + t * axis[1] };
                            double distance = PatchPiece.GetDistance(q, foot);
                            double cost = distance + Math.Abs(t);
                            if (cost >= best || Deviation(rim, i, foot, corners[i]) > 18 ||
                                !Clear(loops, q, foot, distance)) continue;
                            along = i;
                            best = cost;
                            landing = foot;
                        }
                        if (along < 0) break;
                        int k = e + inserted;
                        if (landing != p)
                        {
                            side = Insert(side, k, new[] { landing, b });
                            side[k] = new[] { side[k][0], landing };
                            ids = Insert(ids, k, ids[k]);
                            nodes = Insert(nodes, k, station - inserted);
                            inserted++;
                        }
                        int corner = j == 0 ? e : (e + inserted + 1) % side.Length;
                        cuts.Add((corner, across, 0, rim[across][0]));
                        cuts.Add((landing == p ? corner : k + 1, along, 0, rim[along][0]));
                    }
                    if (cuts.Count != 4 || cuts.Select(c => c.Edge).Distinct().Count() != 4) continue;
                    // Continue the two transverse cuts at the far corners of the same window,
                    // isolating the two straight legs of a narrow frame.
                    var more = FindCuts(loops, edges[0], vertices[0], corners, h, angles, axis);
                    foreach (var cut in more)
                    {
                        if (cut.Corner == e || cut.Corner == end || cuts.Any(c => c.Edge == cut.Edge && c.T == cut.T))
                            continue;
                        if (PatchPiece.GetDistance(window[cut.Corner][0], cut.Point) > span / 3) continue;
                        int index = cut.Corner > e ? cut.Corner + inserted : cut.Corner;
                        cuts.Add((index, cut.Edge, cut.T, cut.Point));
                    }
                    var childLoops = (double[][][][])loops.Clone();
                    var childEdges = (int[][])edges.Clone();
                    var childVertices = (int[][])vertices.Clone();
                    childLoops[h] = side;
                    childEdges[h] = ids;
                    childVertices[h] = nodes;
                    int next = station - inserted;
                    cuts = cuts.OrderBy(c => c.Edge).ThenBy(c => c.T).ToList();
                    var pieces = WindowPieces(id, childLoops, childEdges, childVertices, h, cuts,
                                              tolerance, ref next, out _, depth + 1);
                    if (pieces == null) continue;
                    station = next;
                    return pieces;
                }
            }
            return null;
        }

        // A window opposite a chamfer can have short shoulders on both axes. Prefer the
        // existing ends of the chamfer to projections onto distant walls.
        private static SubmapFace[] MixedWindow(int id, double[][][][] loops, int[][] edges, int[][] vertices,
                                               double tolerance, ref int station)
        {
            double[] corners = PatchFaceDetector.GetLoopAnglesDeg(loops[0]);
            bool Shoulder(double angle) { return angle > 180 && Math.Abs(angle - Math.Round(angle / 90) * 90) > 20; }
            if (corners.Count(Shoulder) < 2) return null;
            SubmapFace[] result = null;
            double best = 0;
            for (int h = 1; h < loops.Length; h++)
            {
                double[][][] window = loops[h];
                if (window.Length < 4) continue;
                double[] angles = PatchFaceDetector.GetLoopAnglesDeg(window);
                var axes = new List<double[]>();
                foreach (double[][] line in window)
                {
                    if (Math.Abs(PatchPiece.GetTurnDeg(line)) > 1E-5) continue;
                    double[] axis = PatchPiece.GetDirection(line[0], line.Last());
                    double[] normal = new[] { -axis[1], axis[0] };
                    if (axes.Any(u => Parallel(axis, u) || Parallel(normal, u))) continue;
                    axes.Add(axis);
                    var along = FindCuts(loops, edges[0], vertices[0], corners, h, angles, axis);
                    var across = FindCuts(loops, edges[0], vertices[0], corners, h, angles, normal);
                    if (!along.Any(c => c.T == 0 && Shoulder(corners[c.Edge])) ||
                        !across.Any(c => c.T == 0 && Shoulder(corners[c.Edge]))) continue;
                    var cuts = along.Concat(across).Where(c => c.T == 0 && Shoulder(corners[c.Edge])).ToList();
                    // Use the shoulder widths as the local scale. Avoid a second pair of projections
                    // past a slot whose two corners already connect to the inclined sides.
                    var widths = cuts.Select(c => PatchPiece.GetDistance(window[c.Corner][0], c.Point)).OrderBy(v => v).ToArray();
                    double reach = widths[widths.Length / 2] * 1.25;
                    var anchored = new HashSet<int>(cuts.Select(c => c.Corner));
                    foreach (var group in along.Concat(across).Where(c => c.T > 0).GroupBy(c => c.Edge))
                    {
                        var nearby = group.Where(c => PatchPiece.GetDistance(window[c.Corner][0], c.Point) <= reach).ToList();
                        if (nearby.Count > 1 && nearby.All(c => anchored.Contains(c.Corner))) continue;
                        cuts.AddRange(nearby);
                    }
                    if (cuts.Count < 4) continue;
                    cuts = cuts.OrderBy(c => c.Edge).ThenBy(c => c.T).ToList();
                    int candidate = station;
                    var pieces = WindowPieces(id, loops, edges, vertices, h, cuts, tolerance, ref candidate,
                                              out double score, mixed: true);
                    if (pieces == null) continue;
                    int mapped = pieces.Count(p => p.EdgeDirections != null);
                    if (mapped < 2 || 2 * mapped < pieces.Length) continue;
                    score *= (double)mapped / pieces.Length;
                    if (score <= best) continue;
                    result = pieces;
                    best = score;
                }
            }
            return result;
        }
        private static bool Parallel(double[] a, double[] b)
        {
            return Math.Abs(a[0] * b[1] - a[1] * b[0]) < ParallelSine;
        }
        private static List<(int Corner, int Edge, double T, double[] Point)> FindCuts(double[][][][] loops, int[] edges,
            int[] vertices, double[] corners, int hole, double[] angles, double[] axis)
        {
            var cuts = new List<(int Corner, int Edge, double T, double[] Point)>();
            double[][][] rim = loops[0], window = loops[hole];
            for (int j = 0; j < window.Length; j++)
            {
                if (Math.Abs(angles[j] - 270) > 5) continue;
                double[] a = window[j][0];
                int before = (j + window.Length - 1) % window.Length;
                double[] u = PatchPiece.GetDirection(window[j][1], a);
                if (!Parallel(u, axis))
                {
                    u = PatchPiece.GetDirection(window[before][window[before].Length - 2], a);
                    if (!Parallel(u, axis)) continue;
                }
                double nearest = double.MaxValue;
                int edge = -1;
                double parameter = 0;
                double[] point = null;
                for (int k = 0; k < rim.Length; k++)
                {
                    int next = (k + 1) % rim.Length;
                    // A projected shoulder may already have split this wall. Its remaining
                    // straight sections can still receive window cuts at distinct stations.
                    if (edges[k] == Cut) continue;
                    double[] b = rim[k][0], c = rim[next][0];
                    // Prefer an existing vertex close to the extension, including a chamfer endpoint.
                    double length = PatchPiece.GetDistance(a, b);
                    double[] direction = PatchPiece.GetDirection(a, b);
                    if (vertices[k] >= 0 && length < nearest && direction[0] * u[0] + direction[1] * u[1] > 0.9962 &&
                        Deviation(rim, k, a, corners[k]) < 55 && Clear(loops, a, b, length))
                    {
                        nearest = length;
                        edge = k;
                        parameter = 0;
                        point = b;
                    }
                    if (Math.Abs(PatchPiece.GetTurnDeg(rim[k])) > 1E-5) continue;
                    double span = PatchPiece.GetDistance(b, c);
                    double[] v = PatchPiece.GetDirection(b, c);
                    if (Math.Abs(u[0] * v[0] + u[1] * v[1]) > ParallelSine) continue;
                    double t = (a[0] - b[0]) * v[0] + (a[1] - b[1]) * v[1];
                    double[] p = { b[0] + t * v[0], b[1] + t * v[1] };
                    double gap = (p[0] - a[0]) * u[0] + (p[1] - a[1]) * u[1];
                    if (!(gap > 0 && gap < nearest && Math.Min(t, span - t) >= 0.2 * gap)) continue;
                    if (!Clear(loops, a, p, gap)) continue;
                    nearest = gap;
                    edge = k;
                    parameter = t / span;
                    point = p;
                }
                if (edge >= 0) cuts.Add((j, edge, parameter, point));
            }
            return cuts.OrderBy(c => c.Edge).ThenBy(c => c.T).ToList();
        }
        private static SubmapFace[] WindowPieces(int id, double[][][][] loops, int[][] edges, int[][] vertices, int h,
            List<(int Corner, int Edge, double T, double[] Point)> cuts, double tolerance, ref int station,
            out double score, int depth = -1, bool mixed = false)
        {
            score = 0;
            double[][][] rim = loops[0], window = loops[h];
            int[] ids = edges[0], nodes = vertices[0];
            int[] anchors = new int[cuts.Count];
            int inserted = 0;
            for (int i = 0; i < cuts.Count; i++)
            {
                var cut = cuts[i];
                int e = cut.Edge + inserted;
                if (cut.T > 0)
                {
                    rim = Insert(rim, e, new[] { cut.Point, rim[e].Last() });
                    rim[e] = new[] { rim[e][0], cut.Point };
                    ids = Insert(ids, e, ids[e]);
                    nodes = Insert(nodes, e, station - inserted);
                    inserted++;
                    e++;
                }
                anchors[i] = e;
            }
            //
            // The outside runs counterclockwise and the window clockwise. Walk each once,
            // closing successive pairs of cuts and assigning every remaining hole exactly once.
            station -= inserted;
            var pieces = new List<SubmapFace>();
            var assigned = new HashSet<int> { 0, h };
            int covered = 0;
            double total = 0;
            int rectangles = 0;
            for (int i = 0; i < cuts.Count; i++)
            {
                int next = (i + 1) % cuts.Count;
                int a = anchors[i], b = anchors[next];
                int u = cuts[next].Corner, v = cuts[i].Corner;
                if (a == b || PatchPiece.GetDistance(rim[a][0], rim[b][0]) < 1E-6) return null;
                covered += (v - u + window.Length) % window.Length;
                var side = Slice(rim, a, b, new[] { rim[b][0], window[u][0] })
                           .Concat(Slice(window, u, v, new[] { window[v][0], rim[a][0] })).ToArray();
                double area = PatchFaceDetector.GetSignedArea(side);
                if (!(area > 0)) return null;
                total += area;
                var children = new List<double[][][]> { side };
                var lines = new List<int[]> { Slice(ids, a, b, Cut).Concat(Slice(edges[h], u, v, Cut)).ToArray() };
                int[] outer = Slice(nodes, a, b, nodes[b]).Concat(Slice(vertices[h], u, v, vertices[h][v])).ToArray();
                var points = new List<int[]> { outer };
                for (int k = 1; k < loops.Length; k++)
                {
                    if (k == h || !Contains(side, loops[k][0][0])) continue;
                    if (!assigned.Add(k)) return null;
                    children.Add(loops[k]);
                    lines.Add(edges[k]);
                    points.Add(vertices[k]);
                }
                double[] turns = PatchFaceDetector.GetLoopAnglesDeg(side);
                bool rectangle = children.Count == 1 && turns.Count(angle => Math.Abs(angle - 90) < 5) == 4 &&
                                 turns.All(angle => Math.Abs(angle - 90) < 5 || Math.Abs(angle - 180) < 5) &&
                                 side.All(line => Math.Abs(PatchPiece.GetTurnDeg(line)) < 1E-5);
                if (rectangle)
                {
                    rectangles++;
                    score += area;
                }
                if (depth >= 0 && children.Count > 1)
                    Divide(id, children.ToArray(), lines.ToArray(), points.ToArray(), tolerance, depth, pieces, ref station, true);
                else pieces.Add(Classify(id, children.ToArray(), lines.ToArray(), points.ToArray(), tolerance, rectangle,
                                         mixed: mixed));
            }
            double expected = PatchFaceDetector.GetSignedArea(loops[0]) + PatchFaceDetector.GetSignedArea(window);
            if ((depth < 0 && rectangles == 0) || assigned.Count != loops.Length || covered != window.Length ||
                Math.Abs(total - expected) > 1E-7 * expected) return null;
            score += expected * 0.1 * rectangles;
            return pieces.ToArray();
        }

    }
}
