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
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;


namespace UserControls
{
    // While an accessibility client listens, the label edit box of a tree view sets two WinEvent hooks whose callback is
    // a delegate of the box. The box can set them again while it is released and then leaves them set, so the delegate
    // is collected and the next WinEvent of the thread ends the process. Each box is held here until it is released and
    // its hooks are removed; a box whose hooks cannot be read is held for good.
    public static class TreeViewLabelEditHooks
    {
        // Variables
        private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        private static readonly FieldInfo _labelEditField = typeof(TreeView).GetField("_labelEdit", InstanceFields);
        private static readonly List<NativeWindow> _labelEditWindows = new List<NativeWindow>();


        // Properties
        public static bool Pending { get { return _labelEditWindows.Count > 0; } }


        // Methods
        public static void Update(TreeView treeView)
        {
            if (_labelEditField != null && _labelEditField.GetValue(treeView) is NativeWindow labelEditWindow &&
                !_labelEditWindows.Contains(labelEditWindow))
                _labelEditWindows.Add(labelEditWindow);
            //
            for (int i = _labelEditWindows.Count - 1; i >= 0; i--)
            {
                if (_labelEditWindows[i].Handle == IntPtr.Zero && RemoveWinEventHooks(_labelEditWindows[i]))
                    _labelEditWindows.RemoveAt(i);
            }
        }
        private static bool RemoveWinEventHooks(NativeWindow labelEditWindow)
        {
            try
            {
                FieldInfo installedField = FindField(labelEditWindow.GetType(), "_winEventHooksInstalled");
                FieldInfo valueChangeHookField = FindField(labelEditWindow.GetType(), "_valueChangeHook");
                FieldInfo textSelectionHookField = FindField(labelEditWindow.GetType(), "_textSelectionChangedHook");
                if (installedField == null || valueChangeHookField == null || textSelectionHookField == null) return false;
                //
                if ((bool)installedField.GetValue(labelEditWindow))
                {
                    UnhookWinEvent(GetHookHandle(valueChangeHookField.GetValue(labelEditWindow)));
                    UnhookWinEvent(GetHookHandle(textSelectionHookField.GetValue(labelEditWindow)));
                    installedField.SetValue(labelEditWindow, false);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }
        private static FieldInfo FindField(Type type, string name)
        {
            for (; type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, InstanceFields | BindingFlags.DeclaredOnly);
                if (field != null) return field;
            }
            return null;
        }
        private static IntPtr GetHookHandle(object hook)
        {
            IntPtr buffer = Marshal.AllocHGlobal(IntPtr.Size);
            try
            {
                Marshal.StructureToPtr(hook, buffer, false);
                return Marshal.ReadIntPtr(buffer);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);
    }
}
