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
    /// Coarsens two complete annular rows of a planar patch when one row fits the bore clearance and the adjoining
    /// mesh better. A retained column still connects the same CAD and outer nodes, and patch interfaces stay fixed.
    /// </summary>
    internal static class SubmapPatchRings
    {
        // Variables                                                                                                                
        private const double MaxCircleError = 0.002;
        private const double MinRadialAlignment = 0.94;
        private const double MaxJacobianLoss = 0.008;
        private const double MaxAspectPenaltyShare = 0.92;
        private const double MaxAreaJumpPenaltyShare = 0.75;


        // Static methods                                                                                                           
        internal static bool Improve(ref double[][] points, ref int[][] cells, int boundaryCount, int[][] interfaces,
                                     int[] middleNodes, bool shortContours = false)
        {
            if (interfaces == null || interfaces.Length == 0 || cells.Length == 0) return false;
            double orientation = Math.Sign(GetSignedArea(points, cells[0]));
            if (orientation == 0) return false;
            Dictionary<(int, int), (int First, int Second)> owners = new Dictionary<(int, int), (int, int)>();
            foreach (int[] cell in cells)
                if (cell.Length != 4) return false;
            int[] incidents = new int[points.Length];
            for (int q = 0; q < cells.Length; q++)
            {
                int[] cell = cells[q];
                for (int k = 0; k < cell.Length; k++)
                {
                    int a = cell[k];
                    int b = cell[(k + 1) % cell.Length];
                    incidents[a]++;
                    var edge = GetEdge(a, b);
                    if (owners.TryGetValue(edge, out var owner))
                    {
                        if (owner.Second >= 0) return false;
                        owners[edge] = (owner.First, q);
                    }
                    else owners.Add(edge, (q, -1));
                }
            }
            int[] next = new int[boundaryCount];
            for (int n = 0; n < boundaryCount; n++) next[n] = -1;
            foreach (int[] cell in cells)
            {
                for (int k = 0; k < cell.Length; k++)
                {
                    int a = cell[k];
                    int b = cell[(k + 1) % cell.Length];
                    if (owners[GetEdge(a, b)].Second >= 0) continue;
                    if (a >= boundaryCount || b >= boundaryCount || next[a] >= 0) return false;
                    next[a] = b;
                }
            }
            //
            HashSet<int> held = new HashSet<int>();
            foreach (int[] seam in interfaces) held.UnionWith(seam);
            HashSet<int> originalMiddle = new HashSet<int>(middleNodes ?? Array.Empty<int>());
            HashSet<int> reserved = new HashSet<int>();
            Dictionary<int, int[]> replacements = new Dictionary<int, int[]>();
            HashSet<int> removed = new HashSet<int>();
            bool[] visited = new bool[boundaryCount];
            for (int start = 0; start < boundaryCount; start++)
            {
                if (visited[start] || next[start] < 0) continue;
                List<int> loop = new List<int>();
                int n = start;
                while (n >= 0 && !visited[n])
                {
                    visited[n] = true;
                    loop.Add(n);
                    n = next[n];
                }
                if (n != start || loop.Count < 8) continue;
                int[] bore = loop.ToArray();
                if (orientation * GetSignedArea(points, bore) >= 0 ||
                    !TryGetCircle(points, bore, out double[] centre)) continue;
                //
                if (!TryGetNextRow(bore, null, cells, owners, out int[] middle, out int[] innerCells) ||
                    !TryGetNextRow(middle, innerCells, cells, owners, out int[] rim, out int[] outerCells)) continue;
                HashSet<int> allNodes = new HashSet<int>(bore);
                bool isolated = true;
                int marked = 0;
                foreach (int node in middle)
                {
                    if (node < boundaryCount || held.Contains(node) || incidents[node] != 4 || !allNodes.Add(node))
                    {
                        isolated = false;
                        break;
                    }
                    if (originalMiddle.Contains(node)) marked++;
                }
                // A partly retained original middle row can meet a rebuilt sweep transition.
                if (!isolated || (marked > 0 && marked < middle.Length)) continue;
                foreach (int node in rim)
                {
                    if (node < boundaryCount || !allNodes.Add(node))
                    {
                        isolated = false;
                        break;
                    }
                }
                if (!isolated || !AreRadialRows(points, centre, bore, middle, rim)) continue;
                //
                HashSet<int> band = new HashSet<int>(innerCells);
                band.UnionWith(outerCells);
                if (band.Count != 2 * bore.Length || band.Overlaps(reserved)) continue;
                int[][] merged = new int[bore.Length][];
                double oldAspect = 0, newAspect = 0, oldJump = 0, newJump = 0;
                double maxOldJump = 0, maxNewJump = 0;
                double oldQuality = 1, newQuality = 1;
                for (int k = 0; k < bore.Length; k++)
                {
                    int j = (k + 1) % bore.Length;
                    var edge = owners[GetEdge(rim[k], rim[j])];
                    int outside = edge.First == outerCells[k] ? edge.Second : edge.First;
                    if (outside < 0 || band.Contains(outside) || reserved.Contains(outside))
                    {
                        isolated = false;
                        break;
                    }
                    double neighbourArea = Math.Abs(GetSignedArea(points, cells[outside]));
                    double previousArea = Math.Abs(GetSignedArea(points, cells[outerCells[k]]));
                    int[] quad = new int[] { bore[k], bore[j], rim[j], rim[k] };
                    merged[k] = quad;
                    double mergedArea = orientation * GetSignedArea(points, quad);
                    if (!(neighbourArea > 0 && previousArea > 0 && mergedArea > 0))
                    {
                        isolated = false;
                        break;
                    }
                    oldQuality = Math.Min(oldQuality, GetQuality(points, cells[innerCells[k]], orientation));
                    oldQuality = Math.Min(oldQuality, GetQuality(points, cells[outerCells[k]], orientation));
                    newQuality = Math.Min(newQuality, GetQuality(points, quad, orientation));
                    oldAspect += 0.5 * (GetAspectPenalty(points, bore, middle, k, j) +
                                        GetAspectPenalty(points, middle, rim, k, j));
                    newAspect += GetAspectPenalty(points, bore, rim, k, j);
                    double oldPenalty = GetSizePenalty(previousArea, neighbourArea);
                    double newPenalty = GetSizePenalty(mergedArea, neighbourArea);
                    oldJump += oldPenalty;
                    newJump += newPenalty;
                    maxOldJump = Math.Max(maxOldJump, oldPenalty);
                    maxNewJump = Math.Max(maxNewJump, newPenalty);
                }
                // A regular closed contour with fewer than 20 edges has to bend by more than
                // 18 degrees on average. Prefer a single ring if it improves the aspect ratio
                // while keeping the adjacent areas within a factor of two and the corners sound.
                bool sharp = shortContours && bore.Length < 20 && newQuality >= 0.75 &&
                             newAspect < oldAspect && maxNewJump < GetSizePenalty(2, 1);
                if (!isolated || !sharp && (!(newQuality > 0 && newQuality >= oldQuality - MaxJacobianLoss) ||
                    !(newAspect < MaxAspectPenaltyShare * oldAspect) ||
                    !(newJump < MaxAreaJumpPenaltyShare * oldJump && maxNewJump <= maxOldJump))) continue;
                //
                reserved.UnionWith(band);
                for (int k = 0; k < bore.Length; k++)
                {
                    int j = (k + 1) % bore.Length;
                    var edge = owners[GetEdge(rim[k], rim[j])];
                    reserved.Add(edge.First == outerCells[k] ? edge.Second : edge.First);
                    replacements.Add(innerCells[k], merged[k]);
                    removed.Add(outerCells[k]);
                }
            }
            if (removed.Count == 0) return false;
            int[][] result = new int[cells.Length - removed.Count][];
            int pos = 0;
            for (int q = 0; q < cells.Length; q++)
                if (!removed.Contains(q)) result[pos++] = replacements.TryGetValue(q, out int[] quad) ? quad : cells[q];
            cells = result;
            return true;
        }
        private static (int, int) GetEdge(int a, int b)
        {
            return a < b ? (a, b) : (b, a);
        }
        private static bool TryGetNextRow(int[] row, int[] inside, int[][] cells,
                                          Dictionary<(int, int), (int First, int Second)> owners,
                                          out int[] next, out int[] outside)
        {
            int n = row.Length;
            next = new int[n];
            outside = new int[n];
            int previousEnd = -1;
            for (int k = 0; k < n; k++)
            {
                int a = row[k];
                int b = row[(k + 1) % n];
                if (!owners.TryGetValue(GetEdge(a, b), out var edge)) return false;
                int prior = inside == null ? -1 : inside[k];
                if (edge.First != prior && edge.Second != prior) return false;
                int q = edge.First == prior ? edge.Second : edge.First;
                if (q < 0) return false;
                int[] cell = cells[q];
                int j = Array.IndexOf(cell, a);
                if (j < 0 || cell[(j + 1) % 4] != b) return false;
                next[k] = cell[(j + 3) % 4];
                outside[k] = q;
                if (k > 0 && previousEnd != next[k]) return false;
                previousEnd = cell[(j + 2) % 4];
            }
            return previousEnd == next[0];
        }
        private static bool TryGetCircle(double[][] points, int[] loop, out double[] centre)
        {
            centre = null;
            double[] a = points[loop[0]];
            double[] b = points[loop[loop.Length / 3]];
            double[] c = points[loop[2 * loop.Length / 3]];
            double bx = b[0] - a[0], by = b[1] - a[1];
            double cx = c[0] - a[0], cy = c[1] - a[1];
            double b2 = bx * bx + by * by, c2 = cx * cx + cy * cy;
            double cross = bx * cy - by * cx;
            if (!(Math.Abs(cross) > 1E-8 * Math.Sqrt(b2 * c2))) return false;
            double x = (cy * b2 - by * c2) / (2 * cross);
            double y = (bx * c2 - cx * b2) / (2 * cross);
            double radius = Math.Sqrt(x * x + y * y);
            double[] candidate = new double[] { a[0] + x, a[1] + y };
            foreach (int n in loop)
                if (!(Math.Abs(PatchPiece.GetDistance(points[n], candidate) - radius) <= MaxCircleError * radius)) return false;
            centre = candidate;
            return true;
        }
        private static bool AreRadialRows(double[][] points, double[] centre, int[] bore, int[] middle, int[] rim)
        {
            for (int k = 0; k < bore.Length; k++)
            {
                double[] p = points[bore[k]];
                double[] q = points[middle[k]];
                double[] r = points[rim[k]];
                double ux = p[0] - centre[0], uy = p[1] - centre[1];
                double vx = r[0] - p[0], vy = r[1] - p[1];
                double length = Math.Sqrt((ux * ux + uy * uy) * (vx * vx + vy * vy));
                if (!(length > 0 && ux * vx + uy * vy >= MinRadialAlignment * length) ||
                    PatchPiece.GetDistance(q, centre) <= PatchPiece.GetDistance(p, centre) ||
                    PatchPiece.GetDistance(r, centre) <= PatchPiece.GetDistance(q, centre)) return false;
            }
            return true;
        }
        private static double GetAspectPenalty(double[][] points, int[] start, int[] end, int a, int b)
        {
            double tangent = PatchPiece.GetDistance(points[start[a]], points[start[b]]) +
                             PatchPiece.GetDistance(points[end[a]], points[end[b]]);
            double radial = PatchPiece.GetDistance(points[start[a]], points[end[a]]) +
                            PatchPiece.GetDistance(points[start[b]], points[end[b]]);
            return GetSizePenalty(tangent, radial);
        }
        private static double GetSizePenalty(double a, double b)
        {
            double jump = Math.Log(a / b);
            return jump * jump;
        }
        private static double GetSignedArea(double[][] points, int[] cycle)
        {
            double[] a = points[cycle[0]];
            double area = 0;
            for (int i = 2; i < cycle.Length; i++)
            {
                double[] b = points[cycle[i - 1]];
                double[] c = points[cycle[i]];
                area += (b[0] - a[0]) * (c[1] - a[1]) - (b[1] - a[1]) * (c[0] - a[0]);
            }
            return 0.5 * area;
        }
        private static double GetQuality(double[][] points, int[] quad, double orientation)
        {
            double min = 1;
            for (int k = 0; k < 4; k++)
                min = Math.Min(min, QuadSmoothing.GetScaledJacobian(points, quad, k, orientation));
            return min;
        }
    }
}

