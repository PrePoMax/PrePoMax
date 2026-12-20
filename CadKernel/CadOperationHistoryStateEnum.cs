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
    // cadn_history_state: what an entity of an input became in an output
    public enum CadOperationHistoryStateEnum
    {
        Kept = 0,       // one new id, the same entity
        Modified = 1,   // new ids, possibly several
        Deleted = 2,    // no new id: not in this output
        Unknown = 3     // the operation does not trace it
    }
}
