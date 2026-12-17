using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

namespace MemoryPalace
{
    // Builds a room from PalaceData: stations on an arc around the player, walked
    // clockwise starting from the "door" on the player's left. Unity owns layout;
    // the AI only decides order, objects and wording.
    public class PalaceBuilder : MonoBehaviour
    {
        [Header("Content")]
        [Tooltip("Palace JSON used when no live result is supplied (demo/offline).")]
        public TextAsset fallbackPalace;
        public ObjectLibrary library;

        [Header("Layout (metres)")]
        public float radius = 1.6f;
        [Tooltip("Arc the stations span, in degrees, centred in front of the player.")]
        public float arcDegrees = 240f;
        public float plinthHeight = 0.9f;
        public float objectSize = 0.35f;
        public float appearStagger = 0.45f;

        [Header("Interaction")]
        [Tooltip("Let the learner pinch-grab station objects; released objects glide back to their plinth.")]
        public bool grabbableObjects = true;

        [Header("Debug")]
        [Tooltip("Log once, a few seconds after building, whether station shaders are supported and renderers visible (logcat tag Unity).")]
        public bool logRenderCheck = true;

        [Header("Look")]
        public Material plinthMaterial;
        public Material placeholderMaterial;
        public TMPro.TMP_FontAsset labelFont;

        public PalaceData Current { get; private set; }
        public IReadOnlyList<PalaceStation> Stations => _stations;
        public event System.Action<PalaceData> Built;

        readonly List<PalaceStation> _stations = new List<PalaceStation>();
        TMPro.TextMeshPro _titleText;

        void Start()
        {
            if (fallbackPalace != null) Build(PalaceData.FromJson(fallbackPalace.text));
        }

        public void Build(PalaceData data)
        {
            Clear();
            Current = data;
            int n = data.ideas.Length;
            // Walk clockwise from the left end of the arc to the right end.
            float start = -arcDegrees / 2f, step = n > 1 ? arcDegrees / (n - 1) : 0f;

            for (int i = 0; i < n; i++)
            {
                float yaw = start + step * i;
                Vector3 dir = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
                var station = new GameObject($"Station {data.ideas[i].order}: {data.ideas[i].title}");
                station.transform.SetParent(transform, false);
                station.transform.localPosition = dir * radius;
                station.transform.localRotation = Quaternion.LookRotation(-dir, Vector3.up); // face the player

                var plinth = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                plinth.name = "Plinth";
                plinth.transform.SetParent(station.transform, false);
                plinth.transform.localScale = new Vector3(0.45f, plinthHeight / 2f, 0.45f);
                plinth.transform.localPosition = new Vector3(0f, plinthHeight / 2f, 0f);
                var plinthRenderer = plinth.GetComponent<Renderer>();
                if (plinthMaterial) plinthRenderer.material = new Material(plinthMaterial);

                var obj = SpawnObject(data.ideas[i].@object, station.transform);
                var label = MakeText(station.transform, $"{data.ideas[i].order}. {data.ideas[i].title}",
                    new Vector3(0f, plinthHeight + objectSize * 1.6f, 0f), 0.6f);

                var comp = station.AddComponent<PalaceStation>();
                comp.Init(data.ideas[i], obj, plinthRenderer, label, appearStagger * i);
                _stations.Add(comp);
            }

            _titleText = MakeText(transform, data.title, new Vector3(0f, 2.3f, radius + 0.4f), 1.4f);
            _titleText.transform.localRotation = Quaternion.identity;
            Built?.Invoke(data);
            if (logRenderCheck) StartCoroutine(LogRenderCheck());
        }

