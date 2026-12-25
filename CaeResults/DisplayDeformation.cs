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

namespace CaeResults
{
    internal sealed class DisplayDeformation : IDisplayCoordinates
    {
        // Variables                                                                                                                
        private readonly Dictionary<int, FeNode> _original;
        private readonly ResultNodeLookup _lookup;
        private readonly float[][] _components;
        private readonly float _scale;


        // Constructor                                                                                                              
        public DisplayDeformation(Dictionary<int, FeNode> original, ResultNodeLookup lookup, float[][] components, float scale)
        {
            _original = original;
            _lookup = lookup;
            _components = components;
            _scale = scale;
        }


        // Methods                                                                                                                  
        public bool CanReuseBounds(Dictionary<int, FeNode> original)
        {
            return ReferenceEquals(_original, original) && (_components == null || _lookup?.IsCompact == true);
        }
        public void FillCoordinates(int[] ids, double[][] coordinates, Span<double> points)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                int id = ids[i];
                FeNode node = _original[id];
                double x = node.X;
                double y = node.Y;
                double z = node.Z;
                if (_components != null && _lookup != null && _lookup.TryGetResultNodeId(id, out int index))
                {
                    x += _scale * _components[0][index];
                    y += _scale * _components[1][index];
                    z += _scale * _components[2][index];
                }
                double[] row = coordinates[i];
                points[3 * i] = row[0] = x;
                points[3 * i + 1] = row[1] = y;
                points[3 * i + 2] = row[2] = z;
            }
        }
        public FeNode GetNode(int id)
        {
            FeNode node = _original[id];
            if (_components == null || _lookup == null || !_lookup.TryGetResultNodeId(id, out int index)) return node;
            return new FeNode(node.Id, node.X + _scale * _components[0][index], node.Y + _scale * _components[1][index],
                              node.Z + _scale * _components[2][index]);
        }
    }
}
