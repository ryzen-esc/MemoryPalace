using System;
using TMPro;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace MemoryPalace
{
    // A pressable 3D button: BoxCollider + XRSimpleInteractable, so the hand interactors
    // press it with a pinch (near or by ray) or a poke.
    public class PanelButton : MonoBehaviour
    {
        public event Action Pressed;
        public string Label => _label ? _label.text : "";
        public bool Enabled => _enabled;

        Renderer _face;
        TextMeshPro _label;
        Color _idle = PanelKit.IdleColor;
        bool _hovered, _enabled = true;

        public static PanelButton Create(string name, Transform parent, Vector3 localPos, Vector2 size, float depth,
            string text, float fontSize, Material material, TMP_FontAsset font)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            // Collider first: XRBaseInteractable collects colliders when it is added.
            var col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(size.x, size.y, depth);

            var button = go.AddComponent<PanelButton>();
            button._face = PanelKit.Box("Face", go.transform, Vector3.zero, col.size, PanelKit.IdleColor, material).GetComponent<Renderer>();
            button._label = PanelKit.Text("Label", go.transform, new Vector3(0f, 0f, -depth / 2f - 0.002f), fontSize, text,
                new Vector2(size.x - 0.02f, size.y), font);

            var interactable = go.AddComponent<XRSimpleInteractable>();
            interactable.hoverEntered.AddListener(_ => { button._hovered = true; button.Refresh(); });
            interactable.hoverExited.AddListener(_ => { button._hovered = false; button.Refresh(); });
            interactable.selectEntered.AddListener(_ => button.Press());
            return button;
        }

        // Also what a pinch does; public so tests and tools can press it.
        public void Press()
        {
            if (!_enabled || !gameObject.activeInHierarchy) return;
            _face.material.color = PanelKit.PressedColor;
            Pressed?.Invoke();
        }

        public void SetLabel(string text) { if (_label) _label.text = text; }
        public void SetIdleColor(Color c) { _idle = c; Refresh(); }
        public void SetEnabled(bool enabled) { _enabled = enabled; Refresh(); }

        void OnDisable() => _hovered = false; // a hidden button must not stay highlighted

        void Refresh()
        {
            if (_face) _face.material.color = !_enabled ? PanelKit.DisabledColor : _hovered ? PanelKit.HoverColor : _idle;
        }
    }
}
