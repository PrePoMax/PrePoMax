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
using System.Security.Cryptography;
using System.Text;
using CadKernel;
using CaeGlobals;

namespace CaeMesh
{
    // The live shapes of the geometry kernel made from the stored CAD text of geometry parts. A shape is made the
    // first time a part is queried and kept until its part is removed, its text is replaced, the model is cleared or
    // more than MaxNumOfLiveShapes are alive, when the least recently used goes. Nothing here is stored or copied with
    // a part: a part only remembers the hash of its text, which names its shape.
    // A text is read in process only when it is qualified: it came out of a worker package in this session, or the
    // worker read it with the same reader (ICadTextQualifier). What the worker answered is remembered for the session
    // by the hash of the text and the version of the kernel. A part whose text failed gets no shape
    public static class CadShapeCache
    {
        // Variables                                                                                                                
        public const int MaxNumOfLiveShapes = 64;
        private static readonly object _lock = new object();
        private static readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private static readonly LinkedList<string> _recentlyUsed = new LinkedList<string>();
        private static readonly Dictionary<string, string> _qualificationErrors = new Dictionary<string, string>();
        private static readonly HashSet<string> _qualifiedKeys = new HashSet<string>();
        private static ICadTextQualifier _qualifier;


        // Properties                                                                                                               
        public static ICadTextQualifier Qualifier
        {
            get { lock (_lock) return _qualifier; }
            set { lock (_lock) _qualifier = value; }
        }
        public static int NumOfLiveShapes { get { lock (_lock) return _entries.Count; } }


