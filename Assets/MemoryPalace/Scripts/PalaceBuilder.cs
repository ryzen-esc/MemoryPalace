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
        [Tooltip("Smallest grab collider side (metres), so thin objects such as a key or a ladder stay easy to pinch.")]
        public float minGrabSize = 0.08f;

        [Header("Debug")]
        [Tooltip("Log once, a few seconds after building, whether station shaders are supported and renderers visible (logcat tag Unity).")]
        public bool logRenderCheck = true;

        [Header("Look")]
        public Material plinthMaterial;
        [Tooltip("Plinth shape, bottom at y=0 and plinthHeight tall. Empty: a plain cylinder.")]
        public Mesh plinthMesh;
        public Material placeholderMaterial;
        public TMPro.TMP_FontAsset labelFont;
        [Tooltip("Optional font material for labels and the title (e.g. one with an outline). Must match labelFont " +
                 "(or the default font when labelFont is empty).")]
        public Material labelMaterial;
        [Tooltip("Light column marking the station being tested (open tube mesh, 1 m tall, bottom at y=0).")]
        public Mesh beaconMesh;
        public Material beaconMaterial;
        public float beaconHeight = 1.3f;

        [Header("Title")]
        public Vector3 titlePosition = new Vector3(0f, 2.3f, 2.0f);
        public float titleFontSize = 1.4f;
        public Vector2 titleSize = new Vector2(2.3f, 0.44f);
        public Color titleColor = Color.white;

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

                var plinthRenderer = MakePlinth(station.transform);
                var obj = SpawnObject(data.ideas[i].@object, station.transform, out float objectTop);
                // Label just above the object (so short objects don't leave it floating high,
                // and it stays below the reading stand's shelf from the start position).
                var label = MakeText(station.transform, $"{data.ideas[i].order}. {data.ideas[i].title}",
                    new Vector3(0f, Mathf.Max(plinthHeight + 0.24f, objectTop + 0.12f), 0f), 0.6f);

                var comp = station.AddComponent<PalaceStation>();
                comp.Init(data.ideas[i], obj, plinthRenderer, label, MakeBeacon(station.transform), appearStagger * i);
                _stations.Add(comp);
            }

            _titleText = MakeText(transform, data.title, titlePosition, titleFontSize);
            _titleText.transform.localRotation = Quaternion.identity;
            _titleText.rectTransform.sizeDelta = titleSize;
            _titleText.color = titleColor;
            // Long titles shrink to fit (up to two lines) instead of spilling past the plaque.
            _titleText.enableAutoSizing = true;
            _titleText.fontSizeMax = titleFontSize;
            _titleText.fontSizeMin = titleFontSize * 0.45f;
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

        Renderer MakePlinth(Transform station)
        {
            GameObject plinth;
            if (plinthMesh)
            {
                plinth = new GameObject("Plinth", typeof(MeshFilter), typeof(MeshRenderer));
                plinth.transform.SetParent(station, false);
                plinth.GetComponent<MeshFilter>().sharedMesh = plinthMesh;
                float h = plinthMesh.bounds.max.y;
                if (h > 0.01f) plinth.transform.localScale = new Vector3(1f, plinthHeight / h, 1f);
            }
            else
            {
                plinth = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                plinth.name = "Plinth";
                plinth.transform.SetParent(station, false);
                plinth.transform.localScale = new Vector3(0.45f, plinthHeight / 2f, 0.45f);
                plinth.transform.localPosition = new Vector3(0f, plinthHeight / 2f, 0f);
                Destroy(plinth.GetComponent<Collider>()); // nothing rests on it physically; keep rays free
            }
            var r = plinth.GetComponent<Renderer>();
            if (plinthMaterial) r.material = new Material(plinthMaterial);
            return r;
        }

        GameObject MakeBeacon(Transform station)
        {
            if (!beaconMesh || !beaconMaterial) return null;
            var beacon = new GameObject("Beacon", typeof(MeshFilter), typeof(MeshRenderer));
            beacon.transform.SetParent(station, false);
            beacon.transform.localPosition = new Vector3(0f, plinthHeight + 0.01f, 0f);
            beacon.transform.localScale = new Vector3(1f, beaconHeight, 1f);
            beacon.GetComponent<MeshFilter>().sharedMesh = beaconMesh;
            var r = beacon.GetComponent<MeshRenderer>();
            r.sharedMaterial = new Material(beaconMaterial); // own copy: it pulses per station
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            beacon.SetActive(false);
            return beacon;
        }

        // objectTop: the top of the placed object, in station space.
        GameObject SpawnObject(ObjectData od, Transform parent, out float objectTop)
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
            go.transform.localPosition = Vector3.zero;
            FitToSize(go, objectSize * Mathf.Clamp(od.scale <= 0 ? 1f : od.scale, 0.2f, 2f));
            // Stand it on the plinth: library models have their pivot at the bottom centre,
            // placeholder primitives at their centre, so place by the rendered bounds.
            float bottom = 0f, top = objectSize;
            if (TryGetLocalBounds(go, parent, out var b)) { bottom = b.min.y; top = b.max.y; }
            go.transform.localPosition = new Vector3(0f, plinthHeight + 0.004f - bottom, 0f);
            objectTop = plinthHeight + 0.004f + (top - bottom);
            if (grabbableObjects) MakeGrabbable(go, minGrabSize);
            return go;
        }

        // Renderer bounds of go, in the space of `space` (the station), around go's current pose.
        static bool TryGetLocalBounds(GameObject go, Transform space, out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (var mf in go.GetComponentsInChildren<MeshFilter>())
            {
                if (!mf.sharedMesh) continue;
                var m = space.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                var c = mf.sharedMesh.bounds.center; var e = mf.sharedMesh.bounds.extents;
                for (int i = 0; i < 8; i++)
                {
                    var p = m.MultiplyPoint3x4(c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1)));
                    if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; } else bounds.Encapsulate(p);
                }
            }
            return any;
        }

        // Same setup the PICO grab block (pico_xr_grab make_grabbable) gives scene
        // objects: a collider, a kinematic gravity-free Rigidbody so it stays on the
        // plinth, and an XRGrabInteractable that hand interactors can pinch. Order
        // matters: XRGrabInteractable collects colliders in Awake (on AddComponent).
        static void MakeGrabbable(GameObject go, float minSize)
        {
            if (go.GetComponentInChildren<Collider>(true) == null)
            {
                // A box around the model, in its own space, no thinner than minSize on any side.
                var col = go.AddComponent<BoxCollider>();
                if (TryGetLocalBounds(go, go.transform, out var b))
                {
                    var s = go.transform.lossyScale;
                    var size = b.size;
                    for (int axis = 0; axis < 3; axis++)
                    {
                        float scale = Mathf.Abs(s[axis]) > 1e-5f ? Mathf.Abs(s[axis]) : 1f;
                        size[axis] = Mathf.Max(size[axis], minSize / scale);
                    }
                    col.center = b.center;
                    col.size = size;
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
            if (!TryGetLocalBounds(go, go.transform.parent, out var b)) return;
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
            if (labelMaterial) tmp.fontSharedMaterial = labelMaterial;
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
