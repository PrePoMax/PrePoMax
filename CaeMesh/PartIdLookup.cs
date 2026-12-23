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
    internal sealed class PartIdLookup
    {
        // Variables                                                                                                                
        private readonly long _collectionVersion;
        private readonly long _partIdVersion;
        private readonly Dictionary<int, int> _positions;


        // Constructor                                                                                                              
        public PartIdLookup(CaeGlobals.OrderedDictionary<string, BasePart> parts)
        {
            _collectionVersion = parts.Version;
            _partIdVersion = BasePart.PartIdVersion;
            // Keep the first match and avoid retaining deleted parts through the cache.
            _positions = new Dictionary<int, int>(parts.Count);
            for (int i = 0; i < parts.Count; i++) _positions.TryAdd(parts.GetValueByIndex(i).PartId, i);
        }


        // Methods                                                                                                                  
        public bool IsCurrent(CaeGlobals.OrderedDictionary<string, BasePart> parts)
        {
            return _collectionVersion == parts.Version && _partIdVersion == BasePart.PartIdVersion;
        }
        public BasePart Find(CaeGlobals.OrderedDictionary<string, BasePart> parts, int id)
        {
            if (_positions.TryGetValue(id, out int index)) return parts.GetValueByIndex(index);
            return null;
        }
    }
}
