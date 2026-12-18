using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityGLTF;

namespace MemoryPalace.EditorTools
{
    // Imports the cleaned library models (art/models/<key>.glb) with the glTF package
    // (com.plattar.unitygltf) into Assets/MemoryPalace/Models/<key>/, converts the
    // importer's built-in "Standard" materials to URP Lit (Standard renders pink under URP),
    // and fills the ObjectLibrary asset: one entry per key in design/object-library.json,
    // with the model's prefab when there is one and the placeholder primitive otherwise.
    //
    // Menu: Memory Palace > Import Library Models. Re-running replaces the imported models.
    public static class LibraryModelImporter
    {
        public const string ModelsFolder = "Assets/MemoryPalace/Models";
        public const string LibraryPath = "Assets/MemoryPalace/ObjectLibrary.asset";

        static string ProjectRoot => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static string ArtModels => Path.Combine(ProjectRoot, "art", "models");
        static string LibraryJson => Path.Combine(ProjectRoot, "design", "object-library.json");

        [MenuItem("Memory Palace/Import Library Models")]
        static void ImportFromMenu() => Debug.Log(ImportAll());

        // Imports every art/models/<key>.glb (or only the given keys), then rebuilds the library.
        public static string ImportAll(string[] onlyKeys = null)
        {
            var report = new StringBuilder();
            var placeholders = ReadPlaceholders();
            var keys = new List<string>(placeholders.Keys);
            if (onlyKeys != null && onlyKeys.Length > 0) keys = new List<string>(onlyKeys);

            int imported = 0;
            foreach (var key in keys)
            {
                string glb = Path.Combine(ArtModels, key + ".glb");
                if (!File.Exists(glb)) { report.AppendLine($"{key}: no model (placeholder)"); continue; }
                try
                {
                    report.AppendLine($"{key}: {ImportOne(key, glb)}");
                    imported++;
                }
                catch (Exception e)
                {
                    report.AppendLine($"{key}: FAILED {e.GetType().Name}: {e.Message}");
                }
            }
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            report.AppendLine($"Imported {imported} model(s).");
            report.AppendLine(RebuildLibrary(placeholders));
            return report.ToString();
        }

