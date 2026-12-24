// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Xml.Linq;

namespace UserControls
{
    internal struct SvgStyle
    {
        // Variables                                                                                                                
        public Color Fill;
        public Color Stroke;
        public float StrokeWidth;
        public float Opacity;
        public float FillOpacity;
        public float StrokeOpacity;
        public LineJoin LineJoin;
        public LineCap LineCap;
        public FillMode FillMode;


        // Properties                                                                                                               
        public static SvgStyle Default
        {
            get
            {
                SvgStyle style = new SvgStyle();
                style.Fill = Color.Black;
                style.Stroke = Color.Empty;
                style.StrokeWidth = 1;
                style.Opacity = 1;
                style.FillOpacity = 1;
                style.StrokeOpacity = 1;
                style.LineJoin = LineJoin.Miter;
                style.LineCap = LineCap.Flat;
                style.FillMode = FillMode.Winding;
                return style;
            }
        }
        public Color FillColor { get { return WithOpacity(Fill, Opacity * FillOpacity); } }
        public Color StrokeColor { get { return WithOpacity(Stroke, Opacity * StrokeOpacity); } }


        // Methods                                                                                                                  
        public SvgStyle With(XElement element)
        {
            SvgStyle style = this;
            foreach (XAttribute attribute in element.Attributes())
            {
                string value = attribute.Value.Trim();
                switch (attribute.Name.LocalName)
                {
                    case "fill": style.Fill = ReadColor(value); break;
                    case "stroke": style.Stroke = ReadColor(value); break;
                    case "stroke-width": style.StrokeWidth = ReadNumber(value); break;
                    case "opacity": style.Opacity *= ReadNumber(value); break;
                    case "fill-opacity": style.FillOpacity = ReadNumber(value); break;
                    case "stroke-opacity": style.StrokeOpacity = ReadNumber(value); break;
                    case "stroke-linejoin": style.LineJoin = ReadLineJoin(value); break;
                    case "stroke-linecap": style.LineCap = ReadLineCap(value); break;
                    case "fill-rule": style.FillMode = ReadFillMode(value); break;
                    case "style":
                    case "transform":
                    case "class":
                        throw new NotSupportedException("The SVG attribute " + attribute.Name.LocalName + " is not supported.");
                }
            }
            return style;
        }
        public static float ReadNumber(string value)
        {
            return float.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        private static Color WithOpacity(Color color, float opacity)
        {
            if (color.IsEmpty) return color;
            int alpha = (int)Math.Round(255 * Math.Max(0, Math.Min(1, opacity)));
            return Color.FromArgb(alpha, color);
        }
        private static Color ReadColor(string value)
        {
            if (value == "none") return Color.Empty;
            if (value.StartsWith("#") && value.Length == 4)
                value = "#" + value[1] + value[1] + value[2] + value[2] + value[3] + value[3];
            if (value.StartsWith("#") && value.Length == 7)
                return Color.FromArgb(255, Convert.ToInt32(value.Substring(1, 2), 16), Convert.ToInt32(value.Substring(3, 2), 16),
                                      Convert.ToInt32(value.Substring(5, 2), 16));
            Color color = Color.FromName(value);
            if (!color.IsKnownColor) throw new NotSupportedException("The SVG color " + value + " is not supported.");
            return Color.FromArgb(255, color);
        }
        private static LineJoin ReadLineJoin(string value)
        {
            if (value == "round") return LineJoin.Round;
            else if (value == "bevel") return LineJoin.Bevel;
            else if (value == "miter") return LineJoin.Miter;
            else throw new NotSupportedException("The SVG line join " + value + " is not supported.");
        }
        private static LineCap ReadLineCap(string value)
        {
            if (value == "round") return LineCap.Round;
            else if (value == "square") return LineCap.Square;
            else if (value == "butt") return LineCap.Flat;
            else throw new NotSupportedException("The SVG line cap " + value + " is not supported.");
        }
        private static FillMode ReadFillMode(string value)
        {
            if (value == "evenodd") return FillMode.Alternate;
            else if (value == "nonzero") return FillMode.Winding;
            else throw new NotSupportedException("The SVG fill rule " + value + " is not supported.");
        }
    }
}
