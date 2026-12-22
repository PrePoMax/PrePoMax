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
    internal sealed partial class PatchCornerSweep
    {
        // Methods                                                                                                                  
        // A radial change must continue round the bore. Stop at a transition or a shared interface,
        // keeping the last complete contour fixed. The strip is ordered from the outside in.
        private static List<int[]> TraceRings(int[][] cells, int[][] strip, int count, HashSet<int> held,
                                              out HashSet<int> taken, out int[] beyond)
        {
            var owner = new Dictionary<(int, int), int>();
            for (int q = 0; q < cells.Length; q++)
                for (int j = 0; j < 4; j++)
                    owner.Add((cells[q][j], cells[q][(j + 1) % 4]), q);
            taken = new HashSet<int>();
            beyond = Enumerable.Repeat(-1, strip.Last().Length).ToArray();
            int[] inside = strip.Last();
            int n = inside.Length;
            var rings = new List<int[]> { inside };
            var seen = new HashSet<int>(inside);
            for (int i = strip.Length - 2; i >= 0; i--)
            {
                var outside = new int[n];
                var band = new HashSet<int>();
                // At a regular node both incident quads on the far side lead to the same next spoke.
                for (int j = 0; j < n; j++)
                {
                    int u = inside[j];
                    beyond[j] = -1;
                    if (!owner.TryGetValue((inside[(j + 1) % n], u), out int right) ||
                        !owner.TryGetValue((u, inside[(j + n - 1) % n]), out int left)) continue;
                    int v = cells[right][(Array.IndexOf(cells[right], u) + 1) % 4];
                    if (v == cells[left][(Array.IndexOf(cells[left], u) + 3) % 4]) beyond[j] = v;
                }
                for (int j = 0; j < n; j++)
                {
                    int next = (j + 1) % n;
                    if (!owner.TryGetValue((inside[next], inside[j]), out int q) || taken.Contains(q) || !band.Add(q))
                        return rings;
                    int[] cell = cells[q];
                    int a = Array.IndexOf(cell, inside[j]);
                    int u = cell[(a + 1) % 4], v = cell[(a + 2) % 4];
                    if (!seen.Add(u) || j > 0 && outside[j] != u || next == 0 && outside[0] != v) return rings;
                    outside[j] = u;
                    outside[next] = v;
                }
                if (!outside.Take(strip[i].Length).SequenceEqual(strip[i])) break;
                rings.Add(outside);
                taken.UnionWith(band);
                // The current strip was reserved by Balance. Its interior rows may be resampled.
                if (i == 0 || outside.Any(id => id < count) || outside.Skip(strip[i].Length).Any(held.Contains))
                {
                    beyond = Enumerable.Repeat(-1, n).ToArray();
                    break;
                }
                inside = outside;
            }
            return rings;
        }
        // Resample complete rings along the existing spokes. Only internal nodes are free.
        private static int[][] ResampleRings(double[][] points, List<int[]> rings, int layers, out double[][] trial)
        {
            int depth = rings.Count - 1;
            int n = rings[0].Length;
            int[][] result = new int[layers + 1][];
            result[0] = rings[0];
            result[layers] = rings[depth];
            trial = new double[points.Length + n * Math.Max(0, layers - depth)][];
            points.CopyTo(trial, 0);
            int next = points.Length;
            for (int i = 1; i < layers; i++)
            {
                double position = (double)i * depth / layers;
                int a = (int)position;
                double f = position - a;
                result[i] = new int[n];
                for (int j = 0; j < n; j++)
                {
                    double[] p = points[rings[a][j]], q = points[rings[a + 1][j]];
                    int id = i < depth ? rings[i][j] : next++;
                    result[i][j] = id;
                    double[] at = { p[0] + f * (q[0] - p[0]), p[1] + f * (q[1] - p[1]) };
                    // Preserve the original direction at the bore, even when skipping a complete row.
                    if (i == 1 && layers < depth)
                    {
                        double[] a0 = points[rings[0][j]], a1 = points[rings[1][j]];
                        double scale = PatchPiece.GetDistance(a0, at) / PatchPiece.GetDistance(a0, a1);
                        for (int k = 0; k < 2; k++) at[k] = a0[k] + scale * (a1[k] - a0[k]);
                    }
                    trial[id] = at;
                }
            }
            return result;
        }
        private static int[][] RingCells(IList<int[]> rings)
        {
            int n = rings[0].Length;
            int[][] cells = new int[(rings.Count - 1) * n][];
            for (int i = 1; i < rings.Count; i++)
            {
                int[] inside = rings[i - 1], outside = rings[i];
                for (int j = 0; j < n; j++)
                {
                    int next = (j + 1) % n;
                    cells[(i - 1) * n + j] = new[] { outside[j], outside[next], inside[next], inside[j] };
                }
            }
            return cells;
        }
        // The swept part is scored separately with its proposed column count. Check the rest
        // of the annulus as well, including the spacing change at the first untouched row.
        private static double RingScore(double[][] points, int[][] band, int columns, int[] beyond, double size,
                                        double minSize, double orientation, double floor, out double worst)
        {
            int n = beyond.Length;
            worst = 1;
            double sum = 0;
            int count = 0;
            if (!(QuadSmoothing.GetMinScaledJacobian(points, band, orientation) >= floor - 1E-8)) return double.MaxValue;
            for (int j = 0; j < band.Length; j++)
            {
                if (j >= band.Length - n && beyond[j % n] >= 0)
                {
                    double[] a = points[band[j][3]], b = points[band[j][0]], c = points[beyond[j % n]];
                    double first = PatchPiece.GetDistance(a, b), second = PatchPiece.GetDistance(b, c);
                    double dot = (b[0] - a[0]) * (c[0] - b[0]) + (b[1] - a[1]) * (c[1] - b[1]);
                    if (Math.Max(first, second) >= 2 * Math.Min(first, second) ||
                        dot < Math.Cos(Math.PI / 6) * first * second) return double.MaxValue;
                }
                int[] cell = band[j];
                for (int k = 0; k < 2; k++)
                {
                    double length = PatchPiece.GetDistance(points[cell[k]], points[cell[3 - k]]);
                    if (length < minSize || length > 1.5 * size) return double.MaxValue;
                    if (j < n) continue;
                    int[] prev = band[j - n];
                    double previous = PatchPiece.GetDistance(points[prev[k]], points[prev[3 - k]]);
                    if (Math.Max(previous, length) >= 2 * Math.Min(previous, length)) return double.MaxValue;
                }
                if (j % n < columns) continue;
                double stretch = Math.Sqrt(PatchLineSmoothing.EdgeRatioSquared(points, cell));
                worst = Math.Max(worst, stretch);
                sum += stretch;
                count++;
            }
            return count > 0 ? worst * sum / count : double.MaxValue;
        }
        internal bool Optimize(ref double[][] points, ref int[][] cells, int[][] strip, int seam, int count, HashSet<int> held,
                               double size, double minSize, double before, double after, double orientation, double floor,
                               out int divisions, out int[][] added)
        {
            added = null;
            int k = strip[0].Length - 1;
            divisions = k;
            if (!(size > 0 && before > 0 && after > 0) || strip.Last().Skip(1).Take(k - 1).Contains(seam)) return false;
            double columnScore = ChooseColumns(points, strip, size, minSize, before, after, orientation, floor,
                                               out divisions, out double[][] result);
            if (columnScore == double.MaxValue) return false;
            var rings = TraceRings(cells, strip, count, held, out HashSet<int> taken, out int[] beyond);
            int depth = rings.Count - 1;
            int[][] chosen = strip, replacement = null;
            double[][] uv = points;
            if (depth > 0)
            {
                double baseline = RingScore(points, RingCells(rings), k, beyond, size, 0, orientation, floor, out double worst);
                double best = baseline * Math.Sqrt(columnScore);
                for (int layers = Math.Max(1, depth / 2); layers <= depth + 1; layers++)
                {
                    int rows = strip.Length - 1 + layers - depth;
                    if (layers == depth || rows < 3 || baseline == double.MaxValue) continue;
                    int[][] trialRings = ResampleRings(points, rings, layers, out double[][] trial);
                    int[][] band = RingCells(trialRings);
                    double score = RingScore(trial, band, k, beyond, size, minSize, orientation, floor, out double stretch);
                    if (score == double.MaxValue || stretch > worst * 1.02 || score > baseline * 1.02) continue;
                    int[][] grid = new int[rows + 1][];
                    int prefix = strip.Length - depth;
                    Array.Copy(strip, grid, prefix);
                    for (int i = 1; i < layers; i++) grid[rows - i] = trialRings[i].Take(k + 1).ToArray();
                    grid[rows] = strip.Last();
                    double fit = ChooseColumns(trial, grid, size, minSize, before, after, orientation, floor,
                                               out int m, out double[][] layout);
                    if (fit == double.MaxValue) continue;
                    // Require a material improvement for a finer ring. Prefer a cheaper mesh on a near tie.
                    double candidate = score * Math.Sqrt(fit);
                    double cost = layers > depth ? Math.Sqrt((double)layers / depth) : 1;
                    if (candidate * cost >= best * (layers < depth && replacement == null ? 1.03 : 0.9)) continue;
                    best = candidate;
                    divisions = m;
                    result = layout;
                    chosen = grid;
                    replacement = band;
                    uv = trial;
                }
            }
            if (replacement == null && divisions == k) return false;
            int[][] mesh = replacement == null ? cells : cells.Where((cell, q) => !taken.Contains(q)).Concat(replacement).ToArray();
            if (divisions != k && !ResizeColumns(ref uv, ref mesh, chosen, divisions, result, out added)) return false;
            points = uv;
            cells = mesh;
            return true;
        }
        // Compare both rims. Whole columns can be removed or added without terminating a row inside the strip.
        private double ChooseColumns(double[][] points, int[][] strip, double size, double minSize, double before,
                                     double after, double orientation, double floor, out int divisions, out double[][] result)
        {
            int k = strip[0].Length - 1;
            int rows = strip.Length - 1;
            int[] bore = strip[rows];
            int limit = (int)Math.Round(bore.Length * _angle / (2 * Math.PI));
            divisions = k;
            result = null;
            double radius = PatchPiece.GetDistance(points[strip[0][0]], _cornerCentre);
            bool aligned = limit == k;
            if (aligned)
            {
                // A uniform bore only justifies denser sampling if the outer rim needs it.
                double outer = radius * 2 * Math.Sin(_angle / (2 * k));
                if (outer > 1.5 * Math.Min(size, Math.Min(before, after)))
                    limit = (int)Math.Min(2 * k, Math.Ceiling(radius * _angle / size));
            }
            double left = PatchPiece.GetDistance(points[bore[0]], points[bore.Last()]);
            double right = PatchPiece.GetDistance(points[bore[k]], points[bore[k + 1]]);
            if (!(left > 0 && right > 0)) return double.MaxValue;
            double start = Angle(points[bore[0]], _boreCentre);
            double end = Angle(points[bore[k]], _boreCentre);
            double angle = Math.Sin(end - start) > 0 ? _angle : -_angle;
            //
            // Score only the strip. Its two sides stay fixed, so the adjacent elements keep
            // their shape. Avoid moving a large pitch jump from the outer rim onto the bore.
            double best = double.MaxValue, bestStretch = double.MaxValue, bestJump = double.MaxValue;
            // Preserve at least six chords per quadrant when coarsening. Compare the current count
            // first so a smaller candidate must retain both the shape and the tangent spacing.
            int lower = Math.Max((int)Math.Ceiling(_angle / (Math.PI / 12) - 1E-8), (k + 1) / 2);
            var counts = new List<int> { k };
            for (int i = k - 1; i >= lower; i--) counts.Add(i);
            for (int i = k + 1; i <= limit; i++) counts.Add(i);
            double currentScore = double.MaxValue, currentStretch = double.MaxValue, currentJump = double.MaxValue;
            foreach (int m in counts)
            {
                double chord = 2 * Math.Sin(_angle / (2 * m));
                double pitch = _boreRadius * chord;
                if (m > k && pitch < minSize) break;
                double jump = Math.Max(Math.Max(left, right) / pitch, pitch / Math.Min(left, right));
                if (m < k && (radius * chord > 1.25 * size || pitch < minSize || jump > 1.5)) continue;
                if (aligned || m < k)
                {
                    if (m > k && jump > 1.5) break;
                    double outer = radius * chord;
                    jump = Math.Max(jump, Math.Max(Math.Max(before, after) / outer, outer / Math.Min(before, after)));
                }
                if ((m < k && jump > 1.5) || (m != k && jump >= 2)) continue;
                double[][] trial = new double[(rows + 1) * (m + 1)][];
                int[][] grid = new int[rows * m][];
                for (int i = 0; i <= rows; i++)
                {
                    int first = i * (m + 1);
                    trial[first] = points[strip[i][0]];
                    trial[first + m] = points[strip[i][k]];
                    Contour(i, rows, radius, out double x, out double y, out double r);
                    for (int j = 1; j < m; j++)
                    {
                        if (m == k) trial[first + j] = points[strip[i][j]];
                        else if (aligned && i > 0 && i < rows)
                        {
                            // Interpolate the smoothed row in a rotating frame. A circular row stays circular.
                            double u = (double)j * k / m;
                            int a = (int)u;
                            double f = u - a;
                            double[] p = points[strip[i][a]], q = points[strip[i][a + 1]];
                            double t = f * angle / k, v = (f - 1) * angle / k;
                            double px = (1 - f) * (p[0] - x), py = (1 - f) * (p[1] - y);
                            double qx = f * (q[0] - x), qy = f * (q[1] - y);
                            double dx = px * Math.Cos(t) - py * Math.Sin(t) + qx * Math.Cos(v) - qy * Math.Sin(v);
                            double dy = px * Math.Sin(t) + py * Math.Cos(t) + qx * Math.Sin(v) + qy * Math.Cos(v);
                            trial[first + j] = new[] { x + dx, y + dy };
                        }
                        else
                        {
                            double a = start + angle * j / m;
                            trial[first + j] = new[] { x + r * Math.Cos(a), y + r * Math.Sin(a) };
                        }
                    }
                    if (i == rows) break;
                    for (int j = 0; j < m; j++)
                    {
                        int n = first + j;
                        grid[i * m + j] = new[] { n, n + 1, n + m + 2, n + m + 1 };
                    }
                }
                if (!(QuadSmoothing.GetMinScaledJacobian(trial, grid, orientation) >= floor - 1E-8)) continue;
                // Penalize stretch, jumps, oversized outer edges and turns above 15 degrees.
                // Keep the smaller grid when the improvement is less than three percent.
                double stretch = Math.Sqrt(grid.Max(cell => PatchLineSmoothing.EdgeRatioSquared(trial, cell)));
                double oversize = Math.Max(1, radius * chord / size);
                double coarse = Math.Max(1, _angle / m / (Math.PI / 12));
                double score = stretch * jump * Math.Sqrt(oversize * coarse);
                // Extra columns must improve either the worst element or the transition at a tangent.
                if (m == k)
                {
                    currentScore = score;
                    currentStretch = stretch;
                    currentJump = jump;
                }
                else if (m < k)
                {
                    if (score > 1.03 * Math.Min(best, currentScore) || stretch > 1.03 * currentStretch ||
                        jump > Math.Max(1.25, currentJump)) continue;
                }
                else if (score >= 0.97 * best || stretch >= bestStretch && jump >= bestJump) continue;
                best = score;
                bestStretch = stretch;
                bestJump = jump;
                divisions = m;
                result = trial;
            }
            return best;
        }
        private static bool ResizeColumns(ref double[][] points, ref int[][] cells, int[][] strip, int divisions,
                                          double[][] result, out int[][] added)
        {
            added = null;
            int k = strip[0].Length - 1;
            int rows = strip.Length - 1;
            // Reuse the old nodes in curve order. Only the extra stations require new tags.
            var interior = new HashSet<int>();
            foreach (int[] row in strip)
                for (int j = 1; j < k; j++) interior.Add(row[j]);
            var keep = cells.Where(cell => !cell.Any(interior.Contains)).ToList();
            if (cells.Length - keep.Count != k * rows) return false;
            var uv = new List<double[]>(points);
            added = new int[2][];
            int[] previous = null;
            for (int i = 0; i <= rows; i++)
            {
                int[] row = new int[divisions + 1];
                row[0] = strip[i][0];
                row[divisions] = strip[i][k];
                for (int j = 1; j < divisions; j++)
                {
                    double[] point = result[i * (divisions + 1) + j];
                    row[j] = j < k ? strip[i][j] : uv.Count;
                    if (j < k) uv[row[j]] = point;
                    else uv.Add(point);
                }
                if (i == 0 || i == rows) added[i == 0 ? 0 : 1] = row.Skip(k).Take(Math.Max(0, divisions - k)).ToArray();
                if (previous != null)
                    for (int j = 0; j < divisions; j++) keep.Add(new[] { previous[j], previous[j + 1], row[j + 1], row[j] });
                previous = row;
            }
            points = uv.ToArray();
            cells = keep.ToArray();
            return true;
        }
    }
}
