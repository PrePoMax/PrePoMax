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
using System.Threading.Tasks;
using CadKernel;
using CaeMesh;

namespace PrePoMax
{
    // Builds the visualization meshes of the parts of an imported CAD file in the order the parts are added, a bounded
    // number of parts ahead on the thread pool. Each part's texts and visualization are read from the list when its
    // mesh is built and dropped when the part is taken, so only the window is in memory. Take must be called in the
    // adding order; a part that is never taken (a compound that failed drops its sub parts) is skipped
    internal sealed class CadPartMeshes : IDisposable
    {
        // Variables                                                                                                                
        private readonly ICadPartList _parts;
        private readonly int[] _order;
        private readonly int _windowSize;
        private readonly Dictionary<int, Task<CadPartMesh>> _tasks;
        private int _nextPosition;
        private int _nextToStart;
        private double _waitSeconds;


        // Properties                                                                                                               
        // The time the adding of the parts waited for meshes that were not built yet
        public double WaitSeconds { get { return _waitSeconds; } }


        // Constructor                                                                                                              
        public CadPartMeshes(ICadPartList parts, int[] order, int windowSize)
        {
            _parts = parts;
            _order = order;
            _windowSize = Math.Max(1, windowSize);
            _tasks = new Dictionary<int, Task<CadPartMesh>>();
            _nextPosition = 0;
            _nextToStart = 0;
        }


        // Methods                                                                                                                  
        public CadPartMesh Take(int partIndex)
        {
            int position = Array.IndexOf(_order, partIndex, _nextPosition);
            if (position < 0) throw new InvalidOperationException("The part " + partIndex + " is not taken in its order.");
            for (int i = _nextPosition; i < position; i++) Forget(i);
            _nextPosition = position + 1;
            StartWindow(position);
            Task<CadPartMesh> task = _tasks[position];
            _tasks.Remove(position);
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            CadPartMesh partMesh = task.GetAwaiter().GetResult();
            _waitSeconds += watch.Elapsed.TotalSeconds;
            return partMesh;
        }
        // The text of a part without a visualization of its own, a compound
        public string GetBrepText(int partIndex)
        {
            return _parts.GetData(partIndex).BrepText;
        }
        public void Dispose()
        {
            foreach (var entry in _tasks)
            {
                try
                {
                    entry.Value.Wait();
                }
                catch
                {
                }
            }
            _tasks.Clear();
        }
        private void StartWindow(int position)
        {
            if (_nextToStart < position) _nextToStart = position;
            while (_nextToStart < _order.Length && _nextToStart < position + _windowSize)
            {
                int partIndex = _order[_nextToStart];
                _tasks[_nextToStart] = Task.Run(() => Build(partIndex));
                _nextToStart++;
            }
        }
        private void Forget(int position)
        {
            Task<CadPartMesh> task;
            if (_tasks.TryGetValue(position, out task))
            {
                _tasks.Remove(position);
                try
                {
                    task.Wait();
                }
                catch
                {
                }
            }
        }
        private CadPartMesh Build(int partIndex)
        {
            CadPartData data = null;
            FeMesh mesh = null;
            Exception exception = null;
            try
            {
                data = _parts.GetData(partIndex);
                if (data.VisData != null) mesh = FileInOut.Input.VisFileReader.ReadFromVisData(data.VisData);
                if (mesh != null && mesh.Parts.Count > 0 && mesh.Parts.GetValueByIndex(0) is GeometryPart part)
                    part.CADFileData = data.BrepText;
            }
            catch (Exception ex)
            {
                exception = ex;
            }
            return new CadPartMesh(mesh, data?.BrepText, exception);
        }
    }
}
