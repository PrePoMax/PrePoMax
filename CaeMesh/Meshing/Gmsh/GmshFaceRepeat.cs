// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace CaeMesh
{
    /// <summary>
    /// One way a plane surface repeats itself (GmshFaceSymmetry): a turn about its centre, the origin of its frame, by an angle,
    /// after a mirroring across the first axis of the frame when it is mirrored. The mirror line then lies at half the angle.
    /// </summary>
    internal class GmshFaceRepeat
    {
        // Variables                                                                                                    
        private readonly double _cosine;
        private readonly double _sine;


        // Properties                                                                                                   
        public double Angle { get; }
        public bool IsMirrored { get; }


        // Constructors                                                                                                 
        public GmshFaceRepeat(double angle, bool isMirrored)
        {
            Angle = angle;
            IsMirrored = isMirrored;
            _cosine = Math.Cos(angle);
            _sine = Math.Sin(angle);
        }


        // Methods                                                                                                      
        public double[] Apply(double[] point)
        {
            double y = IsMirrored ? -point[1] : point[1];
            return new[] { _cosine * point[0] - _sine * y, _sine * point[0] + _cosine * y };
        }
        public double[] ApplyInverse(double[] point)
        {
            double y = _cosine * point[1] - _sine * point[0];
            return new[] { _cosine * point[0] + _sine * point[1], IsMirrored ? -y : y };
        }
    }
}
