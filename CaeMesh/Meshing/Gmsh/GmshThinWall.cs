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
    /// <summary>
    /// A wall of a plane face that is thinner than MaxThicknessFactor of the elements along it: a straight edge and the
    /// straight edge that faces it from end to end, or the edges of one line that do with the feet of other thin walls between
    /// them. One row of elements spans such a wall, and with unlike counts on its two sides every element of it leans.
    /// </summary>
    internal class GmshThinWall
    {
        // Variables                                                                                                    
        private const double MinParallelCosine = 0.99;
        private const double MaxThicknessFactor = 0.75;
        private const double MaxOffsetFactor = 0.25;
        private const double MaxEndFactor = 2;
        //
        private readonly int _edgeId;
        private readonly int[] _facingEdgeIds;
        private readonly double _thickness;


        // Properties                                                                                                   
        public int EdgeId { get { return _edgeId; } }
        /// <summary>
        /// The edges that face the edge, in their order along it.
        /// </summary>
        public int[] FacingEdgeIds { get { return _facingEdgeIds; } }
        /// <summary>
        /// The elements the edge carries more than the edges that face it, one for every foot between them.
        /// </summary>
        public int NumOfFeet { get { return _facingEdgeIds.Length - 1; } }


        // Constructors                                                                                                 
        private GmshThinWall(int edgeId, int[] facingEdgeIds, double thickness)
        {
            _edgeId = edgeId;
            _facingEdgeIds = facingEdgeIds;
            _thickness = thickness;
        }


        // Methods                                                                                                      
        /// <summary>
        /// The thin walls of the face by the numbers of elements on its edges, those between two edges first; an edge is a
        /// side of one wall only.
        /// </summary>
        public static List<GmshThinWall> Find(int surfaceId, Func<int, int> getCount)
        {
            List<GmshThinWall> walls = new List<GmshThinWall>();
            if (!GmshQuadSurface.IsPlane(surfaceId)) return walls;
            Gmsh.Model.GetAdjacencies(2, surfaceId, out _, out int[] ids);
            Side[] sides = ids.Select(Math.Abs).Distinct().Where(id => Gmsh.Model.GetType(1, id) == "Line").OrderBy(id => id)
                              .Select(id => new Side(id, getCount(id))).ToArray();
            List<(Side Side, List<Facing> Facing)> found = new List<(Side Side, List<Facing> Facing)>();
            foreach (Side side in sides)
            {
                List<Facing> facing = GetFacing(surfaceId, side, sides);
                if (facing != null) found.Add((side, facing));
            }
            HashSet<int> used = new HashSet<int>();
            foreach (var entry in found.OrderBy(entry => entry.Facing.Count).ThenBy(entry => entry.Facing[0].Thickness))
            {
                int[] facingEdgeIds = entry.Facing.Select(facing => facing.Side.EdgeId).ToArray();
                if (used.Contains(entry.Side.EdgeId) || facingEdgeIds.Any(used.Contains)) continue;
                used.Add(entry.Side.EdgeId);
                used.UnionWith(facingEdgeIds);
                walls.Add(new GmshThinWall(entry.Side.EdgeId, facingEdgeIds, entry.Facing[0].Thickness));
            }
            return walls;
        }
        /// <summary>
        /// The straight edges at the ends of the walls of a face that consists of them, which has no other edge longer than
        /// MaxEndFactor of their thickness; null for a face that is more than its walls.
        /// </summary>
        public static int[] GetEnds(int surfaceId, List<GmshThinWall> walls)
        {
            if (walls.Count == 0) return null;
            double maxLength = MaxEndFactor * walls.Max(wall => wall._thickness);
            HashSet<int> sideIds = new HashSet<int>(walls.SelectMany(wall => wall._facingEdgeIds.Append(wall._edgeId)));
            Gmsh.Model.GetAdjacencies(2, surfaceId, out _, out int[] ids);
            List<int> ends = new List<int>();
            foreach (int id in ids.Select(Math.Abs).Distinct().Where(id => !sideIds.Contains(id)).OrderBy(id => id))
            {
                Gmsh.Model.OCC.GetMass(1, id, out double length);
                if (length > maxLength) return null;
                if (Gmsh.Model.GetType(1, id) == "Line") ends.Add(id);
            }
            return ends.ToArray();
        }
        /// <summary>
        /// The sides that face the given one from its start to its end, nearest ones only; null when they leave a part of it
        /// free that is no foot of a thin wall.
        /// </summary>
        private static List<Facing> GetFacing(int surfaceId, Side side, Side[] sides)
        {
            List<Facing> all = new List<Facing>();
            foreach (Side other in sides)
            {
                double cosine = GetDot(side.Way, other.Way);
                if (other == side || Math.Abs(cosine) < MinParallelCosine) continue;
                double[] between = other.Start.Select((value, d) => value - side.Start[d]).ToArray();
                double start = GetDot(between, side.Way);
                double end = start + cosine * other.Length;
                double[] middle = between.Select((value, d) => value + other.Way[d] * other.Length / 2).ToArray();
                double along = GetDot(middle, side.Way);
                double thickness = Math.Sqrt(Math.Max(0, GetDot(middle, middle) - along * along));
                double tolerance = MaxOffsetFactor * thickness;
                if (!(thickness > 0) || thickness > MaxThicknessFactor * Math.Min(side.Spacing, other.Spacing) ||
                    Math.Min(start, end) < -tolerance || Math.Max(start, end) > side.Length + tolerance) continue;
                double[] inside = middle.Select((value, d) => side.Start[d] + (value + along * side.Way[d]) / 2).ToArray();
                if (Gmsh.Model.IsInside(2, surfaceId, inside, false) > 0)
                    all.Add(new Facing(other, Math.Min(start, end), Math.Max(start, end), thickness));
            }
            if (all.Count == 0) return null;
            double nearest = all.Min(facing => facing.Thickness);
            List<Facing> line = all.Where(facing => facing.Thickness <= (1 + MaxOffsetFactor) * nearest)
                                   .OrderBy(facing => facing.Start).ToList();
            if (line[0].Start > MaxOffsetFactor * nearest || line[line.Count - 1].End < side.Length - MaxOffsetFactor * nearest)
                return null;
            for (int k = 1; k < line.Count; k++)
            {
                double foot = line[k].Start - line[k - 1].End;
                if (!(foot > 0) || foot > MaxThicknessFactor * side.Spacing) return null;
            }
            return line;
        }
        private static double GetDot(double[] a, double[] b)
        {
            return a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        }


        // Classes                                                                                                      
        private class Side
        {
            // Variables                                                                                                
            public readonly int EdgeId;
            public readonly double[] Start;
            public readonly double[] Way;
            public readonly double Length;
            public readonly double Spacing;


            // Constructors                                                                                             
            public Side(int edgeId, int count)
            {
                EdgeId = edgeId;
                Gmsh.Model.GetParametrizationBounds(1, edgeId, out double[] min, out double[] max);
                Gmsh.Model.GetValue(1, edgeId, new double[] { min[0], max[0] }, out double[] ends);
                Start = ends.Take(3).ToArray();
                double[] way = ends.Skip(3).Select((value, d) => value - ends[d]).ToArray();
                Length = Math.Sqrt(GetDot(way, way));
                Way = way.Select(value => value / Length).ToArray();
                Spacing = Length / Math.Max(1, count);
            }
        }
        /// <summary>
        /// A side across from another one, with the stretch of that one it faces.
        /// </summary>
        private class Facing
        {
            // Variables                                                                                                
            public readonly Side Side;
            public readonly double Start;
            public readonly double End;
            public readonly double Thickness;


            // Constructors                                                                                             
            public Facing(Side side, double start, double end, double thickness)
            {
                Side = side;
                Start = start;
                End = end;
                Thickness = thickness;
            }
        }
    }
}
