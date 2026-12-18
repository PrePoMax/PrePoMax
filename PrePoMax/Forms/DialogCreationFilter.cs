// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Windows.Forms;

namespace PrePoMax
{
    // Calls back before the first input message of the user is dispatched, so that what the input reaches exists by then
    public class DialogCreationFilter : IMessageFilter
    {
        // Variables                                                                                                                
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_XBUTTONDOWN = 0x020B;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int WM_NCRBUTTONDOWN = 0x00A4;
        private readonly Action _beforeInput;


        // Constructor                                                                                                              
        public DialogCreationFilter(Action beforeInput)
        {
            _beforeInput = beforeInput;
        }


        // Methods                                                                                                                  
        public bool PreFilterMessage(ref Message m)
        {
            int msg = m.Msg;
            if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN || msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN ||
                msg == WM_MBUTTONDOWN || msg == WM_XBUTTONDOWN || msg == WM_NCLBUTTONDOWN ||
                msg == WM_NCRBUTTONDOWN)
                _beforeInput();
            return false;
        }
    }
}
