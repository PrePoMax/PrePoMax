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
using FileInOut.Input;

namespace PrePoMax
{
    // Builds the visualization meshes of the parts of an imported CAD file in the order the parts are added, a bounded
    // number of parts ahead on the thread pool. Each part's texts and visualization are read from the list when its
    // mesh is built and dropped when the part is taken, so only the window is in memory. Take must be called in the
    // adding order; a part that is never taken (a compound that failed drops its sub parts) is skipped. A part whose
    // visualization has the topology of an earlier one in the adding order, another placement of the same shape, is
    // copied from the template of the first such part, which is kept until the last of them is built; a copy is the
    // mesh a full build gives, so which parts are copied does not change any mesh. The meshes are built by at most
    // one worker per processor, the one needed first first, and a part not started when it is taken is built by the
    // adding thread itself
    internal sealed class CadPartMeshes : IDisposable
    {
        // Variables                                                                                                                
        private const int MaxCopiesPerWindowPart = 4;
        private readonly ICadPartList _parts;
        private readonly int[] _order;
        private readonly int _windowSize;
        private readonly int _maxNumOfWorkers;
        private readonly object _lock;
        private readonly TaskCompletionSource<CadPartMesh>[] _meshes;
        private readonly PriorityQueue<int, int> _readyPositions;
        private readonly bool[] _claimed;
        private readonly int[] _templatePositions;
        private readonly int[] _numOfTemplateUsers;
        private readonly Dictionary<int, VisMeshTemplate> _templates;
        private readonly Dictionary<int, List<int>> _positionsWaitingForTemplate;
        private int _numOfWorkers;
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
            _maxNumOfWorkers = Math.Max(1, Environment.ProcessorCount);
            _lock = new object();
            _meshes = new TaskCompletionSource<CadPartMesh>[order.Length];
            _readyPositions = new PriorityQueue<int, int>();
            _claimed = new bool[order.Length];
            _templatePositions = new int[order.Length];
            _numOfTemplateUsers = new int[order.Length];
            _templates = new Dictionary<int, VisMeshTemplate>();
            _positionsWaitingForTemplate = new Dictionary<int, List<int>>();
            _numOfWorkers = 0;
            _nextPosition = 0;
            _nextToStart = 0;
            FindTemplatePositions();
        }


