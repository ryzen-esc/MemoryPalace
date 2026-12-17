using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace MemoryPalace
{
    // Lets the learner pick a station object up to look at it, then glides it back
    // onto its plinth after release, so the room always matches the walking route.
    [RequireComponent(typeof(XRGrabInteractable))]
    public class ReturnToPlinth : MonoBehaviour
    {
        [Tooltip("Seconds after release before the object starts moving back.")]
        public float delay = 0.6f;
        [Tooltip("Seconds the glide back to the plinth takes.")]
        public float duration = 0.5f;

        XRGrabInteractable _grab;
        Transform _homeParent;
        Vector3 _homePosition;
        Quaternion _homeRotation;
        bool _hasHome;
        Coroutine _returning;

        public bool IsHeld => _grab != null && _grab.isSelected;

        // Record the current local pose as the resting place. Call once the object
        // sits on its plinth.
        public void SetHome()
        {
            _homeParent = transform.parent;
            _homePosition = transform.localPosition;
            _homeRotation = transform.localRotation;
            _hasHome = true;
        }

        void Awake() => _grab = GetComponent<XRGrabInteractable>();

        void OnEnable()
        {
            _grab.selectEntered.AddListener(OnGrabbed);
            _grab.selectExited.AddListener(OnReleased);
        }

        void OnDisable()
        {
            _grab.selectEntered.RemoveListener(OnGrabbed);
            _grab.selectExited.RemoveListener(OnReleased);
            // Hidden (e.g. by the recall test) or destroyed: be back home when shown again.
            _returning = null;
            SnapHome();
        }

        void OnGrabbed(SelectEnterEventArgs args)
        {
            if (_returning != null) { StopCoroutine(_returning); _returning = null; }
        }

        void OnReleased(SelectExitEventArgs args)
        {
            if (!_hasHome || !isActiveAndEnabled) return;
            if (_returning != null) StopCoroutine(_returning);
            _returning = StartCoroutine(GlideHome());
        }

        IEnumerator GlideHome()
        {
            yield return new WaitForSeconds(delay);
            if (_homeParent == null) yield break;
            if (transform.parent != _homeParent) transform.SetParent(_homeParent, true);

            Vector3 fromPos = transform.localPosition;
            Quaternion fromRot = transform.localRotation;
            for (float t = 0f; t < 1f; t += Time.deltaTime / Mathf.Max(0.01f, duration))
            {
                float e = 1f - Mathf.Pow(1f - t, 3f); // ease-out
                transform.localPosition = Vector3.Lerp(fromPos, _homePosition, e);
                transform.localRotation = Quaternion.Slerp(fromRot, _homeRotation, e);
                yield return null;
            }
            transform.localPosition = _homePosition;
            transform.localRotation = _homeRotation;
            _returning = null;
        }

        void SnapHome()
        {
            if (!_hasHome || _homeParent == null) return;
            if (transform.parent != _homeParent) transform.SetParent(_homeParent, true);
            transform.localPosition = _homePosition;
            transform.localRotation = _homeRotation;
        }
    }
}
