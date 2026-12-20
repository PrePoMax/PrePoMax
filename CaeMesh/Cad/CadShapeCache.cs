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
using System.Threading.Tasks;
using CadKernel;
using CaeGlobals;

namespace CaeMesh
{
    // The live shapes of the geometry kernel made from the stored CAD text of geometry parts. A shape is made the
    // first time a part is queried and kept until its part is removed, its text is replaced, the model is cleared, or
    // more than MaxNumOfLiveShapes shapes or MaxLiveTextLength characters of their texts are alive, when the least
    // recently used go. The cache is keyed by the hash of the text, so a shape is never stale nor another part's: a
    // part dropped without passing through a release only keeps its shape until it is evicted. Nothing here is stored
    // or copied with a part: a part only remembers the hash of its text.
    // A text is read in process only when it is qualified: the worker read and visualized it in a package or an
    // operation result of this session, or the worker read it with the same reader (ICadTextQualifier). What the worker answered about a text is remembered for
    // the session by the hash of the text and the version of the kernel; a part whose text failed gets no shape. A
    // qualifier run that could not be made (no work directory, a file that could not be written, a cancel, a worker
    // that does not answer) says nothing about the texts: it is remembered until the model is cleared or for
    // RunRetryDelayS, during which QualifyInBackground starts no run. Use never runs the worker: Qualify does, and
    // QualifyInBackground off the calling thread
    public static class CadShapeCache
    {
        // Variables
        public const int MaxNumOfLiveShapes = 64;
        public const long MaxLiveTextLength = 256L * 1024 * 1024;
        public const int RunRetryDelayS = 30;
        private static readonly object _lock = new object();
        private static readonly Dictionary<string, Entry> _entries = new Dictionary<string, Entry>();
        private static readonly LinkedList<string> _recentlyUsed = new LinkedList<string>();
        private static readonly Dictionary<string, string> _qualificationErrors = new Dictionary<string, string>();
        private static readonly HashSet<string> _qualifiedKeys = new HashSet<string>();
        private static ICadTextQualifier _qualifier;
        private static Task _backgroundQualification;
        private static string _runError;
        private static DateTime _runRetryTimeUtc;
        private static long _liveTextLength;


