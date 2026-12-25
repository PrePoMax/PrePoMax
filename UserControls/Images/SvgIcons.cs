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
using System.Drawing.Imaging;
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
    // an image is recognized by its pixels. The images of the resources of this assembly are recognized by the drawings
    // of the same names, and a drawing is also found by its name alone, as for the images of an image list
    public static class SvgIcons
    {
        // Variables                                                                                                                
        private const string _prefix = "SvgIcon.";
        private const string _extension = ".svg";
        private const int _maxResourceImageSize = 64;
        private static readonly Dictionary<string, SvgImage> _drawingsByName = new Dictionary<string, SvgImage>();
        private static readonly Dictionary<string, SvgImage> _drawings = new Dictionary<string, SvgImage>();
        private static readonly ConditionalWeakTable<Image, string> _pixelKeys = new ConditionalWeakTable<Image, string>();
        private static readonly ConditionalWeakTable<Image, SvgImage> _drawingsOfDrawnImages =
            new ConditionalWeakTable<Image, SvgImage>();
        private static readonly Dictionary<Tuple<SvgImage, Size>, Image> _drawnImages =
            new Dictionary<Tuple<SvgImage, Size>, Image>();


        // Methods                                                                                                                  
        public static void Register(ResourceManager resources, Assembly assembly)
        {
            foreach (string name in assembly.GetManifestResourceNames())
            {
                if (!name.StartsWith(_prefix) || !name.EndsWith(_extension)) continue;
                //
                string resourceName = name.Substring(_prefix.Length, name.Length - _prefix.Length - _extension.Length);
                SvgImage drawing;
                if (!_drawingsByName.TryGetValue(resourceName, out drawing))
                {
                    using (StreamReader reader = new StreamReader(assembly.GetManifestResourceStream(name)))
                    {
                        drawing = SvgImage.Parse(reader.ReadToEnd());
                    }
                    _drawingsByName.Add(resourceName, drawing);
                }
                AddPixelKey(resources.GetObject(resourceName) as Image, drawing);
                AddPixelKey(Properties.Resources.ResourceManager.GetObject(resourceName) as Image, drawing);
            }
        }
        private static void AddPixelKey(Image image, SvgImage drawing)
        {
            string pixelKey = GetPixelKey(image);
            if (pixelKey != null && !_drawings.ContainsKey(pixelKey)) _drawings.Add(pixelKey, drawing);
        }
        public static bool HasDrawing(Image image)
        {
            return GetDrawing(image) != null;
        }
        public static Image GetImage(Image image, Size size)
        {
            if (image == null || size.Width <= 0 || size.Height <= 0) return image;
            //
            SvgImage drawing = GetDrawing(image);
            if (drawing == null) return image;
            else return GetDrawnImage(drawing, size);
        }
        public static Image GetImage(string name, Size size)
        {
            SvgImage drawing;
            if (name == null || size.Width <= 0 || size.Height <= 0 || !_drawingsByName.TryGetValue(name, out drawing))
                return null;
            else return GetDrawnImage(drawing, size);
        }
        // An image list mixes the partly transparent pixels of an added bitmap with gray but keeps the ones of a PNG icon
        public static void AddToImageList(ImageList imageList, string key, Image image)
        {
            using (MemoryStream imageStream = new MemoryStream())
            using (MemoryStream iconStream = new MemoryStream())
            using (BinaryWriter writer = new BinaryWriter(iconStream))
            {
                image.Save(imageStream, ImageFormat.Png);
                // Header
                writer.Write((short)0);
                writer.Write((short)1);
                writer.Write((short)1);
                // Image entry
                writer.Write((byte)image.Width);
                writer.Write((byte)image.Height);
                writer.Write((short)0);
                writer.Write((short)1);
                writer.Write((short)32);
                writer.Write((int)imageStream.Length);
                writer.Write(22);
                // Image
                writer.Write(imageStream.ToArray());
                writer.Flush();
                iconStream.Position = 0;
                imageList.Images.Add(key, new Icon(iconStream, image.Size));
            }
        }
        private static SvgImage GetDrawing(Image image)
        {
            SvgImage drawing;
            if (image == null) return null;
            if (_drawingsOfDrawnImages.TryGetValue(image, out drawing)) return drawing;
            //
            string pixelKey = GetPixelKey(image);
            if (pixelKey != null && _drawings.TryGetValue(pixelKey, out drawing)) return drawing;
            else return null;
        }
        private static Image GetDrawnImage(SvgImage drawing, Size size)
        {
            Tuple<SvgImage, Size> key = new Tuple<SvgImage, Size>(drawing, size);
            Image drawnImage;
            if (!_drawnImages.TryGetValue(key, out drawnImage))
            {
                drawnImage = drawing.Render(size);
                _drawnImages.Add(key, drawnImage);
                _drawingsOfDrawnImages.Add(drawnImage, drawing);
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
        public static void Attach(ToolStripDropDown dropDown)
        {
            dropDown.Opening -= DropDown_Opening;
            dropDown.Opening += DropDown_Opening;
        }
        private static void DropDown_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            Apply((ToolStrip)sender);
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
