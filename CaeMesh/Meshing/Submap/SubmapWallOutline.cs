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
    /// The logical outline of a plane submapped face where its walls really lie, for a face every side of whose lattice
    /// runs for MinWallShare of its length along one straight wall, square to the walls beside it. A side then has the
    /// place of its wall and a vertex on it its own place along the wall, so that two nodes with the same coordinate on
    /// opposite walls face each other square across the profile, as they would at the ends of a cut made there. The
    /// corner of a fillet at an end of the lattice is where its two walls meet, and that of one at a corner, past which
    /// the rows go on, its middle, where they start.
    /// SubmapFaceDetector.GetIdealOutline closes the outline by stretching all sides of a direction instead, so that a
    /// slanted piece at one end of a profile, or a fillet, which is shorter than the corner it cuts, moves the nodes of one
    /// wall along those of the other all over the face.
    /// </summary>
    internal static class SubmapWallOutline
    {
        // Variables                                                                                                                
        private const double MinWallShare = 0.5;
        private const double WallTolerance = 0.02;
        private const double SameTolerance = 1E-6;


        // Methods                                                                                                                  
        /// <summary>
        /// The start of every logical edge of the loop on the outline of its walls, and its own place in the same frame,
        /// from the points along its edges; false for a face without such walls.
        /// </summary>
        public static bool TryGet(SubmapFace face, List<double[]>[] polylines, out double[][] outline, out double[][] places)
        {
            outline = null;
            places = null;
            double[][] frame = SubmapFaceDetector.GetPlaneFrame(polylines.SelectMany(line => line.Take(line.Count - 1)).ToList());
            if (frame == null) return false;
            int[] directions = face.LogicalEdgeDirections;
            int n = directions.Length;
            // The pieces of the edges between the vertices and the turns of the lattice; a piece of a fillet stands for
            // the wall it is tangent to
            List<double[]>[] pieces = new List<double[]>[n];
            double[][] starts = new double[n][];
            bool[] ofFillet = new bool[n];
            int numOfPieces = 0;
            for (int k = 0; k < polylines.Length; k++)
            {
                List<double[]> points = polylines[k].Select(point => SubmapFaceDetector.ToPlane(frame, point)).ToList();
                int turn = Math.Abs(face.GetEdgeTurn(k));
                if (turn == 0)
                {
                    starts[numOfPieces] = points[0];
                    pieces[numOfPieces++] = points;
                    continue;
                }
                double[][] parts = TransfiniteFaceDetector.Resample(points.Select(p => new double[] { p[0], p[1], 0 }).ToList(),
                                                                    2 * turn, out _);
                for (int p = 0; p <= turn; p++)
                {
                    starts[numOfPieces] = parts[Math.Max(0, 2 * p - 1)];
                    ofFillet[numOfPieces] = true;
                    pieces[numOfPieces++] = new List<double[]> { parts[p == 0 ? 0 : p == turn ? 2 * turn : turn] };
                }
            }
            double angle = GetFrameAngle(pieces, ofFillet, directions);
            if (double.IsNaN(angle)) return false;
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            Func<double[], double[]> turnBack = p => new double[] { cos * p[0] + sin * p[1], cos * p[1] - sin * p[0] };
            for (int k = 0; k < n; k++)
            {
                starts[k] = turnBack(starts[k]);
                pieces[k] = pieces[k].Select(turnBack).ToList();
            }
            // The place of the wall of every side
            int first = Enumerable.Range(0, n).FirstOrDefault(k => directions[k] != directions[(k + n - 1) % n]);
            double[] walls = new double[n];
            for (int k = 0, count; k < n; k += count)
            {
                count = 1;
                while (k + count < n && directions[(first + k + count) % n] == directions[(first + k) % n]) count++;
                int[] side = Enumerable.Range(k, count).Select(i => (first + i) % n).ToArray();
                if (!TryGetWall(side.Select(i => pieces[i]).ToArray(), 1 - directions[side[0]] % 2, out double wall))
                    return false;
                foreach (int i in side) walls[i] = wall;
            }
            //
            double[][] corners = new double[n][];
            for (int k = 0; k < n; k++)
            {
                int previous = (k + n - 1) % n;
                int across = 1 - directions[k] % 2;
                corners[k] = (double[])starts[k].Clone();
                if (ofFillet[k] && ofFillet[previous] && directions[k] == (directions[previous] + 3) % 4) continue;
                corners[k][across] = walls[k];
                if (directions[k] != directions[previous]) corners[k][1 - across] = walls[previous];
            }
            for (int k = 0; k < n; k++)
            {
                int along = directions[k] % 2;
                double length = corners[(k + 1) % n][along] - corners[k][along];
                if (!(directions[k] < 2 ? length > 0 : length < 0)) return false;
            }
            outline = corners;
            places = starts;
            return true;
        }
        /// <summary>
        /// Whether two outlines of a loop differ by their place only.
        /// </summary>
        public static bool IsSame(double[][] first, double[][] second)
        {
            double size = first.Max(corner => Math.Abs(corner[0] - first[0][0]) + Math.Abs(corner[1] - first[0][1]));
            for (int k = 1; k < first.Length; k++)
            {
                for (int d = 0; d < 2; d++)
                {
                    if (Math.Abs((first[k][d] - first[0][d]) - (second[k][d] - second[0][d])) > SameTolerance * size)
                        return false;
                }
            }
            return true;
        }
        /// <summary>
        /// The angle of the lattice in the plane that most of the length of the edges runs along.
        /// </summary>
        private static double GetFrameAngle(List<double[]>[] pieces, bool[] ofFillet, int[] directions)
        {
            double sumSin = 0;
            double sumCos = 0;
            for (int k = 0; k < pieces.Length; k++)
            {
                if (ofFillet[k]) continue;
                SubmapFaceDetector.AddChordAngle(pieces[k][0], pieces[k][pieces[k].Count - 1], directions[k], ref sumSin,
                                                 ref sumCos);
            }
            if (sumSin == 0 && sumCos == 0) return double.NaN;
            double mean = Math.Atan2(sumSin, sumCos);
            List<(double Value, double Weight)> angles = new List<(double Value, double Weight)>();
            for (int k = 0; k < pieces.Length; k++)
            {
                for (int i = 1; i < pieces[k].Count; i++)
                {
                    double dx = pieces[k][i][0] - pieces[k][i - 1][0];
                    double dy = pieces[k][i][1] - pieces[k][i - 1][1];
                    double turned = Math.Atan2(dy, dx) - 0.5 * Math.PI * directions[k] - mean;
                    angles.Add((Math.IEEERemainder(turned, 2 * Math.PI), Math.Sqrt(dx * dx + dy * dy)));
                }
            }
            return mean + GetMedian(angles);
        }
        /// <summary>
        /// The place across a side that most of its length lies at; false when less than MinWallShare of it does. The end of a
        /// round slot, which has fillets only, lies where they are farthest out.
        /// </summary>
        private static bool TryGetWall(List<double[]>[] pieces, int across, out double wall)
        {
            List<(double Value, double Weight)> places = new List<(double Value, double Weight)>();
            for (int k = 0; k < pieces.Length; k++)
            {
                for (int i = 1; i < pieces[k].Count; i++)
                    places.Add((0.5 * (pieces[k][i][across] + pieces[k][i - 1][across]),
                                Math.Sqrt(Math.Pow(pieces[k][i][0] - pieces[k][i - 1][0], 2) +
                                          Math.Pow(pieces[k][i][1] - pieces[k][i - 1][1], 2))));
            }
            if (places.Count == 0)
            {
                wall = pieces.Average(piece => piece[0][across]);
                return true;
            }
            double length = places.Sum(place => place.Weight);
            double median = wall = GetMedian(places);
            return places.Where(place => Math.Abs(place.Value - median) <= WallTolerance * length)
                         .Sum(place => place.Weight) >= MinWallShare * length;
        }
        private static double GetMedian(List<(double Value, double Weight)> values)
        {
            double half = 0.5 * values.Sum(value => value.Weight);
            double sum = 0;
            foreach (var value in values.OrderBy(value => value.Value))
            {
                sum += value.Weight;
                if (sum >= half) return value.Value;
            }
            return 0;
        }
    }
}
