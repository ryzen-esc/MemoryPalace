using ByteDance.PICO.XR;
using UnityEngine;

namespace MemoryPalace
{
    // PXR_Hand keeps drawing the last pose it received, so a hand that stops being
    // tracked stays frozen in view. Hide its mesh using the same rule PICO's own
    // XR Hands provider uses: joint data available AND isActive != 0.
    // The aim ray is left alone: PXR_Hand already toggles it from the aim state.
    [RequireComponent(typeof(PXR_Hand))]
    public class HideHandWhenUntracked : MonoBehaviour
    {
        [Tooltip("Seconds without tracking before the hand mesh hides (avoids flicker).")]
        public float hideDelay = 0.2f;

        PXR_Hand _hand;
        Renderer[] _renderers;
        HandJointLocations _locations = new HandJointLocations();
        float _lastTracked = float.NegativeInfinity;
        bool _visible = true;

        void Awake()
        {
            _hand = GetComponent<PXR_Hand>();
            // Basemesh is the wrist bone; the visible hand is a sibling SkinnedMeshRenderer
            // skinned to that skeleton. Pick those, which leaves the aim-ray mesh alone.
            var skeleton = _hand.Basemesh;
            var list = new System.Collections.Generic.List<Renderer>();
            foreach (var smr in GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (skeleton == null || (smr.rootBone != null && (smr.rootBone == skeleton || smr.rootBone.IsChildOf(skeleton))))
                    list.Add(smr);
            _renderers = list.ToArray();
            SetVisible(false); // nothing is tracked until the first valid frame
        }

        void LateUpdate()
        {
            bool tracked = PXR_HandTracking.GetJointLocations(_hand.handType, ref _locations)
                           && _locations.isActive != 0U;
            if (tracked) _lastTracked = Time.unscaledTime;
            bool show = tracked || Time.unscaledTime - _lastTracked < hideDelay;
            if (show != _visible) SetVisible(show);
        }

        void SetVisible(bool visible)
        {
            _visible = visible;
            foreach (var r in _renderers)
                if (r != null) r.enabled = visible;
        }
    }
}
