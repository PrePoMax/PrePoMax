// PrePoMax - Copyright (C) 2016-2026 Matej BorovinĹˇek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej BorovinĹˇek
// Contributors:

using System;
using System.Collections.Generic;
using System.Linq;
using CaeGlobals;

namespace CaeMesh
{
    public partial class PatchPartition
    {
        // Methods                                                                                                                  
        // Project across a cylindrical or conical web at constant azimuth or constant height.
        // Keep distances along the original chart polylines so the count solver and CAD lift
        // still use the same boundary. Never measure a conical web at a mean radius.
        private void AddNormalCuts(PatchGraph graph, PatchRegion region, Dictionary<int, double[][]> directions,
                                   Func<double[], Vec3D> lift, List<(PatchCut Cut, double Score)> candidates)
        {
            double[][][] lines = graph.CadPolylines;
            Vec3D[][] xyz = lines.Select(line => line.Select(lift).ToArray()).ToArray();
            // The longest circular trim is the best conditioned reference for the axis.
            Vec3D center = null, axis = null;
            double radius = 0;
            foreach (Vec3D[] arc in xyz.Where(e => e.Length >= 3).OrderByDescending(e => (e.Last() - e[0]).Len2))
            {
                Vec3D a = arc[0], b = arc[arc.Length / 2], c = arc.Last();
                if (Vec3D.CrossProduct(b - a, c - a).Len <= 1E-5 * (c - a).Len2) continue;
                Vec3D.GetCircle(a, b, c, out radius, out center, out axis);
                break;
            }
            if (axis == null || !(radius > 0) || !(axis.Normalize() > 0)) return;
            double Height(Vec3D p) { return Vec3D.DotProduct(p - center, axis); }
            Vec3D Radial(Vec3D p) { return p - center - Height(p) * axis; }
            double Angle(Vec3D a, Vec3D b)
            {
                return Math.Atan2(Vec3D.DotProduct(axis, Vec3D.CrossProduct(a, b)), Vec3D.DotProduct(a, b));
            }
            // Reject oblique trims, a different circle axis and the apex. A periodic seam
            // is harmless since all angles are measured on one directed segment at a time.
            double tol = 1E-6 * radius;
            Vec3D far = xyz.SelectMany(e => e).OrderByDescending(p => Math.Abs(Height(p))).First();
            if (Math.Abs(Height(far)) < tol) return;
            double slope = (Radial(far).Len - radius) / Height(far);
            bool[] rings = new bool[lines.Length];
            for (int e = 0; e < lines.Length; e++)
            {
                Vec3D a = xyz[e][0];
                rings[e] = Math.Abs(Height(a) - Height(xyz[e].Last())) < tol;
                foreach (Vec3D p in xyz[e])
                {
                    double r = Radial(p).Len;
                    if (!(r > tol && Math.Abs(r - radius - slope * Height(p)) < tol)) return;
                    if (rings[e] ? Math.Abs(Height(p) - Height(a)) > tol : Math.Abs(Angle(Radial(a), Radial(p))) > 1E-6)
                        return;
                }
            }
            foreach (var corner in directions)
            {
                int node = corner.Key;
                Vec3D p = xyz[node][0];
                double[] a = graph.NodePoints[node];
                for (int e = 0; e < lines.Length; e++)
                {
                    double along = 0;
                    for (int i = 1; i < lines[e].Length; i++)
                    {
                        Vec3D u = xyz[e][i - 1], v = xyz[e][i];
                        double t = rings[e] ? Angle(Radial(u), Radial(p)) / Angle(Radial(u), Radial(v)) :
                                              (Height(p) - Height(u)) / (Height(v) - Height(u));
                        double span = PatchPiece.GetDistance(lines[e][i - 1], lines[e][i]);
                        along += span;
                        if (!(t >= -1E-8 && t <= 1 + 1E-8)) continue;
                        double distance = rings[e] ? Math.Abs(Height(p) - Height(u)) * Math.Sqrt(1 + slope * slope) :
                                                     Radial(p).Len * Math.Abs(Angle(Radial(p), Radial(u)));
                        if (!(distance > tol)) break;
                        PatchPoint end = new PatchPoint(e, along - (1 - Math.Max(0, Math.Min(1, t))) * span);
                        double[] b = graph.GetPoint(end);
                        double[] ray = PatchPiece.GetDirection(a, b);
                        if (corner.Value.Min(d => GetAngleBetweenDeg(d, ray)) > MaxCornerDeviationDeg) break;
                        PatchPoint hit = CastPoint(graph, region, a, ray, node);
                        if (hit == null || hit.IsVertex || hit.CadEdge != e || Math.Abs(hit.Along - end.Along) > 1E-6 * span)
                            break;
                        double angle = GetAngleBetweenDeg(ray, GetTangentAt(lines[e], end.Along));
                        if (Math.Abs(90 - angle) <= MaxCornerDeviationDeg)
                            candidates.Add((new PatchCut(new PatchPoint(node), end), distance * (1 - 1E-6)));
                        break;
                    }
                }
            }
        }
    }
}
