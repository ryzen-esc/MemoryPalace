using System;
using UnityEngine;

namespace MemoryPalace
{
    // Mirrors palace.schema.json. JsonUtility needs public fields and [Serializable].
    [Serializable]
    public class PalaceData
    {
        public string topic;
        public string title;
        public IdeaData[] ideas;

        public static PalaceData FromJson(string json)
        {
            var data = JsonUtility.FromJson<PalaceData>(json);
            if (data == null || data.ideas == null || data.ideas.Length == 0)
                throw new FormatException("Palace JSON has no ideas.");
            Array.Sort(data.ideas, (a, b) => a.order.CompareTo(b.order));
            return data;
        }
    }

    [Serializable]
    public class IdeaData
    {
        public int order;
        public string title;
        public string summary;
        public ObjectData @object;
        public RecallData recall;
    }

    [Serializable]
    public class ObjectData
    {
        public string libraryKey;
        public string why;
        public string generatePrompt;
        public string tint;
        public float scale = 1f;

        public Color TintOr(Color fallback) =>
            !string.IsNullOrEmpty(tint) && ColorUtility.TryParseHtmlString(tint, out var c) ? c : fallback;
    }

    [Serializable]
    public class RecallData
    {
        public string[] answers;
    }
}