        // Properties
        public static ICadTextQualifier Qualifier
        {
            get { lock (_lock) return _qualifier; }
            set { lock (_lock) _qualifier = value; }
        }
        public static int NumOfLiveShapes { get { lock (_lock) return _entries.Count; } }
        public static long LiveTextLength { get { lock (_lock) return _liveTextLength; } }
        public static bool IsQualifying
        {
            get { lock (_lock) return _backgroundQualification != null && !_backgroundQualification.IsCompleted; }
        }
        // Why the last qualifier run could not be made, null after a run that answered
        public static string RunError { get { lock (_lock) return _runError; } }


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
        // A part of a worker package or result whose text the worker read: only a part it also visualized, which it
        // did from a fresh read of exactly that text, is evidence; a part with an error or without a visualization
        // is not, and its text is qualified by the worker when a query needs it
        public static void MarkQualifiedIfRead(CadPartData part)
        {
            if (part == null || part.Failed || part.Error != null || part.VisData == null ||
                string.IsNullOrEmpty(part.BrepText)) return;
            MarkQualified(part.BrepText);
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
            return TryGetQualification(part.CADFileDataHash, out error);
        }
        private static bool TryGetQualification(string textHash, out string error)
        {
            error = null;
            string key = GetQualificationKey(textHash);
            lock (_lock)
            {
                if (_qualifiedKeys.Contains(key)) return true;
                return _qualificationErrors.TryGetValue(key, out error);
            }
        }
        // Asks the worker about every text of the parts it was not asked about yet, in one run, on the calling thread.
        // A run that fails as a whole answers for none of its texts; it is remembered as the run error
        public static void Qualify(IEnumerable<GeometryPart> parts)
        {
            Dictionary<string, string> hashText = new Dictionary<string, string>();
            string error;
            foreach (GeometryPart part in parts)
            {
                if (part == null || !part.IsCADPart) continue;
                string text = part.CADFileData;
                string textHash = GetTextHash(text);
                if (!TryGetQualification(textHash, out error) && !hashText.ContainsKey(textHash))
                    hashText.Add(textHash, text);
            }
            if (hashText.Count == 0) return;
            //
            string[] textHashes = hashText.Keys.ToArray();
            string[] texts = textHashes.Select(textHash => hashText[textHash]).ToArray();
            string[] errors;
            ICadTextQualifier qualifier = Qualifier;
            try
            {
                if (qualifier == null) throw new CaeException("No worker is set to qualify CAD geometry.");
                errors = qualifier.Qualify(texts);
                if (errors == null || errors.Length != texts.Length)
                    throw new CaeException("The worker that qualifies CAD geometry gave no answer for every text.");
            }
            catch (Exception ex)
            {
                lock (_lock)
                {
                    _runError = ex.Message;
                    _runRetryTimeUtc = DateTime.UtcNow.AddSeconds(RunRetryDelayS);
                }
                return;
            }
            lock (_lock)
            {
                _runError = null;
                for (int i = 0; i < textHashes.Length; i++)
                {
                    string key = GetQualificationKey(textHashes[i]);
                    if (errors[i] == null) _qualifiedKeys.Add(key);
                    else _qualificationErrors[key] = errors[i];
                }
            }
        }
        // Qualify on a thread of the pool; a call while a run is going on, or within RunRetryDelayS of a run that could
        // not be made, starts nothing
        public static void QualifyInBackground(IEnumerable<GeometryPart> parts)
        {
            GeometryPart[] partArray = parts.ToArray();
            lock (_lock)
            {
                if (_backgroundQualification != null && !_backgroundQualification.IsCompleted) return;
                if (_runError != null && DateTime.UtcNow < _runRetryTimeUtc) return;
                _backgroundQualification = Task.Run(() => Qualify(partArray));
            }
        }
        // Runs the function on the live shape of the part, made first when there is none; the shape is not released
        // while the function runs. The hash the part keeps decides the qualification and names the shape, so a live
        // shape is used without reading the text; a text that has to be parsed is read and checked against that hash
        // first, so a text that changes meanwhile is never parsed unqualified
        public static T Use<T>(GeometryPart part, Func<CadShape, T> function)
        {
            if (part == null) throw new ArgumentNullException(nameof(part));
            if (!part.IsCADPart) throw new CaeException("The part " + part.Name + " has no CAD geometry.");
            //
            string textHash = part.CADFileDataHash;
            string error;
            if (!TryGetQualification(textHash, out error))
                throw new CaeException("The CAD geometry of the part " + part.Name + " is not checked by the geometry " +
                                       "kernel worker yet.");
            if (error != null)
                throw new CaeException("The CAD geometry of the part " + part.Name + " cannot be queried: the geometry " +
                                       "kernel worker could not read it (" + error + ").");
            //
            Entry entry = Acquire(textHash, () =>
            {
                string text = part.CADFileData;
                if (text == null || GetTextHash(text) != textHash)
                    throw new CaeException("The CAD geometry of the part " + part.Name + " changed while it was " +
                                           "queried.");
                return text;
            });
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
        // The live shapes go, and a run that could not be made is tried again; what the worker answered about the texts
        // stays for the session
        public static void Clear()
        {
            List<Entry> released = new List<Entry>();
            lock (_lock)
            {
                _runError = null;
                foreach (Entry entry in _entries.Values.ToArray())
                {
                    Remove(entry);
                    if (entry.NumOfUsers == 0) released.Add(entry);
                }
            }
            foreach (Entry entry in released) entry.Shape.Dispose();
        }
        private static Entry Acquire(string textHash, Func<string> getText)
        {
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
            string text = getText();
            CadShape shape = CadShape.FromBrepText(text);
            List<Entry> evicted = new List<Entry>();
            lock (_lock)
            {
                Entry existing;
                if (_entries.TryGetValue(textHash, out existing))
                {
                    evicted.Add(new Entry(textHash, shape, 0));
                    entry = existing;
                    _recentlyUsed.Remove(entry.Node);
                    _recentlyUsed.AddFirst(entry.Node);
                }
                else
                {
                    entry = new Entry(textHash, shape, text.Length);
                    entry.Node = _recentlyUsed.AddFirst(textHash);
                    _entries.Add(textHash, entry);
                    _liveTextLength += entry.TextLength;
                    while (_entries.Count > 1 && (_entries.Count > MaxNumOfLiveShapes ||
                                                  _liveTextLength > MaxLiveTextLength))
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
            _liveTextLength -= entry.TextLength;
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
            public readonly long TextLength;
            public LinkedListNode<string> Node;
            public int NumOfUsers;
            public bool Removed;
            //
            public Entry(string textHash, CadShape shape, long textLength)
            {
                TextHash = textHash;
                Shape = shape;
                TextLength = textLength;
            }
        }
    }
}
