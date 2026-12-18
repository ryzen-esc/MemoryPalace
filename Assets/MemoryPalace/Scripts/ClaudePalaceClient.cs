using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace MemoryPalace
{
    // Asks Claude for a palace on a topic. Two routes, tried in this order:
    //   1. Proxy mode (public APK): POST <proxyUrl>/palace {"topic": "..."} to the Memory
    //      Palace proxy (proxy/CONTRACT.md), which holds the API key server-side.
    //   2. Direct mode (development): the Messages API with a developer key read at runtime
    //      from a local file, never stored in the project, the scene or the APK (docs/API_KEY.md).
    // Either way the reply is constrained to palace.schema.json and checked before use.
    public class ClaudePalaceClient : MonoBehaviour
    {
        public const string KeyFileName = "claude_key.txt";
        const string Endpoint = "https://api.anthropic.com/v1/messages";
        const string ApiVersion = "2026-10-21";
        const string FallbackBeta = "server-side-fallback-2026-07-01";

        [Header("Proxy (public, no secret)")]
        [Tooltip("Proxy URL and timeout. Empty URL: skip the proxy and use a developer key file if present.")]
        public PalaceServiceConfig config;

        [Header("Direct request (developer key)")]
        public string model = "claude-sonnet-5-5";
        [Tooltip("output_config.effort: low, medium, high, xhigh or max. Lower answers faster.")]
        public string effort = "low";
        public int maxTokens = 16000;
        [Tooltip("If a safety classifier declines, let the API re-run the request on its default fallback model.")]
        public bool serverSideFallbacks = true;
        [Tooltip("Seconds before the request is abandoned; the app then builds an offline palace.")]
        public int timeoutSeconds = 60;

        [Header("Prompt files (written by design/sync_app_data.py)")]
        public TextAsset systemPrompt;
        public TextAsset userPrompt;
        public TextAsset libraryKeys;
        public TextAsset apiSchema;

        public bool Busy { get; private set; }

        // On a device or the emulator: <persistentDataPath>/claude_key.txt, pushed with adb.
        public static string DeviceKeyPath => Path.Combine(Application.persistentDataPath, KeyFileName);
        // In the Editor: <project>/.secrets/claude_key.txt (gitignored), or ANTHROPIC_API_KEY.
        public static string EditorKeyPath =>
            Path.GetFullPath(Path.Combine(Application.dataPath, "..", ".secrets", KeyFileName));

        public bool HasApiKey => !string.IsNullOrEmpty(LoadApiKey());
        public bool HasProxy => config != null && config.HasProxy;
        // Whether a live room can be asked for at all (proxy URL set, or a developer key).
        public bool CanRequest => HasProxy || HasApiKey;

        static string LoadApiKey()
        {
#if UNITY_EDITOR
            var fromEditorFile = ReadKeyFile(EditorKeyPath);
            if (!string.IsNullOrEmpty(fromEditorFile)) return fromEditorFile;
            var fromEnv = Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY");
            if (!string.IsNullOrWhiteSpace(fromEnv)) return fromEnv.Trim();
#endif
            return ReadKeyFile(DeviceKeyPath);
        }

        static string ReadKeyFile(string path)
        {
            try { return File.Exists(path) ? File.ReadAllText(path).Trim() : null; }
            catch (Exception) { return null; } // unreadable file counts as no key; never log its contents
        }

        // Runs as a coroutine. Exactly one of onPalace / onError is called; the error is a short
        // reason fit for the status line. Proxy URL first, then the developer key.
        public IEnumerator RequestPalace(string topic, Action<PalaceData> onPalace, Action<string> onError)
        {
            if (HasProxy) return RequestViaProxy(topic, onPalace, onError);
            return RequestDirect(topic, onPalace, onError);
        }

        IEnumerator RequestViaProxy(string topic, Action<PalaceData> onPalace, Action<string> onError)
        {
            topic = (topic ?? "").Trim();
            string url = config.proxyUrl.Trim().TrimEnd('/') + "/palace";
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            { onError?.Invoke("proxy URL is not a web address"); yield break; }

            Busy = true;
            float started = Time.realtimeSinceStartup;
            UnityWebRequest request = null;
            string error = null;
            try
            {
                request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST);
                // Exactly {"topic": "..."}; the proxy refuses any other key. No Origin header.
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes("{\"topic\":" + Json(topic) + "}"));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = Mathf.Max(65, config.proxyTimeoutSeconds);
                request.SetRequestHeader("Content-Type", "application/json");
            }
            catch (Exception e) { error = "proxy URL is invalid (" + e.Message + ")"; }

            if (error == null)
            {
                UnityWebRequestAsyncOperation op = null;
                try { op = request.SendWebRequest(); }
                catch (Exception e) { error = "proxy request failed (" + e.Message + ")"; }
                if (op != null) yield return op; // the transfer itself runs off the main thread
            }
            Busy = false;
            float seconds = Time.realtimeSinceStartup - started;

            PalaceData palace = null;
            if (error == null)
            {
                if (request.result == UnityWebRequest.Result.ConnectionError)
                    error = "can't reach the live-room server (" + request.error + ")";
                else if (request.responseCode != 200)
                    error = DescribeProxyError(request.responseCode, request.downloadHandler?.text, out _);
                else
                {
                    try
                    {
                        palace = PalaceData.FromJson(request.downloadHandler.text);
                        error = Check(palace);
                        if (error != null) palace = null;
                    }
                    catch (Exception e) { error = "live room was unreadable (" + e.Message + ")"; }
                }
            }

            if (palace != null)
            {
                string answeredBy = request.GetResponseHeader("X-Palace-Model");
                string left = request.GetResponseHeader("X-RateLimit-Remaining");
                Debug.Log($"[MemoryPalace] Proxy built '{palace.title}' ({palace.ideas.Length} ideas) in {seconds:F1}s" +
                          $" (model {answeredBy ?? "?"}, rooms left this hour {left ?? "?"})");
                request.Dispose();
                onPalace?.Invoke(palace);
            }
            else
            {
                Debug.LogWarning($"[MemoryPalace] Proxy request failed after {seconds:F1}s: {error}");
                request?.Dispose();
                onError?.Invoke(error);
            }
        }

        // Turns a proxy error ({"error":{"code","message"}}, proxy/CONTRACT.md) into the short
        // text the contract suggests for the status line. Public for tests.
        public static string DescribeProxyError(long status, string body, out string code)
        {
            code = null;
            try { code = JsonUtility.FromJson<ErrorResponse>(body ?? "")?.error?.code; } catch (Exception) { }
            switch (code)
            {
                case "invalid_topic": return "Try a different topic";
                case "topic_refused": return "Claude declined this topic";
                case "rate_limited": return "Live rooms used up for now";
                case "daily_cap_reached": return "Live rooms used up for today";
                case "upstream_auth":
                case "upstream_rejected":
                case "not_configured": return "Live rooms are offline";
                case "upstream_busy": return "Claude is busy, try again shortly";
                case "upstream_timeout": return "Live room timed out";
                case "palace_cut_off":
                case "bad_palace":
                case "upstream_unreachable":
                case "upstream_error":
                case "internal_error": return "Live room failed";
                case null:
                case "": return $"live-room server error {status}";
                default: return $"live-room server error {status} ({code})"; // app bug or wrong URL
            }
        }

        IEnumerator RequestDirect(string topic, Action<PalaceData> onPalace, Action<string> onError)
        {
            var key = LoadApiKey();
            if (string.IsNullOrEmpty(key)) { onError?.Invoke("no API key"); yield break; }
            if (!systemPrompt || !userPrompt || !libraryKeys || !apiSchema)
            { onError?.Invoke("prompt files not assigned"); yield break; }

            Busy = true;
            float started = Time.realtimeSinceStartup;
            using (var request = new UnityWebRequest(Endpoint, UnityWebRequest.kHttpVerbPOST))
            {
                request.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(BuildBody(topic)));
                request.downloadHandler = new DownloadHandlerBuffer();
                request.timeout = timeoutSeconds;
                request.SetRequestHeader("content-type", "application/json");
                request.SetRequestHeader("x-api-key", key);
                request.SetRequestHeader("anthropic-version", ApiVersion);
                if (serverSideFallbacks) request.SetRequestHeader("anthropic-beta", FallbackBeta);

                yield return request.SendWebRequest(); // the transfer itself runs off the main thread
                Busy = false;

                float seconds = Time.realtimeSinceStartup - started;
                string error = null;
                PalaceData palace = null;

                if (request.result == UnityWebRequest.Result.ConnectionError)
                    error = "no connection (" + request.error + ")";
                else if (request.result == UnityWebRequest.Result.ProtocolError)
                    error = DescribeApiError(request.responseCode, request.downloadHandler.text);
                else
                    palace = ParsePalace(request.downloadHandler.text, out error);

                if (palace != null)
                {
                    Debug.Log($"[MemoryPalace] Claude built '{palace.title}' ({palace.ideas.Length} ideas) in {seconds:F1}s");
                    onPalace?.Invoke(palace);
                }
                else
                {
                    Debug.LogWarning($"[MemoryPalace] Claude request failed after {seconds:F1}s: {error}");
                    onError?.Invoke(error);
                }
            }
        }

        string BuildBody(string topic)
        {
            string system = systemPrompt.text.Replace("{{LIBRARY_KEYS}}", libraryKeys.text.Trim()).Trim();
            string user = userPrompt.text.Replace("{{TOPIC}}", topic).Trim();
            var sb = new StringBuilder(4096);
            sb.Append("{\"model\":").Append(Json(model))
              .Append(",\"max_tokens\":").Append(maxTokens)
              .Append(",\"system\":").Append(Json(system))
              .Append(",\"messages\":[{\"role\":\"user\",\"content\":").Append(Json(user)).Append("}]")
              .Append(",\"output_config\":{\"effort\":").Append(Json(effort))
              .Append(",\"format\":{\"type\":\"json_schema\",\"schema\":").Append(apiSchema.text.Trim()).Append("}}");
            if (serverSideFallbacks) sb.Append(",\"fallbacks\":\"default\"");
            sb.Append('}');
            return sb.ToString();
        }

        static PalaceData ParsePalace(string body, out string error)
        {
            MessageResponse response;
            try { response = JsonUtility.FromJson<MessageResponse>(body); }
            catch (Exception) { error = "unreadable response"; return null; }
            if (response == null) { error = "empty response"; return null; }

            switch (response.stop_reason)
            {
                case "refusal": error = "Claude declined this topic"; return null;
                case "max_tokens": error = "reply was cut off"; return null;
            }

            string text = null;
            if (response.content != null)
                foreach (var block in response.content)
                    if (block != null && block.type == "text" && !string.IsNullOrEmpty(block.text)) { text = block.text; break; }
            if (text == null) { error = "reply had no text"; return null; }

            PalaceData palace;
            try { palace = PalaceData.FromJson(text); }
            catch (Exception e) { error = "palace JSON invalid: " + e.Message; return null; }

            error = Check(palace);
            return error == null ? palace : null;
        }

        // Limits from palace.schema.json that structured outputs cannot enforce
        // (they are stripped from the schema we send).
        static string Check(PalaceData p)
        {
            if (p.ideas.Length < 3 || p.ideas.Length > 8) return $"palace has {p.ideas.Length} ideas (expected 3-8)";
            foreach (var idea in p.ideas)
            {
                if (idea == null || idea.@object == null || idea.recall == null || idea.recall.answers == null || idea.recall.answers.Length == 0)
                    return "an idea is missing its object or recall answers";
                if (idea.order < 1 || idea.order > 8) return $"idea order {idea.order} is outside 1-8";
                idea.@object.scale = idea.@object.scale <= 0f ? 1f : Mathf.Clamp(idea.@object.scale, 0.2f, 2f);
                for (int i = 0; i < idea.recall.answers.Length; i++)
                    idea.recall.answers[i] = (idea.recall.answers[i] ?? "").ToLowerInvariant();
            }
            if (string.IsNullOrWhiteSpace(p.title)) p.title = p.topic;
            return null;
        }

        static string DescribeApiError(long status, string body)
        {
            string kind = null;
            try { kind = JsonUtility.FromJson<ErrorResponse>(body)?.error?.type; } catch (Exception) { }
            switch (status)
            {
                case 401: return "API key not accepted (401)";
                case 403: return "API key lacks permission (403)";
                case 429: return "rate limited (429), try again shortly";
                case 529: return "Claude is overloaded (529), try again shortly";
                default: return $"API error {status}" + (string.IsNullOrEmpty(kind) ? "" : $" ({kind})");
            }
        }

        static string Json(string s)
        {
            var sb = new StringBuilder(s.Length + 16).Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default:
                        if (c < 0x20) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            return sb.Append('"').ToString();
        }

        // Only the response fields we read; JsonUtility ignores the rest
        // (thinking blocks, fallback blocks, usage, ...).
        [Serializable] class MessageResponse { public string stop_reason; public ContentBlock[] content; }
        [Serializable] class ContentBlock { public string type; public string text; }
        [Serializable] class ErrorResponse { public ErrorBody error; }
        // Messages API errors carry `type`; proxy errors carry `code` (proxy/CONTRACT.md).
        [Serializable] class ErrorBody { public string type; public string code; public string message; }
    }
}
