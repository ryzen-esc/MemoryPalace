using System.IO;
using UnityEngine;

namespace MemoryPalace
{
    // Where live rooms and voice come from. Holds no secret: the proxy URL is public by design
    // (proxy/CONTRACT.md), so it can ship in the APK. Empty URL = no proxy; the app then
    // uses a developer key file if there is one (docs/API_KEY.md), else offline palaces, and
    // stays text-only (no narration audio beyond bundled clips, no spoken topics).
    [CreateAssetMenu(menuName = "Memory Palace/Service Config")]
    public class PalaceServiceConfig : ScriptableObject
    {
        // Developer override, never shipped: a file holding just a URL, which wins over
        // proxyUrl (e.g. a local test server, or a fresh deploy, without rebuilding the APK).
        // Device/emulator: <persistentDataPath>/proxy_url.txt (push it with adb);
        // Editor: <project>/.secrets/proxy_url.txt (gitignored).
        public const string OverrideFileName = "proxy_url.txt";

        [Tooltip("Base URL of the Memory Palace proxy, e.g. https://memory-palace-proxy.<subdomain>.workers.dev " +
                 "(no trailing /palace). Leave empty to skip the proxy.")]
        public string proxyUrl = "";

        [Tooltip("Seconds before a proxy request is abandoned. The proxy gives Claude up to 55 s, so keep this at 65 or more " +
                 "to hear the proxy's own error first.")]
        [Min(65)] public int proxyTimeoutSeconds = 70;

        static string s_Override;
        static bool s_OverrideRead;

        // The URL in use: the developer override file if present, else proxyUrl.
        public string ProxyUrl
        {
            get
            {
                var o = Override();
                return string.IsNullOrEmpty(o) ? (proxyUrl ?? "").Trim() : o;
            }
        }

        public bool HasProxy => !string.IsNullOrWhiteSpace(ProxyUrl);

        public static string OverridePath =>
#if UNITY_EDITOR
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".secrets", OverrideFileName));
#else
            Path.Combine(Application.persistentDataPath, OverrideFileName);
#endif

        static string Override()
        {
            if (s_OverrideRead) return s_Override;
            s_OverrideRead = true;
            try
            {
                if (File.Exists(OverridePath)) s_Override = File.ReadAllText(OverridePath).Trim();
            }
            catch (System.Exception) { s_Override = null; }
            if (!string.IsNullOrEmpty(s_Override))
                Debug.Log($"[MemoryPalace] Proxy URL override from {OverrideFileName}: {s_Override}");
            return s_Override;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOverride() { s_OverrideRead = false; s_Override = null; } // re-read on each Play
    }
}
