using System.Collections.Generic;
using TMPro;
using UnityEngine;

namespace MemoryPalace
{
    // A small panel of topic buttons near the player (pinch near/ray or poke).
    // The panel faces the player along its +Z axis; place this object in the scene.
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

        readonly List<PanelButton> _buttons = new List<PanelButton>();
        TextMeshPro _status;

        void Start()
        {
            if (director == null) { Debug.LogWarning("[MemoryPalace] TopicPanel has no director."); return; }
            int n = director.topics.Count;
            float columnHeight = n * buttonSize.y + (n - 1) * buttonGap;
            float top = columnHeight / 2f;

            PanelKit.Box("Board", transform, new Vector3(0f, 0.06f, buttonDepth),
                new Vector3(buttonSize.x + 0.05f, columnHeight + 0.21f, 0.01f), PanelKit.BoardColor, material);
            PanelKit.Text("Header", transform, new Vector3(0f, top + 0.045f, 0f), 0.36f, "Pick a topic",
                new Vector2(buttonSize.x, 0.06f), font);
            _status = PanelKit.Text("Status", transform, new Vector3(0f, top + 0.115f, 0f), 0.22f, "",
                new Vector2(buttonSize.x + 0.03f, 0.07f), font);

            for (int i = 0; i < n; i++)
            {
                var topic = director.topics[i];
                float y = top - buttonSize.y / 2f - i * (buttonSize.y + buttonGap);
                var button = PanelButton.Create("Topic: " + topic.label, transform, new Vector3(0f, y, 0f),
                    buttonSize, buttonDepth, topic.label, 0.26f, material, font);
                button.Pressed += () => director.Choose(topic);
                _buttons.Add(button);
            }

            director.StatusChanged += s => _status.text = s;
            director.BusyChanged += busy => { foreach (var b in _buttons) b.SetEnabled(!busy); };
            _status.text = director.Status;
        }
    }
}
