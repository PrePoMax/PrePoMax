// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System;
using CaeMesh;

namespace PrePoMax
{
    // The visualization mesh of one part of an imported CAD file with the text the part keeps, or why it could not be
    // made; the mesh is null when the part has no visualization
    internal class CadPartMesh
    {
        // Variables                                                                                                                
        private readonly FeMesh _mesh;
        private readonly string _brepText;
        private readonly Exception _exception;
        private readonly double _buildSeconds;


        // Properties                                                                                                               
        public FeMesh Mesh { get { return _mesh; } }
        public string BrepText { get { return _brepText; } }
        public Exception Exception { get { return _exception; } }
        public double BuildSeconds { get { return _buildSeconds; } }


        // Constructor                                                                                                              
        public CadPartMesh(FeMesh mesh, string brepText, Exception exception, double buildSeconds)
        {
            _mesh = mesh;
            _brepText = brepText;
            _exception = exception;
            _buildSeconds = buildSeconds;
        }
    }
}
