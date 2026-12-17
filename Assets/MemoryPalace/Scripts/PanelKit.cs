using TMPro;
using UnityEngine;

namespace MemoryPalace
{
    // Shared look and parts for the world-space panels (topics, recall test). Panels face the
    // player along their +Z axis; TextMeshPro reads correctly from that side.
    public static class PanelKit
    {
        public static readonly Color BoardColor = new Color(0.16f, 0.18f, 0.22f);
        public static readonly Color IdleColor = new Color(0.30f, 0.42f, 0.62f);
        public static readonly Color AccentColor = new Color(0.25f, 0.55f, 0.45f);
        public static readonly Color HoverColor = new Color(0.42f, 0.58f, 0.85f);
        public static readonly Color PressedColor = new Color(0.95f, 0.75f, 0.30f);
        public static readonly Color DisabledColor = new Color(0.32f, 0.33f, 0.36f);

        public static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 size, Color color, Material material)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = size;
            UnityEngine.Object.Destroy(go.GetComponent<Collider>());
            var r = go.GetComponent<Renderer>();
            if (material) r.material = new Material(material);
            r.material.color = color;
            return go;
        }

        public static TextMeshPro Text(string name, Transform parent, Vector3 localPos, float fontSize, string text,
            Vector2 size, TMP_FontAsset font)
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
            tmp.rectTransform.sizeDelta = size;
            return tmp;
        }
    }
}
