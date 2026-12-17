using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace MemoryPalace
{
    // A small lectern of topic buttons near the player. Each button is a 3D XRSimpleInteractable,
    // so the existing hand interactors select it with a pinch (near or by ray) or a poke.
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

        static readonly Color BoardColor = new Color(0.16f, 0.18f, 0.22f);
        static readonly Color IdleColor = new Color(0.30f, 0.42f, 0.62f);
        static readonly Color HoverColor = new Color(0.42f, 0.58f, 0.85f);
        static readonly Color PressedColor = new Color(0.95f, 0.75f, 0.30f);
        static readonly Color BusyColor = new Color(0.32f, 0.33f, 0.36f);

        readonly List<Button> _buttons = new List<Button>();
        TextMeshPro _status;

        class Button
        {
            public PalaceDirector.Topic topic;
            public Renderer face;
            public bool hovered;
        }

        void Start()
        {
            if (director == null) { Debug.LogWarning("[MemoryPalace] TopicPanel has no director."); return; }
            int n = director.topics.Count;
            float columnHeight = n * buttonSize.y + (n - 1) * buttonGap;
            float top = columnHeight / 2f;

            var board = MakeBox("Board", transform, new Vector3(0f, 0.06f, buttonDepth),
                new Vector3(buttonSize.x + 0.05f, columnHeight + 0.21f, 0.01f), BoardColor);
            Destroy(board.GetComponent<Collider>()); // only the buttons are interactable

            MakeText("Header", transform, new Vector3(0f, top + 0.045f, 0f), 0.36f, "Pick a topic");
            _status = MakeText("Status", transform, new Vector3(0f, top + 0.115f, 0f), 0.22f, "");
            _status.rectTransform.sizeDelta = new Vector2(buttonSize.x + 0.03f, 0.07f);

            for (int i = 0; i < n; i++)
            {
                var topic = director.topics[i];
                float y = top - buttonSize.y / 2f - i * (buttonSize.y + buttonGap);
                _buttons.Add(MakeButton(topic, new Vector3(0f, y, 0f)));
            }

            director.StatusChanged += s => _status.text = s;
            director.BusyChanged += _ => RefreshColors();
            _status.text = director.Status;
            RefreshColors();
        }

        Button MakeButton(PalaceDirector.Topic topic, Vector3 localPos)
        {
            var go = new GameObject("Topic: " + topic.label);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;

            // Collider first: XRBaseInteractable collects colliders when it is added.
            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(buttonSize.x, buttonSize.y, buttonDepth);
            var face = MakeBox("Face", go.transform, Vector3.zero, col.size, IdleColor);
            Destroy(face.GetComponent<Collider>());
            var label = MakeText("Label", go.transform, new Vector3(0f, 0f, -buttonDepth / 2f - 0.002f), 0.26f, topic.label);
            label.rectTransform.sizeDelta = new Vector2(buttonSize.x - 0.02f, buttonSize.y);

            var button = new Button { topic = topic, face = face.GetComponent<Renderer>() };
            var interactable = go.AddComponent<XRSimpleInteractable>();
            interactable.hoverEntered.AddListener(_ => { button.hovered = true; RefreshColors(); });
            interactable.hoverExited.AddListener(_ => { button.hovered = false; RefreshColors(); });
            interactable.selectEntered.AddListener(_ =>
            {
                if (director.Busy) return;
                button.face.material.color = PressedColor;
                director.Choose(topic);
            });
            return button;
        }

        void RefreshColors()
        {
            foreach (var b in _buttons)
                b.face.material.color = director.Busy ? BusyColor : b.hovered ? HoverColor : IdleColor;
        }

        GameObject MakeBox(string name, Transform parent, Vector3 localPos, Vector3 size, Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            var r = go.GetComponent<Renderer>();
            if (material) r.material = new Material(material);
            r.material.color = color;
            return go;
        }

        TextMeshPro MakeText(string name, Transform parent, Vector3 localPos, float fontSize, string text)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var tmp = go.AddComponent<TextMeshPro>();
            if (font) tmp.font = font;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.rectTransform.sizeDelta = new Vector2(buttonSize.x, 0.06f);
            return tmp; // TMP faces -Z, i.e. toward the player looking along the panel's +Z
        }
    }
}
