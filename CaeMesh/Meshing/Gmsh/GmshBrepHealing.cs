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
    /// Heals a brep file in which a face has a hole whose wire runs the same way as its outer wire. OCC then takes the
    /// area of the hole as part of the face, the plate and the disc together, and triangulates only the disc, so the
    /// visualization and the structured detectors that read it see a disc where gmsh meshes the plate. The healing of
    /// small faces of gmsh (ShapeFix on every face) turns such a wire; of its healings it alone does. A solid is sewn
    /// and made a solid again as well, so that its other faces turn with the healed ones and its volume is the plate
    /// less the hole; a shell is not, so that it stays a shell. The file is written again only when that healing
    /// changes the area of a face of more than one boundary loop and nothing else: the same entities in every dimension
    /// and every other face of the same area. Any other file is left as it is, byte for byte. Gmsh reads a file only
    /// when its visualization gives it away (HasUncoveredFace): the cells of such a face cover the disc alone, far less
    /// than the area OCC gives the face.
    /// </summary>
    public static class GmshBrepHealing
    {
        // Variables
        /// <summary>
        /// The change of the area of a face, as a share of its area, below which the face is taken as unchanged.
        /// </summary>
        private const double AreaTolerance = 1E-6;
        private const double HealingTolerance = 1E-8;
        /// <summary>
        /// The share of the area OCC gives a face that its visualization cells must cover; a triangulation within the
        /// deflection covers nearly all of it.
        /// </summary>
        private const double MinCoveredAreaShare = 0.9;


        // Methods
        /// <summary>
        /// Whether a face of the visualization covers with its cells less than MinCoveredAreaShare of its area, as the
        /// face of a hole wire that runs the way its outer wire runs does.
        /// </summary>
        public static bool HasUncoveredFace(FeMesh visualizationMesh)
        {
            if (visualizationMesh == null) return false;
            foreach (var part in visualizationMesh.Parts.Values)
            {
                VisualizationData vis = part.Visualization;
                if (vis == null || vis.FaceAreas == null || vis.CellIdsByFace == null) continue;
                for (int face = 0; face < vis.FaceCount && face < vis.FaceAreas.Length; face++)
                {
                    double area = 0;
                    foreach (int cellId in vis.CellIdsByFace[face])
                        area += GetCellArea(visualizationMesh.Nodes, vis.Cells[cellId]);
                    if (area < MinCoveredAreaShare * vis.FaceAreas[face]) return true;
                }
            }
            return false;
        }
        private static double GetCellArea(Dictionary<int, FeNode> nodes, int[] cell)
        {
            int numOfCorners = cell.Length == 6 ? 3 : cell.Length == 8 ? 4 : cell.Length;
            double[] a = nodes[cell[0]].Coor;
            double area = 0;
            for (int c = 1; c < numOfCorners - 1; c++)
            {
                double[] b = nodes[cell[c]].Coor;
                double[] d = nodes[cell[c + 1]].Coor;
                double[] u = new double[] { b[0] - a[0], b[1] - a[1], b[2] - a[2] };
                double[] v = new double[] { d[0] - a[0], d[1] - a[1], d[2] - a[2] };
                double x = u[1] * v[2] - u[2] * v[1];
                double y = u[2] * v[0] - u[0] * v[2];
                double z = u[0] * v[1] - u[1] * v[0];
                area += 0.5 * Math.Sqrt(x * x + y * y + z * z);
            }
            return area;
        }
        /// <summary>
        /// Heals the hole wires of the faces of the brep file and writes it again when one was turned. True when the
        /// file was written.
        /// </summary>
        public static bool HealHoleWires(string brepFileName)
        {
            try
            {
                Gmsh.Initialize();
                Gmsh.Option.SetNumber("General.Terminal", 0);
                Gmsh.Model.Add("Healing");
                Gmsh.Model.OCC.ImportShapes(brepFileName, out _, false, "");
                Gmsh.Model.OCC.Synchronize();
                Gmsh.Model.GetEntities(out Tuple<int, int>[] surfaces, 2);
                HashSet<int> holedSurfaceIds = new HashSet<int>(surfaces.Where(surface => CountLoops(surface) > 1)
                                                                        .Select(surface => surface.Item2));
                if (holedSurfaceIds.Count == 0) return false;
                int[] counts = CountEntities();
                Dictionary<int, double> areas = GetAreas();
                //
                bool solid = counts[3] > 0;
                Gmsh.Model.OCC.HealShapes(out _, new Tuple<int, int>[0], HealingTolerance, false, false, true, solid,
                                          solid);
                Gmsh.Model.OCC.Synchronize();
                //
                if (!CountEntities().SequenceEqual(counts)) return false;
                // Sewing a solid numbers its faces anew, so the faces are matched by their areas: every face keeps its
                // area but those of more than one loop, and one of them at least does not
                List<double> healedAreas = GetAreas().Values.ToList();
                bool turned = false;
                foreach (var entry in areas)
                {
                    int match = healedAreas.FindIndex(healedArea => !(Math.Abs(healedArea - entry.Value) >
                                                                      AreaTolerance * Math.Abs(entry.Value)));
                    if (match >= 0) healedAreas.RemoveAt(match);
                    else if (holedSurfaceIds.Contains(entry.Key)) turned = true;
                    else return false;
                }
                if (!turned) return false;
                Gmsh.Write(brepFileName);
                return true;
            }
            finally
            {
                Gmsh.FinalizeAll();
            }
        }
        /// <summary>
        /// The number of boundary loops of a surface: its boundary curves joined where they share a point.
        /// </summary>
        private static int CountLoops(Tuple<int, int> surface)
        {
            Gmsh.Model.GetBoundary(new Tuple<int, int>[] { surface }, out Tuple<int, int>[] curves, false, false, false);
            int[] curveIds = curves.Select(curve => Math.Abs(curve.Item2)).Distinct().ToArray();
            Dictionary<int, int> parent = new Dictionary<int, int>();
            foreach (int curveId in curveIds)
            {
                parent[-curveId] = -curveId;
                Gmsh.Model.GetBoundary(new Tuple<int, int>[] { new Tuple<int, int>(1, curveId) },
                                       out Tuple<int, int>[] points, false, false, false);
                foreach (var point in points)
                {
                    if (!parent.ContainsKey(point.Item2)) parent[point.Item2] = point.Item2;
                    Unite(parent, -curveId, point.Item2);
                }
            }
            return curveIds.Select(curveId => Find(parent, -curveId)).Distinct().Count();
        }
        private static int Find(Dictionary<int, int> parent, int id)
        {
            while (parent[id] != id) id = parent[id] = parent[parent[id]];
            return id;
        }
        private static void Unite(Dictionary<int, int> parent, int id1, int id2)
        {
            int root1 = Find(parent, id1);
            int root2 = Find(parent, id2);
            if (root1 != root2) parent[root1] = root2;
        }
        private static int[] CountEntities()
        {
            int[] counts = new int[4];
            for (int dim = 0; dim < 4; dim++)
            {
                Gmsh.Model.GetEntities(out Tuple<int, int>[] dimTags, dim);
                counts[dim] = dimTags.Length;
            }
            return counts;
        }
        private static Dictionary<int, double> GetAreas()
        {
            Gmsh.Model.GetEntities(out Tuple<int, int>[] surfaces, 2);
            Dictionary<int, double> areas = new Dictionary<int, double>();
            foreach (var surface in surfaces)
            {
                Gmsh.Model.OCC.GetMass(2, surface.Item2, out double area);
                areas[surface.Item2] = area;
            }
            return areas;
        }
    }
}
