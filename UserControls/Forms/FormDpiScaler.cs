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
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace UserControls
{
    public static class FormDpiScaler
    {
        // Variables                                                                                                                
        private static readonly ConditionalWeakTable<PropertyGrid, object> _propertyGridMargins =
            new ConditionalWeakTable<PropertyGrid, object>();


        // Methods                                                                                                                  
        public static void Attach(Form form)
        {
            form.DpiChanged += Form_DpiChanged;
            form.Load += Form_Load;
            SetPropertyGridMargins(form);
        }
        private static void Form_Load(object sender, EventArgs e)
        {
            SetPropertyGridMargins((Form)sender);
        }
        // A property grid in a form can come to the change with bounds that are already changed, so the distances it keeps
        // to its parent are taken while the form is at rest
        private static void SetPropertyGridMargins(Form form)
        {
            List<Control> controls = new List<Control>();
            AddControls(form, controls);
            foreach (Control control in controls)
            {
                if (control is PropertyGrid propertyGrid && control.Dock == DockStyle.None && control.Parent != null)
                {
                    Size size = control.Parent.ClientSize;
                    Padding margins = new Padding(control.Left, control.Top, size.Width - control.Right,
                                                  size.Height - control.Bottom);
                    _propertyGridMargins.Remove(propertyGrid);
                    _propertyGridMargins.Add(propertyGrid, margins);
                }
            }
        }
        private static Rectangle GetPropertyGridBounds(PropertyGrid propertyGrid, Padding margins)
        {
            Size size = propertyGrid.Parent.ClientSize;
            return new Rectangle(margins.Left, margins.Top, size.Width - margins.Left - margins.Right,
                                 size.Height - margins.Top - margins.Bottom);
        }
        // The scaling of the framework applies the anchors of the controls twice, so the form is scaled here: the fonts by
        // the ratio of the DPI and, with the layout suspended, the bounds by the ratio of the measured fonts
        private static void Form_DpiChanged(object sender, DpiChangedEventArgs e)
        {
            Form form = (Form)sender;
            e.Cancel = true;
            if (e.DeviceDpiNew == e.DeviceDpiOld) return;
            //
            float fontFactor = (float)e.DeviceDpiNew / e.DeviceDpiOld;
            bool scaleBounds = form.AutoScaleMode == AutoScaleMode.Font;
            SizeF oldDimensions = form.CurrentAutoScaleDimensions;
            Size oldSize = form.Size;
            Size oldMinimumSize = form.MinimumSize;
            Size oldMaximumSize = form.MaximumSize;
            //
            List<Control> controls = new List<Control>();
            AddControls(form, controls);
            Dictionary<ContainerControl, AutoScaleMode> modes = new Dictionary<ContainerControl, AutoScaleMode>();
            List<PropertyGrid> propertyGrids = new List<PropertyGrid>();
            foreach (Control control in controls)
            {
                if (control is ContainerControl container) modes.Add(container, container.AutoScaleMode);
                if (control is PropertyGrid propertyGrid && _propertyGridMargins.TryGetValue(propertyGrid, out _))
                    propertyGrids.Add(propertyGrid);
            }
            //
            for (int i = controls.Count - 1; i >= 0; i--) controls[i].SuspendLayout();
            try
            {
                foreach (var entry in modes) entry.Key.AutoScaleMode = entry.Key == form ? AutoScaleMode.None : AutoScaleMode.Inherit;
                //
                // The framework scales the font of a control that has its own when the control is told of the change
                form.Font = new Font(form.Font.FontFamily, form.Font.SizeInPoints * fontFactor, form.Font.Style);
                //
                if (scaleBounds)
                {
                    form.AutoScaleMode = AutoScaleMode.Font;
                    SizeF newDimensions = form.CurrentAutoScaleDimensions;
                    form.AutoScaleMode = AutoScaleMode.None;
                    form.MinimumSize = Size.Empty;
                    form.MaximumSize = Size.Empty;
                    SizeF factor = new SizeF(newDimensions.Width / oldDimensions.Width, newDimensions.Height / oldDimensions.Height);
                    form.Scale(factor);
                    // A container in the form is not scaled the same way in every form
                    foreach (PropertyGrid propertyGrid in propertyGrids)
                    {
                        _propertyGridMargins.TryGetValue(propertyGrid, out object value);
                        Padding margins = (Padding)value;
                        margins = new Padding((int)Math.Round(margins.Left * factor.Width),
                                              (int)Math.Round(margins.Top * factor.Height),
                                              (int)Math.Round(margins.Right * factor.Width),
                                              (int)Math.Round(margins.Bottom * factor.Height));
                        _propertyGridMargins.Remove(propertyGrid);
                        _propertyGridMargins.Add(propertyGrid, margins);
                        propertyGrid.Bounds = GetPropertyGridBounds(propertyGrid, margins);
                    }
                }
                //
                foreach (var entry in modes)
                {
                    entry.Key.AutoScaleMode = entry.Value;
                    if (entry.Value == AutoScaleMode.Font) entry.Key.AutoScaleDimensions = entry.Key.CurrentAutoScaleDimensions;
                }
            }
            finally
            {
                // The distances an anchored control keeps to its parent are of the old scale
                foreach (Control control in controls)
                {
                    if (control != form && control.Dock == DockStyle.None &&
                        control.Anchor != (AnchorStyles.Top | AnchorStyles.Left))
                    {
                        AnchorStyles anchor = control.Anchor;
                        control.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                        control.Anchor = anchor;
                    }
                }
                foreach (Control control in controls) control.ResumeLayout(false);
            }
            if (scaleBounds)
            {
                form.MinimumSize = ScaleSize(oldMinimumSize, oldSize, form.Size);
                form.MaximumSize = ScaleSize(oldMaximumSize, oldSize, form.Size);
            }
            form.Location = e.SuggestedRectangle.Location;
            for (int i = controls.Count - 1; i >= 0; i--) controls[i].PerformLayout();
            // A property grid scales its parts once more when it is told of the change, and lays them out on a resize
            if (form.IsHandleCreated && scaleBounds) form.BeginInvoke(new Action(() => LayoutPropertyGrids(form, propertyGrids)));
        }
        private static void LayoutPropertyGrids(Form form, List<PropertyGrid> propertyGrids)
        {
            if (form.IsDisposed) return;
            //
            foreach (PropertyGrid propertyGrid in propertyGrids)
            {
                if (propertyGrid.Parent == null || !_propertyGridMargins.TryGetValue(propertyGrid, out object value)) continue;
                //
                Rectangle bounds = GetPropertyGridBounds(propertyGrid, (Padding)value);
                AnchorStyles anchor = propertyGrid.Anchor;
                propertyGrid.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                propertyGrid.Bounds = new Rectangle(bounds.X, bounds.Y, bounds.Width + 1, bounds.Height + 1);
                propertyGrid.Bounds = bounds;
                propertyGrid.Anchor = anchor;
            }
        }
        private static Size ScaleSize(Size size, Size oldFormSize, Size newFormSize)
        {
            return new Size((int)Math.Round((double)size.Width * newFormSize.Width / oldFormSize.Width),
                            (int)Math.Round((double)size.Height * newFormSize.Height / oldFormSize.Height));
        }
        private static void AddControls(Control control, List<Control> controls)
        {
            controls.Add(control);
            foreach (Control child in control.Controls) AddControls(child, controls);
        }
    }
}
