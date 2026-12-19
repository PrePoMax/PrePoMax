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
    // The cadn_status values of the C API, and the states of the managed side
    public enum CadStatusEnum
    {
        Ok = 0,
        InvalidArgument = 1,
        InvalidHandle = 2,
        BufferTooSmall = 3,
        NotFound = 4,
        Occt = 5,
        Internal = 6,
        Cancelled = 7,
        File = 8,
        AccessViolation = 9,
        LibraryNotLoaded = 100
    }
}
