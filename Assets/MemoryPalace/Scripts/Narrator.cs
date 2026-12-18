using System;
using System.Collections;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace MemoryPalace
{
    // Demo beat 3: pick up a station's object and the idea is explained "in your ear", with a
    // small text card beside the object so it also works muted. Audio comes from, in order:
    //   1. a bundled clip, Resources/Narration/<key>.mp3 (preset rooms; proxy/scripts/make-narration.mjs),
    //   2. a clip fetched earlier for the same text (this room),
    //   3. the proxy's /speak (live rooms), when a proxy URL is set.
    // Otherwise the card alone. Speech stops when another object is picked up, a recall test
    // starts, a new room is built, or the learner mutes it.
    public class Narrator : MonoBehaviour
    {
        const string MutedPref = "MemoryPalace.NarrationMuted";

        public PalaceBuilder builder;
        public RecallTest test;
        public VoiceService voice;

        [Header("Card")]
        [Tooltip("A URP Lit material for the card's board (gets its own tinted copy).")]
        public Material cardMaterial;
        public TMP_FontAsset font;
        public float cardWidth = 0.40f;
        public float titleFontSize = 0.30f;
        public float summaryFontSize = 0.20f;
        public float padding = 0.018f;
        [Tooltip("Seconds the card stays after the object is released (longer while still speaking).")]
        public float holdAfterRelease = 4f;
        [Tooltip("Card scale = its distance / this, so it keeps the same apparent size (about 22 degrees wide).")]
        public float readableDistance = 1.0f;
        [Tooltip("Nearest and farthest the card sits from the viewer (metres). Keep the far limit in front of the " +
                 "reading stand (0.95 m) so the stand never hides it.")]
        public float minCardDistance = 0.55f;
        public float maxCardDistance = 0.8f;

        public bool Muted { get; private set; }
        public bool Speaking => _source && _source.isPlaying;
        public PalaceStation CurrentStation => _current;
        public event Action<bool> MutedChanged;

        AudioSource _source;
        PalaceStation _current;
        float _releasedAt = -1f;
        int _request;                 // bumps on every new narration; stale downloads are dropped
        Coroutine _fetch;
        readonly Dictionary<string, AudioClip> _fetched = new Dictionary<string, AudioClip>();
        readonly HashSet<PalaceStation> _hooked = new HashSet<PalaceStation>();

        Transform _card;
        Transform _board;
        TextMeshPro _title, _summary;

        void Awake()
        {
            _source = GetComponent<AudioSource>();
            if (!_source) _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f; // "in your ear": head-locked, not placed in the room
            _source.loop = false;
            Muted = PlayerPrefs.GetInt(MutedPref, 0) == 1;
        }

        void OnEnable()
        {
            if (builder) builder.Built += OnBuilt;
            if (test) test.Began += Stop;
        }

        void OnDisable()
        {
            if (builder) builder.Built -= OnBuilt;
            if (test) test.Began -= Stop;
            Stop();
        }

        void Start()
        {
            // The first room may have been built before this subscribed.
            if (builder && builder.Stations.Count > 0) HookStations();
        }

        void OnBuilt(PalaceData _)
        {
            Stop();
            foreach (var clip in _fetched.Values) if (clip) Destroy(clip);
            _fetched.Clear();
            _hooked.Clear();
            HookStations();
        }

        void HookStations()
        {
            foreach (var station in builder.Stations)
            {
                if (!station || _hooked.Contains(station) || !station.ObjectInstance) continue;
                var grab = station.ObjectInstance.GetComponent<XRGrabInteractable>();
                if (!grab) continue;
                var s = station;
                grab.selectEntered.AddListener(_ => OnGrabbed(s));
                grab.selectExited.AddListener(_ => OnReleased(s));
                _hooked.Add(station);
            }
        }

        void OnGrabbed(PalaceStation station)
        {
            if (test && test.Running) return; // the recall test is about remembering, not hearing
            Narrate(station);
        }

        void OnReleased(PalaceStation station)
        {
            if (station == _current) _releasedAt = Time.time;
        }

        // Shows the card for `station` and speaks its idea. Public so tests and tools can call it.
        public void Narrate(PalaceStation station)
        {
            if (!station || station.Idea == null) return;
            bool same = station == _current && (_source.isPlaying || _fetch != null);
            _current = station;
            _releasedAt = -1f;
            ShowCard(station.Idea);
            if (same) return; // picked up again while still explaining: don't restart

            StopAudio();
            string text = NarrationText(station.Idea);
            string key = KeyFor(text);
            int request = ++_request;
            if (Muted)
            {
                Debug.Log($"[MemoryPalace] Narration: station {station.Idea.order} '{station.Idea.title}' (muted, card only)");
                return;
            }

            var bundled = Resources.Load<AudioClip>("Narration/" + key);
            if (bundled) { Play(bundled, station, "bundled"); return; }
            if (_fetched.TryGetValue(key, out var cached) && cached) { Play(cached, station, "fetched earlier"); return; }
            if (voice == null || !voice.Available)
            {
                Debug.Log($"[MemoryPalace] Narration: station {station.Idea.order} '{station.Idea.title}' (no voice set up, card only; key {key})");
                return;
            }
            Debug.Log($"[MemoryPalace] Narration: station {station.Idea.order} '{station.Idea.title}' asking the proxy ({text.Length} chars, key {key})");
            _fetch = StartCoroutine(voice.Speak(text,
                clip =>
                {
                    _fetch = null;
                    _fetched[key] = clip;
                    if (request == _request && !Muted && !(test && test.Running)) Play(clip, station, "proxy");
                },
                error =>
                {
                    _fetch = null;
                    if (request == _request) Debug.LogWarning($"[MemoryPalace] Narration audio unavailable ({error}); card only");
                }));
        }

        void Play(AudioClip clip, PalaceStation station, string source)
        {
            _source.clip = clip;
            _source.Play();
            Debug.Log($"[MemoryPalace] Narration playing: station {station.Idea.order} '{station.Idea.title}', {clip.length:F1}s from {source}");
        }

        public void SetMuted(bool muted)
        {
            if (Muted == muted) return;
            Muted = muted;
            PlayerPrefs.SetInt(MutedPref, muted ? 1 : 0);
            PlayerPrefs.Save();
            if (muted) StopAudio();
            Debug.Log($"[MemoryPalace] Narration {(muted ? "muted" : "unmuted")}");
            MutedChanged?.Invoke(muted);
        }

        // Stops speech and hides the card.
        public void Stop()
        {
            StopAudio();
            _current = null;
            if (_card) _card.gameObject.SetActive(false);
        }

        void StopAudio()
        {
            _request++;
            if (_fetch != null) { StopCoroutine(_fetch); _fetch = null; }
            if (_source && _source.isPlaying) _source.Stop();
        }

        void LateUpdate()
        {
            if (!_card || !_card.gameObject.activeSelf) return;
            if (!_current || !_current.ObjectInstance || !_current.ObjectInstance.activeInHierarchy) { _card.gameObject.SetActive(false); return; }
            if (_releasedAt >= 0f && Time.time - _releasedAt > holdAfterRelease && !_source.isPlaying && _fetch == null)
            {
                _card.gameObject.SetActive(false);
                return;
            }
            PlaceCard();
        }

        // Just above the object as the viewer sees it, but at a comfortable reading distance
        // (minCardDistance..maxCardDistance, so always in front of the reading stand and the
        // station labels), facing the viewer and scaled to a constant apparent size.
        void PlaceCard()
        {
            var cam = Camera.main;
            var obj = _current.ObjectInstance;
            Vector3 top = obj.transform.position;
            var renderers = obj.GetComponentsInChildren<Renderer>();
            if (renderers.Length > 0)
            {
                var b = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                top = new Vector3(b.center.x, b.max.y, b.center.z);
            }
            float h = _board.localScale.y;
            if (!cam)
            {
                _card.localScale = Vector3.one;
                _card.position = top + Vector3.up * (0.04f + h / 2f);
                return;
            }
            Vector3 eye = cam.transform.position;
            Vector3 toTop = top - eye;
            float objectDistance = toTop.magnitude;
            if (objectDistance < 1e-4f) return;
            float d = Mathf.Clamp(objectDistance - 0.1f, minCardDistance, maxCardDistance);
            float scale = Mathf.Clamp(d / Mathf.Max(0.1f, readableDistance), 0.4f, 1.8f);
            _card.localScale = Vector3.one * scale;
            // The point on the eye-to-object-top line at the card's distance, then up by half the card.
            Vector3 anchor = eye + toTop / objectDistance * d;
            _card.position = anchor + Vector3.up * (h * scale / 2f + 0.02f * scale);
            Vector3 away = _card.position - eye;
            away.y *= 0.5f; // stay mostly upright
            if (away.sqrMagnitude > 1e-6f) _card.rotation = Quaternion.LookRotation(away, Vector3.up);
        }

        void ShowCard(IdeaData idea)
        {
            if (!_card) BuildCard();
            _title.text = $"{idea.order}. {idea.title}";
            _summary.text = idea.summary ?? "";
            // Fit the board to the text.
            float inner = cardWidth - 2f * padding;
            float titleH = _title.GetPreferredValues(_title.text, inner, 0f).y;
            float summaryH = string.IsNullOrEmpty(_summary.text) ? 0f : _summary.GetPreferredValues(_summary.text, inner, 0f).y;
            float gap = summaryH > 0f ? 0.008f : 0f;
            float boardH = padding * 2f + titleH + gap + summaryH;
            _board.localScale = new Vector3(cardWidth, boardH, 0.006f);
            _title.rectTransform.sizeDelta = new Vector2(inner, titleH);
            _summary.rectTransform.sizeDelta = new Vector2(inner, summaryH);
            float y = boardH / 2f - padding;
            _title.transform.localPosition = new Vector3(0f, y - titleH / 2f, 0f);
            _summary.transform.localPosition = new Vector3(0f, y - titleH - gap - summaryH / 2f, 0f);
            _card.gameObject.SetActive(true);
            PlaceCard();
        }

        void BuildCard()
        {
            _card = new GameObject("Narration Card").transform; // scene root: survives PalaceBuilder.Clear()
            _board = PanelKit.Box("Board", _card, new Vector3(0f, 0f, 0.006f), new Vector3(cardWidth, 0.1f, 0.006f),
                new Color(0.11f, 0.12f, 0.15f), cardMaterial).transform;
            var r = _board.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _title = PanelKit.Text("Title", _card, Vector3.zero, titleFontSize, "", new Vector2(cardWidth, 0.04f), font);
            _title.fontStyle = FontStyles.Bold;
            _title.color = new Color(1f, 0.86f, 0.55f);
            _summary = PanelKit.Text("Summary", _card, Vector3.zero, summaryFontSize, "", new Vector2(cardWidth, 0.1f), font);
            _summary.alignment = TextAlignmentOptions.TopLeft;
            _card.gameObject.SetActive(false);
        }

        void OnDestroy()
        {
            if (_card) Destroy(_card.gameObject);
            foreach (var clip in _fetched.Values) if (clip) Destroy(clip);
        }

        // ---- Narration text and its clip key (shared with proxy/scripts/make-narration.mjs) ----

        static readonly Regex Spaces = new Regex(@"\s+");

        // "<title>. <summary>" (no extra full stop when the title already ends a sentence).
        public static string NarrationText(IdeaData idea)
        {
            string title = Spaces.Replace(idea?.title ?? "", " ").Trim();
            string summary = Spaces.Replace(idea?.summary ?? "", " ").Trim();
            if (summary.Length == 0) return title;
            if (title.Length == 0) return summary;
            char last = title[title.Length - 1];
            return last == '.' || last == '!' || last == '?' ? title + " " + summary : title + ". " + summary;
        }

        // First 16 hex digits of SHA-256(UTF-8 text): the bundled clip's file name.
        public static string KeyFor(string text)
        {
            using (var sha = SHA256.Create())
            {
                var hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
                var sb = new StringBuilder(16);
                for (int i = 0; i < 8; i++) sb.Append(hash[i].ToString("x2"));
                return sb.ToString();
            }
        }
    }
}