        System.Collections.IEnumerator LogRenderCheck()
        {
            yield return new WaitForSeconds(4f);
            var cam = Camera.main;
            var sb = new System.Text.StringBuilder("[MemoryPalace] render check: camera=");
            sb.Append(cam ? cam.transform.position.ToString("F2") : "none");
            if (_stations.Count > 0)
            {
                // The middle station is straight ahead of the player, so isVisible is meaningful.
                var s = _stations[_stations.Count / 2];
                foreach (var r in s.GetComponentsInChildren<Renderer>(true))
                {
                    var m = r.sharedMaterial;
                    sb.Append($"\n  {s.name}/{r.name}: enabled={r.enabled} active={r.gameObject.activeInHierarchy} visible={r.isVisible} " +
                              $"shader={(m ? m.shader.name : "none")} supported={(m && m.shader.isSupported)} " +
                              $"center={r.bounds.center:F2} size={r.bounds.size:F2}");
                }
            }
            Debug.Log(sb.ToString());
        }

        GameObject SpawnObject(ObjectData od, Transform parent)
        {
            GameObject go;
            Color tint = od.TintOr(new Color(0.8f, 0.8f, 0.85f));
            if (library && library.TryGet(od.libraryKey, out var entry) && entry.prefab)
            {
                go = Instantiate(entry.prefab, parent);
            }
            else
            {
                var type = library && library.TryGet(od.libraryKey, out var e) ? e.placeholder : PrimitiveType.Cube;
                go = GameObject.CreatePrimitive(type);
                go.transform.SetParent(parent, false);
                var r = go.GetComponent<Renderer>();
                if (placeholderMaterial) r.material = new Material(placeholderMaterial);
                r.material.color = tint;
            }
            go.name = $"Object ({od.libraryKey})";
            go.transform.localPosition = new Vector3(0f, plinthHeight + objectSize * 0.6f, 0f);
            FitToSize(go, objectSize * Mathf.Clamp(od.scale <= 0 ? 1f : od.scale, 0.2f, 2f));
            if (grabbableObjects) MakeGrabbable(go);
            return go;
        }

        // Same setup the PICO grab block (pico_xr_grab make_grabbable) gives scene
        // objects: a collider, a kinematic gravity-free Rigidbody so it stays on the
        // plinth, and an XRGrabInteractable that hand interactors can pinch. Order
        // matters: XRGrabInteractable collects colliders in Awake (on AddComponent).
        static void MakeGrabbable(GameObject go)
        {
            if (go.GetComponentInChildren<Collider>(true) == null)
            {
                var col = go.AddComponent<BoxCollider>();
                var renderers = go.GetComponentsInChildren<Renderer>();
                if (renderers.Length > 0)
                {
                    var b = renderers[0].bounds;
                    foreach (var r in renderers) b.Encapsulate(r.bounds);
                    var size = go.transform.InverseTransformVector(b.size);
                    col.center = go.transform.InverseTransformPoint(b.center);
                    col.size = new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z));
                }
            }

            var rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.useGravity = false;
            rb.isKinematic = true;

            var grab = go.GetComponent<XRGrabInteractable>();
            if (grab == null) grab = go.AddComponent<XRGrabInteractable>();
            grab.throwOnDetach = false; // it glides home instead of being thrown

            var home = go.GetComponent<ReturnToPlinth>();
            if (home == null) home = go.AddComponent<ReturnToPlinth>();
            home.SetHome();
        }

        static void FitToSize(GameObject go, float size)
        {
            var renderers = go.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return;
            var b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            float largest = Mathf.Max(b.size.x, b.size.y, b.size.z);
            if (largest > 0.0001f) go.transform.localScale *= size / largest;
        }

        TMPro.TextMeshPro MakeText(Transform parent, string text, Vector3 localPos, float fontSize)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var tmp = go.AddComponent<TMPro.TextMeshPro>();
            if (labelFont) tmp.font = labelFont;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.alignment = TMPro.TextAlignmentOptions.Center;
            tmp.rectTransform.sizeDelta = new Vector2(1.2f, 0.3f);
            tmp.textWrappingMode = TMPro.TextWrappingModes.Normal;
            // TextMeshPro faces -Z; flip so it reads correctly from the player's side.
            go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            return tmp;
        }

        public void Clear()
        {
            foreach (Transform child in transform) Destroy(child.gameObject);
            _stations.Clear();
            Current = null;
        }
    }
}
