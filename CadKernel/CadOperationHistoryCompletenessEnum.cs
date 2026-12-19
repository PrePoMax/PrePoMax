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
    // How completely a history table was traced
    public enum CadOperationHistoryCompletenessEnum
    {
        None = 0,       // the table is empty
        Partial = 1,    // an entity without samples is unknown, or the operation moves faces off their origin (offset)
        Complete = 2
    }
}
