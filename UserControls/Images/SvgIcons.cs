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
using System.IO;
using System.Reflection;
using System.Resources;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace UserControls
{
    // An image of the resources that has an SVG drawing embedded under the name SvgIcon.<resource name>.svg is drawn from
    // it at the size it is shown in, so it stays sharp at every scale. The resources give a new image on every read, so
    // an image is recognized by its pixels
    public static class SvgIcons
    {
        // Variables                                                                                                                
        private const string _prefix = "SvgIcon.";
        private const string _extension = ".svg";
        private const int _maxResourceImageSize = 64;
        private static readonly Dictionary<string, SvgImage> _drawings = new Dictionary<string, SvgImage>();
        private static readonly ConditionalWeakTable<Image, string> _pixelKeys = new ConditionalWeakTable<Image, string>();
        private static readonly Dictionary<Tuple<string, Size>, Image> _drawnImages = new Dictionary<Tuple<string, Size>, Image>();


        // Methods                                                                                                                  
        public static void Register(ResourceManager resources, Assembly assembly)
        {
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (!name.StartsWith(_prefix) || !name.EndsWith(_extension)) continue;
                //
                string resourceName = name.Substring(_prefix.Length, name.Length - _prefix.Length - _extension.Length);
                string pixelKey = GetPixelKey(resources.GetObject(resourceName) as Image);
                if (pixelKey == null || _drawings.ContainsKey(pixelKey)) continue;
                //
                using (StreamReader reader = new StreamReader(assembly.GetManifestResourceStream(name)))
                {
                    _drawings.Add(pixelKey, SvgImage.Parse(reader.ReadToEnd()));
                }
            }
        }
        public static Image GetImage(Image image, Size size)
        {
            if (image == null || size.Width <= 0 || size.Height <= 0) return image;
            //
            string pixelKey = GetPixelKey(image);
            SvgImage drawing;
            if (pixelKey == null || !_drawings.TryGetValue(pixelKey, out drawing)) return image;
            //
            Tuple<string, Size> key = new Tuple<string, Size>(pixelKey, size);
            Image drawnImage;
            if (!_drawnImages.TryGetValue(key, out drawnImage))
            {
                drawnImage = drawing.Render(size);
                _drawnImages.Add(key, drawnImage);
                _pixelKeys.Add(drawnImage, pixelKey);
            }
            return drawnImage;
        }
        private static string GetPixelKey(Image image)
        {
            string pixelKey;
            if (image == null) return null;
            if (_pixelKeys.TryGetValue(image, out pixelKey)) return pixelKey;
            //
            Bitmap bitmap = image as Bitmap;
            if (bitmap != null && bitmap.Width <= _maxResourceImageSize && bitmap.Height <= _maxResourceImageSize)
            {
                byte[] pixels = new byte[4 * bitmap.Width * bitmap.Height + 2];
                pixels[0] = (byte)bitmap.Width;
                pixels[1] = (byte)bitmap.Height;
                int position = 2;
                for (int y = 0; y < bitmap.Height; y++)
                {
                    for (int x = 0; x < bitmap.Width; x++)
                    {
                        Color color = bitmap.GetPixel(x, y);
                        pixels[position++] = color.A;
                        pixels[position++] = color.R;
                        pixels[position++] = color.G;
                        pixels[position++] = color.B;
                    }
                }
                pixelKey = Convert.ToHexString(SHA256.HashData(pixels));
            }
            _pixelKeys.Add(image, pixelKey);
            return pixelKey;
        }
        public static void Apply(ToolStrip toolStrip)
        {
            Apply(toolStrip.Items, toolStrip.ImageScalingSize);
        }
        private static void Apply(ToolStripItemCollection items, Size size)
        {
            foreach (ToolStripItem item in items)
            {
                Image image = GetImage(item.Image, size);
                if (image != item.Image) item.Image = image;
                //
                if (item is ToolStripDropDownItem dropDownItem && dropDownItem.HasDropDownItems)
                    Apply(dropDownItem.DropDownItems, dropDownItem.DropDown.ImageScalingSize);
            }
        }
    }
}
