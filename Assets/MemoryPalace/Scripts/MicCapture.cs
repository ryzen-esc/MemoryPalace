using System;
using System.Collections;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace MemoryPalace
{
    // Records one spoken phrase from the microphone, only while the learner asked for it (PICO's
    // microphone guidance: off by default, clearly on while listening, easy to stop). Asks for
    // RECORD_AUDIO the first time; stops on its own after a pause, at maxSeconds, or on Stop().
    // Result: 16 kHz mono 16-bit WAV bytes, trimmed to the speech (what the proxy's /listen takes).
    public class MicCapture : MonoBehaviour
    {
        public const int Rate = 16000;
        [Tooltip("Longest phrase recorded (seconds).")]
        public float maxSeconds = 8f;
        [Tooltip("Give up if no speech starts within this many seconds.")]
        public float waitForSpeechSeconds = 7f;
        [Tooltip("Stop after this much quiet once speech has started (seconds).")]
        public float endSilenceSeconds = 1.1f;
        [Tooltip("RMS level (0-1) over 100 ms that counts as speech.")]
        public float speechLevel = 0.006f;
        [Tooltip("RMS level below which a 100 ms window counts as quiet.")]
        public float quietLevel = 0.003f;
        [Tooltip("Ignore this much audio after the microphone starts delivering (opening click).")]
        public float ignoreStartSeconds = 0.3f;
        [Tooltip("Extra seconds to wait while the microphone delivers only digital silence (emulator warm-up).")]
        public float deadAllowanceSeconds = 6f;
        [Tooltip("Restart the microphone after this much digital silence before speech (emulator first-recording quirk).")]
        public float restartAfterDeadSeconds = 1.5f;

        public bool Listening { get; private set; }
        public float Level { get; private set; } // latest 100 ms RMS, for a meter

        bool _stopRequested;

        public void Stop() => _stopRequested = true;

        static int CountBits(int v) { int n = 0; for (; v != 0; v &= v - 1) n++; return n; }

        public static bool HasPermission
        {
            get
            {
#if UNITY_ANDROID && !UNITY_EDITOR
                return Permission.HasUserAuthorizedPermission(Permission.Microphone);
#else
                return true;
#endif
            }
        }

        // Asks for the microphone if needed; onDone(true) once it may be used.
        public IEnumerator EnsurePermission(Action<bool> onDone)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (Permission.HasUserAuthorizedPermission(Permission.Microphone)) { onDone(true); yield break; }
            bool? answer = null;
            var cb = new PermissionCallbacks();
            cb.PermissionGranted += _ => answer = true;
            cb.PermissionDenied += _ => answer = false;
            Permission.RequestUserPermission(Permission.Microphone, cb);
            float started = Time.realtimeSinceStartup;
            while (answer == null && Time.realtimeSinceStartup - started < 120f) yield return null;
            Debug.Log("[MemoryPalace] Microphone permission: " + (answer == null ? "no answer" : answer.Value ? "granted" : "denied"));
            onDone(answer == true || Permission.HasUserAuthorizedPermission(Permission.Microphone));
#else
            onDone(true);
            yield break;
#endif
        }

        // Records one phrase. onWav gets the WAV bytes; onError a short reason for the panel.
        public IEnumerator Capture(Action<byte[]> onWav, Action<string> onError)
        {
            if (Listening) { onError("already listening"); yield break; }
            if (Microphone.devices.Length == 0) Debug.LogWarning("[MemoryPalace] Microphone.devices is empty; trying the default microphone");
            Listening = true;
            _stopRequested = false;
            Level = 0f;
            const int buffer = 12; // seconds, looping ring buffer
            var clip = Microphone.Start(null, true, buffer, Rate);
            try
            {
                if (clip == null) { onError("the microphone didn't start"); yield break; }
                // The emulator's microphone can take a few seconds to deliver its first samples.
                float waitStart = Time.realtimeSinceStartup;
                while (Microphone.GetPosition(null) <= 0 && Time.realtimeSinceStartup - waitStart < 4f && !_stopRequested) yield return null;
                if (Microphone.GetPosition(null) <= 0) { onError("the microphone didn't start"); yield break; }

                int total = buffer * Rate;
                // Room for the phrase plus a slow start (dead air while the microphone warms up).
                var samples = new float[Mathf.CeilToInt((maxSeconds + deadAllowanceSeconds + 1f) * Rate)];
                int count = 0, read = Microphone.GetPosition(null);
                int firstSpeech = -1, lastSpeech = -1, liveFrom = -1;
                float peak = 0f;
                const int window = Rate / 10;
                var chunk = new float[window];
                int recentLoud = 0;   // loud windows among the last few, as bits
                int deadRun = 0, restarts = 0;
                float started = Time.realtimeSinceStartup;
                Debug.Log("[MemoryPalace] Microphone on: listening for a topic");

                while (!_stopRequested)
                {
                    int pos = Microphone.GetPosition(null);
                    int available = (pos - read + total) % total;
                    while (available >= window && count + window <= samples.Length)
                    {
                        // GetData wraps around the end of a looping clip.
                        clip.GetData(chunk, read);
                        Array.Copy(chunk, 0, samples, count, window);
                        double sum = 0;
                        float windowPeak = 0f;
                        for (int i = 0; i < window; i++) { float v = chunk[i]; sum += v * v; float a = Mathf.Abs(v); if (a > windowPeak) windowPeak = a; }
                        Level = Mathf.Sqrt((float)(sum / window));
                        // The PICO emulator's microphone starts with a short burst and then exact zeros
                        // until the host input is really flowing: count only "live" audio, and ignore
                        // the first moments of it (the opening click).
                        bool dead = windowPeak < 1e-4f;
                        deadRun = dead ? deadRun + window : 0;
                        // A real microphone never gives 100 ms of exact zeros, so dead air before the
                        // phrase means the input isn't flowing yet: start counting again.
                        if (dead && firstSpeech < 0) { liveFrom = -1; recentLoud = 0; }
                        else if (!dead && liveFrom < 0) liveFrom = count;
                        bool settled = liveFrom >= 0 && count - liveFrom >= Rate * ignoreStartSeconds;
                        if (settled && windowPeak > peak) peak = windowPeak;
                        bool loud = settled && Level >= speechLevel;
                        recentLoud = ((recentLoud << 1) | (loud ? 1 : 0)) & 0x1F;
                        if (firstSpeech < 0)
                        {
                            // Speech starts with sustained voice: 3 loud windows within half a second.
                            if (CountBits(recentLoud) >= 3) { firstSpeech = Mathf.Max(0, count + window - Rate / 2); lastSpeech = count + window; }
                        }
                        else if (Level >= speechLevel || (Level >= quietLevel && loud)) lastSpeech = count + window;
                        else if (Level >= quietLevel) lastSpeech = Mathf.Max(lastSpeech, count + window - window / 2); // soft tail
                        count += window;
                        read = (read + window) % total;
                        available -= window;
                    }
                    // In the emulator the first recording after the app starts can stay all zeros;
                    // a fresh recording session then works. Restart (up to twice) on dead air.
                    if (firstSpeech < 0 && deadRun >= Rate * restartAfterDeadSeconds && restarts < 2 && !_stopRequested)
                    {
                        restarts++;
                        deadRun = 0;
                        Debug.Log($"[MemoryPalace] Microphone sent only silence; restarting it ({restarts})");
                        Microphone.End(null);
                        if (clip) Destroy(clip);
                        clip = Microphone.Start(null, true, buffer, Rate);
                        if (clip == null) { onError("the microphone didn't start"); yield break; }
                        float w0 = Time.realtimeSinceStartup;
                        while (Microphone.GetPosition(null) <= 0 && Time.realtimeSinceStartup - w0 < 3f && !_stopRequested) yield return null;
                        read = Mathf.Max(0, Microphone.GetPosition(null));
                        continue;
                    }
                    float live = liveFrom < 0 ? 0f : (count - liveFrom) / (float)Rate;
                    float deadAir = (liveFrom < 0 ? count : liveFrom) / (float)Rate;
                    if (firstSpeech < 0 && live >= waitForSpeechSeconds) break;
                    if (liveFrom < 0 && deadAir >= waitForSpeechSeconds + deadAllowanceSeconds) break;
                    if (firstSpeech >= 0 && (count - lastSpeech) / (float)Rate >= endSilenceSeconds) break;
                    if (firstSpeech >= 0 && (count - firstSpeech) / (float)Rate >= maxSeconds) break;
                    if (count + window > samples.Length) break;
                    if (Time.realtimeSinceStartup - started > maxSeconds + deadAllowanceSeconds + 4f + restarts * 3f) break; // samples stopped coming
                    yield return null;
                }

                float secondsHeard = count / (float)Rate;
                Debug.Log($"[MemoryPalace] Microphone off after {secondsHeard:F1}s: peak {peak:F4}, speech " +
                          (firstSpeech < 0 ? "none" : $"{firstSpeech / (float)Rate:F1}-{lastSpeech / (float)Rate:F1}s"));
                if (count == 0) { onError("the microphone sent nothing"); yield break; }
                if (liveFrom < 0 || peak < 0.0005f) { onError("the microphone sent silence (check the Mac's / headset's mic)"); yield break; }
                if (firstSpeech < 0)
                {
                    // Stopped by hand before the level crossed the threshold: send it all and let the service judge.
                    if (!_stopRequested) { onError("didn't hear anything"); yield break; }
                    firstSpeech = Mathf.Min(count, liveFrom + Mathf.RoundToInt(Rate * ignoreStartSeconds)); lastSpeech = count;
                }
                int from = Mathf.Max(0, firstSpeech - Rate * 3 / 10);
                int to = Mathf.Min(count, lastSpeech + Rate * 4 / 10);
                if (to - from < Rate / 2) to = Mathf.Min(count, from + Rate / 2);
                onWav(VoiceService.EncodeWav(samples, from, to - from, 1, Rate));
            }
            finally
            {
                Microphone.End(null);
                if (clip) Destroy(clip);
                Listening = false;
                _stopRequested = false;
                Level = 0f;
            }
        }
    }
}
