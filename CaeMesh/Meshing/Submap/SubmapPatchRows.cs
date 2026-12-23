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
    /// Gives a shared cut its own interval count. Follow intact rows into the two incident patches,
    /// stopping at their other interfaces, singularities and fixed rims. Each side pays for a compact
    /// transition to the unchanged count on its far edge. Commit both maps together or neither.
    /// </summary>
    internal static class SubmapPatchRows
    {
        // Variables                                                                                                                
        private const int MaxDepth = 32;


        // Static methods                                                                                                           
        internal static bool Improve(ref double[][] points, ref int[][] cells, int boundaryCount,
                                     int[][] interfaces, int[] middleNodes)
        {
            if (interfaces.Length == 0) return false;
            var owners = new Dictionary<(int, int), int>();
            int[] degree = new int[points.Length];
            for (int q = 0; q < cells.Length; q++)
            {
                int[] cell = cells[q];
                for (int k = 0; k < 4; k++)
                {
                    int a = cell[k], b = cell[(k + 1) % 4];
                    if (owners.ContainsKey((a, b))) return false;
                    owners.Add((a, b), q);
                    degree[a]++;
                }
            }
            HashSet<int> held = new HashSet<int>(middleNodes ?? Array.Empty<int>());
            foreach (int[] path in interfaces) held.UnionWith(path);
            List<double[]> vertices = new List<double[]>(points);
            List<int[]> added = new List<int[]>();
            HashSet<int> replaced = new HashSet<int>();
            double orientation = QuadSmoothing.GetMinScaledJacobian(points, cells, 1) > 0 ? 1 : -1;
            double floor = QuadSmoothing.GetMinScaledJacobian(points, cells, orientation);
            if (!(floor > 0)) return false;
            for (int index = 0; index < interfaces.Length; index++)
            {
                int[] path = interfaces[index];
                int n = path.Length - 1;
                // A step of two intervals should change the local line density by at most 20%.
                if (n < 10 || n > 128) continue;
                double length = PatchPiece.GetDistance(points[path[0]], points[path[n]]);
                bool regular = true;
                for (int k = 1; k < n; k++)
                    if (path[k] < boundaryCount || degree[path[k]] != 4) regular = false;
                if (!regular) continue;
                var region = new HashSet<int>();
                List<int[]> left = Follow(path, cells, owners, degree, boundaryCount, held, replaced, region);
                List<int[]> right = Follow(path.Reverse().ToArray(), cells, owners, degree, boundaryCount,
                                           held, replaced, region);
                // Two transitions introduce four irregular vertices. Require at least 32 cells per
                // new vertex to keep them from dominating short, otherwise regular patches.
                if (left.Count < 4 || right.Count < 4 || region.Count < 128) continue;
                // The normal pitch of the two patches is a better scale than the median boundary
                // interval on a plate with many small bores. Avoid transitions in nearly square grids.
                double normal = 0;
                foreach (var rows in new[] { left, right })
                {
                    for (int j = 1; j < rows.Count; j++)
                        for (int k = 0; k <= n; k++)
                            normal += PatchPiece.GetDistance(points[rows[j - 1][k]], points[rows[j][k]]);
                }
                normal /= (left.Count + right.Count - 2) * (n + 1);
                if (!(normal > 0) || Math.Abs(length / normal - n) < 1.1) continue;
                int change = length < n * normal ? -2 : 2;
                if (change < 0 ? length > 0.86 * n * normal : length < 1.17 * n * normal) continue;
                //
                int start = vertices.Count;
                int[] seam = new int[n + change + 1];
                seam[0] = path[0];
                seam[n + change] = path[n];
                for (int k = 1; k < n + change; k++)
                {
                    double t = (double)k / (n + change);
                    double[] a = points[path[0]], b = points[path[n]];
                    seam[k] = vertices.Count;
                    vertices.Add(new double[] { (1 - t) * a[0] + t * b[0], (1 - t) * a[1] + t * b[1] });
                }
                List<int[]> trial = new List<int[]>();
                if (!MapSide(vertices, left, seam, trial) || !MapSide(vertices, right, seam.Reverse().ToArray(), trial) ||
                    !Better(vertices, cells, region, trial, orientation, floor, normal))
                {
                    vertices.RemoveRange(start, vertices.Count - start);
                    continue;
                }
                interfaces[index] = seam;
                replaced.UnionWith(region);
                added.AddRange(trial);
            }
            if (added.Count == 0) return false;
            points = vertices.ToArray();
            cells = cells.Where((cell, q) => !replaced.Contains(q)).Concat(added).ToArray();
            return true;
        }
        private static List<int[]> Follow(int[] row, int[][] cells, Dictionary<(int, int), int> owners, int[] degree,
                                          int boundaryCount, HashSet<int> held, HashSet<int> replaced, HashSet<int> region)
        {
            List<int[]> rows = new List<int[]> { row };
            while (rows.Count <= MaxDepth)
            {
                if (rows.Count > 1)
                {
                    for (int k = 1; k < row.Length - 1; k++)
                        if (row[k] < boundaryCount || degree[row[k]] != 4 || held.Contains(row[k])) return rows;
                }
                int[] next = new int[row.Length];
                int[] strip = new int[row.Length - 1];
                for (int k = 0; k < strip.Length; k++)
                {
                    if (!owners.TryGetValue((row[k], row[k + 1]), out int q) ||
                        replaced.Contains(q) || region.Contains(q)) return rows;
                    int[] cell = cells[q];
                    int p = Array.IndexOf(cell, row[k]);
                    if (k > 0 && next[k] != cell[(p + 3) % 4]) return rows;
                    next[k] = cell[(p + 3) % 4];
                    next[k + 1] = cell[(p + 2) % 4];
                    strip[k] = q;
                }
                region.UnionWith(strip);
                rows.Add(next);
                row = next;
            }
            return rows;
        }
        private static bool MapSide(List<double[]> vertices, List<int[]> rows, int[] seam, List<int[]> trial)
        {
            int depth = rows.Count - 1, n = rows[0].Length - 1;
            List<int> ids = new List<int>(seam);
            for (int k = 1; k < depth; k++) ids.Add(rows[k][n]);
            for (int k = n; k >= 0; k--) ids.Add(rows[depth][k]);
            for (int k = depth - 1; k > 0; k--) ids.Add(rows[k][0]);
            if (new HashSet<int>(ids).Count != ids.Count) return false;
            int[] counts = { seam.Length - 1, depth, n, depth };
            double[][] perimeter = ids.Select(i => vertices[i]).ToArray();
            int transition = seam.Length - 1 < n ? Math.Min(2, depth - 2) : Math.Max(1, depth - 3);
            if (!SubmapPatchTransition.TryMap(perimeter, counts, transition, out double[][] inner, out int[][] cells))
                return false;
            foreach (double[] point in inner)
            {
                ids.Add(vertices.Count);
                vertices.Add(point);
            }
            foreach (int[] cell in cells) trial.Add(new int[] { ids[cell[0]], ids[cell[1]], ids[cell[2]], ids[cell[3]] });
            return true;
        }
        private static bool Better(List<double[]> points, int[][] cells, HashSet<int> region, List<int[]> trial,
                                   double orientation, double floor, double pitch)
        {
            double before = 0, after = 0;
            foreach (int q in region) before += Cost(points, cells[q], orientation, pitch, out _);
            double worst = 1;
            foreach (int[] cell in trial)
            {
                after += Cost(points, cell, orientation, pitch, out double quality);
                worst = Math.Min(worst, quality);
            }
            return worst >= Math.Max(0.76, floor - 0.003) && after / trial.Count < 0.94 * before / region.Count;
        }
        private static double Cost(List<double[]> points, int[] cell, double orientation, double pitch, out double quality)
        {
            quality = 1;
            double cost = 0;
            for (int k = 0; k < 4; k++)
            {
                double[] p = points[cell[k]], a = points[cell[(k + 1) % 4]], b = points[cell[(k + 3) % 4]];
                double u = PatchPiece.GetDistance(p, a), v = PatchPiece.GetDistance(p, b);
                double sine = orientation * ((a[0] - p[0]) * (b[1] - p[1]) - (a[1] - p[1]) * (b[0] - p[0])) / (u * v);
                quality = Math.Min(quality, sine);
                double size = Math.Log(u / pitch);
                cost += size * size + 0.5 * ((u / v + v / u) / (2 * sine) - 1);
            }
            return cost;
        }
        internal static void Compact(ref double[][] points, int[][] cells, int boundaryCount, int[][] interfaces)
        {
            bool[] used = new bool[points.Length];
            foreach (int[] cell in cells)
                foreach (int n in cell) used[n] = true;
            int[] map = new int[points.Length];
            int count = 0;
            for (int n = 0; n < points.Length; n++)
            {
                if (n >= boundaryCount && !used[n]) continue;
                map[n] = count;
                points[count++] = points[n];
            }
            Array.Resize(ref points, count);
            for (int q = 0; q < cells.Length; q++)
            {
                int[] c = cells[q];
                cells[q] = new int[] { map[c[0]], map[c[1]], map[c[2]], map[c[3]] };
            }
            foreach (int[] path in interfaces)
                for (int k = 0; k < path.Length; k++) path[k] = map[path[k]];
        }
    }
}
