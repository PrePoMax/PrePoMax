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
using CaeMesh.Sweep;
using GmshCommon;

namespace CaeMesh
{
    /// <summary>
    /// The shape of the finished solid elements: the worst corner of every hexahedron and wedge, by which these are compared
    /// whatever their proportions, and gmsh's minSICN of the other elements.
    /// </summary>
    internal class GmshSolidQuality
    {
        // Variables                                                                                                    
        private const double MaxMeanLoss = 0.025;
        private const double FairCorner = 0.7;
        private const double MaxFairShare = 0.02;
        private static readonly double[] _weakLimits = new double[] { 0.3, 0.5 };
        private readonly double[] _swept;
        private readonly double[] _others;


        // Constructors                                                                                                 
        private GmshSolidQuality(double[] swept, double[] others)
        {
            _swept = swept;
            _others = others;
        }


        // Methods                                                                                                      
        public static GmshSolidQuality Read()
        {
            Gmsh.Model.Mesh.GetNodes(out IntPtr[] tags, out double[] coor, -1, -1, false, false);
            Dictionary<IntPtr, int> index = new Dictionary<IntPtr, int>();
            for (int i = 0; i < tags.Length; i++) index[tags[i]] = i;
            Gmsh.Model.Mesh.GetElements(out int[] types, out IntPtr[][] elementTags, out IntPtr[][] nodeTags, 3, -1);
            List<double> swept = new List<double>();
            List<double> others = new List<double>();
            SweepQualityBuffers buffers = new SweepQualityBuffers();
            for (int i = 0; i < types.Length; i++)
            {
                int numOfCorners = GetNumOfCorners(types[i]);
                if (numOfCorners == 0)
                {
                    Gmsh.Model.Mesh.GetElementQualities(elementTags[i], out double[] qualities, "minSICN");
                    others.AddRange(qualities);
                    continue;
                }
                int numOfNodes = nodeTags[i].Length / Math.Max(1, elementTags[i].Length);
                for (int k = 0; k < elementTags[i].Length; k++)
                {
                    for (int n = 0; n < numOfCorners; n++) buffers.Nodes[n] = index[nodeTags[i][k * numOfNodes + n]];
                    swept.Add(SweepQuality.ScaledJacobian(coor, buffers, numOfCorners / 2));
                }
            }
            return new GmshSolidQuality(swept.ToArray(), others.ToArray());
        }
        // The linear and the quadratic hexahedra and wedges of gmsh, 0 for any other element
        private static int GetNumOfCorners(int type)
        {
            switch (type)
            {
                case 5: case 12: case 17: return 8;
                case 6: case 13: case 18: return 6;
                default: return 0;
            }
        }
        /// <summary>
        /// Whether the mesh has no more weak hexahedra and wedges than the other one, hardly more of a fair corner, about its
        /// worst and mean corner, and other elements of no worse shape.
        /// </summary>
        public bool IsNoWorseThan(GmshSolidQuality before)
        {
            return KeepsShape(before._swept, _swept) && KeepsShape(before._others, _others) &&
                   _weakLimits.All(limit => CountBelow(_swept, limit) <= CountBelow(before._swept, limit)) &&
                   CountBelow(_swept, FairCorner) <= Math.Max(CountBelow(before._swept, FairCorner),
                                                              MaxFairShare * _swept.Length);
        }
        private static bool KeepsShape(double[] before, double[] after)
        {
            if (before.Length == 0 || after.Length == 0) return after.Length == 0;
            return after.Min() >= GmshBoundaryRows.GetPartialLayoutFloor(before.Min()) &&
                   after.Average() >= before.Average() - MaxMeanLoss;
        }
        private static int CountBelow(double[] qualities, double limit)
        {
            return qualities.Count(quality => quality < limit);
        }
    }
}
