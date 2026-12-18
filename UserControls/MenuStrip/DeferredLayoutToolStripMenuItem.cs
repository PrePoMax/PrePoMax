// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Collections.Generic;
using System.Windows.Forms;
using System.Windows.Forms.Design;

namespace UserControls
{
    // A menu item whose drop down, when it is created between SuspendDropDownLayouts and ResumeDropDownLayouts, is laid
    // out once at the resume instead of at every change of one of its items
    [ToolStripItemDesignerAvailability(ToolStripItemDesignerAvailability.MenuStrip |
                                       ToolStripItemDesignerAvailability.ContextMenuStrip)]
    public class DeferredLayoutToolStripMenuItem : ToolStripMenuItem
    {
        // Variables                                                                                                                
        [ThreadStatic]
        private static List<ToolStripDropDown> _suspendedDropDowns;


        // Constructors                                                                                                             
        public DeferredLayoutToolStripMenuItem()
        {
        }


        // Methods                                                                                                                  
        public static void SuspendDropDownLayouts()
        {
            if (_suspendedDropDowns == null) _suspendedDropDowns = new List<ToolStripDropDown>();
        }
        public static void ResumeDropDownLayouts()
        {
            List<ToolStripDropDown> suspendedDropDowns = _suspendedDropDowns;
            _suspendedDropDowns = null;
            if (suspendedDropDowns == null) return;
            //
            foreach (ToolStripDropDown dropDown in suspendedDropDowns) dropDown.ResumeLayout(true);
        }
        protected override ToolStripDropDown CreateDefaultDropDown()
        {
            ToolStripDropDown dropDown = base.CreateDefaultDropDown();
            if (_suspendedDropDowns != null)
            {
                dropDown.SuspendLayout();
                _suspendedDropDowns.Add(dropDown);
            }
            return dropDown;
        }
    }
}
