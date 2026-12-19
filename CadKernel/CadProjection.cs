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
    // The nearest points of a face or an edge to a batch of points: Closest has 3 values per point, Parameters 2 per
    // point on a face (u v) and 1 on an edge (t), Distances and OnBoundary one; OnBoundary is null for an edge
    public class CadProjection
    {
        // Variables                                                                                                                
        private readonly double[] _closest;
        private readonly double[] _parameters;
        private readonly double[] _distances;
        private readonly bool[] _onBoundary;


        // Properties                                                                                                               
        public int Count { get { return _distances.Length; } }
        public double[] Closest { get { return _closest; } }
        public double[] Parameters { get { return _parameters; } }
        public double[] Distances { get { return _distances; } }
        public bool[] OnBoundary { get { return _onBoundary; } }


        // Constructor                                                                                                              
        internal CadProjection(double[] closest, double[] parameters, double[] distances, bool[] onBoundary)
        {
            _closest = closest;
            _parameters = parameters;
            _distances = distances;
            _onBoundary = onBoundary;
        }


        // Methods                                                                                                                  
        public double[] GetClosest(int index)
        {
            return new double[] { _closest[3 * index], _closest[3 * index + 1], _closest[3 * index + 2] };
        }
    }
}
