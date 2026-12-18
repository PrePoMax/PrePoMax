// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System.Collections.Concurrent;
using CaeMesh;
using vtkControl;

namespace PrePoMax
{
    // The actor data of the parts of a mesh and the geometry of the surfaces its symbols are drawn on, computed on thread
    // pool threads while an opened model is set up, for the first draw of the model to take
    public class PreparedModelDraw
    {
        // Variables                                                                                                                
        private readonly FeMesh _mesh;
        private readonly ConcurrentDictionary<string, vtkMaxActorData> _partsData;
        private readonly ConcurrentDictionary<string, vtkMaxActorData> _visibleSurfacesGeometry;


        // Properties                                                                                                               
        public FeMesh Mesh { get { return _mesh; } }


        // Constructor                                                                                                              
        public PreparedModelDraw(FeMesh mesh)
        {
            _mesh = mesh;
            _partsData = new ConcurrentDictionary<string, vtkMaxActorData>();
            _visibleSurfacesGeometry = new ConcurrentDictionary<string, vtkMaxActorData>();
        }


        // Methods                                                                                                                  
        public void AddPartData(string partName, vtkMaxActorData data)
        {
            _partsData[partName] = data;
        }
        public void AddVisibleSurfaceGeometry(string surfaceName, vtkMaxActorData data)
        {
            _visibleSurfacesGeometry[surfaceName] = data;
        }
        // An item is taken once, since the actor made of it keeps its arrays
        public bool TryTakePartData(string partName, out vtkMaxActorData data)
        {
            return _partsData.TryRemove(partName, out data);
        }
        public bool TryTakeVisibleSurfaceGeometry(string surfaceName, out vtkMaxActorData data)
        {
            return _visibleSurfacesGeometry.TryRemove(surfaceName, out data);
        }
    }
}
