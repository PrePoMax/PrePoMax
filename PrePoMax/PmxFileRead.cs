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
using System.IO;
using System.Threading.Tasks;
using CaeGlobals;
using CaeMesh;
using CaeModel;

namespace PrePoMax
{
    // The part of reading a container file that needs nothing but the file: the container, the bytes of the document, the
    // parsed mesh and the checksums of the results. The mesh and the checksums are computed on thread pool threads while
    // the document is deserialized. A file named on the command line is read so while the main form is being created.
    public class PmxFileRead
    {
        // Variables                                                                                                                
        private readonly string _fileName;
        private readonly long _fileLength;
        private readonly DateTime _fileLastWriteTimeUtc;
        private readonly PmxContainer _container;
        private readonly int _version;
        private readonly byte[] _documentBytes;
        private readonly PmxChunk _meshChunk;
        private readonly Task<FeMeshBinaryData[]> _meshDataTask;
        private readonly Task[] _resultChunkChecks;


        // Properties                                                                                                               
        public PmxContainer Container { get { return _container; } }
        public int Version { get { return _version; } }
        public byte[] DocumentBytes { get { return _documentBytes; } }
        public PmxChunk MeshChunk { get { return _meshChunk; } }
        public Task<FeMeshBinaryData[]> MeshDataTask { get { return _meshDataTask; } }
        public Task[] ResultChunkChecks { get { return _resultChunkChecks; } }


        // Constructor                                                                                                              
        private PmxFileRead(string fileName, string documentChunkName, string meshChunkName, string resultChunkPrefix)
        {
            FileInfo fileInfo = new FileInfo(fileName);
            _fileName = fileInfo.FullName;
            _fileLength = fileInfo.Length;
            _fileLastWriteTimeUtc = fileInfo.LastWriteTimeUtc;
            //
            _container = PmxContainer.Read(fileName);
            _version = Controller.GetPmxVersion(_container.ProgramName);
            //
            PmxChunk documentChunk;
            if (!_container.TryGetChunk(documentChunkName, out documentChunk))
                throw new PmxStorageException("The file holds no model.");
            // The mesh chunk is decompressed and parsed while the document is deserialized, since neither needs the
            // other until the parsed mesh is given to the model
            int version = _version;
            if (_container.TryGetChunk(meshChunkName, out _meshChunk) && version >= 2_004_004)
            {
                PmxChunk meshChunk = _meshChunk;
                _meshDataTask = Task.Run(() =>
                {
                    byte[] meshBytes = meshChunk.GetRawBytes();
                    // A visible buffer lets the arrays of the mesh be copied from it as blocks
                    using (BinaryReader br = new BinaryReader(new MemoryStream(meshBytes, 0, meshBytes.Length, false, true)))
                        return FeModel.ReadBinaryData(br, version);
                });
            }
            // So are the checksums of the results, which are read only when a result is first used
            List<Task> resultChunkChecks = new List<Task>();
            foreach (PmxChunk containerChunk in _container.Chunks)
            {
                PmxChunk resultChunk = containerChunk;
                if (resultChunk.Name.StartsWith(resultChunkPrefix, StringComparison.Ordinal))
                    resultChunkChecks.Add(Task.Run(() => resultChunk.IsIntact()));
            }
            _resultChunkChecks = resultChunkChecks.ToArray();
            //
            _documentBytes = documentChunk.GetRawBytes();
        }


        // Static methods                                                                                                           
        public static PmxFileRead Read(string fileName, string documentChunkName, string meshChunkName,
                                       string resultChunkPrefix)
        {
            return new PmxFileRead(fileName, documentChunkName, meshChunkName, resultChunkPrefix);
        }


        // Methods                                                                                                                  
        // Whether this is the read of the file as it is now
        public bool IsReadOf(string fileName)
        {
            try
            {
                FileInfo fileInfo = new FileInfo(fileName);
                return string.Equals(fileInfo.FullName, _fileName, StringComparison.OrdinalIgnoreCase) &&
                       fileInfo.Exists && fileInfo.Length == _fileLength && fileInfo.LastWriteTimeUtc == _fileLastWriteTimeUtc;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                                       ex is NotSupportedException)
            {
                return false;
            }
        }
    }
}
