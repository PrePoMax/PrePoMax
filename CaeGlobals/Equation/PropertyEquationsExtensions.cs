// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;

namespace CaeGlobals
{
    public static class PropertyEquationsExtensions
    {
        // Methods                                                                                                                  
        public static void CheckPropertyEquations(this IContainsPropertyEquations item)
        {
            item.PropertyEquations.CheckEquations(item);
        }
        public static bool TryCheckPropertyEquations(this IContainsPropertyEquations item)
        {
            try
            {
                item.CheckPropertyEquations();
                item.PropertyEquations.CheckFailed = false;
            }
            catch
            {
                item.PropertyEquations.CheckFailed = true;
            }
            return !item.PropertyEquations.CheckFailed;
        }
    }
}
