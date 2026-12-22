// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

namespace CaeGlobals
{
    // A view of an object that keeps the equations of its numeric properties
    public interface IPropertyEquationsView
    {
        IContainsPropertyEquations GetPropertyEquationsOwner();
    }
}
