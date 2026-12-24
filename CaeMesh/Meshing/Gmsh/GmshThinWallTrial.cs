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
using System.Linq;
using GmshCommon;

namespace CaeMesh
{
    /// <summary>
    /// The trial meshes of a face with thin walls: how poor the last one is and the lines it lays across the walls. The face
    /// is meshed again only when a node of its edges moved.
    /// </summary>
    internal class GmshThinWallTrial
    {
        // Variables                                                                                                     
        private const double PlaceTolerance = 1E-7;
        //
        private readonly GmshThinWallFace _face;
        private readonly Action<int> _meshSurface;
        private double[] _places;
        private double _cost;
        private List<(IntPtr First, IntPtr Second)> _crossings;


        // Properties                                                                                                    
        public double MaxLean { get { return _face.MaxLean; } }


        // Constructors                                                                                                  
        public GmshThinWallTrial(GmshThinWallFace face, Action<int> meshSurface)
        {
            _face = face;
            _meshSurface = meshSurface;
        }


        // Methods                                                                                                       
        /// <summary>
        /// Pairs the nodes of the face by the lines of the last trial mesh.
        /// </summary>
        public void Pair()
        {
            _face.Pair(_crossings);
        }
        /// <summary>
        /// How poor the mesh of the face is on its nodes as they lie; the largest number when it cannot be meshed.
        /// </summary>
        public double GetCost()
        {
            double[] places = _face.GetPlaces();
            if (_places != null && !_places.Where((place, k) => Math.Abs(place - places[k]) > PlaceTolerance).Any()) return _cost;
            _places = places;
            try
            {
                _meshSurface(_face.SurfaceId);
                if (!GmshBoundaryRows.TryReadWalls(_face.SurfaceId, out _cost, out _crossings)) _cost = double.MaxValue;
            }
            catch (Exception ex) when (!(ex is OutOfMemoryException))
            {
                _cost = double.MaxValue;
            }
            finally
            {
                Gmsh.Model.Mesh.Clear(new[] { Tuple.Create(2, _face.SurfaceId) });
            }
            return _cost;
        }
    }
}
