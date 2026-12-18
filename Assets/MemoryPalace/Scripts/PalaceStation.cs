using System.Collections;
using UnityEngine;

namespace MemoryPalace
{
    // One stop on the walking route: a plinth, the idea's object and its label.
    public class PalaceStation : MonoBehaviour
    {
        static readonly Color CorrectColor = new Color(0.3f, 0.9f, 0.5f);
        static readonly Color WrongColor = new Color(0.9f, 0.35f, 0.3f);
        static readonly Color HighlightEmission = new Color(0.95f, 0.70f, 0.20f);
        static readonly Color HighlightLabel = new Color(1f, 0.82f, 0.35f);

        public IdeaData Idea { get; private set; }
        public GameObject ObjectInstance { get; private set; }
        public bool Recalled { get; private set; }
        public bool Hidden { get; private set; }

        Renderer _plinth;
        TMPro.TextMeshPro _label;
        string _fullLabel;
        Color _baseColor, _labelColor = Color.white;
        GameObject _beacon;
        Material _beaconMaterial;
        Color _beaconColor;
        bool _highlighted;
        Color _verdictEmission = Color.black; // kept after the verdict, restored when the highlight ends
        float _appearStart = -1f, _appearDuration = 0.6f;
        Vector3 _targetScale;
        Coroutine _hiding;

        public void Init(IdeaData idea, GameObject obj, Renderer plinth, TMPro.TextMeshPro label, GameObject beacon, float appearDelay)
        {
            Idea = idea;
            ObjectInstance = obj;
            _plinth = plinth;
            _label = label;
            _fullLabel = label ? label.text : idea.title;
            if (label) _labelColor = label.color;
            _beacon = beacon;
            if (beacon)
            {
                _beaconMaterial = beacon.GetComponent<Renderer>().sharedMaterial;
                _beaconColor = _beaconMaterial.GetColor("_BaseColor");
            }
            _baseColor = plinth.material.color;
            _targetScale = obj.transform.localScale;
            obj.transform.localScale = Vector3.zero;
            _appearStart = Time.time + appearDelay;
        }

        void Update()
        {
            if (_highlighted) Pulse();
            if (_appearStart < 0f || ObjectInstance == null) return;
            float t = Mathf.Clamp01((Time.time - _appearStart) / _appearDuration);
            // Ease-out-back so objects "pop" into place.
            float s = 1f + 2.70158f * Mathf.Pow(t - 1f, 3) + 1.70158f * Mathf.Pow(t - 1f, 2);
            ObjectInstance.transform.localScale = _targetScale * (t <= 0f ? 0f : s);
            if (t >= 1f) _appearStart = -1f;
        }

        // Hidden: the object goes (shrinking away when animated) and the label shows only the
        // station number, so the plinths and route stay readable without giving answers away.
        // Shown again: the object pops back in and the full label returns.
        public void SetHidden(bool hidden, bool animate = false)
        {
            Hidden = hidden;
            UpdateLabel();
            if (ObjectInstance == null) return;
            if (_hiding != null) { StopCoroutine(_hiding); _hiding = null; }

            if (hidden)
            {
                _appearStart = -1f;
                if (animate && ObjectInstance.activeSelf && isActiveAndEnabled) _hiding = StartCoroutine(ShrinkAway());
                else ObjectInstance.SetActive(false);
            }
            else if (!ObjectInstance.activeSelf || ObjectInstance.transform.localScale.x < _targetScale.x * 0.99f)
            {
                ObjectInstance.transform.localScale = Vector3.zero;
                ObjectInstance.SetActive(true);
                if (animate) _appearStart = Time.time;
                else ObjectInstance.transform.localScale = _targetScale;
            }
        }

        IEnumerator ShrinkAway()
        {
            var tr = ObjectInstance.transform;
            Vector3 from = tr.localScale;
            for (float t = 0f; t < 1f; t += Time.deltaTime / 0.3f)
            {
                tr.localScale = Vector3.Lerp(from, Vector3.zero, t * t);
                yield return null;
            }
            tr.localScale = _targetScale; // ready for the next reveal
            ObjectInstance.SetActive(false);
            _hiding = null;
        }

        // Marks the station being tested, visible from anywhere in the hall: a pulsing gold
        // glow on the plinth, a column of light above it and a gold "?" label.
        public void SetHighlight(bool on)
        {
            _highlighted = on;
            if (_beacon) _beacon.SetActive(on);
            _plinth.material.EnableKeyword("_EMISSION");
            if (on) Pulse();
            else _plinth.material.SetColor("_EmissionColor", _verdictEmission);
            UpdateLabel();
        }

        void Pulse()
        {
            float k = 0.5f + 0.5f * Mathf.Sin(Time.time * 4f); // ~0.6 pulses a second
            _plinth.material.SetColor("_EmissionColor", HighlightEmission * Mathf.Lerp(0.35f, 0.9f, k));
            if (_beaconMaterial)
            {
                var c = _beaconColor;
                c.a *= Mathf.Lerp(0.55f, 1f, k);
                _beaconMaterial.SetColor("_BaseColor", c);
            }
        }

        void UpdateLabel()
        {
            if (!_label) return;
            _label.text = !Hidden ? _fullLabel : _highlighted ? $"{Idea.order}  ?" : Idea.order.ToString();
            _label.color = _highlighted ? HighlightLabel : _labelColor;
        }

        // Reveal with the verdict: object back on its plinth, plinth green or red.
        public void MarkRecalled(bool correct)
        {
            Recalled = correct;
            SetHidden(false, animate: true);
            _plinth.material.color = correct ? CorrectColor : WrongColor;
            _verdictEmission = _plinth.material.color * (correct ? 0.6f : 0.35f);
            _plinth.material.EnableKeyword("_EMISSION");
            _plinth.material.SetColor("_EmissionColor", _verdictEmission);
        }

        public void ResetVisual()
        {
            Recalled = false;
            _verdictEmission = Color.black;
            _plinth.material.color = _baseColor;
            _plinth.material.SetColor("_EmissionColor", Color.black);
        }
    }
}
