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
        private static readonly ConditionalWeakTable<Form, object> _attachedForms = new ConditionalWeakTable<Form, object>();
        private static readonly ConditionalWeakTable<Control, object> _containerBounds =
            new ConditionalWeakTable<Control, object>();
        private static readonly ConditionalWeakTable<ButtonBase, Tuple<Image, Image>> _buttonImages =
            new ConditionalWeakTable<ButtonBase, Tuple<Image, Image>>();


        // Methods                                                                                                                  
        public static void Attach(Form form)
        {
            if (!_attachedForms.TryGetValue(form, out _))
            {
                _attachedForms.Add(form, null);
                form.DpiChanged += Form_DpiChanged;
                form.Load += Form_Load;
            }
            SetContainerBounds(form);
        }
        private static void Form_Load(object sender, EventArgs e)
        {
            SetContainerBounds((Form)sender);
            ScaleButtonImages((Form)sender);
        }
        public static void ScaleButtonImages(Control control)
        {
            float factor = control.DeviceDpi / 96F;
            List<Control> controls = new List<Control>();
            AddControls(control, controls);
            //
            foreach (Control child in controls)
            {
                if (child is ButtonBase button && button.Image != null)
                {
                    Image image = button.Image;
                    if (_buttonImages.TryGetValue(button, out Tuple<Image, Image> images))
                    {
                        if (image == images.Item2) image = images.Item1;
                    }
                    else if (factor == 1 && !SvgIcons.HasDrawing(image)) continue;
                    //
                    SetButtonImage(button, image, factor);
                }
            }
        }
        public static void SetButtonImage(ButtonBase button, Image image)
        {
            float factor = button.DeviceDpi / 96F;
            bool unchanged = factor == 1 && !_buttonImages.TryGetValue(button, out _) && !SvgIcons.HasDrawing(image);
            if (unchanged) button.Image = image;
            else SetButtonImage(button, image, factor);
        }
        private static void SetButtonImage(ButtonBase button, Image image, float factor)
        {
            Image scaledImage = image;
            int width = image == null ? 0 : (int)Math.Round(image.Width * factor);
            int height = image == null ? 0 : (int)Math.Round(image.Height * factor);
            if (SvgIcons.HasDrawing(image)) scaledImage = SvgIcons.GetImage(image, new Size(width, height));
            else if (factor != 1 && image != null)
            {
                Bitmap bitmap = new Bitmap(width, height);
                using (Graphics graphics = Graphics.FromImage(bitmap))
                {
                    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    graphics.DrawImage(image, 0, 0, width, height);
                }
                scaledImage = bitmap;
            }
            _buttonImages.Remove(button);
            _buttonImages.Add(button, new Tuple<Image, Image>(image, scaledImage));
            button.Image = scaledImage;
        }
        // A container in a form, as a property grid, can come to the change with bounds that are already changed, so its
        // size and the distances it keeps to its parent are taken while the form is at rest: the left and top distance
        // and the size in the rectangle, the right and bottom distance in the padding
        private static void SetContainerBounds(Form form)
        {
            foreach (Control control in GetContainers(form))
            {
                Size size = control.Parent.ClientSize;
                Tuple<Rectangle, Padding> bounds = new Tuple<Rectangle, Padding>(
                    control.Bounds, new Padding(0, 0, size.Width - control.Right, size.Height - control.Bottom));
                _containerBounds.Remove(control);
                _containerBounds.Add(control, bounds);
            }
        }
        private static List<Control> GetContainers(Form form)
        {
            List<Control> containers = new List<Control>();
            AddContainers(form, containers);
            return containers;
        }
        private static void AddContainers(Control control, List<Control> containers)
        {
            foreach (Control child in control.Controls)
            {
                if (child is ContainerControl)
                {
                    if (child.Dock == DockStyle.None) containers.Add(child);
                }
                else AddContainers(child, containers);
            }
        }
        private static void ScaleContainerBounds(Control control, SizeF factor)
        {
            if (!_containerBounds.TryGetValue(control, out object value)) return;
            //
            Tuple<Rectangle, Padding> bounds = (Tuple<Rectangle, Padding>)value;
            Rectangle rectangle = new Rectangle((int)Math.Round(bounds.Item1.X * factor.Width),
                                                (int)Math.Round(bounds.Item1.Y * factor.Height),
                                                (int)Math.Round(bounds.Item1.Width * factor.Width),
                                                (int)Math.Round(bounds.Item1.Height * factor.Height));
            Padding padding = new Padding(0, 0, (int)Math.Round(bounds.Item2.Right * factor.Width),
                                          (int)Math.Round(bounds.Item2.Bottom * factor.Height));
            _containerBounds.Remove(control);
            _containerBounds.Add(control, new Tuple<Rectangle, Padding>(rectangle, padding));
        }
        private static bool TryGetContainerBounds(Control control, out Rectangle rectangle)
        {
            rectangle = Rectangle.Empty;
            if (control.Parent == null || !_containerBounds.TryGetValue(control, out object value)) return false;
            //
            Tuple<Rectangle, Padding> bounds = (Tuple<Rectangle, Padding>)value;
            Size size = control.Parent.ClientSize;
            AnchorStyles anchor = control.Anchor;
            bool left = (anchor & AnchorStyles.Left) != 0;
            bool right = (anchor & AnchorStyles.Right) != 0;
            bool top = (anchor & AnchorStyles.Top) != 0;
            bool bottom = (anchor & AnchorStyles.Bottom) != 0;
            //
            rectangle = bounds.Item1;
            if (left && right) rectangle.Width = size.Width - rectangle.X - bounds.Item2.Right;
            else if (right) rectangle.X = size.Width - bounds.Item2.Right - rectangle.Width;
            else if (!left) rectangle.X = control.Left;
            if (top && bottom) rectangle.Height = size.Height - rectangle.Y - bounds.Item2.Bottom;
            else if (bottom) rectangle.Y = size.Height - bounds.Item2.Bottom - rectangle.Height;
            else if (!top) rectangle.Y = control.Top;
            return true;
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
            List<Control> containers = GetContainers(form);
            Dictionary<ContainerControl, AutoScaleMode> modes = new Dictionary<ContainerControl, AutoScaleMode>();
            foreach (Control control in controls)
            {
                if (control is ContainerControl container) modes.Add(container, container.AutoScaleMode);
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
                    if (form is DpiScaledForm)
                        factor.Width = DpiScaledForm.GetWidthFactor(newDimensions.Width, e.DeviceDpiNew) /
                                       DpiScaledForm.GetWidthFactor(oldDimensions.Width, e.DeviceDpiOld);
                    form.Scale(factor);
                    //
                    foreach (Control container in containers)
                    {
                        ScaleContainerBounds(container, factor);
                        if (TryGetContainerBounds(container, out Rectangle bounds)) container.Bounds = bounds;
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
            ScaleButtonImages(form);
            // A container scales its parts once more when it is told of the change, and lays them out on a resize
            if (form.IsHandleCreated && scaleBounds) form.BeginInvoke(new Action(() => LayoutContainers(form, containers)));
        }
        private static void LayoutContainers(Form form, List<Control> containers)
        {
            if (form.IsDisposed) return;
            //
            foreach (Control container in containers)
            {
                if (!TryGetContainerBounds(container, out Rectangle bounds)) continue;
                //
                AnchorStyles anchor = container.Anchor;
                container.Anchor = AnchorStyles.Top | AnchorStyles.Left;
                container.Bounds = new Rectangle(bounds.X, bounds.Y, bounds.Width + 1, bounds.Height + 1);
                container.Bounds = bounds;
                container.Anchor = anchor;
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
