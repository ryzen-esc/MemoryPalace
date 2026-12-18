using System;
using System.Collections.Generic;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace MemoryPalace.EditorTools
{
    // Builds the virtual memory hall around the station arc in the open scene: a round hall
    // (16-sided, 3.6 m radius) with a patterned stone floor, a gold route inlay from the
    // entrance door (on the left, beside station 1) clockwise past every station, panelled
    // walls with columns and sconces, a starry dome with a glowing oculus, and a reading stand
    // in front of the start position carrying the Recall and Topic panels at eye height (above
    // every station's object and label, inside the emulator's default forward view).
    //
    // Everything is generated: meshes, materials and textures go to Assets/MemoryPalace/Hall/
    // (no downloaded assets). Lighting stays mobile-VR cheap: one realtime directional light
    // (the only pixel light), a gradient ambient, emissive accents and one baked reflection probe.
    //
    // Menu: Memory Palace > Build Hall. Re-running replaces the hall and keeps asset GUIDs.
    public static class HallBuilder
    {
        const string Root = "Assets/MemoryPalace/Hall";
        const string HallName = "Hall";

        // Layout (metres). The stations' arc (PalaceBuilder: radius 1.6, 240 degrees centred on +Z,
        // walked clockwise from the left) sits inside this hall.
        public const float WallRadius = 3.6f;   // polygon corner radius
        public const int Sides = 16;
        public const float WallHeight = 3.0f;
        const float WainscotTop = 0.95f, TrimTop = 1.03f;
        const float DoorYaw = 225f;             // segment centre: just left of station 1 (yaw -120)
        const float DoorWidth = 1.1f, DoorHeight = 2.4f, VestibuleDepth = 1.4f;
        const float RouteRadius = 1.11f, RouteStartYaw = -135f, RouteEndYaw = 120f;
        public static readonly Vector3 EyePoint = new Vector3(0f, 1.6f, 0f); // emulator / standing eye height

        static float Apothem => WallRadius * Mathf.Cos(Mathf.PI / Sides);
        static float HalfChord => WallRadius * Mathf.Sin(Mathf.PI / Sides);

        static Vector3 Dir(float yawDeg) { float a = yawDeg * Mathf.Deg2Rad; return new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)); }
        static Vector3 OnFloor(float r, float yawDeg, float y = 0f) => Dir(yawDeg) * r + Vector3.up * y;

        [MenuItem("Memory Palace/Build Hall")]
        static void BuildFromMenu() => Debug.Log(Build());

        public static string Build()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != "Assets/Scenes/SampleScene.unity") return "Open Assets/Scenes/SampleScene.unity first (active: " + scene.path + ")";
            if (EditorApplication.isPlaying) return "Leave Play mode first";
            EnsureFolder(Root); EnsureFolder(Root + "/Meshes"); EnsureFolder(Root + "/Materials"); EnsureFolder(Root + "/Textures");

            var tex = MakeTextures();
            var mats = MakeMaterials(tex);

            var old = GameObject.Find(HallName);
            if (old) UnityEngine.Object.DestroyImmediate(old);
            var hall = new GameObject(HallName);

            AddPart(hall, "Floor", SaveMesh(FloorMesh(), "Floor"), mats["FloorTiles"], mats["FloorDark"], mats["Gold"]);
            AddPart(hall, "Route", SaveMesh(RouteMesh(), "Route"), mats["Gold"]);
            AddPart(hall, "Walls", SaveMesh(WallMesh(), "Walls"), mats["Wainscot"], mats["Gold"], mats["WallUpper"]);
            AddPart(hall, "Columns", SaveMesh(ColumnsMesh(), "Columns"), mats["Stone"]);
            AddPart(hall, "Cornice", SaveMesh(CorniceMesh(), "Cornice"), mats["Stone"]);
            AddPart(hall, "Dome", SaveMesh(DomeMesh(), "Dome"), mats["DomeSky"]).GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            AddPart(hall, "Oculus", SaveMesh(OculusMesh(), "Oculus"), mats["Gold"], mats["OculusLight"]);
            AddPart(hall, "Sconces", SaveMesh(SconceMesh(), "Sconces"), mats["Gold"], mats["Flame"]);
            AddPart(hall, "Doorway", SaveMesh(DoorwayMesh(), "Doorway"), mats["Stone"], mats["FloorTiles"], mats["WallUpper"], mats["DoorLight"]);
            AddPart(hall, "Title Plaque", SaveMesh(PlaqueMesh(), "TitlePlaque"), mats["Wood"], mats["Gold"]);
            AddEntranceSign(hall);

            var plinth = SaveMesh(PlinthMesh(), "Plinth");
            var beacon = SaveMesh(BeaconMesh(), "Beacon");
            string wiring = WireScene(hall, plinth, beacon, mats);
            string lighting = SetUpLighting(hall);

            foreach (var r in hall.GetComponentsInChildren<MeshRenderer>(true))
                if (!r.GetComponent<TextMeshPro>()) // text meshes are rebuilt at runtime: keep them out of static batches
                    GameObjectUtility.SetStaticEditorFlags(r.gameObject, StaticEditorFlags.BatchingStatic | StaticEditorFlags.ReflectionProbeStatic);

            string bake = Bake();
            EditorSceneManager.MarkSceneDirty(scene);
            bool saved = EditorSceneManager.SaveScene(scene);
            return $"Hall built ({hall.transform.childCount} parts). {wiring} {lighting} {bake} Scene saved: {saved}.";
        }

        // ------------------------------------------------------------------ scene wiring

        static string WireScene(GameObject hall, Mesh plinthMesh, Mesh beaconMesh, Dictionary<string, Material> mats)
        {
            var notes = new List<string>();
            var builder = UnityEngine.Object.FindFirstObjectByType<PalaceBuilder>();
            if (builder)
            {
                Undo.RecordObject(builder, "Wire hall");
                builder.plinthMesh = plinthMesh;
                builder.beaconMesh = beaconMesh;
                builder.beaconMaterial = mats["Beacon"];
                builder.library = AssetDatabase.LoadAssetAtPath<ObjectLibrary>(LibraryModelImporter.LibraryPath);
                builder.titlePosition = new Vector3(0f, PlaqueY, PlaqueZ - 0.035f);
                builder.titleFontSize = 1.3f;
                builder.titleColor = new Color(1f, 0.86f, 0.55f);
                builder.titleSize = new Vector2(PlaqueW - 0.2f, PlaqueH - 0.06f);
                builder.labelMaterial = LabelMaterial();
                EditorUtility.SetDirty(builder);
                notes.Add("PalaceBuilder wired (library " + (builder.library ? "set" : "MISSING") + ").");
            }

            // Reading stand: both panels side by side about 0.95 m ahead, centred a little above eye
            // level, each facing the eye. Stations' objects (12-24 degrees below the eye) and labels
            // (about 5 below) stay clear, and the buttons are inside the emulator's default view
            // (about +-36 degrees vertically), where the Test Server's synthetic hand can reach them.
            var recall = UnityEngine.Object.FindFirstObjectByType<RecallPanel>();
            var topic = UnityEngine.Object.FindFirstObjectByType<TopicPanel>();
            if (recall && topic)
            {
                Undo.RecordObject(recall, "Wire hall"); Undo.RecordObject(topic, "Wire hall");
                recall.buttonSize = new Vector2(0.27f, 0.046f); recall.buttonGap = 0.008f; recall.headerHeight = 0.1f;
                recall.margin = 0.018f; recall.buttonFontSize = 0.21f;
                topic.buttonSize = new Vector2(0.2f, 0.046f); topic.buttonGap = 0.008f; topic.columns = 2; topic.headerHeight = 0.1f;
                topic.margin = 0.018f; topic.buttonFontSize = 0.18f; topic.statusFontSize = 0.17f;
                EditorUtility.SetDirty(recall); EditorUtility.SetDirty(topic);

                float recallW = recall.buttonSize.x + 2f * recall.margin;
                float recallH = 3 * recall.buttonSize.y + 2 * recall.buttonGap + recall.headerHeight + 2f * recall.margin;
                int topics = (topic.director ? topic.director.topics.Count : 5) + (topic.mic ? 1 : 0); // + "Say a topic"
                int rows = Mathf.CeilToInt(topics / 2f);
                float topicW = 2 * topic.buttonSize.x + topic.buttonGap + 2f * topic.margin;
                float topicH = rows * topic.buttonSize.y + (rows - 1) * topic.buttonGap + topic.headerHeight + 2f * topic.margin;

                const float distance = 0.95f, elevation = 7f, gap = 0.04f;
                float centreY = EyePoint.y + distance * Mathf.Sin(elevation * Mathf.Deg2Rad);
                float centreZ = distance * Mathf.Cos(elevation * Mathf.Deg2Rad);
                float total = recallW + gap + topicW;
                var recallPos = new Vector3(-total / 2f + recallW / 2f, centreY, centreZ);
                var topicPos = new Vector3(total / 2f - topicW / 2f, centreY, centreZ);
                Place(recall.transform, recallPos); Place(topic.transform, topicPos);
                AddLectern(hall, recall.transform, recallW, recallH, topic.transform, topicW, topicH, mats);
                notes.Add($"Lectern: recall panel {recallW:F2}x{recallH:F2} at {recallPos:F2}, topic panel {topicW:F2}x{topicH:F2} at {topicPos:F2}.");
            }

            var client = UnityEngine.Object.FindFirstObjectByType<ClaudePalaceClient>();
            if (client)
            {
                const string configPath = "Assets/MemoryPalace/PalaceService.asset";
                var config = AssetDatabase.LoadAssetAtPath<PalaceServiceConfig>(configPath);
                if (!config)
                {
                    config = ScriptableObject.CreateInstance<PalaceServiceConfig>();
                    AssetDatabase.CreateAsset(config, configPath);
                }
                Undo.RecordObject(client, "Wire hall");
                client.config = config;
                EditorUtility.SetDirty(client);
                notes.Add("Proxy config " + (config.HasProxy ? "URL set" : "empty") + ".");
            }
            return string.Join(" ", notes);
        }

        static void Place(Transform panel, Vector3 centre)
        {
            Undo.RecordObject(panel, "Wire hall");
            panel.position = centre;
            panel.rotation = Quaternion.LookRotation(centre - EyePoint, Vector3.up); // front (-Z) faces the eye
        }

        static void AddLectern(GameObject hall, Transform left, float leftW, float leftH, Transform right, float rightW, float rightH,
            Dictionary<string, Material> mats)
        {
            var mb = new MB(2); // 0 wood, 1 gold
            // A shelf under the boards' bottom edges, following their tilt.
            Vector3 lBottom = left.TransformPoint(new Vector3(0f, -leftH / 2f - 0.012f, 0.03f));
            Vector3 rBottom = right.TransformPoint(new Vector3(0f, -rightH / 2f - 0.012f, 0.03f));
            var shelfRot = Quaternion.Slerp(left.rotation, right.rotation, 0.5f);
            Vector3 lEnd = lBottom - left.right * (leftW / 2f), rEnd = rBottom + right.right * (rightW / 2f);
            Vector3 shelfMid = (lEnd + rEnd) / 2f;
            float shelfLen = Vector3.Distance(lEnd, rEnd) + 0.04f;
            mb.Box(0, shelfMid, new Vector3(shelfLen, 0.03f, 0.07f), shelfRot);
            mb.Box(1, shelfMid + shelfRot * new Vector3(0f, 0.017f, -0.03f), new Vector3(shelfLen, 0.006f, 0.012f), shelfRot);
            // Boards' backs: a wooden back plate behind each panel.
            mb.Box(0, left.TransformPoint(new Vector3(0f, 0f, 0.045f)), new Vector3(leftW + 0.03f, leftH + 0.03f, 0.02f), left.rotation);
            mb.Box(0, right.TransformPoint(new Vector3(0f, 0f, 0.045f)), new Vector3(rightW + 0.03f, rightH + 0.03f, 0.02f), right.rotation);
            // No post: the stand floats, so nothing below it hides station 4's object or label.
            AddPart(hall, "Lectern", SaveMesh(mb.ToMesh("Lectern"), "Lectern"), mats["Wood"], mats["Gold"]);
        }

        static void AddEntranceSign(GameObject hall)
        {
            var go = new GameObject("Entrance Sign");
            go.transform.SetParent(hall.transform, false);
            go.transform.position = OnFloor(Apothem - 0.09f, DoorYaw, DoorHeight + 0.32f);
            go.transform.rotation = Quaternion.LookRotation(Dir(DoorYaw), Vector3.up); // reads from inside the hall
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.text = "ENTRANCE";
            tmp.fontSize = 1.1f;
            tmp.characterSpacing = 8f;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(1f, 0.86f, 0.55f);
            tmp.rectTransform.sizeDelta = new Vector2(1.4f, 0.3f);
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            var outline = LabelMaterial();
            if (outline) tmp.fontSharedMaterial = outline;
        }

        // The default TMP font's material with a dark outline, saved as an asset so the
        // OUTLINE_ON shader variant ships (it is a shader_feature). Labels stay readable in
        // front of the pale columns.
        static Material LabelMaterial()
        {
            const string path = "Assets/MemoryPalace/Materials/LabelOutline.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                var font = TMP_Settings.defaultFontAsset;
                if (font == null || font.material == null) return null;
                mat = new Material(font.material) { name = "LabelOutline" };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.EnableKeyword("OUTLINE_ON");
            mat.SetFloat("_OutlineWidth", 0.25f);
            mat.SetColor("_OutlineColor", new Color(0.08f, 0.05f, 0.04f, 1f));
            mat.SetFloat("_FaceDilate", 0.1f);
            ShaderUtilities.UpdateShaderRatios(mat); // outline width only takes effect with the ratios set
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ------------------------------------------------------------------ lighting

        static string SetUpLighting(GameObject hall)
        {
            // Key: the scene's single directional light, warm, from above and behind the start
            // position so the forward stations' fronts are lit. Hard shadows (mobile).
            Light key = null;
            foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (l.type == LightType.Directional) { key = l; break; }
            if (key == null)
            {
                key = new GameObject("Directional Light").AddComponent<Light>();
                key.type = LightType.Directional;
            }
            Undo.RecordObject(key, "Hall lighting"); Undo.RecordObject(key.transform, "Hall lighting");
            key.lightmapBakeType = LightmapBakeType.Realtime;
            key.transform.rotation = Quaternion.Euler(58f, 18f, 0f);
            key.useColorTemperature = true;
            key.colorTemperature = 3600f;
            key.color = Color.white;
            key.intensity = 1.5f;
            key.shadows = LightShadows.Hard;
            key.shadowStrength = 0.65f;

            // Fill: warm gradient ambient (indoor bounce), no fog.
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.36f, 0.32f, 0.40f);
            RenderSettings.ambientEquatorColor = new Color(0.42f, 0.32f, 0.24f);
            RenderSettings.ambientGroundColor = new Color(0.20f, 0.14f, 0.10f);
            RenderSettings.fog = false;

            // One baked reflection probe for the glossy floor, gold and metal objects.
            var probeGo = new GameObject("Reflection Probe");
            probeGo.transform.SetParent(hall.transform, false);
            probeGo.transform.localPosition = new Vector3(0f, 1.5f, 0f);
            var probe = probeGo.AddComponent<ReflectionProbe>();
            probe.mode = ReflectionProbeMode.Baked;
            probe.size = new Vector3(WallRadius * 2f + 0.4f, 5.6f, WallRadius * 2f + 0.4f);
            probe.center = new Vector3(0f, 1.2f, 0f);
            probe.resolution = 128;
            probe.boxProjection = true;
            probe.hdr = false;
            return $"Key light {key.colorTemperature}K x{key.intensity}, ambient trilight, reflection probe added.";
        }

        static string Bake()
        {
            // Unity 6 bakes environment lighting (ambient probe) and reflection probes only on
            // Generate Lighting; nothing here contributes GI, so this makes no lightmaps.
            bool ok = Lightmapping.Bake();
            return ok ? $"Environment bake done ({LightmapSettings.lightmaps.Length} lightmaps)." : "BAKE FAILED.";
        }

        // ------------------------------------------------------------------ meshes

        static Mesh FloorMesh()
        {
            var mb = new MB(3); // 0 tiles, 1 dark centre, 2 gold
            const int segs = 96;
            mb.Annulus(0, 0.56f, WallRadius + 0.35f, 0f, 360f, segs, 0f, worldUV: 0.5f);
            mb.Annulus(1, 0f, 0.5f, 0f, 360f, segs, 0f, worldUV: 1f);
            mb.Annulus(2, 0.5f, 0.56f, 0f, 360f, segs, 0f, worldUV: 1f);
            // An eight-point compass star on the dark centre.
            for (int i = 0; i < 8; i++)
            {
                float yaw = i * 45f, len = i % 2 == 0 ? 0.42f : 0.26f, w = 0.07f;
                var tip = OnFloor(len, yaw, 0.002f);
                var l = OnFloor(w, yaw - 90f, 0.002f); var r = OnFloor(w, yaw + 90f, 0.002f);
                var c = new Vector3(0f, 0.002f, 0f);
                mb.TriUp(2, l, tip, c); mb.TriUp(2, c, tip, r);
            }
            return mb.ToMesh("Floor");
        }

        // The walking route: a double gold line from the door, in to the inner ring, then clockwise
        // past every station, with arrowheads showing the direction.
        static Mesh RouteMesh()
        {
            var mb = new MB(1);
            const float y = 0.003f, half = 0.068f, line = 0.022f;
            int segs = Mathf.CeilToInt((RouteEndYaw - RouteStartYaw) / 2f);
            mb.Annulus(0, RouteRadius - half - line / 2f, RouteRadius - half + line / 2f, RouteStartYaw, RouteEndYaw, segs, y, worldUV: 1f);
            mb.Annulus(0, RouteRadius + half - line / 2f, RouteRadius + half + line / 2f, RouteStartYaw, RouteEndYaw, segs, y, worldUV: 1f);
            // Radial lead-in from the doorway.
            var inward = -Dir(DoorYaw); var side = Vector3.Cross(Vector3.up, inward).normalized;
            Vector3 from = OnFloor(Apothem + 0.3f, DoorYaw, y), to = OnFloor(RouteRadius, DoorYaw, y);
            foreach (float s in new[] { -half, half })
            {
                Vector3 a = from + side * (s - line / 2f), b = from + side * (s + line / 2f);
                Vector3 c = to + side * (s + line / 2f), d = to + side * (s - line / 2f);
                mb.TriUp(0, a, b, c); mb.TriUp(0, a, c, d);
            }
            // Arrowheads: along the lead-in (pointing inward) and along the arc (clockwise).
            for (float r = Apothem - 0.4f; r > RouteRadius + 0.3f; r -= 0.7f)
                Arrow(mb, OnFloor(r, DoorYaw, y + 0.001f), inward);
            for (float yaw = RouteStartYaw + 14f; yaw < RouteEndYaw - 4f; yaw += 20f)
            {
                var p = OnFloor(RouteRadius, yaw, y + 0.001f);
                var fwd = Dir(yaw + 90f); // tangent, clockwise
                Arrow(mb, p, fwd);
            }
            // A bar where the route ends, past the last station.
            var end = OnFloor(RouteRadius, RouteEndYaw, y); var radial = Dir(RouteEndYaw); var tan = Dir(RouteEndYaw + 90f);
            Vector3 e0 = end - radial * (half + line / 2f), e1 = end + radial * (half + line / 2f);
            mb.TriUp(0, e0, e1, e1 + tan * 0.03f); mb.TriUp(0, e0, e1 + tan * 0.03f, e0 + tan * 0.03f);
            return mb.ToMesh("Route");
        }

        static void Arrow(MB mb, Vector3 p, Vector3 fwd)
        {
            fwd.y = 0f; fwd.Normalize();
            var side = Vector3.Cross(Vector3.up, fwd);
            Vector3 tip = p + fwd * 0.05f, l = p - fwd * 0.03f - side * 0.04f, r = p - fwd * 0.03f + side * 0.04f, notch = p - fwd * 0.005f;
            mb.TriUp(0, l, tip, notch); mb.TriUp(0, notch, tip, r);
        }

        static Mesh WallMesh()
        {
            var mb = new MB(3); // 0 wainscot, 1 gold trim, 2 upper wall
            float step = 360f / Sides;
            float u0 = 0f;
            for (int i = 0; i < Sides; i++)
            {
                float yawC = i * step;
                float a0 = yawC - step / 2f, a1 = yawC + step / 2f;
                Vector3 p0 = OnFloor(WallRadius, a0), p1 = OnFloor(WallRadius, a1);
                float len = Vector3.Distance(p0, p1);
                if (Mathf.Approximately(Mathf.Repeat(yawC, 360f), DoorYaw))
                {
                    // Door segment: wall only beside and above the opening.
                    Vector3 mid = (p0 + p1) / 2f, along = (p1 - p0).normalized;
                    Vector3 d0 = mid - along * (DoorWidth / 2f + 0.06f), d1 = mid + along * (DoorWidth / 2f + 0.06f);
                    WallStrip(mb, p0, d0, 0f, WainscotTop, 0, u0, 0f);
                    WallStrip(mb, d1, p1, 0f, WainscotTop, 0, u0, 0f);
                    WallStrip(mb, p0, d0, WainscotTop, TrimTop, 1, u0, 0f);
                    WallStrip(mb, d1, p1, WainscotTop, TrimTop, 1, u0, 0f);
                    WallStrip(mb, p0, d0, TrimTop, DoorHeight + 0.15f, 2, u0, 0f);
                    WallStrip(mb, d1, p1, TrimTop, DoorHeight + 0.15f, 2, u0, 0f);
                    WallStrip(mb, p0, p1, DoorHeight + 0.15f, WallHeight, 2, u0, 0f);
                }
                else
                {
                    WallStrip(mb, p0, p1, 0f, WainscotTop, 0, u0, 0f);
                    WallStrip(mb, p0, p1, WainscotTop, TrimTop, 1, u0, 0f);
                    WallStrip(mb, p0, p1, TrimTop, WallHeight, 2, u0, 0f);
                }
                u0 += len;
            }
            return mb.ToMesh("Walls");
        }

        // A vertical quad from a to b (seen from inside the hall: a left, b right), y0..y1.
        static void WallStrip(MB mb, Vector3 a, Vector3 b, float y0, float y1, int sub, float u0, float inset)
        {
            float len = Vector3.Distance(a, b);
            mb.Quad(sub, a + Vector3.up * y0, a + Vector3.up * y1, b + Vector3.up * y1, b + Vector3.up * y0,
                new Vector2(u0, y0), new Vector2(u0, y1), new Vector2(u0 + len, y1), new Vector2(u0 + len, y0));
        }

        static Mesh ColumnsMesh()
        {
            var mb = new MB(1);
            float step = 360f / Sides;
            var profile = new[]
            {
                new Vector2(0.2f, 0f), new Vector2(0.2f, 0.1f), new Vector2(0.17f, 0.12f), new Vector2(0.16f, 0.17f),
                new Vector2(0.125f, 0.2f), new Vector2(0.115f, 2.7f), new Vector2(0.15f, 2.76f), new Vector2(0.19f, 2.82f),
                new Vector2(0.19f, 2.9f),
            };
            for (int i = 0; i < Sides; i++)
                mb.Lathe(0, OnFloor(WallRadius - 0.07f, i * step + step / 2f), profile, 16, false);
            return mb.ToMesh("Columns");
        }

        static Mesh CorniceMesh()
        {
            var mb = new MB(1);
            var profile = new[]
            {
                new Vector2(WallRadius + 0.05f, 2.84f), new Vector2(WallRadius - 0.12f, 2.88f), new Vector2(WallRadius - 0.22f, 2.96f),
                new Vector2(WallRadius - 0.24f, 3.06f), new Vector2(WallRadius + 0.05f, 3.07f),
            };
            mb.Lathe(0, Vector3.zero, profile, 96, true);
            return mb.ToMesh("Cornice");
        }

        const float DomeBase = 3.05f, DomeRise = 2.3f, OculusRadius = 0.55f;

        static Mesh DomeMesh()
        {
            var mb = new MB(1);
            float rBase = WallRadius - 0.2f;
            float tMax = Mathf.Acos(OculusRadius / rBase);
            var profile = new List<Vector2>();
            for (int k = 0; k <= 20; k++)
            {
                float t = tMax * k / 20f;
                profile.Add(new Vector2(rBase * Mathf.Cos(t), DomeBase + DomeRise * Mathf.Sin(t)));
            }
            mb.Lathe(0, Vector3.zero, profile, 64, true, uRepeat: 3f, normalizeV: true);
            return mb.ToMesh("Dome");
        }

        static Mesh OculusMesh()
        {
            var mb = new MB(2); // 0 gold ring, 1 light
            float top = DomeBase + DomeRise * Mathf.Sin(Mathf.Acos(OculusRadius / (WallRadius - 0.2f)));
            mb.Lathe(0, Vector3.zero, new[]
            {
                new Vector2(OculusRadius + 0.12f, top - 0.06f), new Vector2(OculusRadius - 0.02f, top - 0.04f),
                new Vector2(OculusRadius - 0.03f, top + 0.06f),
            }, 48, true);
            // The light disc, facing down.
            mb.Lathe(1, Vector3.zero, new[] { new Vector2(OculusRadius + 0.05f, top + 0.06f), new Vector2(0f, top + 0.06f) }, 48, true);
            return mb.ToMesh("Oculus");
        }

        static Mesh SconceMesh()
        {
            var mb = new MB(2); // 0 brass, 1 flame
            float step = 360f / Sides;
            for (int i = 1; i < Sides; i += 2)
            {
                float yaw = i * step + step / 2f;
                var col = OnFloor(WallRadius - 0.07f, yaw);
                var inward = -Dir(yaw);
                const float y = 1.95f;
                var rot = Quaternion.LookRotation(inward, Vector3.up);
                mb.Box(0, col + inward * 0.17f + Vector3.up * y, new Vector3(0.04f, 0.04f, 0.16f), rot);
                var cupC = col + inward * 0.26f + Vector3.up * (y - 0.03f);
                mb.Lathe(0, cupC, new[] { new Vector2(0.015f, -0.04f), new Vector2(0.03f, 0.0f), new Vector2(0.065f, 0.05f), new Vector2(0.06f, 0.055f), new Vector2(0f, 0.045f) }, 14, false);
                mb.Lathe(1, cupC + Vector3.up * 0.045f, new[] { new Vector2(0.0f, 0f), new Vector2(0.04f, 0.02f), new Vector2(0.042f, 0.05f), new Vector2(0.025f, 0.1f), new Vector2(0f, 0.15f) }, 12, false);
            }
            return mb.ToMesh("Sconces");
        }

        static Mesh DoorwayMesh()
        {
            var mb = new MB(4); // 0 stone frame, 1 floor, 2 plaster, 3 light
            var outward = Dir(DoorYaw);
            var right = Dir(DoorYaw + 90f); // to the right when facing the door from inside
            Vector3 c = OnFloor(Apothem, DoorYaw);
            float w = DoorWidth / 2f;
            Vector3 P(float x, float y, float z) => c + right * x + Vector3.up * y + outward * z;
            // Vestibule floor, walls, ceiling and the glowing far wall.
            // (Quads are listed bottom-left, top-left, top-right, bottom-right as seen from inside.)
            const float fy = 0.002f; // just above the hall floor, which reaches under the doorway
            mb.Quad(1, P(-w, fy, 0f), P(-w, fy, VestibuleDepth), P(w, fy, VestibuleDepth), P(w, fy, 0f),
                new Vector2(0, 0), new Vector2(0, VestibuleDepth * 0.5f), new Vector2(DoorWidth * 0.5f, VestibuleDepth * 0.5f), new Vector2(DoorWidth * 0.5f, 0));
            mb.Quad(2, P(-w, 0f, 0f), P(-w, DoorHeight, 0f), P(-w, DoorHeight, VestibuleDepth), P(-w, 0f, VestibuleDepth),
                new Vector2(0, 0), new Vector2(0, DoorHeight), new Vector2(VestibuleDepth, DoorHeight), new Vector2(VestibuleDepth, 0));
            mb.Quad(2, P(w, 0f, VestibuleDepth), P(w, DoorHeight, VestibuleDepth), P(w, DoorHeight, 0f), P(w, 0f, 0f),
                new Vector2(0, 0), new Vector2(0, DoorHeight), new Vector2(VestibuleDepth, DoorHeight), new Vector2(VestibuleDepth, 0));
            mb.Quad(2, P(-w, DoorHeight, VestibuleDepth), P(-w, DoorHeight, 0f), P(w, DoorHeight, 0f), P(w, DoorHeight, VestibuleDepth),
                new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0));
            mb.Quad(3, P(-w, 0f, VestibuleDepth), P(-w, DoorHeight, VestibuleDepth), P(w, DoorHeight, VestibuleDepth), P(w, 0f, VestibuleDepth),
                new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0));
            // Stone frame: posts, lintel and keystone, standing slightly into the hall.
            var rot = Quaternion.LookRotation(-outward, Vector3.up);
            mb.Box(0, P(-w - 0.05f, DoorHeight / 2f, 0f), new Vector3(0.12f, DoorHeight, 0.26f), rot);
            mb.Box(0, P(w + 0.05f, DoorHeight / 2f, 0f), new Vector3(0.12f, DoorHeight, 0.26f), rot);
            mb.Box(0, P(0f, DoorHeight + 0.08f, 0f), new Vector3(DoorWidth + 0.34f, 0.16f, 0.3f), rot);
            mb.Box(0, P(0f, DoorHeight + 0.1f, -0.02f), new Vector3(0.16f, 0.26f, 0.3f), rot);
            return mb.ToMesh("Doorway");
        }

        // Title plaque: high on the far wall, hung just in front of the colonnade (it is wider than
        // the gap between two columns) and above the reading stand's boards.
        const float PlaqueY = 2.72f, PlaqueZ = 3.2f, PlaqueW = 2.5f, PlaqueH = 0.42f;

        static Mesh PlaqueMesh()
        {
            var mb = new MB(2); // 0 wood, 1 gold edge
            var c = new Vector3(0f, PlaqueY, PlaqueZ);
            mb.Box(0, c, new Vector3(PlaqueW, PlaqueH, 0.04f), Quaternion.identity);
            mb.Box(1, c + new Vector3(0f, PlaqueH / 2f + 0.01f, -0.005f), new Vector3(PlaqueW + 0.06f, 0.03f, 0.05f), Quaternion.identity);
            mb.Box(1, c + new Vector3(0f, -PlaqueH / 2f - 0.01f, -0.005f), new Vector3(PlaqueW + 0.06f, 0.03f, 0.05f), Quaternion.identity);
            // Two gold rods up to the cornice.
            float rod = 2.92f - PlaqueY - PlaqueH / 2f;
            if (rod > 0.02f)
                foreach (float x in new[] { -PlaqueW / 2f + 0.15f, PlaqueW / 2f - 0.15f })
                    mb.Box(1, new Vector3(x, (PlaqueY + PlaqueH / 2f + 2.92f) / 2f, PlaqueZ + 0.01f),
                    new Vector3(0.018f, 2.92f - PlaqueY - PlaqueH / 2f, 0.018f), Quaternion.identity);
            return mb.ToMesh("TitlePlaque");
        }

        // Plinth: a turned stone pedestal 0.9 m tall, pivot at the bottom centre.
        static Mesh PlinthMesh()
        {
            var mb = new MB(1);
            mb.Lathe(0, Vector3.zero, new[]
            {
                new Vector2(0.26f, 0f), new Vector2(0.26f, 0.06f), new Vector2(0.215f, 0.075f), new Vector2(0.185f, 0.11f),
                new Vector2(0.165f, 0.14f), new Vector2(0.155f, 0.77f), new Vector2(0.19f, 0.8f), new Vector2(0.235f, 0.84f),
                new Vector2(0.245f, 0.85f), new Vector2(0.245f, 0.9f), new Vector2(0f, 0.9f),
            }, 32, false);
            return mb.ToMesh("Plinth");
        }

        // Beacon: an open tube 1 m tall, radius 0.21, v running up (the material fades it out).
        static Mesh BeaconMesh()
        {
            var mb = new MB(1);
            mb.Lathe(0, Vector3.zero, new[] { new Vector2(0.21f, 0f), new Vector2(0.19f, 1f) }, 32, false, normalizeV: true);
            return mb.ToMesh("Beacon");
        }

        // ------------------------------------------------------------------ textures & materials

        static Dictionary<string, Texture2D> MakeTextures()
        {
            var t = new Dictionary<string, Texture2D>();
            t["FloorTiles"] = SaveTexture("FloorTiles", FloorTiles(512), TextureWrapMode.Repeat);
            t["Stone"] = SaveTexture("Stone", Marble(256, new Color(0.93f, 0.90f, 0.84f), 1), TextureWrapMode.Repeat);
            t["Plaster"] = SaveTexture("Plaster", Noise(256, new Color(1f, 1f, 1f), 0.06f, 2), TextureWrapMode.Repeat);
            t["Wood"] = SaveTexture("Wood", Wood(256), TextureWrapMode.Repeat);
            t["Stars"] = SaveTexture("Stars", Stars(1024, 512), TextureWrapMode.Repeat);
            t["BeamGradient"] = SaveTexture("BeamGradient", Gradient(8, 128), TextureWrapMode.Clamp, alpha: true);
            return t;
        }

        static Dictionary<string, Material> MakeMaterials(Dictionary<string, Texture2D> tex)
        {
            var m = new Dictionary<string, Material>();
            m["FloorTiles"] = Lit("FloorTiles", Color.white, tex["FloorTiles"], 0f, 0.55f);
            m["FloorDark"] = Lit("FloorDark", new Color(0.30f, 0.22f, 0.20f), tex["Stone"], 0f, 0.6f);
            m["Gold"] = Lit("Gold", new Color(0.92f, 0.70f, 0.32f), null, 0.6f, 0.62f, emission: new Color(0.16f, 0.11f, 0.03f));
            m["Wainscot"] = Lit("Wainscot", new Color(0.62f, 0.45f, 0.34f), tex["Wood"], 0f, 0.4f);
            m["WallUpper"] = Lit("WallUpper", new Color(0.50f, 0.17f, 0.14f), tex["Plaster"], 0f, 0.15f);
            m["Stone"] = Lit("Stone", Color.white, tex["Stone"], 0f, 0.35f);
            m["Wood"] = Lit("Wood", new Color(0.45f, 0.30f, 0.22f), tex["Wood"], 0f, 0.45f);
            m["DomeSky"] = Unlit("DomeSky", Color.white, tex["Stars"]);
            m["OculusLight"] = Unlit("OculusLight", new Color(1f, 0.92f, 0.76f), null);
            m["Flame"] = Unlit("Flame", new Color(1f, 0.74f, 0.36f), null);
            m["DoorLight"] = Unlit("DoorLight", new Color(1f, 0.88f, 0.66f), null);
            m["Beacon"] = Unlit("Beacon", new Color(1f, 0.78f, 0.32f, 0.7f), tex["BeamGradient"], additive: true);

            // The plinth material the stations use: warm marble. Its _EMISSION keyword stays on
            // (black emission) so the recall glow variant ships in the build.
            var plinth = AssetDatabase.LoadAssetAtPath<Material>("Assets/MemoryPalace/Materials/Plinth.mat");
            if (plinth)
            {
                plinth.SetColor("_BaseColor", new Color(0.97f, 0.94f, 0.88f));
                plinth.SetTexture("_BaseMap", tex["Stone"]);
                plinth.SetFloat("_Smoothness", 0.4f);
                plinth.EnableKeyword("_EMISSION");
                EditorUtility.SetDirty(plinth);
            }
            AssetDatabase.SaveAssets();
            return m;
        }

        static Material GetOrCreate(string name, Shader shader)
        {
            string path = $"{Root}/Materials/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null) { mat = new Material(shader) { name = name }; AssetDatabase.CreateAsset(mat, path); }
            else if (mat.shader != shader) mat.shader = shader;
            return mat;
        }

        static Material Lit(string name, Color color, Texture2D map, float metallic, float smoothness, Color? emission = null)
        {
            var mat = GetOrCreate(name, Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetFloat("_Surface", 0f);
            mat.SetColor("_BaseColor", color);
            mat.SetTexture("_BaseMap", map);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetColor("_EmissionColor", emission ?? Color.black);
            mat.globalIlluminationFlags = emission.HasValue ? MaterialGlobalIlluminationFlags.RealtimeEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            BaseShaderGUI.SetMaterialKeywords(mat);
            if (emission.HasValue) mat.EnableKeyword("_EMISSION");
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Material Unlit(string name, Color color, Texture2D map, bool additive = false)
        {
            var mat = GetOrCreate(name, Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetColor("_BaseColor", color);
            mat.SetTexture("_BaseMap", map);
            mat.SetFloat("_Surface", additive ? 1f : 0f);
            mat.SetFloat("_Blend", additive ? 2f : 0f); // 2 = Additive
            mat.SetFloat("_Cull", additive ? 0f : 2f);  // beam: both sides
            BaseShaderGUI.SetMaterialKeywords(mat);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Texture2D SaveTexture(string name, Color[] pixels, TextureWrapMode wrap, bool alpha = false) =>
            SaveTexture(name, pixels, wrap, alpha, 0, 0);

        static Texture2D SaveTexture(string name, (Color[] px, int w, int h) img, TextureWrapMode wrap, bool alpha = false) =>
            SaveTexture(name, img.px, wrap, alpha, img.w, img.h);

        static Texture2D SaveTexture(string name, Color[] pixels, TextureWrapMode wrap, bool alpha, int w, int h)
        {
            if (w == 0) { w = h = Mathf.RoundToInt(Mathf.Sqrt(pixels.Length)); }
            var t = new Texture2D(w, h, TextureFormat.RGBA32, false);
            t.SetPixels(pixels);
            t.Apply();
            string path = $"{Root}/Textures/{name}.png";
            File.WriteAllBytes(Path.GetFullPath(path), t.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(t);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.wrapMode = wrap;
            ti.mipmapEnabled = true;
            ti.alphaIsTransparency = alpha;
            ti.alphaSource = alpha ? TextureImporterAlphaSource.FromInput : TextureImporterAlphaSource.None;
            ti.anisoLevel = 2;
            ti.maxTextureSize = 1024;
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // Diagonal two-tone marble checkerboard, tiling, 2 m per repeat (0.5 m UV scale).
        static Color[] FloorTiles(int n)
        {
            var px = new Color[n * n];
            var light = new Color(0.86f, 0.80f, 0.70f);
            var dark = new Color(0.50f, 0.38f, 0.30f);
            const int s = 64; // n / s must be even to tile
            var rng = new System.Random(7);
            var tileShade = new float[64];
            for (int i = 0; i < tileShade.Length; i++) tileShade[i] = (float)(rng.NextDouble() - 0.5) * 0.08f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int u = x + y, v = x - y + n;
                    int iu = u / s, iv = v / s;
                    bool odd = ((iu + iv) & 1) == 1;
                    var c = odd ? dark : light;
                    float shade = tileShade[((iu % 8) * 8 + (iv % 8)) & 63];
                    float vein = Vein(x, y, n, 3) * 0.10f;
                    c = c * (1f + shade - vein);
                    int gu = u % s, gv = v % s;
                    if (gu < 2 || gv < 2) c *= 0.72f; // grout
                    c.a = 1f;
                    px[y * n + x] = c;
                }
            return px;
        }

        static Color[] Marble(int n, Color baseColor, int seed)
        {
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float v = Vein(x, y, n, seed) * 0.16f + Fbm(x, y, n, 8, seed + 3) * 0.06f;
                    var c = baseColor * (1f - v); c.a = 1f;
                    px[y * n + x] = c;
                }
            return px;
        }

        static Color[] Noise(int n, Color baseColor, float amount, int seed)
        {
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    var c = baseColor * (1f - amount * Fbm(x, y, n, 6, seed)); c.a = 1f;
                    px[y * n + x] = c;
                }
            return px;
        }

        // Vertical boards 0.25 m wide (u in metres -> 4 boards per repeat) with grain.
        static Color[] Wood(int n)
        {
            var px = new Color[n * n];
            var rng = new System.Random(11);
            var shade = new float[4];
            for (int i = 0; i < 4; i++) shade[i] = (float)(rng.NextDouble() - 0.5) * 0.12f;
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int board = x * 4 / n;
                    float grain = Mathf.Sin((x * 0.9f + Fbm(x, y, n, 4, 5) * 40f) * 0.6f) * 0.5f + 0.5f;
                    float v = 1f + shade[board] - grain * 0.12f;
                    if ((x * 4) % n < 3) v *= 0.6f; // gaps between boards
                    px[y * n + x] = new Color(v, v, v, 1f);
                }
            return px;
        }

        static (Color[], int, int) Stars(int w, int h)
        {
            var px = new Color[w * h];
            var horizon = new Color(0.16f, 0.10f, 0.24f);
            var zenith = new Color(0.03f, 0.04f, 0.12f);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float t = y / (float)(h - 1);
                    var c = Color.Lerp(horizon, zenith, Mathf.SmoothStep(0f, 1f, t));
                    c *= 1f + 0.15f * (Fbm(x, y % w, w, 5, 21) - 0.5f);
                    c.a = 1f;
                    px[y * w + x] = c;
                }
            var rng = new System.Random(3);
            for (int i = 0; i < 1400; i++)
            {
                int x = rng.Next(w), y = rng.Next(h);
                float b = (float)Math.Pow(rng.NextDouble(), 3.0) * 0.9f + 0.1f;
                var tint = Color.Lerp(new Color(1f, 0.92f, 0.8f), new Color(0.8f, 0.88f, 1f), (float)rng.NextDouble());
                int radius = b > 0.75f ? 2 : 1;
                for (int dy = -radius; dy <= radius; dy++)
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        int xx = (x + dx + w) % w, yy = y + dy;
                        if (yy < 0 || yy >= h) continue;
                        float fall = Mathf.Exp(-(dx * dx + dy * dy) / (radius == 2 ? 1.2f : 0.35f));
                        px[yy * w + xx] = Color.Lerp(px[yy * w + xx], tint, Mathf.Clamp01(b * fall));
                    }
            }
            return (px, w, h);
        }

        static (Color[], int, int) Gradient(int w, int h)
        {
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float t = y / (float)(h - 1);
                float a = Mathf.Pow(1f - t, 1.8f) * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t * 25f) * 0.6f + 0.4f);
                for (int x = 0; x < w; x++) px[y * w + x] = new Color(1f, 1f, 1f, a);
            }
            return (px, w, h);
        }

        // Tileable value-noise helpers (period n).
        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                int h = x * 374761393 + y * 668265263 + seed * 982451653;
                h = (h ^ (h >> 13)) * 1274126177;
                return ((h ^ (h >> 16)) & 0xffff) / 65535f;
            }
        }

        static float ValueNoise(float x, float y, int period, int seed)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3 - 2 * fx); fy = fy * fy * (3 - 2 * fy);
            int X0 = ((x0 % period) + period) % period, Y0 = ((y0 % period) + period) % period;
            int X1 = (X0 + 1) % period, Y1 = (Y0 + 1) % period;
            float a = Hash(X0, Y0, seed), b = Hash(X1, Y0, seed), c = Hash(X0, Y1, seed), d = Hash(X1, Y1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        static float Fbm(int px, int py, int n, int baseCells, int seed)
        {
            float sum = 0f, amp = 0.5f;
            int cells = baseCells;
            for (int o = 0; o < 4; o++)
            {
                sum += amp * ValueNoise(px * cells / (float)n, py * cells / (float)n, cells, seed + o);
                amp *= 0.5f; cells *= 2;
            }
            return sum / 0.9375f;
        }

        static float Vein(int px, int py, int n, int seed)
        {
            float f = Fbm(px, py, n, 4, seed);
            return Mathf.Pow(1f - Mathf.Abs(Mathf.Sin(f * 12f)), 6f);
        }

        // ------------------------------------------------------------------ plumbing

        static GameObject AddPart(GameObject hall, string name, Mesh mesh, params Material[] materials)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(hall.transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterials = materials;
            r.lightProbeUsage = LightProbeUsage.Off;
            return go;
        }

        static Mesh SaveMesh(Mesh mesh, string name)
        {
            string path = $"{Root}/Meshes/{name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing)
            {
                existing.Clear();
                EditorUtility.CopySerialized(mesh, existing);
                existing.name = name;
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            mesh.name = name;
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        // Minimal mesh builder: positions, normals, UVs and one triangle list per submesh.
        class MB
        {
            readonly List<Vector3> _v = new List<Vector3>(), _n = new List<Vector3>();
            readonly List<Vector2> _uv = new List<Vector2>();
            readonly List<List<int>> _subs = new List<List<int>>();

            public MB(int submeshes) { for (int i = 0; i < submeshes; i++) _subs.Add(new List<int>()); }

            int V(Vector3 p, Vector3 n, Vector2 uv) { _v.Add(p); _n.Add(n); _uv.Add(uv); return _v.Count - 1; }

            // a b c d: bottom-left, top-left, top-right, bottom-right as seen from the front.
            public void Quad(int sub, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector2 ta, Vector2 tb, Vector2 tc, Vector2 td)
            {
                var n = Vector3.Cross(b - a, d - a).normalized;
                int ia = V(a, n, ta), ib = V(b, n, tb), ic = V(c, n, tc), id = V(d, n, td);
                _subs[sub].AddRange(new[] { ia, ib, ic, ia, ic, id });
            }

            // A floor triangle facing up, whatever order the corners come in. UVs: world xz.
            public void TriUp(int sub, Vector3 a, Vector3 b, Vector3 c)
            {
                if (Vector3.Cross(b - a, c - a).y < 0f) { var t = b; b = c; c = t; }
                int ia = V(a, Vector3.up, new Vector2(a.x, a.z)), ib = V(b, Vector3.up, new Vector2(b.x, b.z)), ic = V(c, Vector3.up, new Vector2(c.x, c.z));
                _subs[sub].AddRange(new[] { ia, ib, ic });
            }

            // A flat ring on the floor (facing up) between radii r0 < r1 and yaws y0 < y1 (degrees).
            public void Annulus(int sub, float r0, float r1, float yaw0, float yaw1, int segs, float y, float worldUV)
            {
                for (int j = 0; j < segs; j++)
                {
                    float a0 = Mathf.Lerp(yaw0, yaw1, j / (float)segs), a1 = Mathf.Lerp(yaw0, yaw1, (j + 1) / (float)segs);
                    Vector3 p00 = OnFloor(r0, a0, y), p10 = OnFloor(r1, a0, y), p11 = OnFloor(r1, a1, y), p01 = OnFloor(r0, a1, y);
                    if (r0 < 1e-4f) { TriUpUV(sub, p00, p10, p11, worldUV); continue; }
                    TriUpUV(sub, p00, p10, p11, worldUV); TriUpUV(sub, p00, p11, p01, worldUV);
                }
            }

            void TriUpUV(int sub, Vector3 a, Vector3 b, Vector3 c, float s)
            {
                if (Vector3.Cross(b - a, c - a).y < 0f) { var t = b; b = c; c = t; }
                int ia = V(a, Vector3.up, new Vector2(a.x, a.z) * s), ib = V(b, Vector3.up, new Vector2(b.x, b.z) * s), ic = V(c, Vector3.up, new Vector2(c.x, c.z) * s);
                _subs[sub].AddRange(new[] { ia, ib, ic });
            }

            // Surface of revolution around a vertical axis through `centre`. Profile points are
            // (radius, height), listed from the bottom up along the surface; faces point outward
            // (or inward/downward with flip). Each profile band gets its own flat normal.
            public void Lathe(int sub, Vector3 centre, IList<Vector2> profile, int segs, bool flip, float uRepeat = 1f, bool normalizeV = false)
            {
                float total = 0f;
                for (int k = 1; k < profile.Count; k++) total += Vector2.Distance(profile[k - 1], profile[k]);
                float vAt = 0f;
                for (int k = 0; k + 1 < profile.Count; k++)
                {
                    Vector2 p0 = profile[k], p1 = profile[k + 1];
                    float segLen = Vector2.Distance(p0, p1);
                    if (segLen < 1e-5f) continue;
                    float v0 = normalizeV ? vAt / total : vAt, v1 = normalizeV ? (vAt + segLen) / total : vAt + segLen;
                    vAt += segLen;
                    Vector2 d = (p1 - p0) / segLen;
                    Vector2 n2 = new Vector2(d.y, -d.x); // outward in (r, y)
                    if (flip) n2 = -n2;
                    for (int j = 0; j < segs; j++)
                    {
                        float f0 = j / (float)segs, f1 = (j + 1) / (float)segs;
                        float a0 = f0 * Mathf.PI * 2f, a1 = f1 * Mathf.PI * 2f;
                        Vector3 R0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0)), R1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));
                        Vector3 a = centre + R0 * p0.x + Vector3.up * p0.y, b = centre + R0 * p1.x + Vector3.up * p1.y;
                        Vector3 c = centre + R1 * p1.x + Vector3.up * p1.y, dd = centre + R1 * p0.x + Vector3.up * p0.y;
                        Vector3 na = R0 * n2.x + Vector3.up * n2.y, nb = R1 * n2.x + Vector3.up * n2.y;
                        int ia = V(a, na, new Vector2(f0 * uRepeat, v0)), ib = V(b, na, new Vector2(f0 * uRepeat, v1));
                        int ic = V(c, nb, new Vector2(f1 * uRepeat, v1)), id = V(dd, nb, new Vector2(f1 * uRepeat, v0));
                        if (!flip) _subs[sub].AddRange(new[] { ia, ib, ic, ia, ic, id });
                        else _subs[sub].AddRange(new[] { ia, ic, ib, ia, id, ic });
                    }
                }
            }

            public void Box(int sub, Vector3 centre, Vector3 size, Quaternion rot)
            {
                Vector3 h = size / 2f;
                Vector3 P(float x, float y, float z) => centre + rot * new Vector3(x * h.x, y * h.y, z * h.z);
                // -Z (front), +Z, -X, +X, +Y, -Y faces; each listed bottom-left, top-left, top-right, bottom-right from outside.
                Quad(sub, P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1), new Vector2(0, 0), new Vector2(0, size.y), new Vector2(size.x, size.y), new Vector2(size.x, 0));
                Quad(sub, P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), P(-1, -1, 1), new Vector2(0, 0), new Vector2(0, size.y), new Vector2(size.x, size.y), new Vector2(size.x, 0));
                Quad(sub, P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), P(-1, -1, -1), new Vector2(0, 0), new Vector2(0, size.y), new Vector2(size.z, size.y), new Vector2(size.z, 0));
                Quad(sub, P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1), new Vector2(0, 0), new Vector2(0, size.y), new Vector2(size.z, size.y), new Vector2(size.z, 0));
                Quad(sub, P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1), new Vector2(0, 0), new Vector2(0, size.z), new Vector2(size.x, size.z), new Vector2(size.x, 0));
                Quad(sub, P(-1, -1, 1), P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1), new Vector2(0, 0), new Vector2(0, size.z), new Vector2(size.x, size.z), new Vector2(size.x, 0));
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                if (_v.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(_v); mesh.SetNormals(_n); mesh.SetUVs(0, _uv);
                mesh.subMeshCount = _subs.Count;
                for (int i = 0; i < _subs.Count; i++) mesh.SetTriangles(_subs[i], i);
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                return mesh;
            }
        }
    }
}
