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
    // adding thread itself. Given the first node and element ids the first added part gets, each mesh is renumbered,
    // in the adding order, to the ids the parts added before it leave, on a thread of the pool before it is taken, so
    // adding it finds its ids already given; a mesh that ends up with other ids is renumbered when it is added. A
    // mesh is built when the work of the meshes before it, spread over the workers, leaves just the time its own build
    // takes, by its number of triangles, so a large part built in full is started early, even outside the window
    internal sealed class CadPartMeshes : IDisposable
    {
        // Variables                                                                                                                
        private const int MaxCopiesPerWindowPart = 4;
        private const int NumOfTrianglesOfEarlyBuild = 20000;
        private const int CopyCostDivisor = 5;
        private readonly ICadPartList _parts;
        private readonly int[] _order;
        private readonly int _windowSize;
        private readonly int _maxNumOfWorkers;
        private readonly object _lock;
        private readonly TaskCompletionSource<CadPartMesh>[] _meshes;
        private readonly PriorityQueue<int, (long, int)> _readyPositions;
        private readonly long[] _buildPriorities;
        private readonly bool[] _started;
        private readonly bool[] _claimed;
        private readonly int[] _templatePositions;
        private readonly int[] _numOfTemplateUsers;
        private readonly Dictionary<int, VisMeshTemplate> _templates;
        private readonly Dictionary<int, List<int>> _positionsWaitingForTemplate;
        private readonly bool _numberAhead;
        private readonly bool[] _ended;
        private readonly CadPartMesh[] _endedMeshes;
        private readonly TaskCompletionSource<CadPartMesh>[] _endedResults;
        private readonly bool[] _renumberPending;
        private readonly int[] _firstNodeIds;
        private readonly int[] _firstElementIds;
        private readonly Queue<int> _renumberPositions;
        private int _nextToNumber;
        private int _nextNodeId;
        private int _nextElementId;
        private bool _disposed;
        private int _numOfWorkers;
        private int _nextPosition;
        private int _nextToStart;
        private double _waitSeconds;


        // Properties                                                                                                               
        // The time the adding of the parts waited for meshes that were not built yet
        public double WaitSeconds { get { return _waitSeconds; } }
        // The number of triangles of the visualizations of the parts not taken yet
        public long NumOfTrianglesToTake
        {
            get
            {
                long numOfTriangles = 0;
                for (int i = _nextPosition; i < _order.Length; i++)
                    numOfTriangles += Math.Max(0, _parts.GetVisNumOfTriangles(_order[i]));
                return numOfTriangles;
            }
        }


        // Constructor                                                                                                              
        public CadPartMeshes(ICadPartList parts, int[] order, int windowSize, int firstNodeId, int firstElementId)
        {
            _parts = parts;
            _order = order;
            _windowSize = Math.Max(1, windowSize);
            _maxNumOfWorkers = Math.Max(1, Environment.ProcessorCount);
            _lock = new object();
            _meshes = new TaskCompletionSource<CadPartMesh>[order.Length];
            _readyPositions = new PriorityQueue<int, (long, int)>();
            _buildPriorities = new long[order.Length];
            _started = new bool[order.Length];
            _claimed = new bool[order.Length];
            _templatePositions = new int[order.Length];
            _numOfTemplateUsers = new int[order.Length];
            _templates = new Dictionary<int, VisMeshTemplate>();
            _positionsWaitingForTemplate = new Dictionary<int, List<int>>();
            _numberAhead = firstNodeId > 0 && firstElementId > 0;
            _ended = new bool[order.Length];
            _endedMeshes = new CadPartMesh[order.Length];
            _endedResults = new TaskCompletionSource<CadPartMesh>[order.Length];
            _renumberPending = new bool[order.Length];
            _firstNodeIds = new int[order.Length];
            _firstElementIds = new int[order.Length];
            _renumberPositions = new Queue<int>();
            _nextToNumber = 0;
            _nextNodeId = firstNodeId;
            _nextElementId = firstElementId;
            _disposed = false;
            _numOfWorkers = 0;
            _nextPosition = 0;
            _nextToStart = 0;
            FindTemplatePositions();
            ComputeBuildPriorities();
            StartEarlyBuilds();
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
            else Renumber(position);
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
            List<TaskCompletionSource<CadPartMesh>> endedResults = new List<TaskCompletionSource<CadPartMesh>>();
            List<CadPartMesh> endedMeshes = new List<CadPartMesh>();
            lock (_lock)
            {
                _disposed = true;
                for (int i = 0; i < _order.Length; i++)
                {
                    if (_endedResults[i] != null)
                    {
                        endedResults.Add(_endedResults[i]);
                        endedMeshes.Add(_endedMeshes[i]);
                    }
                    _renumberPending[i] = false;
                    _endedResults[i] = null;
                    _endedMeshes[i] = null;
                }
                _renumberPositions.Clear();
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
            for (int i = 0; i < endedResults.Count; i++) endedResults[i].TrySetResult(endedMeshes[i]);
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
        // The cost of a build is its number of triangles, of a copy a part of it: a mesh is due when the workers have
        // built the meshes before it, and is started its own cost, times the number of workers, before that
        private void ComputeBuildPriorities()
        {
            long cost;
            long numOfTriangles;
            long cumulativeCost = 0;
            for (int position = 0; position < _order.Length; position++)
            {
                numOfTriangles = Math.Max(0, _parts.GetVisNumOfTriangles(_order[position]));
                cost = _templatePositions[position] < 0 ? numOfTriangles : numOfTriangles / CopyCostDivisor;
                _buildPriorities[position] = cumulativeCost - _maxNumOfWorkers * cost;
                cumulativeCost += cost;
            }
        }
        private void StartEarlyBuilds()
        {
            lock (_lock)
            {
                for (int position = 0; position < _order.Length; position++)
                {
                    if (_templatePositions[position] >= 0 ||
                        _parts.GetVisNumOfTriangles(_order[position]) < NumOfTrianglesOfEarlyBuild) continue;
                    _started[position] = true;
                    _meshes[position] =
                        new TaskCompletionSource<CadPartMesh>(TaskCreationOptions.RunContinuationsAsynchronously);
                    EnqueueReady(position);
                }
                StartWorkers();
            }
        }
        private void EnqueueReady(int position)
        {
            _readyPositions.Enqueue(position, (_buildPriorities[position], position));
        }
        private void StartWindow(int position)
        {
            if (_nextToStart < position)
            {
                for (int i = _nextToStart; i < position; i++)
                {
                    if (!_started[i]) SkipUnstarted(i);
                }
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
                    if (_started[_nextToStart])
                    {
                        numOfFullBuilds++;
                        _nextToStart++;
                        continue;
                    }
                    _started[_nextToStart] = true;
                    _meshes[_nextToStart] =
                        new TaskCompletionSource<CadPartMesh>(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (templatePosition < 0)
                    {
                        numOfFullBuilds++;
                        EnqueueReady(_nextToStart);
                    }
                    else if (_templates.ContainsKey(templatePosition)) EnqueueReady(_nextToStart);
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
                End(position, mesh, new CadPartMesh(null, null, null));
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
            End(position, null, new CadPartMesh(null, null, null));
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
            while (_numOfWorkers < _maxNumOfWorkers && _numOfWorkers < _readyPositions.Count + _renumberPositions.Count)
            {
                _numOfWorkers++;
                Task.Run(Work);
            }
        }
        private void Work()
        {
            int position;
            bool renumber;
            TaskCompletionSource<CadPartMesh> mesh;
            while (true)
            {
                position = -1;
                renumber = false;
                mesh = null;
                lock (_lock)
                {
                    while (position < 0 && _renumberPositions.Count > 0)
                    {
                        position = _renumberPositions.Dequeue();
                        if (!_renumberPending[position]) position = -1;
                    }
                    if (position >= 0) renumber = true;
                    else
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
                }
                if (renumber) Renumber(position);
                else Build(position, mesh);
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
                    foreach (int waitingPosition in waitingPositions) EnqueueReady(waitingPosition);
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
            End(position, mesh, new CadPartMesh(partMesh, data?.BrepText, exception));
        }
        // The meshes are renumbered in the adding order: a mesh that ends is given its ids once every mesh before it
        // has ended, and the meshes that then follow it and have ended are given theirs too and are renumbered by the
        // workers, before any mesh is built, or by the adding thread when it takes one first
        private void End(int position, TaskCompletionSource<CadPartMesh> result, CadPartMesh partMesh)
        {
            if (!_numberAhead)
            {
                result?.TrySetResult(partMesh);
                return;
            }
            lock (_lock)
            {
                if (_disposed)
                {
                    result?.TrySetResult(partMesh);
                    return;
                }
                _ended[position] = true;
                _endedMeshes[position] = partMesh;
                _endedResults[position] = result;
                while (_nextToNumber < _order.Length && _ended[_nextToNumber])
                {
                    FeMesh mesh = _endedMeshes[_nextToNumber].Mesh;
                    if (_endedMeshes[_nextToNumber].Exception == null && mesh != null && mesh.Parts.Count > 0)
                    {
                        _firstNodeIds[_nextToNumber] = _nextNodeId;
                        _firstElementIds[_nextToNumber] = _nextElementId;
                        _nextNodeId += mesh.Nodes.Count;
                        _nextElementId += mesh.Elements.Count;
                    }
                    else
                    {
                        _firstNodeIds[_nextToNumber] = -1;
                        _firstElementIds[_nextToNumber] = -1;
                    }
                    _renumberPending[_nextToNumber] = true;
                    if (_nextToNumber != position) _renumberPositions.Enqueue(_nextToNumber);
                    _nextToNumber++;
                }
                StartWorkers();
            }
            Renumber(position);
        }
        private void Renumber(int position)
        {
            int firstNodeId;
            int firstElementId;
            CadPartMesh partMesh;
            TaskCompletionSource<CadPartMesh> result;
            lock (_lock)
            {
                if (!_renumberPending[position]) return;
                _renumberPending[position] = false;
                firstNodeId = _firstNodeIds[position];
                firstElementId = _firstElementIds[position];
                partMesh = _endedMeshes[position];
                result = _endedResults[position];
                _endedMeshes[position] = null;
                _endedResults[position] = null;
            }
            if (firstNodeId > 0)
            {
                try
                {
                    partMesh.Mesh.RenumberNodes(firstNodeId);
                    partMesh.Mesh.RenumberElements(firstElementId);
                }
                catch (Exception ex)
                {
                    partMesh = new CadPartMesh(null, partMesh.BrepText, ex);
                }
            }
            result?.TrySetResult(partMesh);
        }
    }
}
