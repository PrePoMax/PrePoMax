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
    /// Replaces the two touching fillet patches of an eight-interval semicircle by one strip around a
    /// three by two core. The five nodes across the diameter resume the four rows of the stem.
    /// </summary>
    internal static class PatchRoundEnd
    {
        // Static methods                                                                                                           
        internal static bool TryFit(double[][] points, int[][] cells, int fixedCount, List<List<int>> loops,
                                    List<int>[] incident, double orientation, out double[][] fitted, out int[][] elements)
        {
            fitted = null;
            elements = null;
            if (loops.Count != 2 || !incident.Any(list => list.Count == 6)) return false;
            foreach (List<int> loop in loops)
            {
                if (loop.Count < 11) continue;
                for (int start = 0; start < loop.Count; start++)
                {
                    int[] arc = new int[9];
                    for (int k = 0; k <= 8; k++) arc[k] = loop[(start + k) % loop.Count];
                    double[] a = points[arc[0]];
                    double[] b = points[arc[8]];
                    double[] centre = { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2 };
                    double radius = PatchPiece.GetDistance(a, centre);
                    if (!(radius > 0)) continue;
                    double[] axis = { points[arc[4]][0] - centre[0], points[arc[4]][1] - centre[1] };
                    double[] across = { a[0] - centre[0], a[1] - centre[1] };
                    double[] At(double u, double v)
                    {
                        return new double[] { centre[0] + u * axis[0] + v * across[0],
                                              centre[1] + u * axis[1] + v * across[1] };
                    }
                    if (Math.Abs(axis[0] * across[0] + axis[1] * across[1]) > 1E-6 * radius * radius ||
                        Math.Abs(PatchPiece.GetDistance(centre, points[arc[4]]) - radius) > 1E-6 * radius) continue;
                    int[] strip = new int[9];
                    bool valid = true;
                    for (int k = 0; k <= 8; k++)
                    {
                        double angle = k * Math.PI / 8;
                        if (incident[arc[k]].Count != 2 ||
                            PatchPiece.GetDistance(points[arc[k]], At(Math.Sin(angle), Math.Cos(angle))) > 1E-6 * radius)
                        {
                            valid = false;
                            break;
                        }
                        int[] cell = cells[incident[arc[k]][0]];
                        int j = Array.IndexOf(cell, arc[k]);
                        strip[k] = cell[(j + 1) % 4] < fixedCount ? cell[(j + 3) % 4] : cell[(j + 1) % 4];
                    }
                    if (!valid || strip.Any(n => n < fixedCount) || strip.Distinct().Count() != 9) continue;
                    HashSet<int> removed = new HashSet<int>();
                    for (int k = 1; k < 8; k++) removed.UnionWith(incident[strip[k]]);
                    if (removed.Count != 12) continue;
                    HashSet<int> other = new HashSet<int>(removed.SelectMany(q => cells[q]));
                    other.ExceptWith(arc);
                    other.ExceptWith(strip);
                    if (other.Count != 1) continue;
                    int middle = other.First();
                    if (middle < fixedCount || incident[middle].Count != 6 || incident[middle].Count(removed.Contains) != 4 ||
                        incident[strip[0]].Count(removed.Contains) != 2 || incident[strip[8]].Count(removed.Contains) != 2)
                        continue;
                    //
                    // The twelve old cells must meet the stem only along these four edges.
                    int[] seam = { arc[0], strip[0], middle, strip[8], arc[8] };
                    if (!MatchesBoundary(cells, removed, arc, seam)) continue;
                    double[][] trial = QuadSmoothing.CopyPoints(points);
                    Array.Resize(ref trial, points.Length + 2);
                    trial[middle] = centre;
                    trial[strip[4]] = At(0.72, 0);
                    int[] spine = { middle, points.Length, points.Length + 1, strip[4] };
                    trial[spine[1]] = At(0.24, 0);
                    trial[spine[2]] = At(0.48, 0);
                    List<int[]> patch = new List<int[]>();
                    for (int k = 0; k < 8; k++)
                        patch.Add(new int[] { arc[k], arc[k + 1], strip[k + 1], strip[k] });
                    for (int side = 0; side < 2; side++)
                    {
                        int sign = side == 0 ? 1 : -1;
                        int first = side * 8;
                        trial[strip[first]] = At(0, sign * 0.5);
                        trial[strip[first + sign]] = At(0.26, sign * 0.49);
                        trial[strip[first + 2 * sign]] = At(0.49, sign * 0.38);
                        trial[strip[first + 3 * sign]] = At(0.72, sign * 0.26);
                        for (int k = 0; k < 3; k++)
                        {
                            int[] quad = { strip[first + sign * k], strip[first + sign * (k + 1)], spine[k + 1], spine[k] };
                            if (side == 1) Array.Reverse(quad);
                            patch.Add(quad);
                        }
                    }
                    if (QuadSmoothing.GetElementScaledJacobian(trial, patch[0], 0, orientation) < 0)
                        foreach (int[] quad in patch) Array.Reverse(quad);
                    Relax(trial, cells, incident, fixedCount, loops.First(l => l != loop), strip, middle, axis, radius);
                    int[][] result = cells.Where((cell, q) => !removed.Contains(q)).Concat(patch).ToArray();
                    double quality = QuadSmoothing.GetMinScaledJacobian(trial, result, orientation);
                    if (!(quality >= QuadSmoothing.GetMinScaledJacobian(points, cells, orientation))) continue;
                    fitted = trial;
                    elements = result;
                    return true;
                }
            }
            return false;
        }
        private static bool MatchesBoundary(int[][] cells, HashSet<int> removed, int[] arc, int[] seam)
        {
            HashSet<(int, int)> edges = new HashSet<(int, int)>();
            foreach (int q in removed)
            {
                int[] cell = cells[q];
                for (int i = 0; i < 4; i++)
                {
                    int a = cell[i];
                    int b = cell[(i + 1) % 4];
                    if (!edges.Remove((b, a))) edges.Add((a, b));
                }
            }
            foreach (int[] path in new int[][] { arc, seam })
                for (int i = 1; i < path.Length; i++)
                    if (!edges.Remove((path[i - 1], path[i])) && !edges.Remove((path[i], path[i - 1]))) return false;
            return edges.Count == 0;
        }
        // Match reflected pairs on the first three contours of a centred bore before relaxing the outer rows.
        private static void Relax(double[][] points, int[][] cells, List<int>[] incident, int fixedCount,
                                  List<int> bore, int[] strip, int middle, double[] axis, double radius)
        {
            double ux = axis[0] / radius;
            double uy = axis[1] / radius;
            double cx = bore.Average(n => points[n][0]);
            double cy = bore.Average(n => points[n][1]);
            double[] centre = { cx, cy };
            double r = PatchPiece.GetDistance(points[bore[0]], centre);
            if (bore.Count < 8 || bore.Count % 4 != 0 || !(r > 0) ||
                bore.Any(n => Math.Abs(PatchPiece.GetDistance(points[n], centre) - r) > 1E-6 * r)) return;
            double X(int n) { return (points[n][0] - cx) * ux + (points[n][1] - cy) * uy; }
            double Y(int n) { return (points[n][1] - cy) * ux - (points[n][0] - cx) * uy; }
            void Set(int n, double x, double y)
            {
                points[n][0] = cx + x * ux - y * uy;
                points[n][1] = cy + y * ux + x * uy;
            }
            double stepAngle = 2 * Math.PI / bore.Count;
            foreach (int n in bore)
            {
                double index = Math.Atan2(Y(n), X(n)) / stepAngle;
                if (Math.Abs(index - Math.Round(index)) > 1E-6) return;
            }
            HashSet<int> held = new HashSet<int>(strip) { middle };
            HashSet<int> previous = new HashSet<int>(bore);
            HashSet<int> used = new HashSet<int>(bore);
            for (int layer = 1; layer <= 3; layer++)
            {
                HashSet<int> next = new HashSet<int>();
                foreach (int node in previous)
                    foreach (int q in incident[node]) next.UnionWith(cells[q]);
                next.ExceptWith(used);
                int count = next.Count;
                if (count != bore.Count + (layer == 3 ? 8 : 0) || next.Any(n => n < fixedCount || held.Contains(n))) return;
                double step = 2 * Math.PI / count;
                int[] ring = next.OrderBy(n => (Math.Atan2(Y(n), X(n)) + 2 * Math.PI + step / 2) % (2 * Math.PI)).ToArray();
                double[] xs = ring.Select(X).ToArray();
                double[] ys = ring.Select(Y).ToArray();
                double mean = ring.Average(n => PatchPiece.GetDistance(points[n], centre));
                // Bring the shoulders of the last contour out to the columns which pass beside the bore.
                // A column has a definite offset only if it meets both long sides at the same station.
                double station = 0;
                if (layer == 3 && count % 8 == 0)
                {
                    int corner = count / 8;
                    double flank = xs.Take(corner + 1).Average();
                    double pitch = mean * step;
                    var ends = Enumerable.Range(0, fixedCount).Where(n => Math.Abs(Math.Abs(X(n)) - flank) < pitch / 2 &&
                                                                       Math.Abs(Y(n)) > mean).ToArray();
                    if (ends.Length == 4 && ends.Max(n => Math.Abs(X(n))) - ends.Min(n => Math.Abs(X(n))) < pitch / 8)
                        station = ends.Average(n => Math.Abs(X(n)));
                }
                for (int k = 0; k < count; k++)
                {
                    int j = (count - k) % count;
                    int a = (k + count / 2) % count;
                    int b = (j + count / 2) % count;
                    double x = (xs[k] + xs[j] - xs[a] - xs[b]) / 4;
                    double y = (ys[k] - ys[j] - ys[a] + ys[b]) / 4;
                    if (station > 0 && Math.Abs(x) >= Math.Abs(y) && Math.Abs(x) < station)
                        x = Math.Sign(x) * station;
                    if (layer == 1)
                    {
                        x = mean * Math.Cos(step * k);
                        y = mean * Math.Sin(step * k);
                    }
                    Set(ring[k], x, y);
                }
                held.UnionWith(next);
                used.UnionWith(next);
                previous = next;
            }
            // Across straight spans, favour the opposite pair perpendicular to each coordinate.
            HashSet<int> transition = new HashSet<int>();
            foreach (int i in previous)
                foreach (int q in incident[i]) transition.UnionWith(cells[q]);
            for (int pass = 0; pass < 240; pass++)
            {
                for (int node = fixedCount; node < incident.Length; node++)
                {
                    if (held.Contains(node) || incident[node].Count != 4) continue;
                    double x = X(node);
                    double y = Y(node);
                    double sx = 0;
                    double sy = 0;
                    double weight = transition.Contains(node) ? 0.06 : 0.005;
                    int horizontal = 0;
                    foreach (int q in incident[node])
                    {
                        int[] cell = cells[q];
                        int n = cell[(Array.IndexOf(cell, node) + 1) % 4];
                        double dx = X(n) - x;
                        double dy = Y(n) - y;
                        bool along = Math.Abs(dx) > Math.Abs(dy);
                        if (along) horizontal++;
                        sx += along ? weight * dx : dx;
                        sy += along ? dy : weight * dy;
                    }
                    if (horizontal == 2) Set(node, x + sx / (2 + 2 * weight), y + sy / (2 + 2 * weight));
                }
            }
        }
    }
}