        // Methods                                                                                                                  
        public static string GetTextHash(string brepText)
        {
            if (brepText == null) throw new ArgumentNullException(nameof(brepText));
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(brepText));
            return Convert.ToHexString(hash);
        }
        // A text that came out of a worker package in this session: the worker read it back
        public static void MarkQualified(string brepText)
        {
            if (brepText == null) return;
            string key = GetQualificationKey(GetTextHash(brepText));
            lock (_lock)
            {
                _qualifiedKeys.Add(key);
                _qualificationErrors.Remove(key);
            }
        }
        public static bool IsQualified(GeometryPart part)
        {
            string error;
            return TryGetQualification(part, out error) && error == null;
        }
        // False when the worker was not asked yet; error is null for a qualified text
        public static bool TryGetQualification(GeometryPart part, out string error)
        {
            error = null;
            if (part == null || !part.IsCADPart) return false;
            string key = GetQualificationKey(part.CADFileDataHash);
            lock (_lock)
            {
                if (_qualifiedKeys.Contains(key)) return true;
                return _qualificationErrors.TryGetValue(key, out error);
            }
        }
        // Asks the worker about every text of the parts it was not asked about yet, in one run
        public static void Qualify(IEnumerable<GeometryPart> parts)
        {
            ICadTextQualifier qualifier = Qualifier;
            if (qualifier == null) throw new CaeException("No worker is set to qualify CAD geometry for the geometry kernel.");
            //
            Dictionary<string, GeometryPart> textHashPart = new Dictionary<string, GeometryPart>();
            string error;
            foreach (GeometryPart part in parts)
            {
                if (part == null || !part.IsCADPart || TryGetQualification(part, out error)) continue;
                if (!textHashPart.ContainsKey(part.CADFileDataHash)) textHashPart.Add(part.CADFileDataHash, part);
            }
            if (textHashPart.Count == 0) return;
            //
            string[] textHashes = textHashPart.Keys.ToArray();
            string[] texts = textHashes.Select(textHash => textHashPart[textHash].CADFileData).ToArray();
            string[] errors = qualifier.Qualify(texts);
            if (errors == null || errors.Length != texts.Length)
                throw new CaeException("The worker that qualifies CAD geometry gave no answer for every text.");
            lock (_lock)
            {
                for (int i = 0; i < textHashes.Length; i++)
                {
                    if (errors[i] == null) _qualifiedKeys.Add(GetQualificationKey(textHashes[i]));
                    else _qualificationErrors[GetQualificationKey(textHashes[i])] = errors[i];
                }
            }
        }
        // Runs the function on the live shape of the part, made first when there is none; the shape is not released
        // while the function runs
        public static T Use<T>(GeometryPart part, Func<CadShape, T> function)
        {
            if (part == null) throw new ArgumentNullException(nameof(part));
            if (!part.IsCADPart) throw new CaeException("The part " + part.Name + " has no CAD geometry.");
            //
            string error;
            if (!TryGetQualification(part, out error))
            {
                Qualify(new GeometryPart[] { part });
                TryGetQualification(part, out error);
            }
            if (error != null)
                throw new CaeException("The CAD geometry of the part " + part.Name + " cannot be queried: the geometry " +
                                       "kernel worker could not read it (" + error + ").");
            //
            Entry entry = Acquire(part);
            try
            {
                return function(entry.Shape);
            }
            finally
            {
                Leave(entry);
            }
        }
        public static void Release(string textHash)
        {
            if (textHash == null) return;
            Entry entry;
            lock (_lock)
            {
                if (!_entries.TryGetValue(textHash, out entry)) return;
                Remove(entry);
                if (entry.NumOfUsers > 0) return;
            }
            entry.Shape.Dispose();
        }
        // The live shapes go; what the worker answered stays for the session
        public static void Clear()
        {
            List<Entry> released = new List<Entry>();
            lock (_lock)
            {
                foreach (Entry entry in _entries.Values.ToArray())
                {
                    Remove(entry);
                    if (entry.NumOfUsers == 0) released.Add(entry);
                }
            }
            foreach (Entry entry in released) entry.Shape.Dispose();
        }
        private static Entry Acquire(GeometryPart part)
        {
            string textHash = part.CADFileDataHash;
            Entry entry;
            lock (_lock)
            {
                if (_entries.TryGetValue(textHash, out entry))
                {
                    _recentlyUsed.Remove(entry.Node);
                    _recentlyUsed.AddFirst(entry.Node);
                    entry.NumOfUsers++;
                    return entry;
                }
            }
            // Read outside the lock, so queries on other shapes go on meanwhile
            CadShape shape = CadShape.FromBrepText(part.CADFileData);
            List<Entry> evicted = new List<Entry>();
            lock (_lock)
            {
                Entry existing;
                if (_entries.TryGetValue(textHash, out existing))
                {
                    evicted.Add(new Entry(textHash, shape));
                    entry = existing;
                    _recentlyUsed.Remove(entry.Node);
                    _recentlyUsed.AddFirst(entry.Node);
                }
                else
                {
                    entry = new Entry(textHash, shape);
                    entry.Node = _recentlyUsed.AddFirst(textHash);
                    _entries.Add(textHash, entry);
                    while (_entries.Count > MaxNumOfLiveShapes)
                    {
                        Entry oldest = _entries[_recentlyUsed.Last.Value];
                        Remove(oldest);
                        if (oldest.NumOfUsers == 0) evicted.Add(oldest);
                    }
                }
                entry.NumOfUsers++;
            }
            foreach (Entry oldEntry in evicted) oldEntry.Shape.Dispose();
            return entry;
        }
        private static void Leave(Entry entry)
        {
            bool dispose;
            lock (_lock)
            {
                entry.NumOfUsers--;
                dispose = entry.Removed && entry.NumOfUsers == 0;
            }
            if (dispose) entry.Shape.Dispose();
        }
        private static void Remove(Entry entry)
        {
            _entries.Remove(entry.TextHash);
            _recentlyUsed.Remove(entry.Node);
            entry.Removed = true;
        }
        private static string GetQualificationKey(string textHash)
        {
            return CadNativeLibrary.GetVersionKey() + ":" + textHash;
        }


        // Classes                                                                                                                  
        private class Entry
        {
            public readonly string TextHash;
            public readonly CadShape Shape;
            public LinkedListNode<string> Node;
            public int NumOfUsers;
            public bool Removed;
            //
            public Entry(string textHash, CadShape shape)
            {
                TextHash = textHash;
                Shape = shape;
            }
        }
    }
}
