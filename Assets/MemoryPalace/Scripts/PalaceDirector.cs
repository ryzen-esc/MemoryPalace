using System;
using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MemoryPalace
{
    // Turns a chosen topic into a room: asks Claude (through the proxy if its URL is set,
    // else with a developer key), and otherwise (or on any failure) builds the bundled
    // offline palace for that topic, so a room always builds. A spoken topic that clearly
    // names a preset opens that preset at once; anything else is asked for live, and without
    // a live room the nearest preset (if any words match) is opened instead.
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

        // A topic heard by the microphone (already transcribed).
        public void ChooseSpoken(string heard)
        {
            if (Busy || builder == null) return;
            StartCoroutine(RunSpoken(heard));
        }

        [Tooltip("A spoken topic that covers at least this share of a preset's words opens that preset directly.")]
        [Range(0f, 1f)] public float presetMatch = 0.6f;

        IEnumerator RunSpoken(string heard)
        {
            SetBusy(true);
            string topic = CleanSpokenTopic(heard);
            Debug.Log($"[MemoryPalace] Spoken topic: heard '{heard}' -> '{topic}'");
            if (topic.Length < 3)
            {
                SetStatus($"Heard \"{heard}\".\nThat's too short; try again.");
                SetBusy(false);
                yield break;
            }

            var preset = NearestPreset(topic, out float score);
            if (preset != null && score >= presetMatch)
            {
                Debug.Log($"[MemoryPalace] Spoken topic matches preset '{preset.label}' ({score:F2})");
                BuildOffline(preset, $"Heard \"{topic}\"\nOpened the {preset.label} room");
                SetBusy(false);
                yield break;
            }

            if (client != null && client.CanRequest)
            {
                SetStatus($"Heard \"{topic}\"\nBuilding your palace...");
                PalaceData palace = null;
                string error = null;
                yield return client.RequestPalace(topic, p => palace = p, e => error = e);
                if (palace != null)
                {
                    builder.Build(palace);
                    SetStatus($"Built live by Claude:\n{palace.title}");
                }
                else if (preset != null && score > 0f)
                    BuildOffline(preset, $"{Capitalise(error)}.\nClosest offline room: {preset.label}");
                else
                    SetStatus($"{Capitalise(error)}.\nPick a topic below.");
            }
            else if (preset != null && score > 0f)
                BuildOffline(preset, $"Live rooms need a connection.\nClosest offline room: {preset.label}");
            else
                SetStatus($"Heard \"{topic}\".\nLive rooms need a connection: pick a topic below.");
            SetBusy(false);
        }

        static readonly Regex Filler = new Regex(
            @"^(?:(?:ok(?:ay)?|so|um+|uh+|hey|please|well)[,\s]+)*(?:(?:can you |could you |please )?(?:teach me|tell me|show me|build (?:me )?(?:a |my )?(?:memory )?palace|make (?:me )?(?:a )?(?:memory )?palace|i(?:'d| would) like to (?:learn|know)|i want to (?:learn|know)|let'?s (?:learn|do|talk)|learn|explain)(?: about| on| for)?\s+|(?:the )?topic(?: is)?:?\s+)?",
            RegexOptions.IgnoreCase);

        // Strips lead-ins ("teach me about ...") and trailing punctuation; at most 80 characters.
        public static string CleanSpokenTopic(string heard)
        {
            string t = Regex.Replace(heard ?? "", @"\s+", " ").Trim();
            t = Filler.Replace(t, "");
            t = Regex.Replace(t, @"[\s.,!?;:]+$", "");
            t = Regex.Replace(t, @"(?:,?\s+please)$", "", RegexOptions.IgnoreCase).Trim();
            if (t.Length > 80)
            {
                int cut = t.LastIndexOf(' ', 80);
                t = t.Substring(0, cut > 40 ? cut : 80).Trim();
            }
            return t;
        }

        static readonly HashSet<string> StopWords = new HashSet<string>
        {
            "the", "a", "an", "of", "and", "or", "to", "in", "on", "for", "about", "how", "what", "why", "is", "are",
            "do", "does", "work", "works", "me", "my", "it", "its", "this", "that",
        };

        // Lower-case content words, with spoken number forms evened out ("WW1", "war I" -> world war one).
        public static List<string> Words(string text)
        {
            string t = " " + (text ?? "").ToLowerInvariant() + " ";
            t = Regex.Replace(t, @"\bww\s*(1|i|one)\b", " world war one ");
            t = Regex.Replace(t, @"\bww\s*(2|ii|two)\b", " world war two ");
            t = Regex.Replace(t, @"\bwar\s+(1|i)\b", "war one");
            t = Regex.Replace(t, @"\bwar\s+(2|ii)\b", "war two");
            t = Regex.Replace(t, @"\b1st\b", "first");
            var words = new List<string>();
            foreach (Match m in Regex.Matches(t, @"[\p{L}\p{N}']+"))
            {
                string w = m.Value.Trim('\'');
                if (w.EndsWith("'s")) w = w.Substring(0, w.Length - 2);
                if (w.Length == 0 || StopWords.Contains(w)) continue;
                // Light plural folding: "vaccines" ~ "vaccine", "causes" ~ "cause".
                if (w.Length > 4 && w.EndsWith("s") && !w.EndsWith("ss")) w = w.Substring(0, w.Length - 1);
                words.Add(w);
            }
            return words;
        }

        // The preset whose words the spoken topic covers best: score = share of the preset's words heard.
        public Topic NearestPreset(string spoken, out float score)
        {
            score = 0f;
            Topic best = null;
            var heard = new HashSet<string>(Words(spoken));
            if (heard.Count == 0) return null;
            foreach (var topic in topics)
            {
                var words = new HashSet<string>(Words(topic.label));
                if (words.Count == 0) continue;
                int hits = 0;
                foreach (var w in words) if (heard.Contains(w)) hits++;
                float s = hits / (float)words.Count;
                if (s > score) { score = s; best = topic; }
            }
            return best;
        }

        static string Capitalise(string s) =>
            string.IsNullOrEmpty(s) ? "Live room failed" : char.ToUpperInvariant(s[0]) + s.Substring(1).TrimEnd('.');

        void SetStatus(string status) { Status = status; StatusChanged?.Invoke(status); }
        void SetBusy(bool busy) { Busy = busy; BusyChanged?.Invoke(busy); }
    }
}
