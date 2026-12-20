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
    // copied from the template of the first such part, which is kept until the last of them is built, so which mesh
    // a part gets does not depend on the threads
    internal sealed class CadPartMeshes : IDisposable
    {
        // Variables                                                                                                                
        private const int MaxCopiesPerWindowPart = 4;
        private readonly ICadPartList _parts;
        private readonly int[] _order;
        private readonly int _windowSize;
        private readonly Dictionary<int, Task<CadPartMesh>> _tasks;
        private readonly int[] _templatePositions;
        private readonly int[] _numOfTemplateUsers;
        private readonly Dictionary<int, TaskCompletionSource<VisMeshTemplate>> _templates;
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
            _templatePositions = new int[order.Length];
            _numOfTemplateUsers = new int[order.Length];
            _templates = new Dictionary<int, TaskCompletionSource<VisMeshTemplate>>();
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
            lock (_templates)
            {
                _templates.Clear();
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
            while (_nextToStart < _order.Length && numOfFullBuilds < _windowSize &&
                   _nextToStart < position + MaxCopiesPerWindowPart * _windowSize)
            {
                int partIndex = _order[_nextToStart];
                int templatePosition = _templatePositions[_nextToStart];
                if (templatePosition < 0) numOfFullBuilds++;
                if (templatePosition >= 0)
                {
                    _tasks[_nextToStart] = GetTemplate(templatePosition).Task.ContinueWith(template =>
                    {
                        try
                        {
                            return Build(partIndex, template.Result, false, -1);
                        }
                        finally
                        {
                            ReleaseTemplate(templatePosition);
                        }
                    }, TaskScheduler.Default);
                }
                else
                {
                    int startPosition = _nextToStart;
                    bool createTemplate = _numOfTemplateUsers[startPosition] > 0;
                    _tasks[_nextToStart] = Task.Run(() => Build(partIndex, null, createTemplate, startPosition));
                }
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
        // A part skipped before its mesh was started gives no template, and uses none
        private void SkipUnstarted(int position)
        {
            SetTemplate(position, null);
            if (_templatePositions[position] >= 0) ReleaseTemplate(_templatePositions[position]);
        }
        private void SetTemplate(int position, VisMeshTemplate template)
        {
            lock (_templates)
            {
                if (_numOfTemplateUsers[position] > 0) GetTemplate(position).TrySetResult(template);
            }
        }
        private TaskCompletionSource<VisMeshTemplate> GetTemplate(int position)
        {
            lock (_templates)
            {
                TaskCompletionSource<VisMeshTemplate> template;
                if (!_templates.TryGetValue(position, out template))
                {
                    template = new TaskCompletionSource<VisMeshTemplate>(TaskCreationOptions.RunContinuationsAsynchronously);
                    _templates.Add(position, template);
                }
                return template;
            }
        }
        private void ReleaseTemplate(int position)
        {
            lock (_templates)
            {
                if (--_numOfTemplateUsers[position] == 0) _templates.Remove(position);
            }
        }
        private CadPartMesh Build(int partIndex, VisMeshTemplate template, bool createTemplate, int position)
        {
            CadPartData data = null;
            FeMesh mesh = null;
            VisMeshTemplate createdTemplate = null;
            Exception exception = null;
            try
            {
                data = _parts.GetData(partIndex);
                if (data.VisData != null)
                {
                    if (createTemplate) mesh = VisFileReader.ReadFromVisData(data.VisData, out createdTemplate);
                    else mesh = VisFileReader.ReadFromVisData(data.VisData, template);
                }
                if (mesh != null && mesh.Parts.Count > 0 && mesh.Parts.GetValueByIndex(0) is GeometryPart part)
                    part.CADFileData = data.BrepText;
            }
            catch (Exception ex)
            {
                exception = ex;
            }
            finally
            {
                if (createTemplate) SetTemplate(position, createdTemplate);
            }
            return new CadPartMesh(mesh, data?.BrepText, exception);
        }
    }
}
