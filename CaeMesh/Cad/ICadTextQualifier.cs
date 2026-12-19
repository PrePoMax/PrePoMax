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
    // Has a worker process read the texts of .brep files with the reader of the geometry kernel, each under a time
    // limit, before the host reads them in process: a text is qualified when the worker read exactly its bytes and
    // succeeded. All texts of one call are read in one run of the worker
    public interface ICadTextQualifier
    {
        // Methods                                                                                                                  
        // One answer per text, in order: null when the text is qualified, else why it is not
        string[] Qualify(string[] brepTexts);
    }
}
