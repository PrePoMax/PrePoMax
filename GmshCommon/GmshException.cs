// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace GmshCommon
{
    // A call into Gmsh that reported an error, with the text of the last Gmsh error
    public class GmshException : Exception
    {
        // Constructors                                                                                                             
        public GmshException(string message)
            : base(message)
        {
        }
    }
}
