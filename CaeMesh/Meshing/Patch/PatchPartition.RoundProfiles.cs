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
    public partial class PatchPartition
    {
        // Methods                                                                                                                  
        private static double[] Midpoint(double[] a, double[] b)
        {
            return new double[] { (a[0] + b[0]) / 2, (a[1] + b[1]) / 2 };
        }
        // A broad opening surrounded by smaller bores needs more neighbours than an ordinary
        // bolt in the same pattern. Return the typical bore perimeter, or zero for a uniform field.
        internal static double GetWindowBorePerimeter(double[] lengths)
        {
            if (lengths.Length < 5) return 0;
            double small = lengths.OrderBy(x => x).ElementAt(lengths.Length / 2);
            if (!(small > 0) || lengths.Count(v => v <= 1.8 * small) < 4) return 0;
            // Windows flanking a common web can be individually smaller than a single central opening.
            if (lengths.Max() <= 2.5 * small && lengths.Count(v => v > 1.6 * small) < 2 &&
                lengths.Count(v => v > 1.4 * small) < 3) return 0;
            return small;
        }
        // Smooth contours have no reflex vertices to start the shoulder cuts. Work in the surface chart,
        // casting from each opening through the material to the first visible boundary.
        private PatchPlan SplitRoundProfiles(PatchGraph graph, PatchRegion region, bool cluster = false, bool retry = false,
                                             bool requireRadial = false)
        {
            int n = region.Holes.Count;
            if (n == 0) return null;
            // Repeated scallops can be shallower than a semicircle. Only broaden the mouth-angle
            // tolerance for a field of bores bounded by at least four pairs of convex corners.
            bool scalloped = cluster && n >= 5 && region.Outer.Length >= 8;
            bool oblique = false;
            List<double[]> corners = new List<double[]>();
            foreach (PatchPiece[] cycle in region.Cycles)
            {
                for (int i = 0; i < cycle.Length; i++)
                {
                    double angle = GetAngleDeg(cycle[(i + cycle.Length - 1) % cycle.Length], cycle[i]);
                    if (Math.Abs(angle - 180) <= StraightToleranceDeg) continue;
                    // A convex trim across a rounded shoulder can leave an obtuse corner.
                    // Keep the vertex and carry two rows through it when both can meet
                    // the nominal corner count, just as on a continuous outer run.
                    if (cluster && cycle == region.Outer && angle < 180 && PatchFace.GetCornerCount(angle) == 2) continue;
                    if (cycle != region.Outer || Math.Abs(angle - 90) > (scalloped ? 48 : StraightToleranceDeg)) return null;
                    if (Math.Abs(angle - 90) > StraightToleranceDeg) oblique = true;
                    corners.Add(cycle[i].Start);
                }
            }
            if (cluster && n < 4 && corners.Count == 0) return null;
            if (corners.Count != 0 && !cluster && (n != 2 || corners.Count != 2)) return null;
            double[] perimeters = region.Holes.Select(h => h.Sum(e => e.Length)).ToArray();
            double small = GetWindowBorePerimeter(perimeters);
            bool window = small > 0;
            int hub = -1;
            bool fanRing = false;
            bool Large(int i)
            {
                return fanRing && hub == i || window && i < n && perimeters[i] > 1.8 * small;
            }
            double[][] centres = new double[n][];
            bool[] elongated = new bool[n];
            bool hasSlot = false;
            int longSlots = 0;
            bool[] bent = new bool[n];
            for (int i = 0; i < n; i++)
            {
                double[][] samples = PatchPiece.Resample(GetClosedPolyline(region.Holes[i]), 64).Take(64).ToArray();
                centres[i] = new double[] { samples.Average(p => p[0]), samples.Average(p => p[1]) };
                double[] radius = region.Holes[i].SelectMany(e => e.Points)
                                                 .Select(p => PatchPiece.GetDistance(p, centres[i])).ToArray();
                double[] sampled = samples.Select(p => PatchPiece.GetDistance(p, centres[i])).ToArray();
                if (sampled.Max() > 1.65 * sampled.Min()) longSlots++;
                if (cluster && sampled.Max() > 1.75 * sampled.Min() &&
                    TrySlotMidpoint(region.Holes[i], samples, retry ? 0.07 : 0.085, out double[] pole))
                {
                    bent[i] = true;
                    if (corners.Count == 0 && PatchRegion.Contains(region.Holes[i], centres[i]))
                        pole = Midpoint(centres[i], pole);
                    centres[i] = pole;
                    elongated[i] = true;
                    hasSlot = true;
                    continue;
                }
                elongated[i] = radius.Max() > 1.4 * radius.Min();
                // A long straight side can have only its end points in the CAD polyline.
                // Also check the sampled contour for a pronounced slot missed at the ends.
                if (elongated[i])
                {
                    hasSlot = true;
                    continue;
                }
                radius = sampled;
                elongated[i] = radius.Max() > 1.75 * radius.Min();
                if (radius.Max() > 1.4 * radius.Min()) hasSlot = true;
            }
            int curvedSlots = bent.Count(value => value);
            // A central bore can see all slots in a single ring even if their perimeters
            // are similar. Distinguish a single ring from staggered rows by centre distances,
            // independent of the number of CAD pieces on each opening.
            if (cluster && corners.Count == 0 && (n >= 6 || curvedSlots == n - 1) && hasSlot)
            {
                double[][] rim = PatchPiece.Resample(GetClosedPolyline(region.Outer), 64).Take(64).ToArray();
                double[] axis = new double[] { rim.Average(p => p[0]), rim.Average(p => p[1]) };
                double[] radii = rim.Select(p => PatchPiece.GetDistance(p, axis)).ToArray();
                double[] distances = centres.Select(p => PatchPiece.GetDistance(p, axis)).ToArray();
                int centre = Array.IndexOf(distances, distances.Min());
                double tolerance = curvedSlots > 0 ? 0.16 : 0.1;
                double roundness = curvedSlots > 0 ? 1.30 : 1.15;
                if (distances[centre] < tolerance * radii.Min() && !elongated[centre] && radii.Max() < roundness * radii.Min())
                {
                    hub = centre;
                    fanRing = distances.Max() < 1.2 * distances.OrderBy(v => v).ElementAt(1);
                }
            }
            // In a field of slots the axes of a rectangular array need not follow any of the flanks.
            bool channels = n >= 4 && elongated.All(value => value);
            if (channels && !cluster) return null;
            bool seekGap = cluster && !channels || n == 3 && elongated.Count(value => value) >= 2;
            if (seekGap && cluster && elongated.Count(value => value) == 1)
            {
                // Leave an axial slot in a symmetric ring connected along the original spokes.
                int slot = Array.IndexOf(elongated, true);
                double[] centre = centres[slot];
                foreach (PatchPiece side in region.Holes[slot])
                {
                    if (Math.Abs(side.TurnDeg) >= 20 || side.Length < 0.1 * region.Holes[slot].Sum(e => e.Length)) continue;
                    double[] tangent = PatchPiece.GetDirection(side.Start, side.End);
                    bool forward = false, backward = false;
                    foreach (double[] point in centres)
                    {
                        if (point == centre) continue;
                        double[] dir = PatchPiece.GetDirection(centre, point);
                        double dot = dir[0] * tangent[0] + dir[1] * tangent[1];
                        if (dot > 0.998) forward = true;
                        if (dot < -0.998) backward = true;
                    }
                    if (forward && backward)
                    {
                        double[] mean = new double[] { centres.Average(p => p[0]), centres.Average(p => p[1]) };
                        if (PatchPiece.GetDistance(mean, centre) < 0.1 * side.Length) seekGap = false;
                    }
                }
            }
            HashSet<int> outer = new HashSet<int>(region.Outer.Select(e => e.Id));
            List<PatchCut> cuts = new List<PatchCut>();
            // The round end of an open slot behaves like part of an opening. Continue the
            // neighbour graph to this virtual centre without capping the mouth.
            List<HashSet<int>> notches = new List<HashSet<int>>();
            bool shallow = scalloped && corners.Count >= 8;
            if (oblique && !shallow) return null;
            bool sameWall = false;
            List<double[]> sites = new List<double[]>(centres);
            List<double[]> mouths = new List<double[]>();
            if (corners.Count > 0 && cluster)
            {
                PatchPiece[] wall = region.Outer;
                foreach (double[] a in corners)
                {
                    int first = Array.FindIndex(wall, e => e.Start == a);
                    List<PatchPiece> run = new List<PatchPiece>();
                    for (int j = first; run.Count < wall.Length; j = (j + 1) % wall.Length)
                    {
                        if (run.Count > 0 && corners.Contains(wall[j].Start)) break;
                        run.Add(wall[j]);
                    }
                    double[] b = run[run.Count - 1].End;
                    if (PatchPiece.GetDistance(a, b) <= Epsilon) return null;
                    double[] across = PatchPiece.GetDirection(a, b);
                    double[] centre = Midpoint(a, b);
                    double radius = PatchPiece.GetDistance(a, b) / 2;
                    double depth = run.SelectMany(e => e.Points)
                                      .Max(p => (p[1] - a[1]) * across[0] - (p[0] - a[0]) * across[1]);
                    if (depth < radius * (shallow ? 0.62 : 1.1) || run.Sum(e => e.TurnDeg) > (shallow ? -105 : -120)) continue;
                    if (mouths.Any(dir => dir[0] * across[0] + dir[1] * across[1] > 0.9)) sameWall = true;
                    mouths.Add(across);
                    centre[0] -= (depth - radius) * across[1];
                    centre[1] += (depth - radius) * across[0];
                    // On a curved surface the two sides can lean together in the chart.
                    // Prefer their inner ends if the mouth normal misses the rounded tip.
                    if (run.Count >= 3 && Math.Abs(run[0].TurnDeg) < 20 && Math.Abs(run[run.Count - 1].TurnDeg) < 20)
                    {
                        double[] tip = Midpoint(run[0].End, run[run.Count - 1].Start);
                        if (PatchPiece.GetDistance(tip, centre) > 0.4 * radius) centre = tip;
                    }
                    sites.Add(centre);
                    notches.Add(new HashSet<int>(run.Select(e => e.Id)));
                }
                int shoulders = corners.Count - notches.Count * 2;
                if (shoulders != 0 && shoulders != 4) return null;
                // Leave four-sided faces with just round bores to the mapped grid.
                if (shoulders == 4 && notches.Count == 0 && !elongated.Any(value => value)) return null;
                centres = sites.ToArray();
            }
            bool hasShoulders = corners.Count == 4 + 2 * notches.Count;
            bool steer = window && !region.Holes.Any(h => h.Any(e => e.Length < 0.02 * small));
            // A failed staggered ring can use the shorter slot flanks in the second layout.
            bool staggeredRim = retry && hub >= 0 && !fanRing && !window;
            if (retry && !staggeredRim)
            {
                if (!window || steer || notches.Count == 0) return null;
                steer = true;
            }
            // Use a single radial row only if there are no other apertures between the
            // slots and the hub. Smaller openings beyond the row can form a bolt circle.
            double slotRadius = 0, nearest = double.MaxValue;
            if (hub >= 0 && curvedSlots >= 2)
            {
                for (int i = 0; i < n; i++)
                {
                    if (i == hub) continue;
                    double distance = PatchPiece.GetDistance(centres[i], centres[hub]);
                    nearest = Math.Min(nearest, distance);
                    if (bent[i]) slotRadius = Math.Max(slotRadius, distance);
                }
            }
            bool singleRow = slotRadius > 0 && nearest >= (curvedSlots == n - 1 ? 0.65 : 0.7) * slotRadius;
            bool twinRows = staggeredRim && curvedSlots >= 3 && n % 2 == 1 && longSlots < n - 1 && longSlots > n / 2;
            if (requireRadial && !singleRow && !twinRows) return null;
            bool[] nested = hub < 0 && !shallow && curvedSlots >= 3 ? GetNestedSlots(region, centres, elongated, bent) : null;
            bool fanWeb = twinRows || singleRow && curvedSlots < n - 1;
            bool ToNotch(int i, int j, double[] direction)
            {
                // A distant bore and an adjacent slot can both snap to the same point on the tip.
                // Aim the longer cut at the straight side of the notch instead.
                if (steer && i < n && !elongated[i] && PatchPiece.GetDistance(centres[i], centres[j]) > 1.05 * perimeters[i])
                {
                    double distance = double.MaxValue;
                    foreach (PatchPiece side in region.Outer)
                    {
                        if (!notches[j - n].Contains(side.Id) || Math.Abs(side.TurnDeg) >= 20) continue;
                        double[] middle = Midpoint(side.Start, side.End);
                        double length = PatchPiece.GetDistance(centres[i], middle);
                        if (!(length < distance) || length <= Epsilon) continue;
                        distance = length;
                        direction = PatchPiece.GetDirection(centres[i], middle);
                    }
                }
                // On an inclined closed slot the centre ray may graze a flank. Start just
                // inside its nearest point and retain the centre ray as a fallback.
                if (steer && i < n && elongated[i])
                {
                    double[] near = region.Holes[i].SelectMany(e => e.Points)
                                                   .OrderBy(p => PatchPiece.GetDistance(p, centres[j])).First();
                    double[] point = new double[] { 0.9 * near[0] + 0.1 * centres[i][0], 0.9 * near[1] + 0.1 * centres[i][1] };
                    if (PatchPiece.GetDistance(point, centres[j]) <= Epsilon) return false;
                    double[] ray = PatchPiece.GetDirection(point, centres[j]);
                    PatchPoint start = CastPoint(graph, region, point, ray, -1);
                    PatchPoint end = start == null ? null : CastPoint(graph, region, graph.GetPoint(start), ray, -1);
                    if (end != null && notches[j - n].Contains(end.IsVertex ? end.Vertex : end.CadEdge) &&
                        region.Holes[i].Any(e => e.Id == (start.IsVertex ? start.Vertex : start.CadEdge)) &&
                        PatchPiece.GetDistance(point, graph.GetPoint(end)) < PatchPiece.GetDistance(point, centres[j]))
                    {
                        cuts.Add(new PatchCut(start, end));
                        return true;
                    }
                }
                PatchPoint a = CastPoint(graph, region, centres[i], direction, -1);
                if (a == null) return false;
                int edge = a.IsVertex ? a.Vertex : a.CadEdge;
                if (i < n ? !region.Holes[i].Any(e => e.Id == edge) : !notches[i - n].Contains(edge)) return false;
                PatchPoint b = CastPoint(graph, region, graph.GetPoint(a), direction, -1);
                if (b == null || !notches[j - n].Contains(b.IsVertex ? b.Vertex : b.CadEdge)) return false;
                if (PatchPiece.GetDistance(centres[i], graph.GetPoint(b)) > PatchPiece.GetDistance(centres[i], centres[j]))
                    return false;
                if (i < n && shallow && notches.Count >= 4)
                {
                    double[] wall = graph.GetPoint(a), end = graph.GetPoint(b);
                    double width = PatchPiece.GetDistance(wall, end), radius = perimeters[i] / (2 * Math.PI);
                    if (width < 0.18 * radius &&
                        Sweep(i, j, wall, end, Midpoint(wall, end), 0.23 * radius, 4 * width)) return true;
                }
                cuts.Add(new PatchCut(a, b));
                return true;
            }
            bool Connect(int i, double[] ray, int other)
            {
                if (other >= n) return ToNotch(i, other, ray);
                if (i >= n) return false;
                if (other >= 0) return Bridge(i, other) || Cast(i, ray, other);
                PatchCut best = null;
                double score = double.MaxValue;
                for (int step = 0; step <= 8; step++)
                {
                    double turn = (step % 2 == 0 ? 1 : -1) * ((step + 1) / 2) * 7.5;
                    if (Math.Abs(turn) >= score) break;
                    double angle = Math.Atan2(ray[1], ray[0]) + turn * Math.PI / 180;
                    if (!Cast(i, new double[] { Math.Cos(angle), Math.Sin(angle) }, other)) continue;
                    PatchCut cut = cuts[cuts.Count - 1];
                    cuts.RemoveAt(cuts.Count - 1);
                    double[] direction = PatchPiece.GetDirection(graph.GetPoint(cut.Start), graph.GetPoint(cut.End));
                    double deviation = 0;
                    foreach (PatchPoint point in new PatchPoint[] { cut.Start, cut.End })
                    {
                        double[] tangent = point.IsVertex ? GetTangentAt(graph.CadPolylines[point.Vertex], 0) :
                                           GetTangentAt(graph.CadPolylines[point.CadEdge], point.Along);
                        deviation = Math.Max(deviation, Math.Abs(90 - GetAngleBetweenDeg(direction, tangent)));
                    }
                    if (cluster)
                    {
                        double[] a = graph.GetPoint(cut.Start), b = graph.GetPoint(cut.End);
                        double length = PatchPiece.GetDistance(a, b);
                        if (cuts.Any(c => hasShoulders && PatchPiece.GetDistance(graph.GetPoint(c.Start), b) < 0.15 * length ||
                                          PatchPiece.GetDistance(graph.GetPoint(c.End), b) < 0.24 * length ||
                                          IntersectRay(a, direction, graph.GetPoint(c.Start), graph.GetPoint(c.End),
                                                       out double distance, out _) && distance >= 0 && distance < length))
                            continue;
                    }
                    double cost = Math.Abs(turn) + Math.Max(0, deviation - 20);
                    if (cost >= score || deviation > 45) continue;
                    score = cost;
                    best = cut;
                }
                if (best == null) return false;
                cuts.Add(best);
                return true;
            }
            double[] Closest(PatchPiece[] rim, double[] target, double minLength = 0)
            {
                double[] best = null;
                double distance = double.MaxValue;
                foreach (PatchPiece piece in rim)
                {
                    if (piece.Length < minLength) continue;
                    for (int k = 1; k < piece.Points.Length; k++)
                    {
                        double[] a = piece.Points[k - 1], b = piece.Points[k];
                        double x = b[0] - a[0], y = b[1] - a[1];
                        if (!(x * x + y * y > 0)) continue;
                        double f = ((target[0] - a[0]) * x + (target[1] - a[1]) * y) / (x * x + y * y);
                        f = Math.Max(0, Math.Min(1, f));
                        double[] point = new double[] { a[0] + f * x, a[1] + f * y };
                        double length = PatchPiece.GetDistance(target, point);
                        if (length >= distance) continue;
                        best = point;
                        distance = length;
                    }
                }
                return best;
            }
            bool Bridge(int i, int j)
            {
                if (!seekGap || !elongated[i] && !elongated[j]) return false;
                // Alternating projections locate the narrow part of the ligament. Bias the bridge
                // towards it, retaining some of the angular spacing given by the centre line.
                double[] u = centres[i], v = centres[j];
                for (int t = 0; t < 10; t++)
                {
                    u = Closest(region.Holes[i], v);
                    if (u == null) return false;
                    v = Closest(region.Holes[j], u);
                    if (v == null) return false;
                }
                double[] forward = PatchPiece.GetDirection(centres[i], centres[j]);
                PatchPoint from = CastPoint(graph, region, centres[i], forward, -1);
                PatchPoint to = CastPoint(graph, region, centres[j], new double[] { -forward[0], -forward[1] }, -1);
                // An oblique centre ray may graze a slot. Use the closest point on that side.
                double[] first = from == null ? u : graph.GetPoint(from);
                double[] second = to == null ? v : graph.GetPoint(to);
                bool arcs = nested != null && nested[i] && nested[j];
                if (!arcs && !fanWeb && from != null && to != null &&
                    PatchPiece.GetDistance(u, v) >= PatchPiece.GetDistance(first, second)) return false;
                // Keep the true closest pair at a slot tip. The centre ray of a curved
                // slot can hit the far flank and displace the cut out of the web.
                for (int k = 0; !arcs && !fanWeb && k < 2; k++)
                {
                    u[k] = 0.6 * u[k] + 0.4 * first[k];
                    v[k] = 0.6 * v[k] + 0.4 * second[k];
                }
                if (PatchPiece.GetDistance(u, v) <= Epsilon) return false;
                double[] mid = Midpoint(u, v);
                PatchPoint a1 = CastPoint(graph, region, mid, PatchPiece.GetDirection(v, u), -1);
                PatchPoint b1 = CastPoint(graph, region, mid, PatchPiece.GetDirection(u, v), -1);
                if (a1 == null || b1 == null ||
                    !region.Holes[i].Any(e => e.Id == (a1.IsVertex ? a1.Vertex : a1.CadEdge)) ||
                    !region.Holes[j].Any(e => e.Id == (b1.IsVertex ? b1.Vertex : b1.CadEdge))) return false;
                double[] x1 = graph.GetPoint(a1), y1 = graph.GetPoint(b1);
                double clear = 0.1 * PatchPiece.GetDistance(x1, y1);
                foreach (PatchCut cut in cuts)
                {
                    foreach (PatchPoint point in new PatchPoint[] { cut.Start, cut.End })
                    {
                        double[] existing = graph.GetPoint(point);
                        if (PatchPiece.GetDistance(x1, existing) < clear || PatchPiece.GetDistance(y1, existing) < clear)
                            return false;
                    }
                }
                double width = PatchPiece.GetDistance(x1, y1);
                if (elongated[i] && elongated[j])
                {
                    // Follow both flanks of a narrow channel. Near the rounded ends the two
                    // cuts must still cross the same gap without leaving the material.
                    double perimeter = Math.Min(perimeters[i], perimeters[j]);
                    // A web narrower than the typical bolt radius also needs a strip.
                    // Give its two cuts more separation as the transverse distances grow.
                    double radius = small / (2 * Math.PI);
                    double extent = width >= 0.1 * perimeter ? 0.1 * perimeter :
                                    Math.Max(0.075 * perimeter, Math.Min(width, 0.085 * perimeter));
                    // A short split on a neighbouring bore restricts the available row counts.
                    // Carry the sweep farther across the web before introducing a transition.
                    double limit = window && !steer ? 0.12 : 0.10;
                    if (arcs && width < 0.19 * perimeter &&
                        Sweep(i, j, x1, y1, mid, Math.Min(0.081 * perimeter, 0.64 * width), 1.44 * width)) return true;
                    if (width < Math.Max(limit * perimeter, radius) &&
                        Sweep(i, j, x1, y1, arcs ? mid : Midpoint(centres[i], centres[j]), extent, 1.25 * width)) return true;
                }
                else if ((fanWeb || hasShoulders || window && notches.Count > 0) && elongated[i] != elongated[j])
                {
                    int hole = elongated[i] ? j : i, slot = elongated[i] ? i : j;
                    double[] wall = slot == i ? x1 : y1, rim = hole == i ? x1 : y1;
                    double radius = PatchPiece.GetDistance(centres[hole], rim);
                    double offset = hasShoulders ? 0.4 * radius : 0.33 * radius;
                    // The gap between two convex arcs opens quadratically with distance.
                    // Limit the sweep by both the radius and the clearance at its throat.
                    if (fanWeb) offset = Math.Min(0.39 * radius, 0.56 * Math.Sqrt(radius * width));
                    if (width < 1.12 * radius &&
                        Sweep(hole, slot, rim, wall, Midpoint(wall, rim), offset, double.MaxValue)) return true;
                }
                cuts.Add(new PatchCut(a1, b1));
                return true;
            }

            bool Sweep(int i, int j, double[] start, double[] end, double[] centre, double offset, double limit)
            {
                double[] axis = PatchPiece.GetDirection(start, end);
                PatchCut firstCut = null;
                for (int side = -1; side <= 1; side += 2)
                {
                    double[] point = new double[] { centre[0] - side * axis[1] * offset, centre[1] + side * axis[0] * offset };
                    PatchPoint a = CastPoint(graph, region, point, new double[] { -axis[0], -axis[1] }, -1);
                    PatchPoint b = CastPoint(graph, region, point, axis, -1);
                    if (a == null || b == null ||
                        !region.Holes[i].Any(e => e.Id == (a.IsVertex ? a.Vertex : a.CadEdge)) ||
                        (j < 0 ? !outer.Contains(b.IsVertex ? b.Vertex : b.CadEdge) :
                         j >= n ? !notches[j - n].Contains(b.IsVertex ? b.Vertex : b.CadEdge) :
                         !region.Holes[j].Any(e => e.Id == (b.IsVertex ? b.Vertex : b.CadEdge))) ||
                        PatchPiece.GetDistance(graph.GetPoint(a), graph.GetPoint(b)) > limit) return false;
                    if (side < 0) firstCut = new PatchCut(a, b);
                    else
                    {
                        cuts.Add(firstCut);
                        cuts.Add(new PatchCut(a, b));
                    }
                }
                return true;
            }
            bool Cast(int i, double[] ray, int other)
            {
                PatchPoint a = CastPoint(graph, region, centres[i], ray, -1);
                if (a == null || !region.Holes[i].Any(e => e.Id == (a.IsVertex ? a.Vertex : a.CadEdge))) return false;
                PatchPoint b = CastPoint(graph, region, graph.GetPoint(a), ray, -1);
                if (b == null) return false;
                int edge = b.IsVertex ? b.Vertex : b.CadEdge;
                if (other < 0 ? !outer.Contains(edge) : !region.Holes[other].Any(e => e.Id == edge)) return false;
                if (other >= 0 && shallow && notches.Count >= 4)
                {
                    double[] wall = graph.GetPoint(a), end = graph.GetPoint(b);
                    double width = PatchPiece.GetDistance(wall, end);
                    double radius = Math.Min(perimeters[i], perimeters[other]) / (2 * Math.PI);
                    if (width < 0.18 * radius &&
                        Sweep(i, other, wall, end, Midpoint(wall, end), 0.23 * radius, 4 * width)) return true;
                }
                cuts.Add(new PatchCut(a, b));
                return true;
            }
            bool turnAlongLongCut = false;
            bool turnAlongShortCut = false;
            double narrowLimit = double.MaxValue;
            bool keepEven = false;
            if (twinRows || singleRow)
            {
                double[] axis = centres[hub];
                double Angle(int i)
                {
                    return Math.Atan2(centres[i][1] - axis[1], centres[i][0] - axis[0]);
                }
                bool Link(int i, int j)
                {
                    return Bridge(i, j) || Cast(i, PatchPiece.GetDirection(centres[i], centres[j]), j);
                }
                int[] row = Enumerable.Range(0, n).Where(i => i != hub).ToArray();
                if (twinRows)
                {
                    // Pair staggered rings by radius, then join each in angular order.
                    // Refuse the layout if there is no distinct radial gap or two inner
                    // openings would need the same outer partner.
                    int[] ordered = row.OrderBy(i => PatchPiece.GetDistance(centres[i], axis)).ToArray();
                    int count = ordered.Length / 2;
                    if (PatchPiece.GetDistance(centres[ordered[count]], axis) <
                        1.2 * PatchPiece.GetDistance(centres[ordered[count - 1]], axis)) return null;
                    int[] inner = ordered.Take(count).OrderBy(Angle).ToArray();
                    int[] rim = ordered.Skip(count).OrderBy(Angle).ToArray();
                    HashSet<int> partners = new HashSet<int>();
                    for (int k = 0; k < count; k++)
                    {
                        int i = inner[k];
                        if (!Link(i, inner[(k + 1) % count]) ||
                            !Cast(i, PatchPiece.GetDirection(centres[i], axis), hub)) return null;
                        int partner = rim.OrderBy(j => PatchPiece.GetDistance(centres[i], centres[j])).First();
                        if (!partners.Add(partner) || !Link(i, partner)) return null;
                    }
                    for (int k = 0; k < count; k++)
                    {
                        int i = rim[k];
                        if (!Link(i, rim[(k + 1) % count]) ||
                            !Cast(i, PatchPiece.GetDirection(axis, centres[i]), -1)) return null;
                    }
                }
                else
                {
                    int[] bolts = row.Where(i => PatchPiece.GetDistance(centres[i], axis) > 1.32 * slotRadius)
                                     .OrderBy(Angle).ToArray();
                    int[] order = row.Except(bolts).OrderBy(Angle).ToArray();
                    if (bolts.Length == 1 || bolts.Length == 2 || order.Length < 3) return null;
                    for (int k = 0; k < bolts.Length; k++)
                    {
                        int i = bolts[k], j = bolts[(k + 1) % bolts.Length];
                        if (!Cast(i, PatchPiece.GetDirection(axis, centres[i]), -1) ||
                            !Cast(i, PatchPiece.GetDirection(centres[i], centres[j]), j)) return null;
                        double[] dir = PatchPiece.GetDirection(centres[i], axis);
                        bool connected = false;
                        foreach (int slot in order)
                        {
                            if (!bent[slot] || !Cast(i, dir, slot)) continue;
                            connected = true;
                            break;
                        }
                        if (!connected) return null;
                    }
                    for (int k = 0; k < order.Length; k++)
                    {
                        int i = order[k];
                        if (!Link(i, order[(k + 1) % order.Length])) return null;
                        if (!bent[i])
                        {
                            if (!Cast(i, PatchPiece.GetDirection(centres[i], axis), hub)) return null;
                            if (bolts.Length == 0)
                            {
                                if (!Cast(i, PatchPiece.GetDirection(axis, centres[i]), -1)) return null;
                            }
                            else
                            {
                                foreach (int b in bolts.OrderBy(b => PatchPiece.GetDistance(centres[b], centres[i])).Take(2))
                                    if (!Cast(i, PatchPiece.GetDirection(centres[i], centres[b]), b)) return null;
                            }
                            continue;
                        }
                        // Two rays through the opening define corresponding sweep strips on
                        // both sides. Each ray must actually strike the intended contours in order.
                        double spread = Math.Min(0.39 * Math.PI / curvedSlots,
                                                 0.095 * perimeters[i] / PatchPiece.GetDistance(axis, centres[i]));
                        foreach (int side in new int[] { -1, 1 })
                        {
                            double angle = Angle(i) + side * spread;
                            double[] dir = new double[] { Math.Cos(angle), Math.Sin(angle) };
                            PatchPoint a = CastPoint(graph, region, axis, dir, -1);
                            if (a == null || !region.Holes[hub].Any(e => e.Id == (a.IsVertex ? a.Vertex : a.CadEdge))) return null;
                            PatchPoint b = CastPoint(graph, region, graph.GetPoint(a), dir, -1);
                            if (b == null || !region.Holes[i].Any(e => e.Id == (b.IsVertex ? b.Vertex : b.CadEdge))) return null;
                            cuts.Add(new PatchCut(a, b));
                            if (bolts.Length > 0) continue;
                            PatchPoint c = CastPoint(graph, region, graph.GetPoint(b), dir, -1);
                            if (c == null || !region.Holes[i].Any(e => e.Id == (c.IsVertex ? c.Vertex : c.CadEdge))) return null;
                            PatchPoint d = CastPoint(graph, region, graph.GetPoint(c), dir, -1);
                            if (d == null || !outer.Contains(d.IsVertex ? d.Vertex : d.CadEdge)) return null;
                            cuts.Add(new PatchCut(c, d));
                        }
                    }
                }
            }
            else if (cluster)
            {
                if (!ConnectCluster(graph, region, centres, cuts, Connect, Large, hasShoulders, hub >= 0, fanRing && !window,
                                    out turnAlongLongCut, out keepEven))
                    return null;
                turnAlongShortCut = !turnAlongLongCut && !channels;
                if (hasShoulders && notches.Count == 0)
                {
                    turnAlongShortCut = false;
                    turnAlongLongCut = elongated.Count(e => e) > 1;
                    keepEven = false;
                }
            }
            else if (n == 1)
            {
                // Anchor sectors at the ends of straight runs to keep the rows entering the fillets together.
                foreach (PatchPiece side in region.Holes[0])
                {
                    if (Math.Abs(side.TurnDeg) >= 20 || side.Length < 0.06 * region.Holes[0].Sum(e => e.Length)) continue;
                    double[] tangent = PatchPiece.GetDirection(side.Start, side.End);
                    double[] ray = new double[] { -tangent[1], tangent[0] };
                    foreach (int node in new int[] { side.StartNode, side.EndNode })
                    {
                        if (cuts.Any(c => c.Start.Vertex == node)) continue;
                        PatchPoint hit = CastPoint(graph, region, graph.NodePoints[node], ray, node);
                        if (hit == null || !outer.Contains(hit.IsVertex ? hit.Vertex : hit.CadEdge)) return null;
                        cuts.Add(new PatchCut(new PatchPoint(node), hit));
                    }
                }
                if (cuts.Count < 4) return null;
                if (cuts.Count == 4)
                {
                    double[] along = PatchPiece.GetDirection(graph.GetPoint(cuts[0].Start), graph.GetPoint(cuts[1].Start));
                    if (!Connect(0, along, -1) || !Connect(0, new double[] { -along[0], -along[1] }, -1)) return null;
                }
            }
            else
            {
                // Sort a row of openings along its longest baseline. An opening on the inside of a row
                // has two neighbours, while the two ends sweep back to the outside of the part.
                double span = 0;
                double[] axis = null;
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        double length = PatchPiece.GetDistance(centres[i], centres[j]);
                        if (length <= span) continue;
                        span = length;
                        axis = PatchPiece.GetDirection(centres[i], centres[j]);
                    }
                }
                if (axis == null) return null;
                double[] normal = new double[] { -axis[1], axis[0] };
                int[] order = Enumerable.Range(0, n).OrderBy(i => centres[i][0] * axis[0] + centres[i][1] * axis[1]).ToArray();
                double[] firstCentre = centres[order[0]];
                double offset = centres.Max(c => Math.Abs((c[0] - firstCentre[0]) * normal[0] +
                                                          (c[1] - firstCentre[1]) * normal[1]));
                bool row = offset < 0.2 * span || n == 3 && offset < 0.3 * span;
                // Keep a shallow, staggered row tied to the nearest long wall. The bridges between
                // bores still follow their actual centres. Only the rays to the outside use this frame.
                bool IsSlot(PatchPiece[] hole)
                {
                    return hole.Any(e => Math.Abs(e.TurnDeg) < 20 && e.Length > 0.12 * hole.Sum(side => side.Length));
                }
                if (row && n == 2 && IsSlot(region.Holes[0]) != IsSlot(region.Holes[1])) turnAlongLongCut = true;
                if (row && offset >= 0.2 * span) turnAlongLongCut = true;
                if (row && n > 2)
                {
                    PatchPiece guide = region.Outer.Where(e => Math.Abs(e.TurnDeg) < 20)
                                                   .OrderByDescending(e => e.Length).FirstOrDefault();
                    if (guide != null)
                    {
                        double[] along = PatchPiece.GetDirection(guide.Start, guide.End);
                        double skew = Math.Abs(along[0] * normal[0] + along[1] * normal[1]);
                        if (skew > 0.1 && skew < 0.45)
                        {
                            if (along[0] * axis[0] + along[1] * axis[1] < 0) along = new double[] { -along[0], -along[1] };
                            axis = along;
                            normal = new double[] { -axis[1], axis[0] };
                            turnAlongLongCut = true;
                        }
                    }
                }
                if (row)
                {
                    for (int k = 0; k < n; k++)
                    {
                        int i = order[k];
                        if (k == 0 && !Connect(i, new double[] { -axis[0], -axis[1] }, -1)) return null;
                        if (k == n - 1 && !Connect(i, axis, -1)) return null;
                        if (k < n - 1 && !Connect(i, PatchPiece.GetDirection(centres[i], centres[order[k + 1]]), order[k + 1]))
                            return null;
                        foreach (double sign in new double[] { -1, 1 })
                        {
                            double[] ray = new double[] { sign * normal[0], sign * normal[1] };
                            if (!Connect(i, ray, -1)) return null;
                        }
                        if (corners.Count == 0) continue;
                        double[] mouth = Midpoint(corners[0], corners[1]);
                        double[] middle = Midpoint(centres[0], centres[1]);
                        if (PatchPiece.GetDistance(mouth, middle) <= Epsilon) return null;
                        PatchPoint root = CastPoint(graph, region, middle, PatchPiece.GetDirection(middle, mouth), -1);
                        if (root == null) return null;
                        double[] tip = graph.GetPoint(root);
                        if (PatchPiece.GetDistance(tip, mouth) <= Epsilon) return null;
                        double[] up = PatchPiece.GetDirection(tip, mouth);
                        double radius = PatchPiece.GetDistance(corners[0], corners[1]) / 2;
                        double[] target = new double[] { tip[0] + radius * up[0], tip[1] + radius * up[1] };
                        if (!Connect(i, PatchPiece.GetDirection(centres[i], target), -1)) return null;
                    }
                }
                else if (n == 3)
                {
                    // When three openings form a broad triangle, two rays from the apex onto
                    // the nearest edge underfill the shoulders. Send them along the base instead.
                    bool broad = centres.All(c => centres.All(b => c == b || PatchPiece.GetDistance(c, b) > span * 0.7));
                    double[] apex = centres[order[1]];
                    double[] radius = region.Holes[order[1]].SelectMany(e => e.Points)
                                                            .Select(p => PatchPiece.GetDistance(p, apex)).ToArray();
                    bool longApex = radius.Max() > 1.5 * radius.Min();
                    turnAlongLongCut = broad && !longApex;
                    double sign = Math.Sign((apex[0] - firstCentre[0]) * normal[0] + (apex[1] - firstCentre[1]) * normal[1]);
                    for (int i = 0; i < n; i++)
                    {
                        double[] a = PatchPiece.GetDirection(centres[i], centres[(i + 1) % n]);
                        double[] b = PatchPiece.GetDirection(centres[i], centres[(i + 2) % n]);
                        if (!Connect(i, a, (i + 1) % n)) return null;
                        if (broad)
                        {
                            double side = i == order[1] ? sign : -sign;
                            if (!Connect(i, new double[] { side * normal[0], side * normal[1] }, -1)) return null;
                            foreach (int dir in new int[] { -1, 1 })
                            {
                                if (dir < 0 && i == order[2] || dir > 0 && i == order[0]) continue;
                                double slope = sign * (i == order[1] ? 0.15 : 0.25);
                                double[] toward = new double[] { dir * axis[0] + slope * normal[0],
                                                                 dir * axis[1] + slope * normal[1] };
                                if (!Connect(i, PatchPiece.GetDirection(new double[2], toward), -1)) return null;
                            }
                            continue;
                        }
                        double angle = Math.Atan2(a[0] * b[1] - a[1] * b[0], a[0] * b[0] + a[1] * b[1]);
                        for (int j = 1; j <= 2; j++)
                        {
                            double t = Math.Atan2(a[1], a[0]) + j * (angle - Math.Sign(angle) * 2 * Math.PI) / 3;
                            if (!Connect(i, new double[] { Math.Cos(t), Math.Sin(t) }, -1)) return null;
                        }
                    }
                }
                else
                {
                    // A grid of openings needs one bridge between each pair of immediate neighbours.
                    // Assign neighbours in both directions before cutting so that a staggered row cannot
                    // send a second bridge into the same quadrant of an opening.
                    PatchPiece guide = region.Outer.Where(e => Math.Abs(e.TurnDeg) < 20)
                                                   .OrderByDescending(e => e.Length).FirstOrDefault();
                    if (guide == null) return null;
                    axis = PatchPiece.GetDirection(guide.Start, guide.End);
                    double[][] rays = new double[][] { axis, new double[] { -axis[1], axis[0] },
                                                       new double[] { -axis[0], -axis[1] }, new double[] { axis[1], -axis[0] } };
                    int[,] neighbour = new int[n, 4];
                    for (int i = 0; i < n; i++)
                    {
                        for (int k = 0; k < 4; k++)
                        {
                            neighbour[i, k] = -1;
                            double best = double.MaxValue;
                            for (int j = 0; j < n; j++)
                            {
                                if (i == j) continue;
                                double x = centres[j][0] - centres[i][0], y = centres[j][1] - centres[i][1];
                                double along = x * rays[k][0] + y * rays[k][1];
                                double across = x * rays[k][1] - y * rays[k][0];
                                if (along <= 0 || Math.Abs(across) > 0.4 * along || along >= best) continue;
                                best = along;
                                neighbour[i, k] = j;
                            }
                        }
                    }
                    // Find closed cells by following both paths to the opposite corner. An opening
                    // inside such a cell connects diagonally to its corners, even if it can see a
                    // distant axial neighbour across the side of another cell.
                    HashSet<int> inserts = new HashSet<int>();
                    for (int a = 0; a < n; a++)
                    {
                        int b = neighbour[a, 0], d = neighbour[a, 1];
                        if (b < 0 || d < 0) continue;
                        int c = neighbour[b, 1];
                        if (c < 0 || c != neighbour[d, 0] || neighbour[b, 2] != a || neighbour[d, 3] != a ||
                            neighbour[c, 3] != b || neighbour[c, 2] != d) continue;
                        int[] cell = new int[] { a, b, c, d };
                        for (int i = 0; i < n; i++)
                        {
                            if (cell.Contains(i)) continue;
                            bool inside = true;
                            for (int k = 0; k < 4; k++)
                            {
                                double[] from = centres[cell[k]], to = centres[cell[(k + 1) % 4]];
                                double[] tangent = PatchPiece.GetDirection(from, to);
                                if ((centres[i][1] - from[1]) * tangent[0] - (centres[i][0] - from[0]) * tangent[1] > Epsilon)
                                    continue;
                                inside = false;
                                break;
                            }
                            if (!inside) continue;
                            if (!inserts.Add(i)) return null;
                            foreach (int j in cell)
                                if (!Connect(i, PatchPiece.GetDirection(centres[i], centres[j]), j)) return null;
                        }
                    }
                    // A chain of internally braced cells or an elongated opening leaves uneven
                    // space for the outer strip. Move the transition across the shorter cut.
                    bool outerSlot = Enumerable.Range(0, n).Any(k => !inserts.Contains(k) && IsSlot(region.Holes[k]));
                    turnAlongShortCut = inserts.Count > 0 && n - inserts.Count > 4 || outerSlot;
                    for (int i = 0; i < n; i++)
                    {
                        if (inserts.Contains(i)) continue;
                        for (int k = 0; k < 4; k++)
                        {
                            int j = neighbour[i, k];
                            if (j >= 0 && (inserts.Contains(j) || neighbour[j, (k + 2) % 4] != i)) return null;

                            if (j >= 0 && j <= i) continue;
                            double[] direction = j < 0 ? rays[k] : PatchPiece.GetDirection(centres[i], centres[j]);
                            if (!Connect(i, direction, j)) return null;
                        }
                    }
                    // With close, braced cells only redirect the strips along the tighter wall.
                    // Treat a small variation between wall clearances as a uniform row.
                    if (turnAlongShortCut && !outerSlot)
                    {
                        double widest = 0;
                        foreach (PatchCut cut in cuts)
                        {
                            if (!outer.Contains(cut.End.IsVertex ? cut.End.Vertex : cut.End.CadEdge)) continue;
                            widest = Math.Max(widest, PatchPiece.GetDistance(graph.GetPoint(cut.Start), graph.GetPoint(cut.End)));
                        }
                        narrowLimit = 0.97 * widest;
                    }
                }
            }
            if (notches.Count > 0)
            {
                // Split long prongs at the ends of the straight flanks. A rounded shoulder
                // with one mouth corner then forms a three-sided patch with a regular rim.
                foreach (PatchPiece side in region.Outer)
                {
                    if (Math.Abs(side.TurnDeg) >= 20 || !notches.Any(h => h.Contains(side.Id))) continue;
                    if (side.Length < region.Outer.Sum(e => e.Length) * 0.02) continue;
                    int start = corners.Contains(side.Start) ? side.EndNode :
                                corners.Any(c => PatchPiece.GetDistance(c, side.End) < Epsilon) ? side.StartNode : -1;
                    if (start < 0) continue;
                    double[] a = graph.NodePoints[start], tangent = PatchPiece.GetDirection(side.Start, side.End);
                    double[] ray = new double[] { -tangent[1], tangent[0] };
                    PatchPoint b = CastPoint(graph, region, a, ray, start);
                    if (b == null || !outer.Contains(b.IsVertex ? b.Vertex : b.CadEdge)) continue;
                    double[] p = graph.GetPoint(b);
                    double length = PatchPiece.GetDistance(a, p);
                    if (length <= Epsilon) continue;
                    double[] dir = PatchPiece.GetDirection(a, p);
                    if (cuts.Any(c => new PatchPoint[] { c.Start, c.End }.Any(q =>
                                 Math.Min(PatchPiece.GetDistance(a, graph.GetPoint(q)),
                                          PatchPiece.GetDistance(p, graph.GetPoint(q))) < 0.15 * length) ||
                                 IntersectRay(a, dir, graph.GetPoint(c.Start), graph.GetPoint(c.End),
                                              out double along, out _) && along > 0 && along < length)) continue;
                    cuts.Add(new PatchCut(new PatchPoint(start), b));
                }
                // When several mouths share a wall, carry a row of openings across the
                // prongs. Offset rows instead leave the transition on the outside edge.
                if (sameWall)
                {
                    bool row = true;
                    double[] axis = mouths[0];
                    double span = centres.Take(n).Max(z => PatchPiece.GetDistance(z, centres[0]));
                    for (int i = 1; i < n; i++)
                    {
                        double offset = axis[0] * (centres[i][1] - centres[0][1]) - axis[1] * (centres[i][0] - centres[0][0]);
                        if (Math.Abs(offset) > 0.15 * span) row = false;
                    }
                    turnAlongLongCut = row;
                    turnAlongShortCut = false;
                    keepEven = false;
                }
                else if (n > 2 && !elongated.Any(value => value))
                {
                    turnAlongLongCut = true;
                    turnAlongShortCut = false;
                    keepEven = true;
                }
            }
            // On the side of a closed slot facing away from an open notch, sweep the
            // complete straight flank. The two end rays replace any crossing wall cuts.
            if (notches.Count > 0 && n > 2 && !steer)
            {
                for (int i = 0; i < n; i++)
                {
                    if (!elongated[i]) continue;
                    PatchPiece[] hole = region.Holes[i];
                    PatchPiece flank = hole.Where(e => Math.Abs(e.TurnDeg) < 20).OrderByDescending(e => e.Length).FirstOrDefault();
                    if (flank == null) continue;
                    double[] tangent = PatchPiece.GetDirection(flank.Start, flank.End);
                    bool divided = false;
                    foreach (PatchPiece side in hole)
                    {
                        if (Math.Abs(side.TurnDeg) >= 20 || side.Length < 0.14 * hole.Sum(e => e.Length)) continue;
                        double[] dir = PatchPiece.GetDirection(side.Start, side.End);
                        double[] ray = new double[] { -dir[1], dir[0] };
                        if (centres.Skip(n).Any(z => (z[0] - centres[i][0]) * ray[0] + (z[1] - centres[i][1]) * ray[1] > 0))
                            continue;
                        PatchPoint a = CastPoint(graph, region, side.Start, ray, side.StartNode);
                        PatchPoint b = CastPoint(graph, region, side.End, ray, side.EndNode);
                        if (a == null || b == null || !outer.Contains(a.IsVertex ? a.Vertex : a.CadEdge) ||
                            !outer.Contains(b.IsVertex ? b.Vertex : b.CadEdge)) continue;
                        if (notches.Any(h => h.Contains(a.IsVertex ? a.Vertex : a.CadEdge) ||
                                             h.Contains(b.IsVertex ? b.Vertex : b.CadEdge))) continue;
                        divided = true;
                        cuts.RemoveAll(c => !c.Start.IsVertex && c.Start.CadEdge == side.Id &&
                                           outer.Contains(c.End.IsVertex ? c.End.Vertex : c.End.CadEdge));
                        cuts.Add(new PatchCut(new PatchPoint(side.StartNode), a));
                        cuts.Add(new PatchCut(new PatchPoint(side.EndNode), b));
                    }
                    if (!divided) continue;
                    foreach (double sign in new double[] { -1, 1 })
                    {
                        double[] dir = new double[] { sign * tangent[0], sign * tangent[1] };
                        if (!Cast(i, dir, -1)) continue;
                        PatchCut last = cuts[cuts.Count - 1];
                        double[] a = graph.GetPoint(last.Start), b = graph.GetPoint(last.End);
                        double len = PatchPiece.GetDistance(a, b);
                        cuts.RemoveAll(c => c != last && outer.Contains(c.End.IsVertex ? c.End.Vertex : c.End.CadEdge) &&
                                            IntersectRay(a, dir, graph.GetPoint(c.Start), graph.GetPoint(c.End),
                                                         out double along, out _) && along > 0 && along < len);
                    }
                }
            }
            // A straight flank of a slot has two tangency points. Trace a strip over the
            // complete flank where both normals reach the outer wall without hitting a bore.
            if (n > 1 && (cluster ? corners.Count == 0 && !channels : !turnAlongShortCut))
            {
                foreach (PatchPiece[] hole in region.Holes)
                {
                    foreach (PatchPiece side in hole)
                    {
                        if (Math.Abs(side.TurnDeg) >= 20 || side.Length < (cluster ? 0.22 : 0.08) *
                            hole.Sum(e => e.Length)) continue;
                        int index = cuts.FindIndex(c => !c.Start.IsVertex && c.Start.CadEdge == side.Id &&
                                                   outer.Contains(c.End.IsVertex ? c.End.Vertex : c.End.CadEdge));
                        if (index < 0 && (cuts.Any(c => !c.End.IsVertex && c.End.CadEdge == side.Id ||
                                                       !c.Start.IsVertex && c.Start.CadEdge == side.Id) ||
                                          side.Length < 0.14 * hole.Sum(e => e.Length) ||
                                          cuts.Any(c => c.Start.Vertex == side.StartNode || c.Start.Vertex == side.EndNode)))
                            continue;
                        double[] tangent = PatchPiece.GetDirection(side.Start, side.End);
                        double[] ray = new double[] { -tangent[1], tangent[0] };
                        PatchPoint a = CastPoint(graph, region, side.Start, ray, side.StartNode);
                        PatchPoint b = CastPoint(graph, region, side.End, ray, side.EndNode);
                        if (a == null || b == null || !outer.Contains(a.IsVertex ? a.Vertex : a.CadEdge) ||
                            !outer.Contains(b.IsVertex ? b.Vertex : b.CadEdge)) continue;
                        if (index < 0) cuts.Add(new PatchCut(new PatchPoint(side.StartNode), a));
                        else cuts[index] = new PatchCut(new PatchPoint(side.StartNode), a);
                        cuts.Add(new PatchCut(new PatchPoint(side.EndNode), b));
                    }
                }
            }
            // Prefer a transverse cut on a long flank to a longer bridge between two bores.
            // Keep the original corridors when short trims need space for local grading.
            if (steer && notches.Count == 0)
            {
                for (int i = 0; i < n; i++)
                {
                    if (!Large(i)) continue;
                    foreach (PatchPiece side in region.Holes[i])
                    {
                        if (Math.Abs(side.TurnDeg) >= 20 || side.Length < 0.24 * small) continue;
                        if (cuts.Any(c => !c.Start.IsVertex && c.Start.CadEdge == side.Id &&
                                          outer.Contains(c.End.IsVertex ? c.End.Vertex : c.End.CadEdge))) continue;
                        double[] dir = PatchPiece.GetDirection(side.Start, side.End);
                        double[] ray = new double[] { -dir[1], dir[0] };
                        PatchPoint start = new PatchPoint(side.Id, side.Length * 0.5);
                        double[] a = graph.GetPoint(start);
                        PatchPoint end = CastPoint(graph, region, a, ray, -1);
                        if (end == null || !outer.Contains(end.IsVertex ? end.Vertex : end.CadEdge)) continue;
                        double[] b = graph.GetPoint(end);
                        double width = PatchPiece.GetDistance(a, b);
                        PatchCut[] crossed = cuts.Where(c => IntersectRay(a, ray, graph.GetPoint(c.Start), graph.GetPoint(c.End),
                                                                          out double t, out _) && t > 0 && t < width).ToArray();
                        if (crossed.Length != 1) continue;
                        PatchCut bridge = crossed[0];
                        if (outer.Contains(bridge.End.IsVertex ? bridge.End.Vertex : bridge.End.CadEdge)) continue;
                        if (PatchPiece.GetDistance(graph.GetPoint(bridge.Start), graph.GetPoint(bridge.End)) < 0.95 * width)
                            continue;
                        if (cuts.Any(c => PatchPiece.GetDistance(a, graph.GetPoint(c.Start)) < 0.23 * width ||
                                          PatchPiece.GetDistance(a, graph.GetPoint(c.End)) < 0.23 * width ||
                                          PatchPiece.GetDistance(b, graph.GetPoint(c.End)) < 0.35 * width)) continue;
                        cuts.Remove(bridge);
                        cuts.Add(new PatchCut(start, end));
                    }
                }
            }
            // Two rows with different populations have no one-to-one pairing. Preserve the
            // visible links between them, then sweep the exposed flanks to their own rim.
            // Classify by distance to the bore, but aim the outer rays from the rim centre.
            if (hub >= 0 && !twinRows && !singleRow && curvedSlots >= n - 2 && n >= 7)
            {
                double Distance(int i)
                {
                    return PatchPiece.GetDistance(centres[i], centres[hub]);
                }
                int[] slots = Enumerable.Range(0, n).Where(i => i != hub).OrderBy(Distance).ToArray();
                int split = 3;
                double ratio = 0;
                for (int k = 3; k <= slots.Length - 3; k++)
                {
                    double gap = Distance(slots[k]) / Distance(slots[k - 1]);
                    if (gap <= ratio) continue;
                    split = k;
                    ratio = gap;
                }
                if (ratio > 1.28 && 2 * split != slots.Length)
                {
                    List<PatchCut> rays = new List<PatchCut>();
                    bool AddRays()
                    {
                        double[][] rim = PatchPiece.Resample(GetClosedPolyline(region.Outer), 64).Take(64).ToArray();
                        double[] centre = new double[] { rim.Average(p => p[0]), rim.Average(p => p[1]) };
                        double radius = region.Outer.SelectMany(e => e.Points).Max(p => PatchPiece.GetDistance(centre, p));
                        for (int k = 0; k < slots.Length; k++)
                        {
                            bool inside = k < split;
                            int i = slots[k];
                            double[] origin = inside ? centres[hub] : centre;
                            double angle = Math.Atan2(centres[i][1] - origin[1], centres[i][0] - origin[0]);
                            int count = inside ? split : slots.Length - split;
                            double spread = Math.Min(0.455 * Math.PI / count,
                                                     0.115 * perimeters[i] / PatchPiece.GetDistance(origin, centres[i]));
                            // CastPoint snaps to nearby CAD seams in proportion to travel.
                            // Limit the approach for a close pair so their snap ranges stay apart.
                            double reach = radius * (1 + Math.Min(1, 6 * Math.Sin(spread)));
                            for (int side = -1; side <= 1; side += 2)
                            {
                                double t = angle + side * spread;
                                double[] dir = new double[] { Math.Cos(t), Math.Sin(t) };
                                double[] from = origin;
                                if (!inside)
                                {
                                    from = new double[] { origin[0] + reach * dir[0], origin[1] + reach * dir[1] };
                                    dir = new double[] { -dir[0], -dir[1] };
                                }
                                PatchPoint a = CastPoint(graph, region, from, dir, -1);
                                if (a == null) return false;
                                int edge = a.IsVertex ? a.Vertex : a.CadEdge;
                                if (inside ? !region.Holes[hub].Any(e => e.Id == edge) : !outer.Contains(edge)) return false;
                                PatchPoint b = CastPoint(graph, region, graph.GetPoint(a), dir, -1);
                                if (b == null) return false;
                                int flank = b.IsVertex ? b.Vertex : b.CadEdge;
                                if (!region.Holes[i].Any(e => e.Id == flank)) return false;
                                if (side > 0)
                                {
                                    PatchCut first = rays[rays.Count - 1];
                                    if (PatchPiece.GetDistance(graph.GetPoint(first.Start), graph.GetPoint(a)) < Epsilon ||
                                        PatchPiece.GetDistance(graph.GetPoint(first.End), graph.GetPoint(b)) < Epsilon) return false;
                                }
                                rays.Add(new PatchCut(a, b));
                            }
                        }
                        return true;
                    }
                    // If one flank is obscured, retain the original visible connections.
                    if (AddRays())
                    {
                        HashSet<int> rims = new HashSet<int>(outer);
                        foreach (PatchPiece part in region.Holes[hub]) rims.Add(part.Id);
                        cuts.RemoveAll(c => rims.Contains(c.Start.IsVertex ? c.Start.Vertex : c.Start.CadEdge) ||
                                            rims.Contains(c.End.IsVertex ? c.End.Vertex : c.End.CadEdge));
                        cuts.AddRange(rays);
                    }
                }
            }
            if (hub < 0 && curvedSlots >= 3)
                SweepSlotGroups(graph, region, centres, perimeters, elongated, bent, cuts);
            // A long slot beside the rim can carry a strip across its whole flank.
            // Replace the outward spokes together, only if both new cuts reach the wall.
            if (nested != null)
            {
                for (int i = 0; i < n; i++)
                {
                    if (!bent[i] || !nested[i]) continue;
                    List<PatchCut> links = cuts.Where(c => outer.Contains(c.End.IsVertex ? c.End.Vertex : c.End.CadEdge) &&
                        region.Holes[i].Any(e => e.Id == (c.Start.IsVertex ? c.Start.Vertex : c.Start.CadEdge))).ToList();
                    if (links.Count == 0) continue;
                    double perimeter = perimeters[i];
                    double[] wall = Closest(region.Outer, centres[i], 0.3 * perimeter);
                    if (wall == null || PatchPiece.GetDistance(centres[i], wall) > 0.235 * perimeter) continue;
                    double[] direction = PatchPiece.GetDirection(centres[i], wall);
                    PatchPoint start = CastPoint(graph, region, centres[i], direction, -1);
                    if (start == null || !region.Holes[i].Any(e => e.Id == (start.IsVertex ? start.Vertex : start.CadEdge)))
                        continue;
                    double[] tip = graph.GetPoint(start);
                    double gap = PatchPiece.GetDistance(tip, wall);
                    if (gap > 0.17 * perimeter) continue;
                    int retained = cuts.Count;
                    if (!Sweep(i, -1, tip, wall, Midpoint(tip, wall), 0.139 * perimeter, 1.75 * gap)) continue;
                    if (Conflicts(retained, links) || Conflicts(retained + 1, links)) cuts.RemoveRange(retained, 2);
                    else cuts.RemoveAll(c => links.Contains(c));
                }
            }
            // A line of sight between two bores can pass through an intervening window.
            // Let the direct layout fail on a grazing cut so the cluster can offer a better bridge.
            // Only prune the cluster layout. A removed chord can leave a long eight-sided gap.
            bool sharedTips = shallow && notches.Count >= 4;
            bool reroute = cluster && (window || curvedSlots > 0 || staggeredRim) && hasSlot &&
                           PruneWindowCuts(graph, region, cuts, steer || notches.Count == 0 || sharedTips || curvedSlots > 0);
            // Snapping or steering two nearby rays may join their ends or cross them.
            // Two rays snapping to one corner would give that vertex an extra element.
            // Keep the first visible connection and let the usual coverage checks verify the graph.
            if (sharedTips)
            {
                for (int i = cuts.Count - 1; i >= 0; i--)
                {
                    double[] a = graph.GetPoint(cuts[i].Start), b = graph.GetPoint(cuts[i].End);
                    for (int j = 0; j < i; j++)
                    {
                        double[] c = graph.GetPoint(cuts[j].Start), e = graph.GetPoint(cuts[j].End);
                        if (PatchPiece.GetDistance(a, c) < Epsilon || PatchPiece.GetDistance(b, e) < Epsilon ||
                            PatchPiece.GetDistance(a, e) < Epsilon || PatchPiece.GetDistance(b, c) < Epsilon)
                        {
                            cuts.RemoveAt(i);
                            break;
                        }
                    }
                }
            }
            bool Conflicts(int i, List<PatchCut> replaced)
            {
                double[] a = graph.GetPoint(cuts[i].Start), b = graph.GetPoint(cuts[i].End);
                double length = PatchPiece.GetDistance(a, b);
                if (!(length > Epsilon)) return true;
                double[] ray = PatchPiece.GetDirection(a, b);
                for (int j = 0; j < i; j++)
                {
                    if (replaced != null && replaced.Contains(cuts[j])) continue;
                    double[] c = graph.GetPoint(cuts[j].Start), e = graph.GetPoint(cuts[j].End);
                    if (PatchPiece.GetDistance(a, c) < Epsilon || PatchPiece.GetDistance(b, e) < Epsilon ||
                        PatchPiece.GetDistance(a, e) < Epsilon || PatchPiece.GetDistance(b, c) < Epsilon ||
                        IntersectRay(a, ray, c, e, out double distance, out _) && distance >= 0 && distance <= length)
                        return true;
                }
                return false;
            }
            for (int i = 0; i < cuts.Count; i++)
                if (Conflicts(i, null) || !graph.AddCut(cuts[i])) return null;
            PatchRegion[] patches = graph.GetRegions().ToArray();
            // An eight-sided gap between staggered long slots couples four independent rim runs.
            // A cross-cut leaves two six-sided gaps with room to choose their own fan lengths.
            // The same constraint occurs when several openings share each recessed sector.
            bool splitGaps = curvedSlots >= 2 && hub < 0 || twinRows || reroute || curvedSlots > 0 && sharedTips ||
                             hasSlot && (sharedTips && !window && n > 2 * notches.Count + 1 ||
                                                    hub >= 0 && !fanRing && 2 * longSlots > n);
            if (shallow || splitGaps)
            {
                // Up to fourteen sides need at most three rounds (14 to 10 to 8 to 6).
                // Revisit only children of a split, leaving unrelated fans alone.
                int firstSplit = cuts.Count;
                for (int pass = 0; pass < 3; pass++)
                {
                    int previous = cuts.Count;
                    foreach (PatchRegion patch in patches)
                    {
                        if (pass > 0 && !patch.Outer.Any(piece => piece.IsCut && piece.Id >= firstSplit)) continue;
                        PatchCut cut = FindBridgeCut(graph, patch, splitGaps);
                        if (cut == null) continue;
                        if (!graph.AddCut(cut)) return null;
                        cuts.Add(cut);
                    }
                    if (cuts.Count == previous) break;
                    patches = graph.GetRegions().ToArray();
                }
            }
            if (patches.Length != cuts.Count + 1 - n || patches.Any(p => p.HasSlit || p.Holes.Count > 0) ||
                Math.Abs(patches.Sum(p => p.Area) - region.Area) > 1E-6 * region.Area) return null;
            // These are topology proposals. Quality is measured on the joined mesh in 3D,
            // once the shared interval counts are known.
            List<PatchEvaluation> evaluations = new List<PatchEvaluation>();
            foreach (PatchRegion patch in patches)
            {
                PatchPiece[] cycle = patch.Outer;
                List<int> starts = new List<int>();
                for (int i = 0; i < cycle.Length; i++)
                {
                    PatchPiece previous = cycle[(i + cycle.Length - 1) % cycle.Length];
                    double angle = GetAngleDeg(previous, cycle[i]);
                    if (!previous.IsCut && !cycle[i].IsCut &&
                        (Math.Abs(angle - 180) <= StraightToleranceDeg ||
                         cluster && angle < 180 && PatchFace.GetCornerCount(angle) == 2)) continue;
                    if (Math.Abs(angle - 90) > (cluster ? 53 : 50)) return null;
                    starts.Add(i);
                }
                int sides = starts.Count;
                if (sides < (notches.Count > 0 ? 3 : 4) || sides > 6 && sides != 8) return null;
                int first = starts.FindIndex(k => !cycle[k].IsCut && outer.Contains(cycle[k].Id));
                if (sides == 8)
                {
                    if (first >= 0 && notches.Count == 0) return null;
                    first = starts.FindIndex(k => cycle[k].IsCut);
                }
                if (first >= 0 && sides == 6 && (turnAlongLongCut || turnAlongShortCut))
                {
                    double a = cycle[starts[(first + 1) % sides]].Length, b = cycle[starts[(first + 5) % sides]].Length;
                    if ((a + b) / 2 < narrowLimit && (!keepEven || Math.Min(a, b) <= 0.9 * Math.Max(a, b)))
                        first = (first + ((a > b) == turnAlongLongCut ? 1 : 2)) % sides;
                }
                // Between two open ends choose the short bridge on both sides, independently
                // of which end of the strip comes first in the boundary walk.
                if (hasShoulders && notches.Count > 1 && sides == 6 &&
                    starts.Count(k => !cycle[k].IsCut && outer.Contains(cycle[k].Id)) == 2)
                {
                    first = Enumerable.Range(0, sides).Where(k => cycle[starts[k]].IsCut)
                                      .OrderBy(k => cycle[starts[k]].Length).First();
                }
                if (first < 0 && (sides == 6 || sides == 4))
                    first = Enumerable.Range(0, sides).Where(k => cycle[starts[k]].IsCut)
                                      .OrderByDescending(k => cycle[starts[k]].Length).First();
                // Both opposite runs carry the strip between two fans. Match the longest
                // usable pair, counting all CAD pieces on each side, even on a split arc.
                if ((window || hub >= 0 || shallow && hasSlot) && sides == 6)
                {
                    double[] spans = new double[6];
                    for (int j = 0; j < sides; j++)
                        for (int k = starts[j]; k != starts[(j + 1) % sides]; k = (k + 1) % cycle.Length)
                            spans[j] += cycle[k].Length;
                    // A broad hub leaves a narrow annulus. Carry its strip through
                    // the shortest bridge between adjacent slots instead of along a spoke.
                    IEnumerable<int> bridges = Enumerable.Range(0, 6).Where(j => cycle[starts[j]].IsCut);
                    if (window && fanRing) first = bridges.OrderBy(j => spans[j]).DefaultIfEmpty(first).First();
                    else first = bridges.OrderByDescending(j => Math.Min(spans[j], spans[(j + 3) % 6]))
                                        .DefaultIfEmpty(first).First();
                }
                if (first < 0) return null;
                int[] directions = new int[cycle.Length];
                for (int j = 0; j < sides; j++)
                {
                    int start = starts[(first + j) % sides], end = starts[(first + j + 1) % sides];
                    for (int k = start; k != end; k = (k + 1) % cycle.Length) directions[k] = j;
                }
                evaluations.Add(new PatchEvaluation(false, directions, new int[cycle.Length],
                                                    double.NaN, double.NaN, double.NaN));
            }
            return new PatchPlan(graph, patches, evaluations.ToArray(), double.NaN, double.NaN, null);
        }
        // Prune before adding the cuts to the graph. Keep the shorter bridge where two
        // compete for the same endpoint, independently of the order of the CAD edges.
        private static bool PruneWindowCuts(PatchGraph graph, PatchRegion region, List<PatchCut> cuts, bool resolveRays)
        {
            int original = cuts.Count;
            cuts.RemoveAll(cut =>
            {
                double[] a = graph.GetPoint(cut.Start), b = graph.GetPoint(cut.End);
                double length = PatchPiece.GetDistance(a, b);
                if (length <= Epsilon) return true;
                double[] ray = PatchPiece.GetDirection(a, b);
                double tolerance = 1E-5 * length;
                foreach (PatchPiece part in region.Pieces)
                {
                    for (int j = 1; j < part.Points.Length; j++)
                    {
                        double[] x = part.Points[j - 1], y = part.Points[j];
                        if (!IntersectRay(a, ray, x, y, out double t, out _) || t < -tolerance || t > length + tolerance) continue;
                        if (t > tolerance && t < length - tolerance) return true;
                        double[] tangent = PatchPiece.GetDirection(x, y);
                        if (Math.Abs(90 - GetAngleBetweenDeg(ray, tangent)) > 52) return true;
                    }
                }
                return false;
            });
            // When another route along a slot flank is available, try it before deleting
            // intersecting rays. Extra cuts at a shared notch tip still need one connection.
            if (!resolveRays) return original != cuts.Count;
            for (int i = cuts.Count - 1; i >= 0; i--)
            {
                double[] a = graph.GetPoint(cuts[i].Start), b = graph.GetPoint(cuts[i].End);
                double[] ray = PatchPiece.GetDirection(a, b);
                double length = PatchPiece.GetDistance(a, b);
                for (int j = i - 1; j >= 0; j--)
                {
                    double[] x = graph.GetPoint(cuts[j].Start), y = graph.GetPoint(cuts[j].End);
                    if (PatchPiece.GetDistance(a, x) > Epsilon && PatchPiece.GetDistance(b, y) > Epsilon &&
                        PatchPiece.GetDistance(a, y) > Epsilon && PatchPiece.GetDistance(b, x) > Epsilon &&
                        (!IntersectRay(a, ray, x, y, out double t, out _) || t < 0 || t > length)) continue;
                    if (length >= PatchPiece.GetDistance(x, y))
                    {
                        cuts.RemoveAt(i);
                        break;
                    }
                    cuts.RemoveAt(j);
                    i--;
                }
            }
            return cuts.Count != original;
        }
        // The contour mean of an arched opening can fall outside the slot. Intersect the
        // perpendicular bisector of its longest chord with the two actual flanks.
        private static bool TrySlotMidpoint(PatchPiece[] rim, double[][] samples, double minimumOffset,
                                            out double[] pole)
        {
            pole = null;
            double diameter = 0;
            double[] first = null, last = null;
            for (int i = 0; i < samples.Length; i++)
            {
                for (int j = 0; j < i; j++)
                {
                    double distance = PatchPiece.GetDistance(samples[i], samples[j]);
                    if (distance <= diameter) continue;
                    diameter = distance;
                    first = samples[i];
                    last = samples[j];
                }
            }
            if (!(diameter > Epsilon)) return false;
            double[] middle = Midpoint(first, last), axis = PatchPiece.GetDirection(first, last);
            double[] normal = new double[] { -axis[1], axis[0] };
            double low = double.MaxValue, high = double.MinValue;
            foreach (PatchPiece part in rim)
            {
                double[][] p = part.Points;
                for (int k = 1; k < p.Length; k++)
                {
                    if (!IntersectRay(middle, normal, p[k - 1], p[k], out double t, out _)) continue;
                    low = Math.Min(low, t);
                    high = Math.Max(high, t);
                }
            }
            double width = high - low, offset = (high + low) / 2;
            if (!(width > Epsilon && width < diameter / 2 && Math.Abs(offset) > minimumOffset * width)) return false;
            pole = new double[] { middle[0] + offset * normal[0], middle[1] + offset * normal[1] };
            return PatchRegion.Contains(rim, pole);
        }
        // A rectangular cover can have several independent groups of curved slots.
        // Count distinct slots in radial directions from each bore. Successive
        // slots on opposite sides distinguish nested channels from adjacent groups.
        private static bool[] GetNestedSlots(PatchRegion region, double[][] centres, bool[] elongated, bool[] bent)
        {
            if (elongated.Count(v => v) < 6) return null;
            bool[] found = null;
            for (int h = 0; h < elongated.Length; h++)
            {
                if (elongated[h]) continue;
                double[] p = centres[h];
                List<(int Slot, double Start, double End)> spans = new List<(int, double, double)>();
                for (int i = 0; i < elongated.Length; i++)
                {
                    if (!elongated[i]) continue;
                    double angle = Math.Atan2(centres[i][1] - p[1], centres[i][0] - p[0]);
                    double low = 0, high = 0;
                    foreach (PatchPiece piece in region.Holes[i])
                    {
                        foreach (double[] point in piece.Points)
                        {
                            double delta = Math.Atan2(point[1] - p[1], point[0] - p[0]) - angle;
                            if (delta > Math.PI) delta -= 2 * Math.PI;
                            if (delta < -Math.PI) delta += 2 * Math.PI;
                            low = Math.Min(low, delta);
                            high = Math.Max(high, delta);
                        }
                    }
                    double start = angle + low;
                    if (start < 0) start += 2 * Math.PI;
                    spans.Add((i, start, start + high - low));
                }
                bool Covered(double ray, bool[] members = null, bool curvedOnly = true)
                {
                    if (ray >= 2 * Math.PI) ray -= 2 * Math.PI;
                    int count = 0;
                    foreach (var span in spans)
                    {
                        double t = ray < span.Start ? ray + 2 * Math.PI : ray;
                        if (t > span.End) continue;
                        if (members != null) members[span.Slot] = true;
                        if (!curvedOnly || bent[span.Slot]) count++;
                    }
                    return count >= 2;
                }
                foreach (var span in spans)
                {
                    if (!Covered(span.Start) || !Covered(span.Start + Math.PI)) continue;
                    // Independent groups need an open corridor between their end fans.
                    if (found != null) return null;
                    found = new bool[elongated.Length];
                    foreach (var group in spans)
                    {
                        if (Covered(group.Start, null, false)) Covered(group.Start, found, false);
                    }
                    break;
                }
            }
            return found;
        }
        // Look for a bore enclosed by the slots it already sees. Keep links to other
        // holes and replace the single slot links only if all paired rays are visible.
        private void SweepSlotGroups(PatchGraph graph, PatchRegion region, double[][] centres, double[] perimeters,
                                     bool[] elongated, bool[] bent, List<PatchCut> cuts)
        {
            Dictionary<int, int> openings = new Dictionary<int, int>();
            for (int i = 0; i < region.Holes.Count; i++)
                foreach (PatchPiece part in region.Holes[i]) openings[part.Id] = i;
            int Opening(PatchPoint point)
            {
                return openings.TryGetValue(point.IsVertex ? point.Vertex : point.CadEdge, out int index) ? index : -1;
            }
            for (int h = 0; h < region.Holes.Count; h++)
            {
                if (bent[h] || elongated[h]) continue;
                List<PatchCut> links = new List<PatchCut>();
                List<int> neighbours = new List<int>();
                foreach (PatchCut cut in cuts)
                {
                    int a = Opening(cut.Start), b = Opening(cut.End);
                    if (a != h && b != h) continue;
                    int slot = a == h ? b : a;
                    if (slot < 0 || !bent[slot]) continue;
                    links.Add(cut);
                    neighbours.Add(slot);
                }
                int count = neighbours.Count;
                if (count < 3) continue;
                // Two local bridges can already join one slot to the bore. Count slots,
                // not bridges, when all elongated openings form a single enclosing ring.
                bool paired = neighbours.Distinct().Count() != count;
                if (paired)
                {
                    neighbours = neighbours.Distinct().ToList();
                    count = neighbours.Count;
                    if (count < 3 || count != bent.Count(value => value)) continue;
                    if (Enumerable.Range(0, bent.Length).Any(i => elongated[i] && !bent[i])) continue;
                }
                double[] centre = centres[h];
                double Angle(int i)
                {
                    return Math.Atan2(centres[i][1] - centre[1], centres[i][0] - centre[0]);
                }
                // The neighbouring slots must surround the bore with some angular margin.
                double[] angles = neighbours.Select(Angle).OrderBy(v => v).ToArray();
                double gap = angles[0] + 2 * Math.PI - angles[count - 1];
                for (int k = 1; k < count; k++) gap = Math.Max(gap, angles[k] - angles[k - 1]);
                if (gap > 0.94 * Math.PI) continue;
                bool single = paired || count >= 4 && count == bent.Count(value => value);
                List<PatchCut> rays = new List<PatchCut>();
                foreach (int i in neighbours)
                {
                    double spread = Math.Min((single ? 0.415 : 0.32) * Math.PI / count,
                                             (single ? 0.102 : 0.078) * perimeters[i] / PatchPiece.GetDistance(centre, centres[i]));
                    for (int side = -1; side <= 1; side += 2)
                    {
                        double angle = Angle(i) + side * spread;
                        double[] dir = new double[] { Math.Cos(angle), Math.Sin(angle) };
                        PatchPoint a = CastPoint(graph, region, centre, dir, -1);
                        if (a == null || Opening(a) != h) break;
                        PatchPoint b = CastPoint(graph, region, graph.GetPoint(a), dir, -1);
                        if (b == null || Opening(b) != i) break;
                        rays.Add(new PatchCut(a, b));
                    }
                }
                if (rays.Count != 2 * count) continue;
                cuts.RemoveAll(links.Contains);
                cuts.AddRange(rays);
            }
        }
        // Split a gap into two fans using only opposing CAD runs. A new endpoint
        // inside a shared cut would leave a hanging node on the neighbouring patch.
        private PatchCut FindBridgeCut(PatchGraph graph, PatchRegion patch, bool splitGaps)
        {
            PatchPiece[] cycle = patch.Outer;
            List<int> starts = new List<int>();
            for (int i = 0; i < cycle.Length; i++)
            {
                PatchPiece previous = cycle[(i + cycle.Length - 1) % cycle.Length];
                double angle = GetAngleDeg(previous, cycle[i]);
                if (previous.IsCut || cycle[i].IsCut || angle > 180 + StraightToleranceDeg ||
                    angle < 180 && PatchFace.GetCornerCount(angle) != 2)
                    starts.Add(i);
            }
            int count = starts.Count;
            if (count != 7 && (!splitGaps || count < 8 || count > 14)) return null;
            // Sample by arc length over the complete run, even if a CAD seam splits it.
            double[] lengths = new double[count];
            for (int i = 0; i < count; i++)
                for (int k = starts[i]; k != starts[(i + 1) % count]; k = (k + 1) % cycle.Length)
                    lengths[i] += cycle[k].Length;
            PatchPoint At(int run, double t)
            {
                double position = t * lengths[run];
                for (int k = starts[run]; k != starts[(run + 1) % count]; k = (k + 1) % cycle.Length)
                {
                    PatchPiece part = cycle[k];
                    if (position <= part.Length) return new PatchPoint(part.Id, part.From + position);
                    position -= part.Length;
                }
                return graph.GetPatchPoint(cycle[starts[(run + 1) % count]].StartNode);
            }
            double[] Tangent(int run, double share)
            {
                return PatchPiece.GetDirection(graph.GetPoint(At(run, share - 0.03)), graph.GetPoint(At(run, share + 0.03)));
            }
            // Prefer a short cut close to the inward normal at both ends. Stay away from
            // the neighbouring cuts and reject rays whose first hit is on another contour.
            double best = double.MaxValue;
            PatchCut chosen = null;
            for (int j = 0; j < count; j++)
            {
                // If CAD and cut sides alternate, an odd offset hits another cut.
                // Use the nearest even offset for a bridge with two CAD endpoints.
                int k = (j + (count % 4 == 2 ? count / 2 - 1 : count / 2)) % count;
                if (cycle[starts[j]].IsCut || cycle[starts[k]].IsCut) continue;
                for (int p = 2; p <= 6; p++)
                {
                    PatchPoint a = At(j, p / 8.0);
                    double[] x = graph.GetPoint(a), u = Tangent(j, p / 8.0);
                    for (int q = 2; q <= 6; q++)
                    {
                        PatchPoint b = At(k, q / 8.0);
                        double[] y = graph.GetPoint(b);
                        double length = PatchPiece.GetDistance(x, y);
                        if (!(length > Epsilon && length < best)) continue;
                        double[] ray = PatchPiece.GetDirection(x, y), v = Tangent(k, q / 8.0);
                        double sine = Math.Min(u[0] * ray[1] - u[1] * ray[0], ray[0] * v[1] - ray[1] * v[0]);
                        if (sine < 0.67) continue;
                        double score = length / (sine * sine) * (1 + 0.025 * (Math.Abs(p - 4) + Math.Abs(q - 4)));
                        if (score >= best) continue;
                        PatchPoint hit = CastPoint(graph, patch, x, ray, -1);
                        if (hit == null || PatchPiece.GetDistance(graph.GetPoint(hit), y) > 0.14 * length) continue;
                        chosen = new PatchCut(a, b);
                        best = score;
                    }
                }
            }
            return chosen;
        }
        // Connect visible neighbours first. A regular grid is handled above, but a staggered pattern
        // can have three neighbours on one side of the same hole and none on the other.
        private static bool ConnectCluster(PatchGraph graph, PatchRegion region, double[][] centres, List<PatchCut> cuts,
                                           Func<int, double[], int, bool> connect, Func<int, bool> large,
                                           bool hasShoulders, bool radial, bool spokes,
                                           out bool alongLong, out bool staggered)
        {
            alongLong = false;
            staggered = false;
            int n = centres.Length;
            bool circular = region.Holes.All(h => !h.Any(e => Math.Abs(e.TurnDeg) < 20 &&
                                                               e.Length > 0.12 * h.Sum(side => side.Length)));
            bool useChords = circular && n > 6;
            List<int>[] adjacent = centres.Select(c => new List<int>()).ToArray();
            List<(int A, int B, double Length)> links = new List<(int, int, double)>();
            for (int i = 0; i < n; i++)
            {
                for (int j = i + 1; j < n; j++)
                {
                    // An empty diameter disc can leave a large unfilled polygon inside a bolt circle.
                    // Try chords whose opposite angles admit an empty circumcircle, omitting thin ears.
                    double left = 0, right = 0;
                    bool blocked = false;
                    for (int k = 0; k < n; k++)
                    {
                        if (k == i || k == j) continue;
                        double[] a = PatchPiece.GetDirection(centres[k], centres[i]);
                        double[] b = PatchPiece.GetDirection(centres[k], centres[j]);
                        if (!useChords)
                        {
                            // An open end is only a partial obstacle. Allow a larger subtended angle,
                            // checking that the ray reaches the intended contour in ToNotch.
                            double limit = hasShoulders && j >= region.Holes.Count ? -0.72 : -0.2;
                            if (a[0] * b[0] + a[1] * b[1] > limit) continue;
                            blocked = true;
                            break;
                        }
                        double dot = a[0] * b[0] + a[1] * b[1];
                        double sine = a[0] * b[1] - a[1] * b[0];
                        if (Math.Abs(sine) < 1E-8)
                        {
                            if (dot > 0) continue;
                            blocked = true;
                            break;
                        }
                        double angle = Math.Atan2(Math.Abs(sine), dot);
                        if (sine > 0) left = Math.Max(left, angle);
                        else right = Math.Max(right, angle);
                        if (left + right <= Math.PI + 0.02 && Math.Max(left, right) < 0.77 * Math.PI) continue;
                        blocked = true;
                        break;
                    }
                    // A point representing a window can be behind a bore although its near
                    // flank is visible. Try the bridge, retaining all intersection checks.
                    if (!blocked || large(i) || large(j) || hasShoulders && i >= region.Holes.Count)
                        links.Add((i, j, PatchPiece.GetDistance(centres[i], centres[j])));
                }
            }
            // Connect visible slot tips before the bores. A slightly shorter diagonal
            // between bores would otherwise block the transverse cut in a wide web.
            foreach (var link in links.OrderBy(pair => !hasShoulders || pair.A < region.Holes.Count ? pair.Length : 0))
            {
                int i = link.A, j = link.B;
                double[] dir = PatchPiece.GetDirection(centres[i], centres[j]);
                if (cuts.Any(c => IntersectRay(centres[i], dir, graph.GetPoint(c.Start), graph.GetPoint(c.End),
                                               out double along, out _) && along > 0 && along < link.Length)) continue;
                // Keep an almost rectangular gap as a single patch instead of cutting its diagonal.
                int[] common = adjacent[i].Intersect(adjacent[j]).ToArray();
                if ((!hasShoulders || j < region.Holes.Count) && !large(i) && !large(j) && common.Length == 2 &&
                    PatchPiece.GetDistance(centres[common[0]], centres[common[1]]) < 1.07 * link.Length)
                    continue;
                if (!connect(i, dir, j)) continue;
                adjacent[i].Add(j);
                adjacent[j].Add(i);
            }
            //
            PatchPiece guide = region.Outer.Where(e => Math.Abs(e.TurnDeg) < 20).OrderByDescending(e => e.Length).FirstOrDefault();
            double[] axis = guide == null ? null : PatchPiece.GetDirection(guide.Start, guide.End);
            List<(int Index, double Angle, double Arc)> gaps = new List<(int, double, double)>();
            for (int i = 0; i < n; i++)
            {
                if (i >= region.Holes.Count) continue;
                if (adjacent[i].Count == 0) return false;
                double[] angles = adjacent[i].Select(j => Math.Atan2(centres[j][1] - centres[i][1],
                                                                     centres[j][0] - centres[i][0])).OrderBy(t => t).ToArray();
                for (int k = 0; k < angles.Length; k++)
                {
                    double arc = (k + 1 == angles.Length ? angles[0] + 2 * Math.PI : angles[k + 1]) - angles[k];
                    if (arc < (radial ? 90 : 115) * Math.PI / 180) continue;
                    double angle = angles[k] + arc / 2;
                    gaps.Add((i, angle, arc));
                    if (Math.Abs(arc - Math.PI) < 0.1) staggered = true;
                }
            }
            // In a staggered row of circular holes the exposed sectors are nearly thirds of
            // a circle. Preserve this spacing on both sides rather than turning a single spoke.
            bool roundRow = staggered && circular;
            bool surrounded = gaps.Select(g => g.Index).Distinct().Count() < n;
            bool ring = gaps.Count > 0 && gaps.All(g => g.Arc < 1.5 * Math.PI);
            alongLong = roundRow || ring && surrounded || staggered && gaps.Count(g => g.Arc > 1.4 * Math.PI) > 2;
            bool tightRing = ring && surrounded && gaps.All(g => g.Arc < 1.39 * Math.PI);
            bool divide = tightRing || staggered && gaps.Any(g => g.Arc > 1.7 * Math.PI);
            if (tightRing) alongLong = false;
            if (adjacent.Any(row => row.Count == 1)) alongLong = true;
            // Once the mean angular pitch about a hub falls below 36 degrees the
            // surrounding bores already subdivide the wall densely. Bisect each exposed gap.
            bool denseRing = ring && surrounded && adjacent.Any(ids => ids.Count > 10);
            foreach (var gap in gaps)
            {
                double x = Math.Cos(gap.Angle), y = Math.Sin(gap.Angle);
                double alignment = axis == null ? 0 : Math.Abs(x * axis[0] + y * axis[1]);
                int parts = 3;
                if (gap.Arc >= 1.4 * Math.PI && alignment > 0.95 || gap.Arc >= 1.72 * Math.PI && alignment > 0.84) parts = 4;
                else if (gap.Arc < 1.14 * Math.PI || !roundRow && gap.Arc < 1.4 * Math.PI && alignment < 0.6) parts = 2;
                if (divide && gap.Arc > 1.13 * Math.PI) parts = 3;
                if (denseRing) parts = 2;
                if (radial && gap.Arc > Math.PI) parts = 3;
                if (parts == 2 && axis != null && alignment < 0.84 && !roundRow && !(ring && surrounded))
                {
                    double sign = Math.Sign(axis[0] * y - axis[1] * x);
                    if (connect(gap.Index, new double[] { -sign * axis[1], sign * axis[0] }, -1)) continue;
                }
                double step = gap.Arc / parts;
                // Keep both cuts on the outward end of a spoke. Between offset rows,
                // cap their divergence where a wide gap exposes the outer wall.
                if (radial && parts == 3)
                {
                    if (spokes) step = 0.49;
                    else if (gap.Arc > 1.5 * Math.PI) step = Math.PI / 4;
                }
                if (parts == 4 && !alongLong) step = Math.Max(step, 76 * Math.PI / 180);
                // A nearby opening may hide the outside wall. Skip the blocked ray and
                // validate the number of sides and the complete partition below.
                for (int t = 1; t < parts; t++)
                {
                    double angle = gap.Angle + (t - parts * 0.5) * step;
                    connect(gap.Index, new double[] { Math.Cos(angle), Math.Sin(angle) }, -1);
                }
            }
            staggered = roundRow || ring && !surrounded;
            return true;
        }
    }
}
