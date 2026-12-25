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
    /// The numbers of elements of a mesh around a hole in a region with four sides (QuadHoleFrame): of the parts of the hole that
    /// face the four sides, of the first side before and after its part, and of the rows between the hole and its frame and
    /// between the frame and the first (Above) and the third side (Below).
    /// </summary>
    internal readonly struct QuadHoleFrameLayout
    {
        // Properties                                                                                                   
        public int First { get; }
        public int Second { get; }
        public int Third { get; }
        public int Fourth { get; }
        public int Start { get; }
        public int End { get; }
        public int Above { get; }
        public int Below { get; }
        public int Rows { get; }
        public int NumOfSecondSide { get { return Above + Second + Below; } }
        public int NumOfFourthSide { get { return Above + Fourth + Below; } }


        // Constructors                                                                                                 
        public QuadHoleFrameLayout(int first, int second, int third, int fourth, int start, int end, int above, int below, int rows)
        {
            First = first;
            Second = second;
            Third = third;
            Fourth = fourth;
            Start = start;
            End = end;
            Above = above;
            Below = below;
            Rows = rows;
        }


        // Methods                                                                                                      
        public QuadHoleFrameLayout WithRows(int above, int below, int rows)
        {
            return new QuadHoleFrameLayout(First, Second, Third, Fourth, Start, End, above, below, rows);
        }
    }
}
