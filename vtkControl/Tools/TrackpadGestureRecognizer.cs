// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;


namespace vtkControl
{
    internal class TrackpadGestureRecognizer
    {
        // Variables
        // The contacts carry a small amount of jitter - the tracked quantities are filtered instead of
        // the deltas so that the smoothing lags behind the fingers without losing any of the motion
        private const double _smoothing = 0.6;
        private const double _minSpreadMm = 5;
        // The contacts need a few reports to settle after the second finger lands, and a tracking
        // glitch shows up as a jump no finger could have made - both rebase instead of moving the camera
        private const int _settleReports = 3;
        private const double _maxReportTravelMm = 8;
        // Fingers never hold a perfectly constant distance, so the zoom follows the spread with a small play
        private const double _spreadPlayMm = 0.15;
        // The gesture is a drag when both fingers move together and a pinch otherwise, also when one of them rests.
        // It is judged by the travel of the fingers, and a gesture once judged needs a clearer travel to change
        private const double _firstDecisionTravelMm = 1;
        private const double _nextDecisionTravelMm = 3;
        private const double _dragTravelRatio = 0.35;
        private const double _pinchToDragTravelRatio = 0.6;
        private const double _dragToPinchTravelRatio = 0.2;
        private const double _pinchToDragCosine = 0.7;
        //
        private bool _active;
        private int _reportsSinceStart;
        private int _firstId;
        private int _secondId;
        private double _centroidX;
        private double _centroidY;
        private double _spread;
        private double _zoomReferenceSpread;
        private GestureKind _kind;
        private TouchContact _firstAnchor;
        private TouchContact _secondAnchor;


        // Properties
        public bool Active { get { return _active; } }


        // Events
        public event Action GestureStarted;
        public event Action<double, double, double> GestureUpdated;
        public event Action GestureEnded;


        // Constructors
        public TrackpadGestureRecognizer()
        {
            _active = false;
        }


        // Methods
        public void Update(TouchContact[] contacts)
        {
            if (contacts == null || contacts.Length != 2)
            {
                End();
                return;
            }
            //
            TouchContact first = contacts[0].Id <= contacts[1].Id ? contacts[0] : contacts[1];
            TouchContact second = contacts[0].Id <= contacts[1].Id ? contacts[1] : contacts[0];
            //
            double centroidX = (first.X + second.X) / 2;
            double centroidY = (first.Y + second.Y) / 2;
            double spread = Math.Sqrt(Math.Pow(second.X - first.X, 2) + Math.Pow(second.Y - first.Y, 2));
            if (spread < _minSpreadMm) spread = _minSpreadMm;
            // A lifted and replaced finger restarts the gesture so that the change of contacts is not
            // mistaken for a very large movement
            if (!_active || first.Id != _firstId || second.Id != _secondId)
            {
                bool wasActive = _active;
                _firstId = first.Id;
                _secondId = second.Id;
                _centroidX = centroidX;
                _centroidY = centroidY;
                _spread = spread;
                _zoomReferenceSpread = spread;
                _kind = GestureKind.Undecided;
                _firstAnchor = first;
                _secondAnchor = second;
                _active = true;
                _reportsSinceStart = 0;
                if (!wasActive && GestureStarted != null) GestureStarted();
                return;
            }
            //
            _reportsSinceStart++;
            double travelX = centroidX - _centroidX;
            double travelY = centroidY - _centroidY;
            if (_reportsSinceStart <= _settleReports ||
                Math.Sqrt(travelX * travelX + travelY * travelY) > _maxReportTravelMm)
            {
                _centroidX = centroidX;
                _centroidY = centroidY;
                _spread = spread;
                _zoomReferenceSpread = spread;
                _firstAnchor = first;
                _secondAnchor = second;
                return;
            }
            //
            double previousX = _centroidX;
            double previousY = _centroidY;
            //
            _centroidX += _smoothing * (centroidX - _centroidX);
            _centroidY += _smoothing * (centroidY - _centroidY);
            _spread += _smoothing * (spread - _spread);
            UpdateKind(first, second);
            //
            double dragX = 0;
            double dragY = 0;
            double spreadRatio = 1;
            if (_kind == GestureKind.Drag)
            {
                dragX = _centroidX - previousX;
                dragY = _centroidY - previousY;
            }
            else if (_kind == GestureKind.Pinch)
            {
                double spreadChange = _spread - _zoomReferenceSpread;
                if (Math.Abs(spreadChange) > _spreadPlayMm)
                {
                    double referenceSpread = _spread - Math.Sign(spreadChange) * _spreadPlayMm;
                    spreadRatio = referenceSpread / _zoomReferenceSpread;
                    _zoomReferenceSpread = referenceSpread;
                }
            }
            //
            if (GestureUpdated != null) GestureUpdated(dragX, dragY, spreadRatio);
        }
        private void UpdateKind(TouchContact first, TouchContact second)
        {
            double firstX = first.X - _firstAnchor.X;
            double firstY = first.Y - _firstAnchor.Y;
            double secondX = second.X - _secondAnchor.X;
            double secondY = second.Y - _secondAnchor.Y;
            double firstTravel = Math.Sqrt(firstX * firstX + firstY * firstY);
            double secondTravel = Math.Sqrt(secondX * secondX + secondY * secondY);
            double longTravel = Math.Max(firstTravel, secondTravel);
            double shortTravel = Math.Min(firstTravel, secondTravel);
            if (longTravel < (_kind == GestureKind.Undecided ? _firstDecisionTravelMm : _nextDecisionTravelMm)) return;
            //
            double travelRatio = shortTravel / longTravel;
            double cosine = shortTravel > 0 ? (firstX * secondX + firstY * secondY) / (firstTravel * secondTravel) : 0;
            GestureKind kind = _kind;
            if (_kind == GestureKind.Undecided)
                kind = travelRatio > _dragTravelRatio && cosine > 0 ? GestureKind.Drag : GestureKind.Pinch;
            else if (_kind == GestureKind.Pinch)
            {
                if (travelRatio > _pinchToDragTravelRatio && cosine > _pinchToDragCosine) kind = GestureKind.Drag;
            }
            else if (travelRatio < _dragToPinchTravelRatio || cosine < 0) kind = GestureKind.Pinch;
            //
            if (kind != _kind) _zoomReferenceSpread = _spread;
            _kind = kind;
            _firstAnchor = first;
            _secondAnchor = second;
        }
        public void End()
        {
            if (!_active) return;
            //
            _active = false;
            if (GestureEnded != null) GestureEnded();
        }


        // Nested types
        private enum GestureKind
        {
            Undecided,
            Drag,
            Pinch
        }
    }
}
