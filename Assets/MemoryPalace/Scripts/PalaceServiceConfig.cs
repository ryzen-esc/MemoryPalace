using UnityEngine;

namespace MemoryPalace
{
    // Where live rooms come from. Holds no secret: the proxy URL is public by design
    // (proxy/CONTRACT.md), so it can ship in the APK. Empty URL = no proxy; the app then
    // uses a developer key file if there is one (docs/API_KEY.md), else offline palaces.
    [CreateAssetMenu(menuName = "Memory Palace/Service Config")]
    public class PalaceServiceConfig : ScriptableObject
    {
        [Tooltip("Base URL of the Memory Palace proxy, e.g. https://memory-palace-proxy.<subdomain>.workers.dev " +
                 "(no trailing /palace). Leave empty to skip the proxy.")]
        public string proxyUrl = "";

        [Tooltip("Seconds before a proxy request is abandoned. The proxy gives Claude up to 55 s, so keep this at 65 or more " +
                 "to hear the proxy's own error first.")]
        [Min(65)] public int proxyTimeoutSeconds = 70;

        public bool HasProxy => !string.IsNullOrWhiteSpace(proxyUrl);
    }
}
