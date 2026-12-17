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
        private const int _wmKeyDown = 0x0100;
        private const int _wmSysKeyDown = 0x0104;
        private const int _wmLeftButtonDown = 0x0201;
        private const int _wmRightButtonDown = 0x0204;
        private const int _wmMiddleButtonDown = 0x0207;
        private const int _wmXButtonDown = 0x020B;
        private const int _wmNonClientLeftButtonDown = 0x00A1;
        private const int _wmNonClientRightButtonDown = 0x00A4;
        private readonly Action _beforeInput;


        // Constructors                                                                                                             
        public DialogCreationFilter(Action beforeInput)
        {
            _beforeInput = beforeInput;
        }


        // Methods                                                                                                                  
        public bool PreFilterMessage(ref Message m)
        {
            int msg = m.Msg;
            if (msg == _wmKeyDown || msg == _wmSysKeyDown || msg == _wmLeftButtonDown || msg == _wmRightButtonDown ||
                msg == _wmMiddleButtonDown || msg == _wmXButtonDown || msg == _wmNonClientLeftButtonDown ||
                msg == _wmNonClientRightButtonDown)
                _beforeInput();
            return false;
        }
    }
}
