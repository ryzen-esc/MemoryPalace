using UnityEngine;

namespace MemoryPalace
{
    // One stop on the walking route: a plinth, the idea's object and its label.
    public class PalaceStation : MonoBehaviour
    {
        public IdeaData Idea { get; private set; }
        public GameObject ObjectInstance { get; private set; }
        public bool Recalled { get; private set; }

        Renderer _plinth;
        TMPro.TextMeshPro _label;
        Color _baseColor;
        float _appearStart = -1f, _appearDuration = 0.6f;
        Vector3 _targetScale;

        public void Init(IdeaData idea, GameObject obj, Renderer plinth, TMPro.TextMeshPro label, float appearDelay)
        {
            Idea = idea;
            ObjectInstance = obj;
            _plinth = plinth;
            _label = label;
            _baseColor = plinth.material.color;
            _targetScale = obj.transform.localScale;
            obj.transform.localScale = Vector3.zero;
            _appearStart = Time.time + appearDelay;
        }

        void Update()
        {
            if (_appearStart < 0f || ObjectInstance == null) return;
            float t = Mathf.Clamp01((Time.time - _appearStart) / _appearDuration);
            // Ease-out-back so objects "pop" into place.
            float s = 1f + 2.70158f * Mathf.Pow(t - 1f, 3) + 1.70158f * Mathf.Pow(t - 1f, 2);
            ObjectInstance.transform.localScale = _targetScale * (t <= 0f ? 0f : s);
            if (t >= 1f) _appearStart = -1f;
        }

        public void SetHidden(bool hidden)
        {
            if (ObjectInstance) ObjectInstance.SetActive(!hidden);
            if (_label) _label.gameObject.SetActive(!hidden);
        }

        public void MarkRecalled(bool correct)
        {
            Recalled = correct;
            SetHidden(false);
            _plinth.material.color = correct ? new Color(0.3f, 0.9f, 0.5f) : new Color(0.9f, 0.35f, 0.3f);
            _plinth.material.EnableKeyword("_EMISSION");
            _plinth.material.SetColor("_EmissionColor", _plinth.material.color * (correct ? 1.5f : 0.6f));
        }

        public void ResetVisual()
        {
            Recalled = false;
            _plinth.material.color = _baseColor;
            _plinth.material.SetColor("_EmissionColor", Color.black);
        }
    }
}
