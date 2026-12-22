// PrePoMax - Copyright (C) 2016-2026 Matej Borovinšek
//
// Licensed under the terms defined in the LICENSE file located in the root directory of this source code.
//
// Source code: https://github.com/PrePoMax/PrePoMax
//
// Author: Matej Borovinšek
// Contributors:

using System.Collections.Generic;

namespace CaeMesh
{
    /// <summary>
    /// Neighbouring faces and their minimum boundary angles in radians for one unchanged part.
    /// Each pick still uses its own starting face and angle limit.
    /// </summary>
    public class SurfaceAngleMap
    {
        // Variables                                                                                                                
        private readonly Dictionary<int, Dictionary<int, double>> _neighbours;


        // Constructor                                                                                                              
        internal SurfaceAngleMap(Dictionary<int[], double[]> facePairAngles)
        {
            _neighbours = new Dictionary<int, Dictionary<int, double>>();
            foreach (var pair in facePairAngles)
            {
                AddNeighbour(pair.Key[0], pair.Key[1], pair.Value[0]);
                AddNeighbour(pair.Key[1], pair.Key[0], pair.Value[0]);
            }
        }


        // Methods                                                                                                                  
        private void AddNeighbour(int faceId, int neighbourId, double angle)
        {
            if (!_neighbours.TryGetValue(faceId, out Dictionary<int, double> neighbours))
            {
                neighbours = new Dictionary<int, double>();
                _neighbours.Add(faceId, neighbours);
            }
            neighbours.Add(neighbourId, angle);
        }
        internal void AddConnectedFaces(int faceId, double angle, HashSet<int> surfaceIds)
        {
            Queue<int> pending = new Queue<int>();
            pending.Enqueue(faceId);
            while (pending.Count > 0)
            {
                if (!_neighbours.TryGetValue(pending.Dequeue(), out Dictionary<int, double> neighbours)) continue;
                foreach (var neighbour in neighbours)
                {
                    if (neighbour.Value <= angle && surfaceIds.Add(neighbour.Key)) pending.Enqueue(neighbour.Key);
                }
            }
        }
    }
}