        static string ImportOne(string key, string glbPath)
        {
            string folder = $"{ModelsFolder}/{key}";
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            Directory.CreateDirectory(Path.Combine(ProjectRoot, ModelsFolder));

            bool done = false;
            var importer = new GLTFEditorImporter((step, current, total) => { }, () => done = true);
            importer.setupForPath(glbPath, Path.Combine(ProjectRoot, folder), key, false);
            importer.Load();
            for (int i = 0; !done && i < 100000; i++) importer.Update();
            if (!done) throw new Exception("importer did not finish");
            AssetDatabase.Refresh();

            var notes = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { folder }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                string note = ConvertToUrpLit(mat);
                if (note != null) notes.Add(note);
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { folder }))
            {
                // Library textures are small palettes/atlases: cap them like the art pipeline did.
                var ti = AssetImporter.GetAtPath(AssetDatabase.GUIDToAssetPath(guid)) as TextureImporter;
                if (ti != null && ti.maxTextureSize > 1024) { ti.maxTextureSize = 1024; ti.SaveAndReimport(); }
            }

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{folder}/{key}.prefab");
            if (prefab == null) throw new Exception("no prefab written");
            int tris = 0, renderers = 0;
            Bounds? bounds = null;
            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (!mf.sharedMesh) continue;
                renderers++;
                tris += mf.sharedMesh.triangles.Length / 3;
                var b = TransformBounds(mf.transform, prefab.transform, mf.sharedMesh.bounds);
                if (bounds == null) bounds = b; else { var bb = bounds.Value; bb.Encapsulate(b); bounds = bb; }
            }
            var size = bounds?.size ?? Vector3.zero;
            return $"{renderers} part(s), {tris} tris, size {size:F2}, min.y {bounds?.min.y:F3}" +
                   (notes.Count > 0 ? " [" + string.Join("; ", notes) + "]" : "");
        }

        // Bounds of a mesh in the prefab root's space (prefab parts may be nested).
        static Bounds TransformBounds(Transform part, Transform root, Bounds local)
        {
            var m = root.worldToLocalMatrix * part.localToWorldMatrix;
            var c = local.center; var e = local.extents;
            var result = new Bounds(m.MultiplyPoint3x4(c), Vector3.zero);
            for (int i = 0; i < 8; i++)
                result.Encapsulate(m.MultiplyPoint3x4(c + Vector3.Scale(e, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            return result;
        }

        // Rewrites a Standard material (as the glTF importer makes them) into URP Lit, in place,
        // so prefab references stay valid. Returns a note for emissive / transparent materials.
        static string ConvertToUrpLit(Material src)
        {
            if (src == null) return null;
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit == null) throw new Exception("URP Lit shader not found");
            if (src.shader == lit) return null;

            Color color = src.HasProperty("_Color") ? src.GetColor("_Color") : Color.white;
            Texture mainTex = src.HasProperty("_MainTex") ? src.GetTexture("_MainTex") : null;
            Vector2 mainScale = src.HasProperty("_MainTex") ? src.GetTextureScale("_MainTex") : Vector2.one;
            Vector2 mainOffset = src.HasProperty("_MainTex") ? src.GetTextureOffset("_MainTex") : Vector2.zero;
            float metallic = src.HasProperty("_Metallic") ? src.GetFloat("_Metallic") : 0f;
            float smooth = src.HasProperty("_Glossiness") ? src.GetFloat("_Glossiness") : 0.5f;
            Texture metalMap = src.HasProperty("_MetallicGlossMap") ? src.GetTexture("_MetallicGlossMap") : null;
            Texture bump = src.HasProperty("_BumpMap") ? src.GetTexture("_BumpMap") : null;
            float bumpScale = src.HasProperty("_BumpScale") ? src.GetFloat("_BumpScale") : 1f;
            Texture occlusion = src.HasProperty("_OcclusionMap") ? src.GetTexture("_OcclusionMap") : null;
            float occStrength = src.HasProperty("_OcclusionStrength") ? src.GetFloat("_OcclusionStrength") : 1f;
            Color emission = src.HasProperty("_EmissionColor") ? src.GetColor("_EmissionColor") : Color.black;
            Texture emissionMap = src.HasProperty("_EmissionMap") ? src.GetTexture("_EmissionMap") : null;
            float mode = src.HasProperty("_Mode") ? src.GetFloat("_Mode") : 0f; // 0 opaque, 1 cutout, 2/3 fade
            float cutoff = src.HasProperty("_Cutoff") ? src.GetFloat("_Cutoff") : 0.5f;

            var m = new Material(lit) { name = src.name };
            m.SetColor("_BaseColor", color);
            if (mainTex) { m.SetTexture("_BaseMap", mainTex); m.SetTextureScale("_BaseMap", mainScale); m.SetTextureOffset("_BaseMap", mainOffset); }
            m.SetFloat("_Metallic", metallic);
            m.SetFloat("_Smoothness", smooth);
            if (metalMap) { m.SetTexture("_MetallicGlossMap", metalMap); m.EnableKeyword("_METALLICSPECGLOSSMAP"); }
            if (bump) { m.SetTexture("_BumpMap", bump); m.SetFloat("_BumpScale", bumpScale); m.EnableKeyword("_NORMALMAP"); }
            if (occlusion) { m.SetTexture("_OcclusionMap", occlusion); m.SetFloat("_OcclusionStrength", occStrength); m.EnableKeyword("_OCCLUSIONMAP"); }

            string note = null;
            bool emissive = emissionMap || emission.maxColorComponent > 0.01f;
            if (emissive)
            {
                m.SetColor("_EmissionColor", emission);
                if (emissionMap) m.SetTexture("_EmissionMap", emissionMap);
                m.EnableKeyword("_EMISSION");
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                note = $"{src.name}: emissive";
            }
            else
            {
                m.SetColor("_EmissionColor", Color.black);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }

            if (mode >= 2f || color.a < 0.99f)
            {
                // Alpha-blended (e.g. glass).
                m.SetFloat("_Surface", 1f);
                m.SetFloat("_Blend", 0f);
                m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
                m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
                m.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
                m.SetFloat("_ZWrite", 0f);
                m.SetOverrideTag("RenderType", "Transparent");
                m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                m.SetShaderPassEnabled("DepthOnly", false);
                m.SetShaderPassEnabled("ShadowCaster", false);
                m.renderQueue = (int)RenderQueue.Transparent;
                note = (note == null ? "" : note + ", ") + $"{src.name}: transparent a={color.a:F2}";
            }
            else if (mode >= 1f)
            {
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", cutoff);
                m.EnableKeyword("_ALPHATEST_ON");
                m.SetOverrideTag("RenderType", "TransparentCutout");
                m.renderQueue = (int)RenderQueue.AlphaTest;
                note = (note == null ? "" : note + ", ") + $"{src.name}: cutout";
            }

            EditorUtility.CopySerialized(m, src);
            UnityEngine.Object.DestroyImmediate(m);
            EditorUtility.SetDirty(src);
            return note;
        }

        // key -> placeholder primitive, from design/object-library.json (the keys Claude may pick).
        static Dictionary<string, PrimitiveType> ReadPlaceholders()
        {
            var result = new Dictionary<string, PrimitiveType>();
            var text = File.ReadAllText(LibraryJson);
            foreach (Match m in Regex.Matches(text, "\"([a-z0-9-]+)\"\\s*:\\s*\\{\\s*\"placeholder\"\\s*:\\s*\"([a-z]+)\""))
            {
                PrimitiveType type;
                switch (m.Groups[2].Value)
                {
                    case "sphere": type = PrimitiveType.Sphere; break;
                    case "cylinder": type = PrimitiveType.Cylinder; break;
                    case "capsule": type = PrimitiveType.Capsule; break;
                    case "torus": type = PrimitiveType.Cylinder; break; // no torus primitive
                    default: type = PrimitiveType.Cube; break;
                }
                result[m.Groups[1].Value] = type;
            }
            if (result.Count == 0) throw new Exception("no keys found in design/object-library.json");
            return result;
        }

        static string RebuildLibrary(Dictionary<string, PrimitiveType> placeholders)
        {
            var library = AssetDatabase.LoadAssetAtPath<ObjectLibrary>(LibraryPath);
            if (library == null)
            {
                library = ScriptableObject.CreateInstance<ObjectLibrary>();
                AssetDatabase.CreateAsset(library, LibraryPath);
            }
            library.entries.Clear();
            int withModel = 0;
            var missing = new List<string>();
            foreach (var kv in placeholders)
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"{ModelsFolder}/{kv.Key}/{kv.Key}.prefab");
                library.entries.Add(new ObjectLibrary.Entry { key = kv.Key, prefab = prefab, placeholder = kv.Value });
                if (prefab) withModel++; else missing.Add(kv.Key);
            }
            EditorUtility.SetDirty(library);
            AssetDatabase.SaveAssets();
            return $"ObjectLibrary: {library.entries.Count} keys, {withModel} with a model; placeholders: {string.Join(", ", missing)}";
        }
    }
}
