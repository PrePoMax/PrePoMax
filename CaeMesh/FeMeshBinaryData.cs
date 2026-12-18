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

namespace CaeMesh
{
    // The nodes, the elements and the part visualizations of a mesh as they are read from a file, before they are
    // given to the mesh they belong to
    public class FeMeshBinaryData
    {
        // Variables                                                                                                                
        private Dictionary<int, FeNode> _nodes;
        private Dictionary<int, FeElement> _elements;
        private List<KeyValuePair<string, VisualizationData>> _partVisualizations;


        // Properties                                                                                                               
        public Dictionary<int, FeNode> Nodes { get { return _nodes; } set { _nodes = value; } }
        public Dictionary<int, FeElement> Elements { get { return _elements; } set { _elements = value; } }
        public List<KeyValuePair<string, VisualizationData>> PartVisualizations { get { return _partVisualizations; } }


        // Constructor                                                                                                              
        public FeMeshBinaryData()
        {
            _partVisualizations = new List<KeyValuePair<string, VisualizationData>>();
        }
    }
}
