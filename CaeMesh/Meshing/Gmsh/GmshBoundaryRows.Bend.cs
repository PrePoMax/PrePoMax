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
using GmshCommon;

namespace CaeMesh
{
    public static partial class GmshBoundaryRows
    {
        // Static methods                                                                                                           
        // Opposite quarter circles have the same angular stations. Only consider an isolated shell
        // with straight runs beyond both ends so the transition cannot change a neighbouring face.
        internal static bool FindBend(SubmapFace face, double[][][] p, Dictionary<int, int> counts,
                                      out (int Outer, int Inner, int Start, int End) bend)
        {
            bend = default;
            if (!GmshQuadSurface.IsPlane(face.FaceId)) return false;
            SubmapFace[] loops = face.Loops;
            for (int l = 1; l < loops.Length; l++)
            {
                SubmapFace hole = loops[l];
                if (!hole.HasTurnEdges || hole.IsRound) continue;
                for (int i = 0; i < face.EdgeIds.Length; i++)
                {
                    if (face.GetEdgeTurn(i) != 1) continue;
                    for (int j = 0; j < hole.EdgeIds.Length; j++)
                    {
                        if (hole.GetEdgeTurn(j) != -1) continue;
                        double[] a = p[0][i], b = p[0][(i + 1) % p[0].Length];
                        double[] c = p[l][j], d = p[l][(j + 1) % p[l].Length];
                        double gap = (PatchPiece.GetDistance(a, b) - PatchPiece.GetDistance(c, d)) / Math.Sqrt(2);
                        if (gap <= 0 || Math.Abs(PatchPiece.GetDistance(a, d) - gap) > 1E-5 * gap ||
                            Math.Abs(PatchPiece.GetDistance(b, c) - gap) > 1E-5 * gap) continue;
                        double dot = (a[0] - d[0]) * (b[0] - c[0]) + (a[1] - d[1]) * (b[1] - c[1]);
                        if (Math.Abs(dot) > 1E-5 * gap * gap) continue;
                        int outer = face.EdgeIds[i];
                        int inner = hole.EdgeIds[j];
                        double pitch = Math.PI * PatchPiece.GetDistance(a, b) / (2 * Math.Sqrt(2) * counts[outer]);
                        if (counts[outer] < 4 || counts[inner] > counts[outer] || gap < 1.5 * pitch || gap > 3 * pitch)
                            continue;
                        int start = hole.EdgeIds[(j + 1) % hole.EdgeIds.Length];
                        int end = hole.EdgeIds[(j + hole.EdgeIds.Length - 1) % hole.EdgeIds.Length];
                        if (start == end || Gmsh.Model.GetType(1, outer) != "Circle" || Gmsh.Model.GetType(1, inner) != "Circle" ||
                            Gmsh.Model.GetType(1, start) != "Line" || Gmsh.Model.GetType(1, end) != "Line") continue;
                        foreach (int id in face.AllEdgeIds)
                        {
                            Gmsh.Model.GetAdjacencies(1, id, out int[] adjacent, out _);
                            if (adjacent.Length != 1) return false;
                        }
                        bend = (outer, inner, start, end);
                        return true;
                    }
                }
            }
            return false;
        }
        private static bool SweepBend(RowFace face, (int Outer, int Inner, int Start, int End) bend, double orientation)
        {
            int[] Arc(int edge)
            {
                Gmsh.Model.GetAdjacencies(1, edge, out _, out int[] ends);
                GmshThreeBlockMesher.GetSideNodes(face.SurfaceId, ends[0], ends[1], new[] { edge }, out var tags, out _);
                return tags.Select(tag => face.NodeTags.IndexOf(tag)).ToArray();
            }
            int[] outer = Arc(bend.Outer);
            int[] inner = Arc(bend.Inner);
            int n = outer.Length - 1;
            if (n < 4 || inner.Length != outer.Length || outer.Concat(inner).Any(k => k < 0 || k >= face.NumOfFixedNodes))
                return false;
            double Distance(int a, int b)
            {
                return PatchPiece.GetDistance(face.Uv[a], face.Uv[b]);
            }
            if (Distance(outer[0], inner[n]) < Distance(outer[0], inner[0])) Array.Reverse(inner);
            double width = Distance(outer[0], inner[0]);
            for (int i = 0; i <= n; i++)
                if (Math.Abs(Distance(outer[i], inner[i]) - width) > 1E-5 * width) return false;
            //
            int Next(int a, int b)
            {
                List<int> loop = face.Loops[face.NodeLoop[b]];
                int k = loop.IndexOf(b);
                return loop[(k + 1) % loop.Count] == a ? loop[(k + loop.Count - 1) % loop.Count] : loop[(k + 1) % loop.Count];
            }
            IEnumerable<int> Neighbours(int v)
            {
                foreach (int q in face.NodeElements[v])
                {
                    int[] cell = face.Elements[q];
                    int pos = Array.IndexOf(cell, v);
                    yield return cell[(pos + 1) % 4];
                    yield return cell[(pos + 3) % 4];
                }
            }
            // A two-row grid that turns a logical corner consumes two extra outer intervals on each
            // tangent. Continue the radial rows two stations onto each straight to absorb that offset.
            int[] outside = new int[n + 5];
            int[] inside = new int[n + 5];
            int[] middle = new int[n + 5];
            outer.CopyTo(outside, 2);
            inner.CopyTo(inside, 2);
            int last = n + 4;
            int firstNew = face.Uv.Length;
            List<double[]> uv = new List<double[]>(face.Uv);
            double[] Interpolate(int a, int b, double t)
            {
                return new[] { (1 - t) * uv[a][0] + t * uv[b][0], (1 - t) * uv[a][1] + t * uv[b][1] };
            }
            List<Action> split = new List<Action>();
            Gmsh.Model.Mesh.GetMaxNodeTag(out IntPtr maxTag);
            var fixedTags = face.NodeTags.Take(face.NumOfFixedNodes).ToList();
            var changed = new Dictionary<int, int>();
            foreach (int k in new[] { 0, last })
            {
                int step = k == 0 ? 1 : -1;
                int a = inside[k + 2 * step];
                int b = Next(inside[k + 3 * step], a);
                outside[k + step] = Next(outside[k + 3 * step], outside[k + 2 * step]);
                outside[k] = Next(outside[k + 2 * step], outside[k + step]);
                int[] seam = Neighbours(a).Intersect(Neighbours(outside[k])).Where(v => v >= face.NumOfFixedNodes).ToArray();
                if (seam.Length != 1 || Distance(a, b) < 0.48 * width) return false;
                middle[k] = seam[0];
                inside[k + step] = uv.Count;
                uv.Add(Interpolate(a, b, 1.0 / 3));
                inside[k] = uv.Count;
                uv.Add(Interpolate(a, b, 2.0 / 3));
                changed.Add(a, inside[k]);
                IntPtr one = new IntPtr(maxTag.ToInt64() + uv.Count - firstNew - 1);
                IntPtr two = new IntPtr(one.ToInt64() + 1);
                fixedTags.Add(one);
                fixedTags.Add(two);
                Action apply = SplitStraight(face, bend.Start, a, b, one, two) ?? SplitStraight(face, bend.End, a, b, one, two);
                if (apply == null) return false;
                split.Add(apply);
            }
            // Flood only up to the two cross sections. Every edge of the resulting opening
            // must belong to one of the four sides of the strip.
            var rim = new HashSet<(int, int)>();
            (int, int) Edge(int a, int b)
            {
                return a < b ? (a, b) : (b, a);
            }
            for (int k = 0; k < last; k++) rim.Add(Edge(outside[k], outside[k + 1]));
            for (int k = 0; k < n; k++) rim.Add(Edge(inner[k], inner[k + 1]));
            foreach (int k in new[] { 0, last })
            {
                rim.Add(Edge(outside[k], middle[k]));
                rim.Add(Edge(middle[k], k == 0 ? inner[0] : inner[n]));
            }
            if (outside.Distinct().Count() != outside.Length || middle[0] == middle[last] ||
                rim.Count != last + n + 4) return false;
            var removed = new HashSet<int>();
            var stack = new Stack<int>(face.NodeElements[outer[1]]);
            var reached = new HashSet<(int, int)>();
            while (stack.Count > 0)
            {
                int q = stack.Pop();
                if (!removed.Add(q)) continue;
                if (removed.Count > 4 * last) return false;
                int[] cell = face.Elements[q];
                for (int j = 0; j < 4; j++)
                {
                    int a = cell[j], b = cell[(j + 1) % 4];
                    if (rim.Contains(Edge(a, b)))
                    {
                        if (!reached.Add(Edge(a, b))) return false;
                    }
                    else
                    {
                        int[] pair = face.NodeElements[a].Intersect(face.NodeElements[b]).ToArray();
                        if (pair.Length != 2) return false;
                        stack.Push(pair[0] == q ? pair[1] : pair[0]);
                    }
                }
            }
            if (reached.Count != rim.Count) return false;
            if (outer.Skip(1).Take(n - 1).Concat(inner.Skip(1).Take(n - 1))
                     .Any(v => face.NodeElements[v].Any(q => !removed.Contains(q)))) return false;
            var cells = new List<int[]>();
            for (int q = 0; q < face.Elements.Length; q++)
            {
                if (removed.Contains(q)) continue;
                cells.Add(face.Elements[q].Select(v => changed.TryGetValue(v, out int replacement) ? replacement : v).ToArray());
            }
            for (int i = 0; i <= last; i++)
            {
                if (i > 0 && i < last) middle[i] = uv.Count;
                double[] point = Interpolate(outside[i], inside[i], 0.5);
                if (i == 0 || i == last) uv[middle[i]] = point;
                else uv.Add(point);
            }
            // The first regular node beyond either seam now has a different neighbour. Redistribute
            // the two intervals if the new pitch would otherwise change abruptly.
            foreach (int k in new[] { 0, last })
            {
                foreach (int node in Neighbours(middle[k]))
                {
                    if (node < face.NumOfFixedNodes || face.NodeElements[node].Count != 4 ||
                        face.NodeElements[node].Any(removed.Contains)) continue;
                    int opposite = Neighbours(node).FirstOrDefault(v => v != middle[k] &&
                        !face.NodeElements[v].Intersect(face.NodeElements[middle[k]]).Any());
                    if (opposite < face.NumOfFixedNodes) continue;
                    if (PatchPiece.GetDistance(uv[node], uv[opposite]) > 1.8 * PatchPiece.GetDistance(uv[node], uv[middle[k]]))
                    {
                        double[] midpoint = Interpolate(middle[k], opposite, 0.5);
                        uv[node] = new[] { (uv[node][0] + midpoint[0]) / 2, (uv[node][1] + midpoint[1]) / 2 };
                    }
                }
            }
            double[][] points = uv.ToArray();
            bool reverse = QuadSmoothing.GetElementScaledJacobian(points,
                new[] { outside[2], outside[3], middle[3], middle[2] }, 0, orientation) < 0;
            foreach (int[] row in new[] { outside, middle })
            {
                int[] next = row == outside ? middle : inside;
                for (int k = 0; k < last; k++)
                {
                    int[] quad = { row[k], row[k + 1], next[k + 1], next[k] };
                    if (reverse) Array.Reverse(quad);
                    cells.Add(quad);
                }
            }
            double floor = QuadSmoothing.GetMinScaledJacobian(face.Uv, face.Elements, orientation);
            double quality = QuadSmoothing.GetMinScaledJacobian(points, cells.ToArray(), orientation);
            if (!(quality >= floor && quality >= 0.7)) return false;
            //
            int[] used = cells.SelectMany(cell => cell).Distinct().Where(v => v >= face.NumOfFixedNodes &&
                         (v < firstNew || v >= firstNew + 4)).ToArray();
            int[] map = new int[points.Length];
            for (int i = 0; i < face.NumOfFixedNodes; i++) map[i] = i;
            for (int i = 0; i < 4; i++) map[firstNew + i] = face.NumOfFixedNodes + i;
            for (int i = 0; i < used.Length; i++) map[used[i]] = fixedTags.Count + i;
            double[][] innerUv = used.Select(v => points[v]).ToArray();
            Gmsh.Model.GetValue(2, face.SurfaceId, innerUv.SelectMany(p => p).ToArray(), out double[] coordinates);
            double[][] xyz = new double[used.Length][];
            for (int i = 0; i < used.Length; i++)
                xyz[i] = new[] { coordinates[3 * i], coordinates[3 * i + 1], coordinates[3 * i + 2] };
            foreach (Action apply in split) apply();
            GmshThreeBlockMesher.ReplaceSurfaceElements(face.SurfaceId, fixedTags.ToArray(),
                cells.Select(cell => cell.Select(v => map[v]).ToArray()).ToArray(), innerUv, xyz, face.Reversed, true);
            return true;
        }
        private static Action SplitStraight(RowFace face, int edge, int a, int b, IntPtr one, IntPtr two)
        {
            Gmsh.Model.Mesh.GetElements(out int[] types, out _, out IntPtr[][] nodes, 1, edge);
            if (types.Length != 1 || types[0] != 1) return null;
            var line = new List<IntPtr>(nodes[0]);
            int k = line.IndexOf(face.NodeTags[a]);
            if (k < 0 || line[k ^ 1] != face.NodeTags[b]) return null;
            line.InsertRange(k | 1, k % 2 == 0 ? new[] { one, one, two, two } : new[] { two, two, one, one });
            double[] xyz = new double[6];
            for (int d = 0; d < 3; d++)
            {
                xyz[d] = (2 * face.Xyz[a][d] + face.Xyz[b][d]) / 3;
                xyz[3 + d] = (face.Xyz[a][d] + 2 * face.Xyz[b][d]) / 3;
            }
            Gmsh.Model.GetParametrization(1, edge, xyz, out double[] parameters);
            return () =>
            {
                Gmsh.Model.Mesh.AddNodes(1, edge, new[] { one, two }, xyz, parameters);
                Gmsh.Model.Mesh.RemoveElements(1, edge);
                Gmsh.Model.Mesh.GetMaxElementTag(out IntPtr tag);
                var tags = new IntPtr[line.Count / 2];
                for (int i = 0; i < tags.Length; i++) tags[i] = new IntPtr(tag.ToInt64() + 1 + i);
                Gmsh.Model.Mesh.AddElements(1, edge, types, new[] { tags }, new[] { line.ToArray() });
            };
        }
    }
}
