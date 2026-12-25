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
using CaeMesh;

namespace PrePoMax
{
    // One spatial partition per live part. Recheck mutable coordinates and protect the current field extrema.
    internal sealed class PlotSample
    {
        // Variables                                                                                                                
        private (double X, double Y, double Z)[] _points;
        private int[] _representatives;
        private int[] _ids;
        private int[] _plotIds;
        private WeakReference<object> _source;
        private BoundingBox _before;
        private BoundingBox _after;


        // Methods                                                                                                                  
        public int[] GetPlotIds(FeMesh mesh, ResultPart part)
        {
            _plotIds = mesh.GetPlotNodeIds(part, _plotIds);
            return _plotIds;
        }
        public bool TryApplyBounds(object source, BoundingBox bounds)
        {
            if (source == null || _source == null || !_source.TryGetTarget(out object previous) ||
                !ReferenceEquals(previous, source)) return false;
            // IncludeCoorFast depends on the incoming extrema, including the first point of the first part.
            if (bounds.MinX != _before.MinX || bounds.MinY != _before.MinY || bounds.MinZ != _before.MinZ ||
                bounds.MaxX != _before.MaxX || bounds.MaxY != _before.MaxY || bounds.MaxZ != _before.MaxZ) return false;
            bounds.IncludeBox(_after);
            return true;
        }
        public void RememberBounds(object source, BoundingBox before, BoundingBox after)
        {
            _source = new WeakReference<object>(source);
            _before = before;
            _after = new BoundingBox(after);
        }
        //
        public int[] Select(int[] ids, Dictionary<int, FeNode> original, FeMesh mesh, int target, int[] extremes)
        {
            bool changed = _points == null || _points.Length != ids.Length;
            if (changed) _points = new (double, double, double)[ids.Length];
            for (int i = 0; i < ids.Length; i++)
            {
                if (!original.TryGetValue(ids[i], out FeNode node)) node = mesh.GetDisplayNode(ids[i]);
                var point = _points[i];
                if (point.X == node.X && point.Y == node.Y && point.Z == node.Z) continue;
                _points[i] = (node.X, node.Y, node.Z);
                changed = true;
            }
            if (changed || !ids.AsSpan().SequenceEqual(_ids))
            {
                _source = null;
                _ids = (int[])ids.Clone();
            }
            if (changed) _representatives = null;
            return SpatialPointSampler.SelectPlotPoints(_points, target, extremes, ref _representatives);
        }
    }
}
