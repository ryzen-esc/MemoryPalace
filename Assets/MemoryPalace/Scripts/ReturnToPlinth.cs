using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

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
        [Tooltip("Release the object if the hand holding it stops being tracked for this long (seconds). " +
                 "PICO's hand input device keeps its last pinch state when a hand is lost, so without this " +
                 "an object can stay stuck in mid-air. Hands-only app: controllers are not checked.")]
        public float releaseWhenHandLostAfter = 0.3f;

        static readonly List<XRHandSubsystem> s_HandSubsystems = new List<XRHandSubsystem>();
        IXRSelectInteractor _holder;
        float _handLostSince = -1f;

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
            _holder = args.interactorObject;
            _handLostSince = -1f;
        }

        void Update()
        {
            if (_holder == null || !_grab.isSelected) return;
            if (IsHandTracked(_holder.handedness)) { _handLostSince = -1f; return; }
            if (_handLostSince < 0f) { _handLostSince = Time.unscaledTime; return; }
            if (Time.unscaledTime - _handLostSince >= releaseWhenHandLostAfter && _grab.interactionManager != null)
                _grab.interactionManager.CancelInteractableSelection((IXRSelectInteractable)_grab); // -> OnReleased
        }

        // True when tracking state is unknown (no running XR Hands subsystem, e.g. in the Editor),
        // so the object is only force-released on positive evidence that the hand is gone.
        static bool IsHandTracked(InteractorHandedness handedness)
        {
            if (handedness == InteractorHandedness.None) return true;
            s_HandSubsystems.Clear();
            SubsystemManager.GetSubsystems(s_HandSubsystems);
            foreach (var hands in s_HandSubsystems)
                if (hands.running)
                    return handedness == InteractorHandedness.Left ? hands.leftHand.isTracked : hands.rightHand.isTracked;
            return true;
        }

        void OnReleased(SelectExitEventArgs args)
        {
            _holder = null;
            _handLostSince = -1f;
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
