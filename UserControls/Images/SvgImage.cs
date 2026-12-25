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
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace UserControls
{
    // The part of SVG the icons are drawn with: path, rect, circle, ellipse, line, polyline and polygon in groups, with
    // plain colors, opacity and strokes. Anything else is refused, so that a drawing is never shown incomplete
    public sealed class SvgImage
    {
        // Variables                                                                                                                
        private const int _renderScale = 4;
        private readonly RectangleF _viewBox;
        private readonly List<SvgShape> _shapes;


        // Constructors                                                                                                             
        private SvgImage(RectangleF viewBox)
        {
            _viewBox = viewBox;
            _shapes = new List<SvgShape>();
        }


        // Methods                                                                                                                  
        public static SvgImage Parse(string text)
        {
            XElement root = XDocument.Parse(text).Root;
            if (root.Name.LocalName != "svg") throw new FormatException("The SVG image has no svg element.");
            //
            XAttribute viewBox = root.Attribute("viewBox");
            if (viewBox == null) throw new FormatException("The SVG image has no view box.");
            string[] values = viewBox.Value.Split(new char[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries);
            if (values.Length != 4) throw new FormatException("The view box of the SVG image needs four numbers.");
            //
            SvgImage image = new SvgImage(new RectangleF(SvgStyle.ReadNumber(values[0]), SvgStyle.ReadNumber(values[1]),
                                                         SvgStyle.ReadNumber(values[2]), SvgStyle.ReadNumber(values[3])));
            image.AddChildren(root, SvgStyle.Default);
            return image;
        }
        public Bitmap Render(Size size)
        {
            // GDI+ draws every pen up to 1.5 pixels wide as a line of 1 pixel, so the image is drawn larger and averaged
            using (Bitmap bitmap = Draw(new Size(_renderScale * size.Width, _renderScale * size.Height)))
            {
                return Reduce(bitmap, size);
            }
        }
        private Bitmap Draw(Size size)
        {
            Bitmap bitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            using (Graphics graphics = Graphics.FromImage(bitmap))
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                graphics.PixelOffsetMode = PixelOffsetMode.Half;
                graphics.ScaleTransform(size.Width / _viewBox.Width, size.Height / _viewBox.Height);
                graphics.TranslateTransform(-_viewBox.X, -_viewBox.Y);
                //
                foreach (SvgShape shape in _shapes)
                {
                    if (!shape.Fill.IsEmpty)
                    {
                        using (SolidBrush brush = new SolidBrush(shape.Fill)) graphics.FillPath(brush, shape.Path);
                    }
                    if (!shape.Stroke.IsEmpty && shape.StrokeWidth > 0)
                    {
                        using (Pen pen = new Pen(shape.Stroke, shape.StrokeWidth))
                        {
                            pen.LineJoin = shape.LineJoin;
                            pen.StartCap = shape.LineCap;
                            pen.EndCap = shape.LineCap;
                            pen.MiterLimit = 4;
                            graphics.DrawPath(pen, shape.Path);
                        }
                    }
                }
            }
            return bitmap;
        }
        private static Bitmap Reduce(Bitmap bitmap, Size size)
        {
            Bitmap reducedBitmap = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppPArgb);
            BitmapData data = bitmap.LockBits(new Rectangle(Point.Empty, bitmap.Size), ImageLockMode.ReadOnly,
                                              PixelFormat.Format32bppPArgb);
            byte[] pixels = new byte[data.Stride * data.Height];
            Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
            bitmap.UnlockBits(data);
            //
            BitmapData reducedData = reducedBitmap.LockBits(new Rectangle(Point.Empty, size), ImageLockMode.WriteOnly,
                                                            PixelFormat.Format32bppPArgb);
            byte[] reducedPixels = new byte[reducedData.Stride * reducedData.Height];
            int numOfPixels = _renderScale * _renderScale;
            for (int y = 0; y < size.Height; y++)
            {
                for (int x = 0; x < size.Width; x++)
                {
                    for (int channel = 0; channel < 4; channel++)
                    {
                        int sum = 0;
                        for (int i = 0; i < _renderScale; i++)
                        {
                            int position = (_renderScale * y + i) * data.Stride + 4 * _renderScale * x + channel;
                            for (int j = 0; j < _renderScale; j++) sum += pixels[position + 4 * j];
                        }
                        reducedPixels[y * reducedData.Stride + 4 * x + channel] = (byte)((sum + numOfPixels / 2) / numOfPixels);
                    }
                }
            }
            Marshal.Copy(reducedPixels, 0, reducedData.Scan0, reducedPixels.Length);
            reducedBitmap.UnlockBits(reducedData);
            return reducedBitmap;
        }
        private void AddChildren(XElement parent, SvgStyle parentStyle)
        {
            foreach (XElement element in parent.Elements())
            {
                string name = element.Name.LocalName;
                if (name == "title" || name == "desc") continue;
                //
                SvgStyle style = parentStyle.With(element);
                if (name == "g") AddChildren(element, style);
                else AddShape(GetPath(element, name, style.FillMode), style);
            }
        }
        private void AddShape(GraphicsPath path, SvgStyle style)
        {
            SvgShape shape = new SvgShape();
            shape.Path = path;
            shape.Fill = style.FillColor;
            shape.Stroke = style.StrokeColor;
            shape.StrokeWidth = style.StrokeWidth;
            shape.LineJoin = style.LineJoin;
            shape.LineCap = style.LineCap;
            _shapes.Add(shape);
        }
        private static GraphicsPath GetPath(XElement element, string name, FillMode fillMode)
        {
            GraphicsPath path;
            switch (name)
            {
                case "path":
                    return SvgPathReader.Read(GetText(element, "d"), fillMode);
                case "rect":
                    float radius = GetNumber(element, "rx", 0);
                    if (radius != GetNumber(element, "ry", radius))
                        throw new NotSupportedException("An SVG rectangle with two corner radii is not supported.");
                    return GetRectangle(GetNumber(element, "x", 0), GetNumber(element, "y", 0), GetNumber(element, "width", 0),
                                        GetNumber(element, "height", 0), radius, fillMode);
                case "circle":
                    float r = GetNumber(element, "r", 0);
                    return GetEllipse(GetNumber(element, "cx", 0), GetNumber(element, "cy", 0), r, r, fillMode);
                case "ellipse":
                    return GetEllipse(GetNumber(element, "cx", 0), GetNumber(element, "cy", 0), GetNumber(element, "rx", 0),
                                      GetNumber(element, "ry", 0), fillMode);
                case "line":
                    path = new GraphicsPath(fillMode);
                    path.AddLine(GetNumber(element, "x1", 0), GetNumber(element, "y1", 0), GetNumber(element, "x2", 0),
                                 GetNumber(element, "y2", 0));
                    return path;
                case "polyline":
                case "polygon":
                    return SvgPathReader.Read("M" + GetText(element, "points") + (name == "polygon" ? "Z" : ""), fillMode);
                default:
                    throw new NotSupportedException("The SVG element " + name + " is not supported.");
            }
        }
        private static GraphicsPath GetRectangle(float x, float y, float width, float height, float radius, FillMode fillMode)
        {
            GraphicsPath path = new GraphicsPath(fillMode);
            radius = Math.Min(radius, Math.Min(width, height) / 2);
            if (radius <= 0) path.AddRectangle(new RectangleF(x, y, width, height));
            else
            {
                float diameter = 2 * radius;
                path.AddArc(x, y, diameter, diameter, 180, 90);
                path.AddArc(x + width - diameter, y, diameter, diameter, 270, 90);
                path.AddArc(x + width - diameter, y + height - diameter, diameter, diameter, 0, 90);
                path.AddArc(x, y + height - diameter, diameter, diameter, 90, 90);
                path.CloseFigure();
            }
            return path;
        }
        private static GraphicsPath GetEllipse(float centerX, float centerY, float radiusX, float radiusY, FillMode fillMode)
        {
            GraphicsPath path = new GraphicsPath(fillMode);
            path.AddEllipse(centerX - radiusX, centerY - radiusY, 2 * radiusX, 2 * radiusY);
            return path;
        }
        private static string GetText(XElement element, string name)
        {
            XAttribute attribute = element.Attribute(name);
            if (attribute == null)
                throw new FormatException("The SVG element " + element.Name.LocalName + " has no attribute " + name + ".");
            return attribute.Value;
        }
        private static float GetNumber(XElement element, string name, float defaultValue)
        {
            XAttribute attribute = element.Attribute(name);
            return attribute == null ? defaultValue : SvgStyle.ReadNumber(attribute.Value.Trim());
        }
    }
}
