// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

namespace CaeMesh
{
    /// <summary>
    /// An integer of an interval problem as the solver gets it: its lower bound and the sum of its columns, which fill up in
    /// order. An integer without columns stays at its lower bound.
    /// </summary>
    internal class IntervalVariable
    {
        // Properties                                                                                                               
        public double Lower { get; }
        public double Upper { get; }
        public int[] Columns { get; }


        // Constructor                                                                                                              
        public IntervalVariable(double lower, double upper, int[] columns)
        {
            Lower = lower;
            Upper = upper;
            Columns = columns;
        }
    }
}
