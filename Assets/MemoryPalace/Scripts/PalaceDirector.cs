using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace MemoryPalace
{
    // Turns a chosen topic into a room: asks Claude (through the proxy if its URL is set,
    // else with a developer key), and otherwise (or on any failure) builds the bundled
    // offline palace for that topic, so a room always builds.
    public class PalaceDirector : MonoBehaviour
    {
        [Serializable]
        public class Topic
        {
            public string label;
            [Tooltip("Offline palace used without a key or when the request fails.")]
            public TextAsset offlinePalace;
        }

        public PalaceBuilder builder;
        public ClaudePalaceClient client;
        [Tooltip("Used when a topic has no offline palace of its own.")]
        public TextAsset defaultOfflinePalace;
        public List<Topic> topics = new List<Topic>();

        public bool Busy { get; private set; }
        public string Status { get; private set; } = "";
        public event Action<string> StatusChanged;
        public event Action<bool> BusyChanged;

        public void Choose(Topic topic)
        {
            if (Busy || topic == null || builder == null) return;
            StartCoroutine(Run(topic));
        }

        IEnumerator Run(Topic topic)
        {
            SetBusy(true);
            Debug.Log($"[MemoryPalace] Topic chosen: {topic.label}");
            if (client == null || !client.CanRequest)
            {
                BuildOffline(topic, "Offline palace (live rooms not set up)");
                SetBusy(false);
                yield break;
            }

            SetStatus("Building your palace...");
            PalaceData palace = null;
            string error = null;
            yield return client.RequestPalace(topic.label, p => palace = p, e => error = e);

            if (palace != null)
            {
                builder.Build(palace);
                SetStatus("Built live by Claude");
            }
            else
            {
                BuildOffline(topic, $"{Capitalise(error)}.\nShowing an offline palace.");
            }
            SetBusy(false);
        }

        void BuildOffline(Topic topic, string status)
        {
            var asset = topic.offlinePalace ? topic.offlinePalace : defaultOfflinePalace;
            if (asset == null) { SetStatus("No offline palace for this topic"); return; }
            builder.Build(PalaceData.FromJson(asset.text));
            SetStatus(status);
            Debug.Log($"[MemoryPalace] Built offline palace '{asset.name}': {status.Replace('\n', ' ')}");
        }

        static string Capitalise(string s) =>
            string.IsNullOrEmpty(s) ? "Live room failed" : char.ToUpperInvariant(s[0]) + s.Substring(1).TrimEnd('.');

        void SetStatus(string status) { Status = status; StatusChanged?.Invoke(status); }
        void SetBusy(bool busy) { Busy = busy; BusyChanged?.Invoke(busy); }
    }
}
