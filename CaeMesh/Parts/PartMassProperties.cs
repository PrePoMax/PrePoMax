// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using CaeGlobals;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace CaeMesh
{
    [PmxType(2142)]
    public struct PartMassProperties
    {
        [PmxKey(0)] public double Volume;
        [PmxKey(1)] public double Area;
        [PmxKey(2)] public double[] CenterOfMass;
        [PmxKey(3)] public double[][] InertiaMatrixCG;
        [PmxKey(4)] public double[][] InertiaMatrixOrigin;


        public PartMassProperties(bool initialize)
        {
            Volume = 0;
            Area = 0;
            if (initialize)
            {
                CenterOfMass = new double[3];
                InertiaMatrixCG = new double[3][];
                InertiaMatrixOrigin = new double[3][];
                for (int i = 0; i < 3; i++)
                {
                    InertiaMatrixCG[i] = new double[3];
                    InertiaMatrixOrigin[i] = new double[3];
                }
            }
            else
            {
                CenterOfMass = null;
                InertiaMatrixCG = null;
                InertiaMatrixOrigin = null;
            }
        }
        /// <summary>
        /// The properties of several bodies taken together, each of them with a volume and a center of mass. The volumes
        /// and the areas add up, the center of mass is the mean weighted by volume, and each inertia tensor is moved to
        /// the origin by the parallel axis theorem, added up and moved back to the common center of mass. A body without
        /// an inertia tensor leaves the whole without one, and bodies of no volume together leave it unmeasured.
        /// </summary>
        public static PartMassProperties Combine(IList<PartMassProperties> bodies)
        {
            double volume = 0;
            double area = 0;
            double[] firstMoment = new double[3];
            double[,] inertiaAtOrigin = new double[3, 3];
            bool hasInertia = true;
            foreach (PartMassProperties body in bodies)
            {
                double[] center = body.CenterOfMass;
                volume += body.Volume;
                area += body.Area;
                for (int i = 0; i < 3; i++) firstMoment[i] += body.Volume * center[i];
                if (body.InertiaMatrixCG == null)
                {
                    hasInertia = false;
                    continue;
                }
                //
                double radiusSquared = center[0] * center[0] + center[1] * center[1] + center[2] * center[2];
                for (int row = 0; row < 3; row++)
                {
                    for (int column = 0; column < 3; column++)
                    {
                        double shift = body.Volume * ((row == column ? radiusSquared : 0) - center[row] * center[column]);
                        inertiaAtOrigin[row, column] += body.InertiaMatrixCG[row][column] + shift;
                    }
                }
            }
            if (volume <= 0) return new PartMassProperties(false);
            //
            PartMassProperties properties = new PartMassProperties(true);
            properties.Volume = volume;
            properties.Area = area;
            for (int i = 0; i < 3; i++) properties.CenterOfMass[i] = firstMoment[i] / volume;
            if (!hasInertia)
            {
                properties.InertiaMatrixCG = null;
                properties.InertiaMatrixOrigin = null;
                return properties;
            }
            //
            double[] centerOfMass = properties.CenterOfMass;
            double centerRadiusSquared = centerOfMass[0] * centerOfMass[0] + centerOfMass[1] * centerOfMass[1] +
                                         centerOfMass[2] * centerOfMass[2];
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    properties.InertiaMatrixOrigin[row][column] = inertiaAtOrigin[row, column];
                    double shift = volume * ((row == column ? centerRadiusSquared : 0) -
                                             centerOfMass[row] * centerOfMass[column]);
                    properties.InertiaMatrixCG[row][column] = inertiaAtOrigin[row, column] - shift;
                }
            }
            return properties;
        }
        //public PartMassProperties(PartMassProperties massProperties)
        //{
        //    PartMassProperties copy = new PartMassProperties(true);
        //    copy.Volume = massProperties.Volume;
        //    copy.Area = massProperties.Area;
        //    if (massProperties.CenterOfMass != null) copy.CenterOfMass = new Vec3D(massProperties.CenterOfMass);
        //    if (massProperties.InertiaMatrixCG != null)
        //    {
        //        copy.InertiaMatrixCG[0] = massProperties.InertiaMatrixCG[0].ToArray();
        //        copy.InertiaMatrixCG[1] = massProperties.InertiaMatrixCG[1].ToArray();
        //        copy.InertiaMatrixCG[2] = massProperties.InertiaMatrixCG[2].ToArray();
        //    }
        //    if (massProperties.InertiaMatrixOrigin != null)
        //    {
        //        copy.InertiaMatrixOrigin[0] = massProperties.InertiaMatrixOrigin[0].ToArray();
        //        copy.InertiaMatrixOrigin[1] = massProperties.InertiaMatrixOrigin[1].ToArray();
        //        copy.InertiaMatrixOrigin[2] = massProperties.InertiaMatrixOrigin[2].ToArray();
        //    }
        //    return copy;
        //}
    }
}
