// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using PrePoMax.Properties;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Data;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PrePoMax.Forms
{
    public partial class FrmSplash : Form
    {
        private Size _collapsedSize = new Size(600, 280);
        private Size _expandedSize = new Size(600, 420);
        private bool _topMostWhileApplicationIsInForeground;
        private volatile bool _closeRequested;
        //
        // The startup splash stays above the main form, which is shown beneath it on another thread, but it must not
        // stay above an application the user has switched to meanwhile
        public bool TopMostWhileApplicationIsInForeground
        {
            get { return _topMostWhileApplicationIsInForeground; }
            set { _topMostWhileApplicationIsInForeground = value; }
        }
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (_closeRequested) Close();
        }
        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (_topMostWhileApplicationIsInForeground) TopMost = true;
        }
        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            // The foreground window is known only after the activation change is completed
            if (_topMostWhileApplicationIsInForeground && IsHandleCreated) BeginInvoke((MethodInvoker)LeaveTopMost);
        }
        private void LeaveTopMost()
        {
            if (IsDisposed || !IsHandleCreated) return;
            //
            IntPtr foregroundWindow = ForegroundWindowTools.GetForegroundWindowOfAnotherApplication();
            if (foregroundWindow == IntPtr.Zero) return;
            // Leaving the top most band places the window above all other windows, so it is moved behind the active one
            TopMost = false;
            ForegroundWindowTools.PlaceBehind(Handle, foregroundWindow);
        }
        // The splash is shown on a thread of its own, so it may be asked to close before its window exists
        public void CloseThreadSafe()
        {
            _closeRequested = true;
            try
            {
                if (IsHandleCreated) BeginInvoke((MethodInvoker)Close);
            }
            catch (InvalidOperationException)
            {
                // Already closed
            }
        }
        public FrmSplash()
        {
            InitializeComponent();
            //
            ShowHelp = false;
            labProgramName.Text = Globals.ProgramName;
            // Select the image
            Random rand = new Random(DateTime.Now.Millisecond);
            int splashId = rand.Next(2) + 1;
            //
            if (splashId == 1) BackgroundImage = Resources.Splash_01;
            else if (splashId == 2) BackgroundImage = Resources.Splash_02;
            //
            ScaleImages();
        }
        private SizeF GetScaleFactor()
        {
            return new SizeF(CurrentAutoScaleDimensions.Width / 6F, CurrentAutoScaleDimensions.Height / 13F);
        }
        private void ScaleImages()
        {
            SizeF factor = GetScaleFactor();
            if (factor.Width == 1 && factor.Height == 1) return;
            //
            Image image = BackgroundImage;
            Bitmap scaledImage = new Bitmap((int)Math.Round(image.Width * factor.Width),
                                            (int)Math.Round(image.Height * factor.Height));
            using (Graphics graphics = Graphics.FromImage(scaledImage))
            {
                graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                using (System.Drawing.Imaging.ImageAttributes attributes = new System.Drawing.Imaging.ImageAttributes())
                {
                    attributes.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY);
                    graphics.DrawImage(image, new Rectangle(0, 0, scaledImage.Width, scaledImage.Height), 0, 0, image.Width,
                                       image.Height, GraphicsUnit.Pixel, attributes);
                }
            }
            BackgroundImage = scaledImage;
            panel1.BackgroundImageLayout = ImageLayout.Stretch;
            // The text of a larger font is not wider by the same ratio
            lHelp.Width += lHelp.Width / 8;
        }
        public bool ShowHelp
        {
            set
            {
                llHomePage.Visible = value;
                llClose.Visible = value;
                //progressBar.Visible = !value;
                if (value) progressBar.Style = ProgressBarStyle.Continuous;
                else progressBar.Style = ProgressBarStyle.Marquee;
                //
                Size size;
                if (value) size = _expandedSize;
                else size = _collapsedSize;
                //
                SizeF factor = GetScaleFactor();
                size = new Size((int)Math.Round(size.Width * factor.Width), (int)Math.Round(size.Height * factor.Height));
                this.MinimumSize = Size.Empty;
                this.MaximumSize = Size.Empty;
                this.Size = size;
                this.MinimumSize = size;
                this.MaximumSize = size;
            }
        }
        public void Close(int milliseconds)
        {
            System.Threading.Thread.Sleep(milliseconds);
            this.Close();
        }
        private void llClose_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            this.Close();
        }
        private void llHomePage_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            System.Diagnostics.Process.Start(Globals.HomePage);
        }

        private void llKimm_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            System.Diagnostics.Process.Start("https://www.kimm.re.kr/eng");
        }

        private void llSmartDo_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            System.Diagnostics.Process.Start("https://www.smartdo.co/");
        }

        private void llCapgemini_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
        {
            System.Diagnostics.Process.Start("https://www.capgemini.com/");
        }
    }
}

