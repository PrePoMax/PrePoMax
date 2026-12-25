// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;

namespace UserControls
{
    public class DpiScaledForm : Form
    {
        // Variables                                                                                                        
        private SizeF _designedAutoScaleDimensions;
        private bool _scaled;


        // Properties                                                                                                       
        public new SizeF AutoScaleDimensions
        {
            get { return base.AutoScaleDimensions; }
            set
            {
                _designedAutoScaleDimensions = value;
                base.AutoScaleDimensions = value;
            }
        }
        public override Font Font
        {
            get { return base.Font; }
            set
            {
                if (_scaled || base.AutoScaleMode != AutoScaleMode.Font || _designedAutoScaleDimensions.Width <= 0 ||
                    LicenseManager.UsageMode == LicenseUsageMode.Designtime) base.Font = value;
                else
                {
                    // The font is set in the mode that does not scale, so the form is scaled once with the set width
                    base.AutoScaleMode = AutoScaleMode.None;
                    base.Font = value;
                    base.AutoScaleMode = AutoScaleMode.Font;
                    SetWidthScale();
                }
            }
        }
        protected float WidthScaleFactor { get { return GetWidthFactor(CurrentAutoScaleDimensions.Width, DeviceDpi); } }


        // Methods                                                                                                          
        // The text is wider by the ratio of the DPI, which is more than the ratio of the font widths
        public static float GetWidthFactor(float fontWidth, int deviceDpi)
        {
            return Math.Max(fontWidth / 7F, deviceDpi / 96F);
        }
        private void SetWidthScale()
        {
            float fontWidth = CurrentAutoScaleDimensions.Width;
            float fontFactor = fontWidth / _designedAutoScaleDimensions.Width;
            float widthFactor = Math.Max(fontFactor, DeviceDpi / 96F);
            if (widthFactor > fontFactor)
                base.AutoScaleDimensions = new SizeF(fontWidth / widthFactor, _designedAutoScaleDimensions.Height);
            else base.AutoScaleDimensions = _designedAutoScaleDimensions;
        }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified)
        {
            _scaled = true;
            base.ScaleControl(factor, specified);
        }
    }
}
