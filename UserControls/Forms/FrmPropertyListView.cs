// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using CaeGlobals;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using static System.Windows.Forms.VisualStyles.VisualStyleElement;

namespace UserControls
{
    public partial class FrmPropertyListView : FrmProperties
    {
        // Variables                                                                                                                
        protected int _preselectIndex;
        //
        protected int _numItems;
        private bool _dpiChanged;
        protected int _maxTopLvHeight;
        protected int _minTopLvHeight;
        protected int _initialFormHeight;
        protected int _initialTopGbHeight;
        protected int _initialTopLvHeight;
        protected int _initialBetweenHeight;
        protected int _initialBottomGbHeight;
        

        // Constructors                                                                                                             
        public FrmPropertyListView()
            : this(2.0)
        {
        }
        /// <summary>
        /// 
        /// </summary>
        /// <param name="labelRatio">Larger value means wider second column. Default = 2.0</param>
        public FrmPropertyListView(double labelRatio)
            : base(labelRatio)
        {
            InitializeComponent();
            //
            _preselectIndex = -1;
            _numItems = -1;
            //
            propertyGrid.SetSelectFirstCategory();
            propertyGrid.FocusOnSelectedObjectChanged = false;
        }


        // Event handlers                                                                                                           
        private void FrmPropertyListView_Resize(object sender, EventArgs e)
        {
            if (_numItems == lvTypes.Items.Count)
            {
                int delta = Height - _initialFormHeight;
                int deltaTop = delta;
                if (_initialTopLvHeight + deltaTop > _maxTopLvHeight) deltaTop = _maxTopLvHeight - _initialTopLvHeight;
                if (_initialTopLvHeight + deltaTop < _minTopLvHeight) deltaTop = _minTopLvHeight - _initialTopLvHeight;
                int deltaBottom = delta - deltaTop;
                //
                gbType.Height = _initialTopGbHeight + deltaTop;
                gbProperties.Top = gbType.Bottom + _initialBetweenHeight;
                gbProperties.Height = _initialBottomGbHeight + deltaBottom;
            }
        }
        private void FrmPropertyListView_VisibleChanged(object sender, EventArgs e)
        {
            if (Visible)
            {
                SetInitialHeights();
                //
                OnListViewTypeSelectedIndexChanged();
            }
        }
        protected override void OnDpiChanged(DpiChangedEventArgs e)
        {
            _numItems = -1;
            _dpiChanged = true;
            //
            base.OnDpiChanged(e);
            //
            if (Visible) SetInitialHeights();
        }
        private void SetInitialHeights()
        {
            // Set max list view height based on number of items
            _maxTopLvHeight = 0;
            foreach (ListViewItem item in lvTypes.Items) _maxTopLvHeight += item.Bounds.Height;
            int rowHeight = _maxTopLvHeight / lvTypes.Items.Count;
            _minTopLvHeight = rowHeight * 3;    // show at least three items
            _maxTopLvHeight += LogicalToDeviceUnits(4);
            _minTopLvHeight += LogicalToDeviceUnits(4);
            // The rows of the list follow the font and the list the form, so the last shown row can lack a few pixels
            int borderHeight = LogicalToDeviceUnits(4);
            int numRows = Math.Min(lvTypes.Items.Count, (lvTypes.Height - borderHeight + rowHeight - 1) / rowHeight);
            int missingHeight = numRows * rowHeight + borderHeight - lvTypes.Height;
            if ((DeviceDpi != 96 || _dpiChanged) && missingHeight > 0 && missingHeight <= LogicalToDeviceUnits(6))
            {
                gbType.Height += missingHeight;
                gbProperties.Top += missingHeight;
                gbProperties.Height -= missingHeight;
            }
            _maxTopLvHeight = Math.Max(_maxTopLvHeight, lvTypes.Height);
            //
            _initialFormHeight = Height;
            _initialTopGbHeight = gbType.Height;
            _initialTopLvHeight = lvTypes.Height;
            _initialBetweenHeight = gbProperties.Top - gbType.Bottom;
            _initialBottomGbHeight = gbProperties.Height;
            //
            _numItems = lvTypes.Items.Count;
        }
        private void lvTypes_SelectedIndexChanged(object sender, EventArgs e)
        {
            OnListViewTypeSelectedIndexChanged();
            //
            if (lvTypes.SelectedItems != null && lvTypes.SelectedItems.Count == 1)
            {
                ListViewItem listViewItem = lvTypes.SelectedItems[0];
                lvTypes.EnsureVisible(listViewItem.Index);
            }
        }
        private void lvTypes_MouseUp(object sender, MouseEventArgs e)
        {
            OnListViewTypeMouseUp();
        }


        // Methods                                                                                                                  
        public override bool PrepareForm(string stepName, string itemToEditName)
        {
            lvTypes.Enabled = true;
            //
            bool result = base.PrepareForm(stepName, itemToEditName);
            //
            PreselectListViewItem(_preselectIndex);
            //
            return result;
        }
        protected virtual void OnListViewTypeSelectedIndexChanged()
        {

        }
        protected virtual void OnListViewTypeMouseUp()
        {
            //propertyGrid.Select();
        }
        public void SetPreselectListViewItem(int index)
        {
            // Used by Advisor
            _preselectIndex = index;
        }
        public void PreselectListViewItem(int index)
        {
            _preselectIndex = index;
            //
            if (_preselectIndex >= 0 && _preselectIndex < lvTypes.Items.Count)
            {
                lvTypes.Items[_preselectIndex].Selected = true;
                lvTypes.Enabled = false;
                _preselectIndex = -1;
                propertyGrid.SetSelectFirstProperty();
                propertyGrid.FocusOnSelectedObjectChanged = true;
            }
            else
            {
                propertyGrid.SetSelectFirstCategory();
                propertyGrid.FocusOnSelectedObjectChanged = false;
            }
        }
    }
}
