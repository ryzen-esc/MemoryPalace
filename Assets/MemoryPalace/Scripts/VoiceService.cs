using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace MemoryPalace
{
    // Speech through the Memory Palace proxy (proxy/CONTRACT.md), because PICO OS (and its
    // emulator) has no on-device text-to-speech or speech recognizer an app can use:
    //   POST <proxy>/speak  {"text": "..."} -> MP3 narration (Workers AI, Deepgram Aura-1)
    //   POST <proxy>/listen <16-bit PCM WAV> -> {"text": "..."} (Workers AI, Whisper)
    // No key in the app: the proxy URL is public. Without a proxy URL, Available is false and
    // the app stays text-only (narration cards still show; preset rooms use bundled clips).
    public class VoiceService : MonoBehaviour
    {
        public PalaceServiceConfig config;
        [Tooltip("Seconds before a narration request is abandoned (the proxy gives the model 25 s).")]
        public int speakTimeoutSeconds = 30;
        [Tooltip("Seconds before a transcription request is abandoned.")]
        public int listenTimeoutSeconds = 30;

        public bool Available => config != null && config.HasProxy;

        string Url(string path) => config.ProxyUrl.TrimEnd('/') + path;

        // MP3 narration for `text`. onError gets a short reason for the log or card.
        public IEnumerator Speak(string text, Action<AudioClip> onClip, Action<string> onError)
        {
            if (!Available) { onError?.Invoke("voice is not set up"); yield break; }
            byte[] mp3 = null;
            string error = null;
            yield return Post(Url("/speak"), "application/json", Encoding.UTF8.GetBytes("{\"text\":" + Json(text) + "}"),
                speakTimeoutSeconds, (bytes, _) => mp3 = bytes, e => error = e);
            if (error != null) { onError?.Invoke(error); yield break; }

            // Decode through a temporary file: UnityWebRequestMultimedia decodes MP3 on every platform.
            string path = Path.Combine(Application.temporaryCachePath, $"narration-{Guid.NewGuid():N}.mp3");
            try { File.WriteAllBytes(path, mp3); }
            catch (Exception e) { onError?.Invoke("couldn't store the audio (" + e.Message + ")"); yield break; }
            using (var load = UnityWebRequestMultimedia.GetAudioClip(new Uri(path).AbsoluteUri, AudioType.MPEG))
            {
                ((DownloadHandlerAudioClip)load.downloadHandler).streamAudio = false;
                yield return load.SendWebRequest();
                AudioClip clip = null;
                if (load.result == UnityWebRequest.Result.Success)
                {
                    try { clip = DownloadHandlerAudioClip.GetContent(load); } catch (Exception) { clip = null; }
                }
                TryDelete(path);
                if (clip == null || clip.length <= 0f) { onError?.Invoke("couldn't decode the audio (" + load.error + ")"); yield break; }
                clip.name = "Narration";
                onClip?.Invoke(clip);
            }
        }

        // Text spoken in a WAV recording ("" when nothing was understood).
        public IEnumerator Transcribe(byte[] wav, Action<string> onText, Action<string> onError)
        {
            if (!Available) { onError?.Invoke("spoken topics need a live connection"); yield break; }
            string body = null, error = null;
            yield return Post(Url("/listen"), "audio/wav", wav, listenTimeoutSeconds,
                (bytes, _) => body = Encoding.UTF8.GetString(bytes), e => error = e);
            if (error != null) { onError?.Invoke(error); yield break; }
            TranscriptBody parsed = null;
            try { parsed = JsonUtility.FromJson<TranscriptBody>(body); } catch (Exception) { }
            if (parsed == null || parsed.text == null) { onError?.Invoke("speech service sent no text"); yield break; }
            onText?.Invoke(parsed.text.Trim());
        }

        IEnumerator Post(string url, string contentType, byte[] payload, int timeout, Action<byte[], string> onOk, Action<string> onError)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out _)) { onError("proxy URL is not a web address"); yield break; }
            float started = Time.realtimeSinceStartup;
            UnityWebRequest request;
            try
            {
                request = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
                {
                    uploadHandler = new UploadHandlerRaw(payload),
                    downloadHandler = new DownloadHandlerBuffer(),
                    timeout = Mathf.Max(5, timeout),
                };
                request.SetRequestHeader("Content-Type", contentType); // no Origin header: the proxy refuses browsers
            }
            catch (Exception e) { onError("voice request failed (" + e.Message + ")"); yield break; }

            using (request)
            {
                UnityWebRequestAsyncOperation op = null;
                string sendError = null;
                try { op = request.SendWebRequest(); }
                catch (Exception e) { sendError = "voice request failed (" + e.Message + ")"; }
                if (sendError != null) { onError(sendError); yield break; }
                yield return op;

                float seconds = Time.realtimeSinceStartup - started;
                if (request.result == UnityWebRequest.Result.ConnectionError)
                {
                    onError(request.error != null && request.error.ToLowerInvariant().Contains("timeout")
                        ? "voice timed out" : "no connection to the voice service");
                    Debug.LogWarning($"[MemoryPalace] Voice {UrlPath(url)} failed after {seconds:F1}s: {request.error}");
                    yield break;
                }
                if (request.responseCode != 200)
                {
                    string reason = DescribeError(request.responseCode, request.downloadHandler?.text);
                    Debug.LogWarning($"[MemoryPalace] Voice {UrlPath(url)} answered {request.responseCode} after {seconds:F1}s: {reason}");
                    onError(reason);
                    yield break;
                }
                Debug.Log($"[MemoryPalace] Voice {UrlPath(url)} OK in {seconds:F1}s ({request.downloadHandler.data?.Length ?? 0} bytes)");
                onOk(request.downloadHandler.data, request.GetResponseHeader("Content-Type"));
            }
        }

        static string UrlPath(string url) { try { return new Uri(url).AbsolutePath; } catch { return url; } }

        // Short, user-facing reason for a proxy voice error ({"error":{"code","message"}}).
        public static string DescribeError(long status, string body)
        {
            string code = null;
            try { code = JsonUtility.FromJson<ErrorResponse>(body ?? "")?.error?.code; } catch (Exception) { }
            switch (code)
            {
                case "not_configured": return "voice is not set up on the server";
                case "rate_limited": return "voice limit reached for now";
                case "daily_cap_reached": return "voice limit reached for today";
                case "invalid_audio": return "couldn't use that recording";
                case "invalid_text": return "nothing to say";
                case "upstream_timeout": return "voice timed out";
                default: return code != null ? "voice failed" : $"voice failed (HTTP {status})";
            }
        }

        static void TryDelete(string path) { try { File.Delete(path); } catch (Exception) { } }

        static string Json(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s ?? "")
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

        [Serializable] class TranscriptBody { public string text; }
        [Serializable] class ErrorResponse { public ErrorBody error; }
        [Serializable] class ErrorBody { public string code; public string message; }

        // 16-bit PCM WAV bytes from float samples (what /listen accepts).
        public static byte[] EncodeWav(float[] samples, int offset, int count, int channels, int rate)
        {
            using (var ms = new MemoryStream(44 + count * 2))
            using (var w = new BinaryWriter(ms))
            {
                int bytes = count * 2;
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + bytes);
                w.Write(Encoding.ASCII.GetBytes("WAVEfmt ")); w.Write(16); w.Write((short)1); w.Write((short)channels);
                w.Write(rate); w.Write(rate * channels * 2); w.Write((short)(channels * 2)); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(bytes);
                for (int i = offset; i < offset + count; i++)
                    w.Write((short)Mathf.Clamp(Mathf.RoundToInt(samples[i] * 32767f), -32768, 32767));
                return ms.ToArray();
            }
        }
    }
}
