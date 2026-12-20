// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

namespace CadKernel
{
    // The minimum distance between two entities: PointA lies on the first, PointB on the second. InnerSolution: one
    // lies inside a solid the other is, at distance 0
    public class CadDistance
    {
        // Variables                                                                                                                
        private readonly double _distance;
        private readonly double[] _pointA;
        private readonly double[] _pointB;
        private readonly int _numOfSolutions;
        private readonly bool _innerSolution;


        // Properties                                                                                                               
        public double Distance { get { return _distance; } }
        public double[] PointA { get { return (double[])_pointA.Clone(); } }
        public double[] PointB { get { return (double[])_pointB.Clone(); } }
        public int NumOfSolutions { get { return _numOfSolutions; } }
        public bool InnerSolution { get { return _innerSolution; } }


        // Constructor                                                                                                              
        internal unsafe CadDistance(CadNativeMethods.cadn_distance distance)
        {
            _distance = distance.distance;
            _pointA = new double[] { distance.point_a[0], distance.point_a[1], distance.point_a[2] };
            _pointB = new double[] { distance.point_b[0], distance.point_b[1], distance.point_b[2] };
            _numOfSolutions = distance.num_of_solutions;
            _innerSolution = distance.inner_solution != 0;
        }
    }
}