        // Methods                                                                                                                  
        public CadPartMesh Take(int partIndex)
        {
            int position = Array.IndexOf(_order, partIndex, _nextPosition);
            if (position < 0) throw new InvalidOperationException("The part " + partIndex + " is not taken in its order.");
            for (int i = _nextPosition; i < position; i++) Forget(i);
            _nextPosition = position + 1;
            StartWindow(position);
            System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
            TaskCompletionSource<CadPartMesh> mesh = _meshes[position];
            if (TryClaim(position)) Build(position, mesh);
            CadPartMesh partMesh = mesh.Task.GetAwaiter().GetResult();
            lock (_lock)
            {
                _meshes[position] = null;
            }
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
            List<TaskCompletionSource<CadPartMesh>> builtMeshes = new List<TaskCompletionSource<CadPartMesh>>();
            List<TaskCompletionSource<CadPartMesh>> unbuiltMeshes = new List<TaskCompletionSource<CadPartMesh>>();
            lock (_lock)
            {
                for (int i = 0; i < _meshes.Length; i++)
                {
                    if (_meshes[i] == null) continue;
                    if (_claimed[i]) builtMeshes.Add(_meshes[i]);
                    else unbuiltMeshes.Add(_meshes[i]);
                    _claimed[i] = true;
                    _meshes[i] = null;
                }
                _readyPositions.Clear();
                _templates.Clear();
                _positionsWaitingForTemplate.Clear();
            }
            foreach (var mesh in unbuiltMeshes) mesh.TrySetResult(new CadPartMesh(null, null, null));
            foreach (var mesh in builtMeshes)
            {
                try
                {
                    mesh.Task.Wait();
                }
                catch
                {
                }
            }
        }
        private void FindTemplatePositions()
        {
            Dictionary<string, int> keyPosition = new Dictionary<string, int>();
            for (int position = 0; position < _order.Length; position++)
            {
                _templatePositions[position] = -1;
                byte[] key = _parts.GetVisTopologyKey(_order[position]);
                if (key == null) continue;
                //
                int templatePosition;
                string keyText = Convert.ToHexString(key);
                if (keyPosition.TryGetValue(keyText, out templatePosition))
                {
                    _templatePositions[position] = templatePosition;
                    _numOfTemplateUsers[templatePosition]++;
                }
                else keyPosition.Add(keyText, position);
            }
        }
        private void StartWindow(int position)
        {
            if (_nextToStart < position)
            {
                for (int i = _nextToStart; i < position; i++) SkipUnstarted(i);
                _nextToStart = position;
            }
            int numOfFullBuilds = 0;
            for (int i = position; i < _nextToStart; i++)
            {
                if (_templatePositions[i] < 0) numOfFullBuilds++;
            }
            lock (_lock)
            {
                while (_nextToStart < _order.Length && numOfFullBuilds < _windowSize &&
                       _nextToStart < position + MaxCopiesPerWindowPart * _windowSize)
                {
                    int templatePosition = _templatePositions[_nextToStart];
                    _meshes[_nextToStart] =
                        new TaskCompletionSource<CadPartMesh>(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (templatePosition < 0)
                    {
                        numOfFullBuilds++;
                        _readyPositions.Enqueue(_nextToStart, _nextToStart);
                    }
                    else if (_templates.ContainsKey(templatePosition))
                        _readyPositions.Enqueue(_nextToStart, _nextToStart);
                    else
                    {
                        List<int> waitingPositions;
                        if (!_positionsWaitingForTemplate.TryGetValue(templatePosition, out waitingPositions))
                        {
                            waitingPositions = new List<int>();
                            _positionsWaitingForTemplate.Add(templatePosition, waitingPositions);
                        }
                        waitingPositions.Add(_nextToStart);
                    }
                    _nextToStart++;
                }
                StartWorkers();
            }
        }
        // A part taken over before it was built gives no mesh and no template; its copies are then built in full
        private void Forget(int position)
        {
            TaskCompletionSource<CadPartMesh> mesh;
            lock (_lock)
            {
                mesh = _meshes[position];
                _meshes[position] = null;
            }
            if (mesh == null) return;
            if (TryClaimUnbuilt(position))
            {
                SetTemplate(position, null);
                if (_templatePositions[position] >= 0) ReleaseTemplate(_templatePositions[position]);
                mesh.TrySetResult(new CadPartMesh(null, null, null));
                return;
            }
            try
            {
                mesh.Task.Wait();
            }
            catch
            {
            }
        }
        // A part skipped before its mesh was started gives no template, and uses none
        private void SkipUnstarted(int position)
        {
            _claimed[position] = true;
            SetTemplate(position, null);
            if (_templatePositions[position] >= 0) ReleaseTemplate(_templatePositions[position]);
        }
        private bool TryClaimUnbuilt(int position)
        {
            lock (_lock)
            {
                if (_claimed[position]) return false;
                _claimed[position] = true;
                return true;
            }
        }
        private bool TryClaim(int position)
        {
            lock (_lock)
            {
                if (_claimed[position]) return false;
                if (_templatePositions[position] >= 0 && !_templates.ContainsKey(_templatePositions[position]))
                    return false;
                _claimed[position] = true;
                return true;
            }
        }
        private void StartWorkers()
        {
            while (_numOfWorkers < _maxNumOfWorkers && _numOfWorkers < _readyPositions.Count)
            {
                _numOfWorkers++;
                Task.Run(Work);
            }
        }
        private void Work()
        {
            int position;
            TaskCompletionSource<CadPartMesh> mesh;
            while (true)
            {
                lock (_lock)
                {
                    do
                    {
                        if (!_readyPositions.TryDequeue(out position, out _))
                        {
                            _numOfWorkers--;
                            return;
                        }
                    }
                    while (_claimed[position]);
                    _claimed[position] = true;
                    mesh = _meshes[position];
                }
                Build(position, mesh);
            }
        }
        private void SetTemplate(int position, VisMeshTemplate template)
        {
            lock (_lock)
            {
                if (_numOfTemplateUsers[position] == 0 || _templates.ContainsKey(position)) return;
                _templates.Add(position, template);
                List<int> waitingPositions;
                if (_positionsWaitingForTemplate.TryGetValue(position, out waitingPositions))
                {
                    _positionsWaitingForTemplate.Remove(position);
                    foreach (int waitingPosition in waitingPositions) _readyPositions.Enqueue(waitingPosition, waitingPosition);
                    StartWorkers();
                }
            }
        }
        private void ReleaseTemplate(int position)
        {
            lock (_lock)
            {
                if (--_numOfTemplateUsers[position] == 0) _templates.Remove(position);
            }
        }
        private void Build(int position, TaskCompletionSource<CadPartMesh> mesh)
        {
            int partIndex = _order[position];
            int templatePosition = _templatePositions[position];
            bool createTemplate = templatePosition < 0 && _numOfTemplateUsers[position] > 0;
            VisMeshTemplate template = null;
            if (templatePosition >= 0)
            {
                lock (_lock)
                {
                    template = _templates[templatePosition];
                }
            }
            CadPartData data = null;
            FeMesh partMesh = null;
            VisMeshTemplate createdTemplate = null;
            Exception exception = null;
            try
            {
                data = _parts.GetData(partIndex);
                if (data.VisData != null)
                {
                    if (createTemplate) partMesh = VisFileReader.ReadFromVisData(data.VisData, out createdTemplate);
                    else partMesh = VisFileReader.ReadFromVisData(data.VisData, template);
                }
                if (partMesh != null && partMesh.Parts.Count > 0 && partMesh.Parts.GetValueByIndex(0) is GeometryPart part)
                    part.CADFileData = data.BrepText;
            }
            catch (Exception ex)
            {
                exception = ex;
            }
            finally
            {
                if (createTemplate) SetTemplate(position, createdTemplate);
                if (templatePosition >= 0) ReleaseTemplate(templatePosition);
            }
            mesh?.TrySetResult(new CadPartMesh(partMesh, data?.BrepText, exception));
        }
    }
}
