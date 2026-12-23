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

namespace UserControls
{
    internal sealed class SvgPathReader
    {
        // Variables                                                                                                                
        private readonly string _data;
        private readonly GraphicsPath _path;
        private int _position;
        private PointF _current;
        private PointF _start;
        private PointF _control;
        private char _previousCommand;


        // Constructors                                                                                                             
        private SvgPathReader(string data, FillMode fillMode)
        {
            _data = data;
            _path = new GraphicsPath(fillMode);
        }


        // Methods                                                                                                                  
        public static GraphicsPath Read(string data, FillMode fillMode)
        {
            SvgPathReader reader = new SvgPathReader(data, fillMode);
            reader.Read();
            return reader._path;
        }
        private void Read()
        {
            char command = ' ';
            while (true)
            {
                SkipSeparators();
                if (_position >= _data.Length) break;
                //
                if (char.IsLetter(_data[_position])) command = _data[_position++];
                else if (command == ' ') throw new FormatException("The SVG path must start with a command.");
                else if (command == 'M') command = 'L';
                else if (command == 'm') command = 'l';
                //
                ReadCommand(command);
                _previousCommand = char.ToUpperInvariant(command);
            }
        }
        private void ReadCommand(char command)
        {
            bool relative = char.IsLower(command);
            PointF origin = relative ? _current : PointF.Empty;
            PointF point;
            PointF control1;
            PointF control2;
            //
            switch (char.ToUpperInvariant(command))
            {
                case 'M':
                    _current = ReadPoint(origin);
                    _start = _current;
                    _path.StartFigure();
                    break;
                case 'L':
                    LineTo(ReadPoint(origin));
                    break;
                case 'H':
                    LineTo(new PointF(origin.X + ReadNumber(), _current.Y));
                    break;
                case 'V':
                    LineTo(new PointF(_current.X, origin.Y + ReadNumber()));
                    break;
                case 'C':
                    control1 = ReadPoint(origin);
                    control2 = ReadPoint(origin);
                    CurveTo(control1, control2, ReadPoint(origin));
                    break;
                case 'S':
                    control1 = _previousCommand == 'C' || _previousCommand == 'S' ? Reflect(_control) : _current;
                    control2 = ReadPoint(origin);
                    CurveTo(control1, control2, ReadPoint(origin));
                    break;
                case 'Q':
                    control1 = ReadPoint(origin);
                    QuadraticTo(control1, ReadPoint(origin));
                    break;
                case 'T':
                    control1 = _previousCommand == 'Q' || _previousCommand == 'T' ? Reflect(_control) : _current;
                    QuadraticTo(control1, ReadPoint(origin));
                    break;
                case 'A':
                    float radiusX = Math.Abs(ReadNumber());
                    float radiusY = Math.Abs(ReadNumber());
                    float rotation = ReadNumber();
                    bool largeArc = ReadFlag();
                    bool sweep = ReadFlag();
                    point = ReadPoint(origin);
                    ArcTo(radiusX, radiusY, rotation, largeArc, sweep, point);
                    break;
                case 'Z':
                    _path.CloseFigure();
                    _current = _start;
                    break;
                default:
                    throw new NotSupportedException("The SVG path command " + command + " is not supported.");
            }
        }
        private void LineTo(PointF point)
        {
            _path.AddLine(_current, point);
            _current = point;
        }
        private void CurveTo(PointF control1, PointF control2, PointF point)
        {
            _path.AddBezier(_current, control1, control2, point);
            _control = control2;
            _current = point;
        }
        private void QuadraticTo(PointF control, PointF point)
        {
            PointF control1 = new PointF(_current.X + 2F / 3F * (control.X - _current.X),
                                         _current.Y + 2F / 3F * (control.Y - _current.Y));
            PointF control2 = new PointF(point.X + 2F / 3F * (control.X - point.X), point.Y + 2F / 3F * (control.Y - point.Y));
            _path.AddBezier(_current, control1, control2, point);
            _control = control;
            _current = point;
        }
        private void ArcTo(double radiusX, double radiusY, double rotationDeg, bool largeArc, bool sweep, PointF point)
        {
            if (radiusX == 0 || radiusY == 0)
            {
                LineTo(point);
                return;
            }
            if (point == _current) return;
            // The center form of the arc, as given in the implementation notes of the SVG specification
            double phi = rotationDeg * Math.PI / 180;
            double cos = Math.Cos(phi);
            double sin = Math.Sin(phi);
            double dx = (_current.X - point.X) / 2;
            double dy = (_current.Y - point.Y) / 2;
            double x1 = cos * dx + sin * dy;
            double y1 = -sin * dx + cos * dy;
            double lambda = x1 * x1 / (radiusX * radiusX) + y1 * y1 / (radiusY * radiusY);
            if (lambda > 1)
            {
                radiusX *= Math.Sqrt(lambda);
                radiusY *= Math.Sqrt(lambda);
            }
            double numerator = radiusX * radiusX * radiusY * radiusY - radiusX * radiusX * y1 * y1 - radiusY * radiusY * x1 * x1;
            double denominator = radiusX * radiusX * y1 * y1 + radiusY * radiusY * x1 * x1;
            double factor = Math.Sqrt(Math.Max(0, numerator / denominator));
            if (largeArc == sweep) factor = -factor;
            double centerX1 = factor * radiusX * y1 / radiusY;
            double centerY1 = -factor * radiusY * x1 / radiusX;
            double centerX = cos * centerX1 - sin * centerY1 + (_current.X + point.X) / 2;
            double centerY = sin * centerX1 + cos * centerY1 + (_current.Y + point.Y) / 2;
            double startAngle = Math.Atan2((y1 - centerY1) / radiusY, (x1 - centerX1) / radiusX);
            double endAngle = Math.Atan2((-y1 - centerY1) / radiusY, (-x1 - centerX1) / radiusX);
            double delta = endAngle - startAngle;
            if (sweep && delta < 0) delta += 2 * Math.PI;
            else if (!sweep && delta > 0) delta -= 2 * Math.PI;
            //
            int numberOfSegments = (int)Math.Ceiling(Math.Abs(delta) / (Math.PI / 2) - 1E-9);
            double step = delta / numberOfSegments;
            double handle = 4.0 / 3.0 * Math.Tan(step / 4);
            for (int i = 0; i < numberOfSegments; i++)
            {
                double angle1 = startAngle + i * step;
                double angle2 = angle1 + step;
                PointF control1 = ArcPoint(centerX, centerY, radiusX, radiusY, cos, sin,
                                           Math.Cos(angle1) - handle * Math.Sin(angle1),
                                           Math.Sin(angle1) + handle * Math.Cos(angle1));
                PointF control2 = ArcPoint(centerX, centerY, radiusX, radiusY, cos, sin,
                                           Math.Cos(angle2) + handle * Math.Sin(angle2),
                                           Math.Sin(angle2) - handle * Math.Cos(angle2));
                PointF end = i == numberOfSegments - 1 ? point
                                                       : ArcPoint(centerX, centerY, radiusX, radiusY, cos, sin,
                                                                  Math.Cos(angle2), Math.Sin(angle2));
                CurveTo(control1, control2, end);
            }
        }
        private static PointF ArcPoint(double centerX, double centerY, double radiusX, double radiusY, double cos, double sin,
                                       double unitX, double unitY)
        {
            double x = radiusX * unitX;
            double y = radiusY * unitY;
            return new PointF((float)(centerX + cos * x - sin * y), (float)(centerY + sin * x + cos * y));
        }
        private PointF Reflect(PointF control)
        {
            return new PointF(2 * _current.X - control.X, 2 * _current.Y - control.Y);
        }
        private PointF ReadPoint(PointF origin)
        {
            float x = ReadNumber();
            float y = ReadNumber();
            return new PointF(origin.X + x, origin.Y + y);
        }
        private bool ReadFlag()
        {
            SkipSeparators();
            if (_position >= _data.Length || (_data[_position] != '0' && _data[_position] != '1'))
                throw new FormatException("The SVG path has an arc without a flag.");
            return _data[_position++] == '1';
        }
        private float ReadNumber()
        {
            SkipSeparators();
            int start = _position;
            if (_position < _data.Length && (_data[_position] == '-' || _data[_position] == '+')) _position++;
            bool point = false;
            while (_position < _data.Length)
            {
                char c = _data[_position];
                if (char.IsDigit(c)) _position++;
                else if (c == '.' && !point)
                {
                    point = true;
                    _position++;
                }
                else if ((c == 'e' || c == 'E') && _position + 1 < _data.Length &&
                         (char.IsDigit(_data[_position + 1]) || _data[_position + 1] == '-' || _data[_position + 1] == '+'))
                {
                    _position += 2;
                    point = true;
                }
                else break;
            }
            if (_position == start) throw new FormatException("The SVG path has a command without its numbers.");
            return float.Parse(_data.Substring(start, _position - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        private void SkipSeparators()
        {
            while (_position < _data.Length && (char.IsWhiteSpace(_data[_position]) || _data[_position] == ',')) _position++;
        }
    }
}
