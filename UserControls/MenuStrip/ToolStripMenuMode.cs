// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Reflection;
using System.Windows.Forms;

namespace UserControls
{
    // While a menu is active - after Alt, or with a drop down or a context menu open - Windows Forms hands it the keys
    // in a message filter of its own, which runs after the filters the application added. It tells no one publicly
    public static class ToolStripMenuMode
    {
        // Variables
        private static readonly PropertyInfo _inMenuModeProperty = GetInMenuModeProperty();


        // Properties
        public static bool IsActive
        {
            get
            {
                if (_inMenuModeProperty == null) return false;
                return (bool)_inMenuModeProperty.GetValue(null);
            }
        }


        // Methods
        private static PropertyInfo GetInMenuModeProperty()
        {
            Type modalMenuFilterType = typeof(ToolStripManager).GetNestedType("ModalMenuFilter", BindingFlags.NonPublic);
            if (modalMenuFilterType == null) return null;
            //
            PropertyInfo property = modalMenuFilterType.GetProperty("InMenuMode", BindingFlags.Static | BindingFlags.Public |
                                                                                  BindingFlags.NonPublic);
            if (property == null || property.PropertyType != typeof(bool)) return null;
            return property;
        }
    }
}
