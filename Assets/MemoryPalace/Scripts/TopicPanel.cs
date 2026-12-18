using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace MemoryPalace
{
    // A small panel of topic buttons near the player (pinch near/ray or poke), plus, when a
    // MicCapture and VoiceService are set, a "Say a topic" button in the grid's last cell and
    // a voice on/off toggle in the header for the narration.
    // The panel's front faces its -Z axis (toward the player); the object's origin is the
    // board's centre. Place (and tilt) this object in the scene.
    public class TopicPanel : MonoBehaviour
    {
        public PalaceDirector director;
        [Tooltip("A URP Lit material; each part gets its own tinted copy.")]
        public Material material;
        public TMP_FontAsset font;

        [Header("Voice (optional)")]
        public MicCapture mic;
        public VoiceService voice;
        public Narrator narrator;

        [Header("Layout (metres)")]
        public Vector2 buttonSize = new Vector2(0.30f, 0.055f);
        public float buttonGap = 0.012f;
        public float buttonDepth = 0.025f;
        [Min(1)] public int columns = 1;
        [Tooltip("Space above the buttons for the header and the status line.")]
        public float headerHeight = 0.12f;
        public float margin = 0.02f;
        public float buttonFontSize = 0.26f;
        public float statusFontSize = 0.2f;
        public Vector2 toggleSize = new Vector2(0.085f, 0.03f);

        static readonly Color ListeningColor = new Color(0.80f, 0.22f, 0.22f);
        const string MicLabel = "Say a topic";

        readonly List<PanelButton> _buttons = new List<PanelButton>();
        TextMeshPro _status;
        PanelButton _micButton, _voiceToggle;
        bool _voiceBusy; // listening or transcribing
        Coroutine _spoken;

        public bool HasMic => mic != null;

        void Start()
        {
            if (director == null) { Debug.LogWarning("[MemoryPalace] TopicPanel has no director."); return; }
            int topicCount = director.topics.Count;
            int n = topicCount + (HasMic ? 1 : 0);
            int cols = Mathf.Clamp(columns, 1, Mathf.Max(1, n));
            int rows = Mathf.CeilToInt(n / (float)cols);
            float gridW = cols * buttonSize.x + (cols - 1) * buttonGap;
            float gridH = rows * buttonSize.y + (rows - 1) * buttonGap;
            float boardH = gridH + headerHeight + 2f * margin, boardW = gridW + 2f * margin;
            float top = boardH / 2f - margin, gridTop = top - headerHeight;

            PanelKit.Box("Board", transform, new Vector3(0f, 0f, buttonDepth),
                new Vector3(boardW, boardH, 0.01f), PanelKit.BoardColor, material);
            PanelKit.Text("Header", transform, new Vector3(0f, top - 0.022f, 0f), 0.32f, "Pick a topic",
                new Vector2(gridW, 0.045f), font);
            _status = PanelKit.Text("Status", transform, new Vector3(0f, gridTop + (headerHeight - 0.045f) / 2f, 0f),
                statusFontSize, "", new Vector2(gridW, headerHeight - 0.05f), font);

            for (int i = 0; i < n; i++)
            {
                int row = i / cols, col = i % cols;
                // A short last row is centred.
                int inRow = Mathf.Min(cols, n - row * cols);
                float rowW = inRow * buttonSize.x + (inRow - 1) * buttonGap;
                float x = -rowW / 2f + buttonSize.x / 2f + col * (buttonSize.x + buttonGap);
                float y = gridTop - buttonSize.y / 2f - row * (buttonSize.y + buttonGap);
                if (i < topicCount)
                {
                    var topic = director.topics[i];
                    var button = PanelButton.Create("Topic: " + topic.label, transform, new Vector3(x, y, 0f),
                        buttonSize, buttonDepth, topic.label, buttonFontSize, material, font);
                    button.Pressed += () => director.Choose(topic);
                    _buttons.Add(button);
                }
                else
                {
                    _micButton = PanelButton.Create("Mic", transform, new Vector3(x, y, 0f),
                        buttonSize, buttonDepth, MicLabel, buttonFontSize, material, font);
                    _micButton.SetIdleColor(PanelKit.AccentColor);
                    _micButton.Pressed += OnMicPressed;
                }
            }

            if (narrator != null)
            {
                // Top-right corner of the header, beside "Pick a topic".
                var pos = new Vector3(gridW / 2f - toggleSize.x / 2f, top - 0.022f, 0f);
                _voiceToggle = PanelButton.Create("Voice Toggle", transform, pos, toggleSize, buttonDepth * 0.6f,
                    "", 0.13f, material, font);
                _voiceToggle.Pressed += () => narrator.SetMuted(!narrator.Muted);
                narrator.MutedChanged += _ => RefreshToggle();
                RefreshToggle();
            }

            director.StatusChanged += s => _status.text = s;
            director.BusyChanged += _ => RefreshButtons();
            _status.text = director.Status;
            RefreshButtons();
        }

        void RefreshToggle()
        {
            if (!_voiceToggle) return;
            _voiceToggle.SetLabel(narrator.Muted ? "Voice off" : "Voice on");
            _voiceToggle.SetIdleColor(narrator.Muted ? PanelKit.DisabledColor : PanelKit.AccentColor);
        }

        void RefreshButtons()
        {
            bool busy = director.Busy || _voiceBusy;
            foreach (var b in _buttons) b.SetEnabled(!busy);
            if (_micButton)
            {
                bool listening = mic != null && mic.Listening;
                // While listening the button stays pressable: a second pinch stops the recording.
                _micButton.SetEnabled(listening || !busy);
                _micButton.SetIdleColor(listening ? ListeningColor : PanelKit.AccentColor);
                _micButton.SetLabel(listening ? "Listening... (stop)" : _voiceBusy ? "Understanding..." : MicLabel);
            }
        }

        void OnMicPressed()
        {
            if (mic != null && mic.Listening) { mic.Stop(); return; }
            if (director.Busy || _voiceBusy) return;
            if (voice == null || !voice.Available)
            {
                Debug.Log("[MemoryPalace] Mic pressed, but no voice service is set up");
                _status.text = "Spoken topics need a live connection.\nPick a topic below.";
                return;
            }
            _spoken = StartCoroutine(SpokenTopic(null));
        }

        // Runs the spoken-topic flow on a recording made elsewhere (tests, tools): skips the microphone.
        public void SubmitRecording(byte[] wav)
        {
            if (director.Busy || _voiceBusy || voice == null || !voice.Available) return;
            _spoken = StartCoroutine(SpokenTopic(wav));
        }

        IEnumerator SpokenTopic(byte[] wav)
        {
            _voiceBusy = true;
            if (narrator) narrator.Stop(); // don't record the narration
            try
            {
                if (wav == null)
                {
                    bool allowed = MicCapture.HasPermission;
                    if (!allowed)
                    {
                        _status.text = "Allow the microphone to say a topic.";
                        yield return mic.EnsurePermission(ok => allowed = ok);
                        if (!allowed) { _status.text = "Microphone not allowed.\nPick a topic below."; yield break; }
                    }
                    string micError = null;
                    _status.text = "Listening... say a topic.";
                    var capture = StartCoroutine(mic.Capture(bytes => wav = bytes, e => micError = e));
                    yield return null; // mic.Listening is now true
                    RefreshButtons();
                    yield return capture;
                    if (micError != null) { _status.text = Sentence(micError) + "\nTry again, or pick a topic below."; yield break; }
                }

                RefreshButtons();
                _status.text = "Understanding...";
                string heard = null, error = null;
                yield return voice.Transcribe(wav, t => heard = t, e => error = e);
                if (error != null) { _status.text = Sentence(error) + "\nPick a topic below."; yield break; }
                Debug.Log($"[MemoryPalace] Heard: '{heard}'");
                if (string.IsNullOrWhiteSpace(heard)) { _status.text = "Didn't catch that. Try again."; yield break; }
                _voiceBusy = false;
                director.ChooseSpoken(heard);
            }
            finally
            {
                _voiceBusy = false;
                _spoken = null;
                RefreshButtons();
            }
        }

        static string Sentence(string s) =>
            string.IsNullOrEmpty(s) ? "Something went wrong." : char.ToUpperInvariant(s[0]) + s.Substring(1).TrimEnd('.') + ".";
    }
}
