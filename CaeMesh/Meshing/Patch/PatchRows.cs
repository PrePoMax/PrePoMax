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

namespace CaeMesh
{
    /// <summary>
    /// Straightens runs of regular quads from straight edges of a perforated plane. A run stops at a change of
    /// valence or at the first row of a bore. Its ends, the CAD boundary and the singular nodes stay in place.
    /// </summary>
    internal static class PatchRows
    {
        // Variables                                                                                                                
        private const double MaxBowInPitches = 0.45;
        private const double MinDirectionCosine = 0.94;


        // Static methods                                                                                                           
        internal static bool Improve(double[][] points, int[][] cells, int fixedCount, List<List<int>> loops,
                                     List<int>[] incident, double orientation)
        {
            double floor = QuadSmoothing.GetMinScaledJacobian(points, cells, orientation);
            if (!(floor > 0)) return false;
            double[][] offset = new double[points.Length][];
            for (int i = fixedCount; i < points.Length; i++) offset[i] = new double[2];
            bool[] held = new bool[points.Length];
            for (int i = 0; i < points.Length; i++) held[i] = i < fixedCount || incident[i].Count != 4;
            foreach (List<int> loop in loops) FitRing(points, cells, incident, loop, held, offset);
            //
            HashSet<int> visited = new HashSet<int>();
            foreach (List<int> loop in loops)
            {
                for (int i = 0; i < loop.Count; i++)
                {
                    int start = loop[i];
                    int a = loop[(i + loop.Count - 1) % loop.Count];
                    int b = loop[(i + 1) % loop.Count];
                    if (incident[start].Count != 2) continue;
                    double dx = points[b][0] - points[a][0];
                    double dy = points[b][1] - points[a][1];
                    double length = Math.Sqrt(dx * dx + dy * dy);
                    if (!(length > 0)) continue;
                    double cross = dx * (points[start][1] - points[a][1]) - dy * (points[start][0] - points[a][0]);
                    if (Math.Abs(cross) > 1E-7 * length * length) continue;
                    int next = Partner(cells, incident[start], start, a, b);
                    if (next < fixedCount || held[next] || visited.Contains(start)) continue;
                    // In a narrow passage the opposite wall is the other anchor. Follow the topological opposite
                    // edge, never the geometrically nearest node on a different branch of the mesh.
                    List<int> run = new List<int>() { start };
                    int previous = start;
                    while (!held[next])
                    {
                        run.Add(next);
                        int left = -1;
                        int right = -1;
                        foreach (int q in incident[next])
                        {
                            int[] cell = cells[q];
                            int k = Array.IndexOf(cell, next);
                            if (cell[(k + 1) % 4] == previous) left = cell[(k + 3) % 4];
                            if (cell[(k + 3) % 4] == previous) right = cell[(k + 1) % 4];
                        }
                        if (left < 0 || right < 0) break;
                        int other = Partner(cells, incident[next], next, left, right, previous);
                        if (other < 0 || run.Count > points.Length) break;
                        previous = next;
                        next = other;
                    }
                    if (!held[next]) continue;
                    if (next < fixedCount) visited.Add(next);
                    run.Add(next);
                    Align(points, offset, run, dx / length, dy / length);
                }
            }
            return Apply(points, cells, offset, fixedCount, orientation, floor, held, incident);
        }
        private static int Partner(int[][] cells, List<int> incident, int node, int a, int b, int skip = -1)
        {
            foreach (int q in incident)
            {
                int[] cell = cells[q];
                int k = Array.IndexOf(cell, node);
                int n = cell[(k + 1) % 4];
                if (n != a && n != b && n != skip) return n;
                n = cell[(k + 3) % 4];
                if (n != a && n != b && n != skip) return n;
            }
            return -1;
        }
        private static void Align(double[][] points, double[][] offset, List<int> run, double tx, double ty)
        {
            double[] first = points[run[0]];
            double[] last = points[run[run.Count - 1]];
            double dx = last[0] - first[0];
            double dy = last[1] - first[1];
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (!(length > 0) || Math.Abs(dx * ty - dy * tx) < MinDirectionCosine * length) return;
            double nx = -dy / length;
            double ny = dx / length;
            double limit = MaxBowInPitches * length / (run.Count - 1);
            for (int i = 1; i < run.Count - 1; i++)
            {
                double[] p = points[run[i]];
                double[] before = points[run[i - 1]];
                double[] after = points[run[i + 1]];
                double span = PatchPiece.GetDistance(before, after);
                if (Math.Abs((p[0] - first[0]) * nx + (p[1] - first[1]) * ny) > limit ||
                    (after[0] - before[0]) * dx + (after[1] - before[1]) * dy < MinDirectionCosine * length * span)
                    return;
            }
            for (int i = 1; i < run.Count - 1; i++)
            {
                int node = run[i];
                double distance = (first[0] - points[node][0]) * nx + (first[1] - points[node][1]) * ny;
                offset[node][0] += distance * nx;
                offset[node][1] += distance * ny;
            }
        }
        // Keep the first row of a circular hole radial. Its thickness follows the local clearance already
        // found by the mesher, so a nearby straight edge or second hole can still pinch the row.
        private static void FitRing(double[][] points, int[][] cells, List<int>[] incident, List<int> loop,
                                    bool[] held, double[][] offset)
        {
            int n = loop.Count;
            if (n < 6) return;
            double[] a = points[loop[0]];
            double[] b = points[loop[n / 3]];
            double[] c = points[loop[2 * n / 3]];
            double u = b[0] - a[0];
            double v = b[1] - a[1];
            double x = c[0] - a[0];
            double y = c[1] - a[1];
            double det = 2 * (u * y - v * x);
            double ab = u * u + v * v;
            double ac = x * x + y * y;
            if (Math.Abs(det) <= 1E-8 * (ab + ac)) return;
            double[] centre = new double[] { a[0] + (ab * y - ac * v) / det, a[1] + (ac * u - ab * x) / det };
            double radius = PatchPiece.GetDistance(a, centre);
            foreach (int node in loop)
                if (Math.Abs(PatchPiece.GetDistance(points[node], centre) - radius) > 1E-6 * radius) return;
            for (int i = 0; i < n; i++)
            {
                int node = loop[i];
                if (incident[node].Count != 2) continue;
                int partner = Partner(cells, incident[node], node, loop[(i + n - 1) % n], loop[(i + 1) % n]);
                if (partner < 0 || held[partner]) continue;
                double length = PatchPiece.GetDistance(points[node], points[partner]);
                double r = PatchPiece.GetDistance(points[partner], centre);
                if (r - radius < MinDirectionCosine * length) continue;
                held[partner] = true;
                for (int d = 0; d < 2; d++)
                    offset[partner][d] = centre[d] + (points[node][d] - centre[d]) * r / radius - points[partner][d];
            }
        }
        // Back off only at the cells that would lose quality. Reject the remaining moves if they cannot
        // preserve the worst corner and keep the local edge lengths close to their original values.
        private static bool Apply(double[][] points, int[][] cells, double[][] offset, int fixedCount,
                                  double orientation, double floor, bool[] held, List<int>[] incident)
        {
            double[][] trial = QuadSmoothing.CopyPoints(points);
            double[] minima = new double[cells.Length];
            for (int q = 0; q < cells.Length; q++)
            {
                double value = 1;
                for (int c = 0; c < 4; c++)
                    value = Math.Min(value, QuadSmoothing.GetElementScaledJacobian(points, cells[q], c, orientation));
                minima[q] = Math.Max(floor, Math.Min(0.9, value - 0.04));
            }
            // Spread a correction to the next regular rows. A sharp jump in the displacement creates another
            // kink a cell away from the one removed. Never carry the displacement through a singularity.
            double[][] target = QuadSmoothing.CopyPoints(points);
            for (int i = fixedCount; i < points.Length; i++)
                for (int d = 0; d < 2; d++) target[i][d] += offset[i][d];
            bool[] reduce = new bool[points.Length];
            for (int pass = 0; pass < 12; pass++)
            {
                bool moved = false;
                for (int i = fixedCount; i < points.Length; i++)
                {
                    if (!reduce[i]) continue;
                    for (int d = 0; d < 2; d++)
                        target[i][d] = pass < 6 ? 0.5 * (trial[i][d] + points[i][d]) : points[i][d];
                    reduce[i] = false;
                }
                for (int i = fixedCount; i < points.Length; i++)
                {
                    for (int d = 0; d < 2; d++)
                    {
                        double move = target[i][d] - points[i][d];
                        if (!held[i] && pass < 6)
                        {
                            double sum = 0;
                            foreach (int q in incident[i])
                            {
                                int[] cell = cells[q];
                                int n = cell[(Array.IndexOf(cell, i) + 1) % 4];
                                sum += target[n][d] - points[n][d];
                            }
                            move = 0.6 * move + 0.1 * sum;
                        }
                        trial[i][d] = points[i][d] + move;
                    }
                    moved |= trial[i][0] != points[i][0] || trial[i][1] != points[i][1];
                }
                if (!moved) return false;
                bool valid = true;
                for (int q = 0; q < cells.Length; q++)
                {
                    int[] cell = cells[q];
                    for (int c = 0; c < 4; c++)
                    {
                        int a = cell[c];
                        int b = cell[(c + 1) % 4];
                        double length = PatchPiece.GetDistance(points[a], points[b]);
                        double changed = PatchPiece.GetDistance(trial[a], trial[b]);
                        if (changed >= 0.75 * length && changed <= 1.25 * length &&
                            QuadSmoothing.GetElementScaledJacobian(trial, cell, c, orientation) >= minima[q]) continue;
                        foreach (int node in cell) reduce[node] = true;
                        valid = false;
                        break;
                    }
                }
                if (!valid) continue;
                Array.Copy(trial, points, points.Length);
                return true;
            }
            return false;
        }
    }
}
