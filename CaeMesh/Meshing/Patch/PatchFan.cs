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
    // A five-sided transition has one interior valence-five node. In a long six-sided gap
    // separate the two transitions by a regular strip instead of concentrating them at one node.
    internal static class PatchFan
    {
        // Methods                                                                                                                  
        // Spread the change of pitch at the junctions before the local untangler moves individual corners.
        internal static void Relax(double[][] points, int[][] neighbours, int[][] cells, int start, bool thinWeb)
        {
            for (int step = 0; step < 12; step++)
            {
                for (int i = start; i < points.Length; i++)
                {
                    double x = 0, y = 0;
                    foreach (int j in neighbours[i])
                    {
                        x += points[j][0];
                        y += points[j][1];
                    }
                    points[i][0] = x / neighbours[i].Length;
                    points[i][1] = y / neighbours[i].Length;
                }
            }
            // A non-convex boundary can still fold a harmonic map. Project the bad corners toward
            // positive signed area along its gradient, sharing each correction among the movable nodes.
            for (int pass = 0; pass < (thinWeb ? 160 : 40); pass++)
            {
                bool changed = false;
                foreach (int[] cell in cells)
                {
                    for (int j = 0; j < 4; j++)
                    {
                        int p = cell[j], a = cell[(j + 1) % 4], b = cell[(j + 3) % 4];
                        double x = points[a][0] - points[p][0], y = points[a][1] - points[p][1];
                        double u = points[b][0] - points[p][0], v = points[b][1] - points[p][1];
                        double aa = x * x + y * y, bb = u * u + v * v;
                        // On a thin web include the length terms of the deficit in its gradient.
                        // Otherwise a correction on a long cell can keep stretching its short neighbour.
                        double ratio = thinWeb ? 0.19 : 0.15;
                        double deficit = ratio * (aa + bb) - (x * v - y * u);
                        if (!(deficit > 0)) continue;
                        double weight = thinWeb ? 2 * ratio : 0;
                        double ax = v - weight * x, ay = -u - weight * y;
                        double bx = -y - weight * u, by = x - weight * v;
                        double px = -ax - bx, py = -ay - by;
                        double norm = (a >= start ? ax * ax + ay * ay : 0) + (b >= start ? bx * bx + by * by : 0);
                        if (p >= start) norm += px * px + py * py;
                        if (!(norm > 0) || !thinWeb && norm < 0.01 * (aa + bb)) continue;
                        double step = Math.Min(0.35, (thinWeb ? 0.9 : 1) * deficit / norm);
                        if (a >= start)
                        {
                            points[a][0] += step * ax;
                            points[a][1] += step * ay;
                        }
                        if (b >= start)
                        {
                            points[b][0] += step * bx;
                            points[b][1] += step * by;
                        }
                        if (p >= start)
                        {
                            points[p][0] += step * px;
                            points[p][1] += step * py;
                        }
                        changed = true;
                    }
                }
                if (!changed || QuadSmoothing.CountFoldedElements(points, cells, 1) == 0) break;
            }
        }
        // A short CAD seam can be much smaller than its adjoining rows. Move the two opposite
        // corners together, only if every touched element keeps its angle and stretch bounds.
        internal static void GradeSeams(double[][] points, int[][] cells, List<int>[] incident, int start)
        {
            double floor = Math.Min(0.65, QuadSmoothing.GetMinScaledJacobian(points, cells, 1));
            if (!(floor > 0)) return;
            foreach (int[] cell in cells)
            {
                double ratio = PatchLineSmoothing.EdgeRatioSquared(points, cell);
                if (ratio < 9) continue;
                for (int i = 0; i < 4; i++)
                {
                    int a = cell[i], b = cell[(i + 1) % 4], u = cell[(i + 3) % 4], v = cell[(i + 2) % 4];
                    if (a >= start || b >= start || u < start || v < start) continue;
                    double pitch = PatchPiece.GetDistance(points[a], points[b]);
                    if (Math.Max(PatchPiece.GetDistance(points[u], points[a]), PatchPiece.GetDistance(points[v], points[b]))
                        < 3 * pitch) continue;
                    int[] touched = incident[u].Union(incident[v]).ToArray();
                    double[] left = points[u], right = points[v];
                    for (int step = 1; step <= 12; step++)
                    {
                        double share = 0.05 * step;
                        points[u] = Between(left, points[a], share);
                        points[v] = Between(right, points[b], share);
                        double worst = 0;
                        foreach (int q in touched)
                        {
                            worst = Math.Max(worst, PatchLineSmoothing.EdgeRatioSquared(points, cells[q]));
                            for (int c = 0; c < 4; c++)
                                if (!(QuadSmoothing.GetScaledJacobian(points, cells[q], c, 1) >= floor - 1E-8))
                                    worst = double.MaxValue;
                        }
                        if (worst >= ratio)
                        {
                            points[u] = Between(left, points[a], share - 0.05);
                            points[v] = Between(right, points[b], share - 0.05);
                            break;
                        }
                        ratio = worst;
                        if (ratio < 7) break;
                    }
                    break;
                }
            }
        }
        private static double[] Between(double[] a, double[] b, double t)
        {
            return new double[] { (1 - t) * a[0] + t * b[0], (1 - t) * a[1] + t * b[1] };
        }
        internal static int[] GetSpokes(int[] sides)
        {
            int n = sides.Length;
            if (n != 3 && n != 5) return null;
            // Each step advances two spokes, so an odd number of sides gives a unique solution.
            int[] counts = new int[n];
            for (int i = 0; i < n; i++)
            {
                int twice = 0;
                for (int k = 0; k < n; k++) twice += (k % 2 == 0 ? 1 : -1) * sides[(i + 1 + 2 * k) % n];
                if (twice <= 0 || twice % 2 != 0) return null;
                counts[i] = twice / 2;
            }
            return counts;
        }
        internal static bool Lay(int[] direction, int[][] pieces, int[] counts, List<double[]> points,
                                 List<int[]> elements, out string reason, bool reverse)
        {
            reason = "the sides of a transition do not match its spoke counts";
            int n = direction.Max() + 1;
            if (n != 3 && n != 4 && n != 5 && n != 6 && n != 8) return false;
            int[][] sides = new int[n][];
            for (int i = 0; i < n; i++)
            {
                int start = Array.FindIndex(direction, d => d == i);
                if (start < 0) return false;
                while (direction[(start + direction.Length - 1) % direction.Length] == i)
                    start = (start + direction.Length - 1) % direction.Length;
                List<int> side = new List<int>() { pieces[start][0] };
                for (int j = start; direction[j] == i; j = (j + 1) % direction.Length)
                    side.AddRange(pieces[j].Skip(1));
                sides[i] = side.ToArray();
            }
            if (n == 4)
            {
                if (counts.Length != 8) return false;
                // Start with the wall running from the short cut to the long cut.
                if (reverse)
                {
                    foreach (int[] side in sides) Array.Reverse(side);
                    sides = new int[][] { sides[0], sides[3], sides[2], sides[1] };
                }
                int wall = counts[4] + counts[1];
                int cut = counts[5] + counts[7];
                if (wall >= sides[0].Length || cut >= sides[1].Length) return false;
                int[] seam = Line(points, sides[0][wall], sides[1][cut], counts[0] + counts[2]);
                int[][] outer = new int[][] { sides[0].Skip(wall).ToArray(), sides[1].Take(cut + 1).ToArray(),
                                             seam.Reverse().ToArray() };
                int[][] inner = new int[][] { sides[0].Take(wall + 1).ToArray(), seam, sides[1].Skip(cut).ToArray(),
                                             sides[2], sides[3] };
                if (!LayBlocks(outer, counts.Skip(5).ToArray(), points, elements) ||
                    !LayBlocks(inner, counts.Take(5).ToArray(), points, elements)) return false;
            }
            else if (!LayBlocks(sides, counts, points, elements)) return false;
            reason = null;
            return true;
        }
        private static bool LayBlocks(int[][] sides, int[] counts, List<double[]> points, List<int[]> elements)
        {
            int n = sides.Length;
            int[] centres = new int[n];
            for (int i = 0; i < n; i++)
            {
                int span = n == 8 && i % 2 == 0 ? counts[8 + i % 4 / 2] : n == 6 && i % 3 == 0 ? counts[6] : 0;
                if (sides[i].Length != counts[(i + n - 1) % n] + span + counts[(i + 1) % n] + 1) return false;
            }
            // One centre for each group of corners, estimated from the ends of its spokes.
            for (int group = 0; group < Math.Abs(n - 4); group++)
            {
                List<int> tips = new List<int>();
                for (int i = 0; i < n; i++)
                {
                    if (n == 8 && (i + 1) / 2 % 4 != group) continue;
                    if (n == 6 && (i >= 1 && i <= 3) != (group == 1)) continue;
                    centres[i] = points.Count;
                    int prev = (i + n - 1) % n;
                    tips.Add(sides[i][counts[prev]]);
                    tips.Add(sides[prev][sides[prev].Length - 1 - counts[i]]);
                }
                points.Add(new double[] { tips.Average(k => points[k][0]), tips.Average(k => points[k][1]) });
            }
            int[][] left = new int[n][], right = new int[n][];
            for (int i = 0; i < n; i++)
            {
                int next = (i + 1) % n;
                left[i] = Line(points, sides[i][counts[(i + n - 1) % n]], centres[i], counts[i]);
                right[i] = centres[next] == centres[i] ? left[i] :
                           Line(points, sides[i][sides[i].Length - 1 - counts[next]], centres[next], counts[i]);
            }
            for (int i = 0; i < n; i++)
            {
                int prev = (i + n - 1) % n;
                int[] bottom = sides[i].Take(counts[prev] + 1).ToArray();
                int[] top = right[prev];
                int[] start = sides[prev].Reverse().Take(counts[i] + 1).ToArray();
                Block(points, elements, bottom, top, start, left[i]);
            }
            if (n == 8)
            {
                // In the web between four openings the four strips meet in a regular centre block.
                int[][] middle = new int[4][];
                for (int i = 0; i < n; i += 2)
                {
                    int span = counts[8 + i % 4 / 2];
                    middle[i / 2] = Line(points, centres[i], centres[i + 1], span);
                    int[] bottom = sides[i].Skip(counts[(i + n - 1) % n]).Take(span + 1).ToArray();
                    Block(points, elements, bottom, middle[i / 2], left[i], right[i]);
                }
                Array.Reverse(middle[2]);
                Array.Reverse(middle[3]);
                Block(points, elements, middle[0], middle[2], middle[3], middle[1]);
            }
            if (n == 6)
            {
                int[] middle = Line(points, centres[0], centres[1], counts[6]);
                foreach (int i in new int[] { 0, 3 })
                {
                    int[] bottom = sides[i].Skip(counts[(i + n - 1) % n]).Take(counts[6] + 1).ToArray();
                    Block(points, elements, bottom, middle, left[i], right[i]);
                    Array.Reverse(middle);
                }
            }
            return true;
        }
        private static int[] Line(List<double[]> points, int start, int end, int count)
        {
            int[] line = new int[count + 1];
            line[0] = start;
            line[count] = end;
            for (int i = 1; i < count; i++)
            {
                double t = (double)i / count;
                line[i] = points.Count;
                points.Add(Between(points[start], points[end], t));
            }
            return line;
        }
        private static void Block(List<double[]> points, List<int[]> elements, int[] bottom, int[] top, int[] left, int[] right)
        {
            int[] row = bottom;
            for (int i = 1; i < left.Length; i++)
            {
                int[] next = i == left.Length - 1 ? top : Line(points, left[i], right[i], bottom.Length - 1);
                for (int j = 1; j < next.Length; j++)
                    elements.Add(new int[] { row[j - 1], row[j], next[j], next[j - 1] });
                row = next;
            }
        }
    }
}
