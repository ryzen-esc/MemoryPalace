using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace MemoryPalace
{
    // A small panel of topic buttons near the player (pinch near/ray or poke).
    // The panel's front faces its -Z axis (toward the player); the object's origin is the
    // board's centre. Place (and tilt) this object in the scene.
    public class TopicPanel : MonoBehaviour
    {
        public PalaceDirector director;
        [Tooltip("A URP Lit material; each part gets its own tinted copy.")]
        public Material material;
        public TMP_FontAsset font;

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

        readonly List<PanelButton> _buttons = new List<PanelButton>();
        TextMeshPro _status;

        void Start()
        {
            if (director == null) { Debug.LogWarning("[MemoryPalace] TopicPanel has no director."); return; }
            int n = director.topics.Count;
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
                var topic = director.topics[i];
                int row = i / cols, col = i % cols;
                // A short last row is centred.
                int inRow = Mathf.Min(cols, n - row * cols);
                float rowW = inRow * buttonSize.x + (inRow - 1) * buttonGap;
                float x = -rowW / 2f + buttonSize.x / 2f + col * (buttonSize.x + buttonGap);
                float y = gridTop - buttonSize.y / 2f - row * (buttonSize.y + buttonGap);
                var button = PanelButton.Create("Topic: " + topic.label, transform, new Vector3(x, y, 0f),
                    buttonSize, buttonDepth, topic.label, buttonFontSize, material, font);
                button.Pressed += () => director.Choose(topic);
                _buttons.Add(button);
            }

            director.StatusChanged += s => _status.text = s;
            director.BusyChanged += busy => { foreach (var b in _buttons) b.SetEnabled(!busy); };
            _status.text = director.Status;
        }
    }
}
