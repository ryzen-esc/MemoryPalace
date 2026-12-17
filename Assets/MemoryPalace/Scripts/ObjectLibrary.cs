using System;
using System.Collections.Generic;
using UnityEngine;

namespace MemoryPalace
{
    // Maps library keys (object-library.json) to prefabs. Keys without a prefab yet
    // fall back to a tinted primitive so a room always builds.
    [CreateAssetMenu(menuName = "Memory Palace/Object Library")]
    public class ObjectLibrary : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public string key;
            public GameObject prefab;
            public PrimitiveType placeholder = PrimitiveType.Cube;
        }

        public List<Entry> entries = new List<Entry>();

        Dictionary<string, Entry> _byKey;

        public bool TryGet(string key, out Entry entry)
        {
            if (_byKey == null)
            {
                _byKey = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in entries)
                    if (!string.IsNullOrEmpty(e.key)) _byKey[e.key] = e;
            }
            return _byKey.TryGetValue(key ?? "", out entry);
        }

        void OnValidate() => _byKey = null;
    }
}
