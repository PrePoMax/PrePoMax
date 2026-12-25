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
        // Only the motion the fingers share drags, so a finger moving beside a resting one just zooms. The motion is
        // judged over the last travel of the fingers and the limits are ramps, so that nothing switches on or off
        private const double _motionMemoryMm = 1.5;
        private const double _minMotionMm = 0.2;
        private const double _maxMotionMm = 0.4;
        private const double _minSharedRatio = 0.15;
        private const double _maxSharedRatio = 0.5;
        // The distance of dragging fingers drifts, so a spread that is small beside the drag does not zoom
        private const double _minSpreadRatio = 0.1;
        private const double _maxSpreadRatio = 0.3;
        //
        private bool _active;
        private int _reportsSinceStart;
        private int _firstId;
        private int _secondId;
        private double _centroidX;
        private double _centroidY;
        private double _spread;
        private double _zoomReferenceSpread;
        private double _firstMotionX;
        private double _firstMotionY;
        private double _secondMotionX;
        private double _secondMotionY;
        private TouchContact _firstContact;
        private TouchContact _secondContact;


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
                ResetMotion(first, second);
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
                ResetMotion(first, second);
                return;
            }
            //
            double previousX = _centroidX;
            double previousY = _centroidY;
            //
            _centroidX += _smoothing * (centroidX - _centroidX);
            _centroidY += _smoothing * (centroidY - _centroidY);
            _spread += _smoothing * (spread - _spread);
            UpdateMotion(first, second);
            //
            double dragWeight;
            double zoomWeight;
            GetWeights(out dragWeight, out zoomWeight);
            //
            double spreadRatio = 1;
            double spreadChange = _spread - _zoomReferenceSpread;
            if (Math.Abs(spreadChange) > _spreadPlayMm)
            {
                double referenceSpread = _spread - Math.Sign(spreadChange) * _spreadPlayMm;
                if (zoomWeight > 0) spreadRatio = Math.Pow(referenceSpread / _zoomReferenceSpread, zoomWeight);
                _zoomReferenceSpread = referenceSpread;
            }
            //
            if (GestureUpdated != null)
                GestureUpdated(dragWeight * (_centroidX - previousX), dragWeight * (_centroidY - previousY), spreadRatio);
        }
        private void ResetMotion(TouchContact first, TouchContact second)
        {
            _firstMotionX = 0;
            _firstMotionY = 0;
            _secondMotionX = 0;
            _secondMotionY = 0;
            _firstContact = first;
            _secondContact = second;
        }
        private void UpdateMotion(TouchContact first, TouchContact second)
        {
            double firstX = first.X - _firstContact.X;
            double firstY = first.Y - _firstContact.Y;
            double secondX = second.X - _secondContact.X;
            double secondY = second.Y - _secondContact.Y;
            double travel = Math.Max(Math.Sqrt(firstX * firstX + firstY * firstY),
                                     Math.Sqrt(secondX * secondX + secondY * secondY));
            double memory = Math.Exp(-travel / _motionMemoryMm);
            _firstMotionX = memory * _firstMotionX + firstX;
            _firstMotionY = memory * _firstMotionY + firstY;
            _secondMotionX = memory * _secondMotionX + secondX;
            _secondMotionY = memory * _secondMotionY + secondY;
            _firstContact = first;
            _secondContact = second;
        }
        private void GetWeights(out double dragWeight, out double zoomWeight)
        {
            dragWeight = 0;
            zoomWeight = 1;
            //
            double sumX = _firstMotionX + _secondMotionX;
            double sumY = _firstMotionY + _secondMotionY;
            double sum = Math.Sqrt(sumX * sumX + sumY * sumY);
            if (sum == 0) return;
            // The motion of each finger in the direction of their common motion
            double firstShare = (_firstMotionX * sumX + _firstMotionY * sumY) / sum;
            double secondShare = (_secondMotionX * sumX + _secondMotionY * sumY) / sum;
            double shared = Math.Min(firstShare, secondShare);
            double longest = Math.Max(firstShare, secondShare);
            if (shared <= 0) return;
            //
            dragWeight = Ramp(shared / longest, _minSharedRatio, _maxSharedRatio) *
                         Ramp(longest, _minMotionMm, _maxMotionMm);
            //
            double axisX = _secondContact.X - _firstContact.X;
            double axisY = _secondContact.Y - _firstContact.Y;
            double axis = Math.Sqrt(axisX * axisX + axisY * axisY);
            if (axis == 0) return;
            double spreadMotion = Math.Abs((_secondMotionX - _firstMotionX) * axisX +
                                           (_secondMotionY - _firstMotionY) * axisY) / axis;
            zoomWeight = 1 - dragWeight * (1 - Ramp(spreadMotion / shared, _minSpreadRatio, _maxSpreadRatio));
        }
        private static double Ramp(double value, double min, double max)
        {
            return Math.Max(0, Math.Min(1, (value - min) / (max - min)));
        }
        public void End()
        {
            if (!_active) return;
            //
            _active = false;
            if (GestureEnded != null) GestureEnded();
        }
    }
}
