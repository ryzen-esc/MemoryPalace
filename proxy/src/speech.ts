// Voice for the app, on Workers AI (no extra account or key: the Worker's AI binding).
//   POST /speak  {"text": "..."}   -> MP3 narration (Deepgram Aura-1)
//   POST /listen <16-bit PCM WAV>  -> {"text": "..."} (Whisper large-v3-turbo)
// The PICO emulator has no on-device text-to-speech or speech recognizer, so the app asks here.
// Contract: CONTRACT.md.

import { fail, type Failure } from "./http";
import { HAS_WORD, PRINTABLE } from "./validate";

export const TTS_MODEL = "@cf/deepgram/aura-1";
export const STT_MODEL = "@cf/openai/whisper-large-v3-turbo";

/** Aura-1 voices (Workers AI model page). */
export const SPEAKERS = [
  "angus", "asteria", "arcas", "orion", "orpheus", "athena",
  "luna", "zeus", "perseus", "helios", "hera", "stella",
] as const;
export const DEFAULT_SPEAKER = "athena";

/** A narration is an idea's title plus its summary: schema maxima 40 + 280 characters. */
export const SPEAK_MAX_CHARS = 360;
export const SPEAK_MAX_BODY_BYTES = 4096;
/** 15 s of 16 kHz mono 16-bit PCM is 480,000 bytes; leave room for the header. */
export const LISTEN_MAX_BYTES = 512 * 1024;
export const LISTEN_MIN_SECONDS = 0.3;
export const LISTEN_MAX_SECONDS = 15.5;
/** Transcripts longer than this are cut (a topic is at most 80 characters). */
export const TRANSCRIPT_MAX_CHARS = 200;
const MAX_AUDIO_OUT_BYTES = 4 * 1024 * 1024;
export const AI_TIMEOUT_MS = 25_000;

/** The slice of the Workers AI binding this Worker uses (tests pass a fake). */
export interface AiRunner {
  run(model: string, inputs: Record<string, unknown>): Promise<unknown>;
}

export function speakerFromEnv(value: unknown): string {
  const s = typeof value === "string" ? value.trim().toLowerCase() : "";
  return (SPEAKERS as readonly string[]).includes(s) ? s : DEFAULT_SPEAKER;
}

export type TextResult = { ok: true; text: string } | Failure;

/** Exactly {"text": "..."}: 1 to SPEAK_MAX_CHARS printable characters after trimming. */
export function parseSpeakBody(body: string): TextResult {
  let value: unknown;
  try {
    value = JSON.parse(body);
  } catch {
    return fail(400, "invalid_request", "body must be JSON: {\"text\": \"...\"}");
  }
  if (value === null || typeof value !== "object" || Array.isArray(value))
    return fail(400, "invalid_request", "body must be a JSON object: {\"text\": \"...\"}");
  const keys = Object.keys(value);
  if (keys.length !== 1 || keys[0] !== "text") return fail(400, "invalid_request", "body must contain only \"text\"");
  const raw = (value as { text: unknown }).text;
  if (typeof raw !== "string") return fail(400, "invalid_text", "text must be a string");
  const text = raw.normalize("NFC").replace(/\s+/gu, " ").trim();
  const length = [...text].length;
  if (length < 1 || !HAS_WORD.test(text)) return fail(400, "invalid_text", "text must contain a letter or a digit");
  if (length > SPEAK_MAX_CHARS) return fail(400, "invalid_text", `text must be at most ${SPEAK_MAX_CHARS} characters`);
  if (!PRINTABLE.test(text)) return fail(400, "invalid_text", "text may contain printable text only");
  return { ok: true, text };
}

export function isWavContentType(header: string | null): boolean {
  const t = (header ?? "").split(";")[0]!.trim().toLowerCase();
  return t === "audio/wav" || t === "audio/x-wav" || t === "audio/wave" || t === "audio/vnd.wave";
}

export type WavInfo = { ok: true; sampleRate: number; channels: number; seconds: number } | Failure;

/** Checks a RIFF/WAVE file of 16-bit PCM, mono or stereo, 8–48 kHz, LISTEN_MIN..MAX seconds long. */
export function parseWav(bytes: Uint8Array): WavInfo {
  const bad = (why: string) => fail(400, "invalid_audio", why);
  if (bytes.byteLength < 44) return bad("audio must be a WAV file");
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  const tag = (at: number) => String.fromCharCode(bytes[at]!, bytes[at + 1]!, bytes[at + 2]!, bytes[at + 3]!);
  if (tag(0) !== "RIFF" || tag(8) !== "WAVE") return bad("audio must be a WAV file");

  let format = 0, channels = 0, sampleRate = 0, bits = 0, dataBytes = -1;
  for (let at = 12; at + 8 <= bytes.byteLength; ) {
    const id = tag(at);
    const size = view.getUint32(at + 4, true);
    const body = at + 8;
    if (id === "fmt " && size >= 16 && body + 16 <= bytes.byteLength) {
      format = view.getUint16(body, true);
      channels = view.getUint16(body + 2, true);
      sampleRate = view.getUint32(body + 4, true);
      bits = view.getUint16(body + 14, true);
    } else if (id === "data") {
      dataBytes = Math.min(size, bytes.byteLength - body);
      break;
    }
    at = body + size + (size & 1);
  }
  if (format !== 1 || bits !== 16) return bad("audio must be 16-bit PCM WAV");
  if (channels < 1 || channels > 2) return bad("audio must be mono or stereo");
  if (sampleRate < 8000 || sampleRate > 48000) return bad("audio sample rate must be 8–48 kHz");
  if (dataBytes < 0) return bad("audio has no data");
  const seconds = dataBytes / (sampleRate * channels * 2);
  if (seconds < LISTEN_MIN_SECONDS) return bad(`audio must be at least ${LISTEN_MIN_SECONDS} s long`);
  if (seconds > LISTEN_MAX_SECONDS) return bad(`audio must be at most ${Math.floor(LISTEN_MAX_SECONDS)} s long`);
  return { ok: true, sampleRate, channels, seconds };
}

/** Runs a Workers AI model with a time limit; failures become contract errors. */
async function runModel(ai: AiRunner, model: string, inputs: Record<string, unknown>, timeoutMs: number):
  Promise<{ ok: true; value: unknown } | Failure> {
  let timer: ReturnType<typeof setTimeout> | undefined;
  const timeout = new Promise<"timeout">((resolve) => { timer = setTimeout(() => resolve("timeout"), timeoutMs); });
  try {
    const value = await Promise.race([ai.run(model, inputs), timeout]);
    if (value === "timeout") return fail(504, "upstream_timeout", "the voice service took too long");
    return { ok: true, value };
  } catch (e) {
    const message = e instanceof Error ? e.message : String(e);
    // Free-plan accounts are refused once the day's 10,000 neurons are used.
    if (/neuron|allocation|quota|exceeded/i.test(message))
      return { ...fail(503, "daily_cap_reached", "today's voice allowance is used up; try again tomorrow (UTC)"), detail: `${model}: ${message.slice(0, 200)}` };
    return { ...fail(502, "upstream_error", "the voice service failed"), detail: `${model}: ${message.slice(0, 200)}` };
  } finally {
    clearTimeout(timer);
  }
}

async function toBytes(value: unknown, maxBytes: number): Promise<Uint8Array | null> {
  if (value instanceof Uint8Array) return value;
  if (value instanceof ArrayBuffer) return new Uint8Array(value);
  if (value instanceof ReadableStream) {
    const reader = (value as ReadableStream<Uint8Array>).getReader();
    const chunks: Uint8Array[] = [];
    let total = 0;
    for (;;) {
      const { done, value: chunk } = await reader.read();
      if (done) break;
      total += chunk.byteLength;
      if (total > maxBytes) { await reader.cancel(); return null; }
      chunks.push(chunk);
    }
    const out = new Uint8Array(total);
    let offset = 0;
    for (const c of chunks) { out.set(c, offset); offset += c.byteLength; }
    return out;
  }
  if (value instanceof Response) return toBytes(value.body, maxBytes);
  // Some TTS models answer {"audio": "<base64 MP3>"}.
  if (value && typeof value === "object" && typeof (value as { audio?: unknown }).audio === "string")
    return base64ToBytes((value as { audio: string }).audio);
  return null;
}

export function bytesToBase64(bytes: Uint8Array): string {
  let s = "";
  for (let i = 0; i < bytes.length; i += 0x8000) s += String.fromCharCode(...bytes.subarray(i, i + 0x8000));
  return btoa(s);
}

function base64ToBytes(b64: string): Uint8Array | null {
  try {
    const s = atob(b64);
    const out = new Uint8Array(s.length);
    for (let i = 0; i < s.length; i++) out[i] = s.charCodeAt(i);
    return out;
  } catch {
    return null;
  }
}

/** Narration audio (MP3) for one text. */
export async function synthesize(ai: AiRunner, text: string, speaker: string, timeoutMs = AI_TIMEOUT_MS):
  Promise<{ ok: true; audio: Uint8Array } | Failure> {
  const result = await runModel(ai, TTS_MODEL, { text, speaker, encoding: "mp3" }, timeoutMs);
  if (!result.ok) return result;
  const audio = await toBytes(result.value, MAX_AUDIO_OUT_BYTES);
  if (!audio || audio.byteLength < 64) return { ...fail(502, "upstream_error", "the voice service returned no audio"), detail: `${TTS_MODEL}: empty or unknown reply` };
  return { ok: true, audio };
}

/** Text spoken in a WAV recording ("" when nothing was understood). */
export async function transcribe(ai: AiRunner, wav: Uint8Array, timeoutMs = AI_TIMEOUT_MS):
  Promise<{ ok: true; text: string } | Failure> {
  const result = await runModel(ai, STT_MODEL, { audio: bytesToBase64(wav), task: "transcribe", language: "en", vad_filter: true }, timeoutMs);
  if (!result.ok) return result;
  const raw = (result.value as { text?: unknown } | null)?.text;
  if (typeof raw !== "string") return { ...fail(502, "upstream_error", "the speech service returned no text"), detail: `${STT_MODEL}: no text field` };
  let text = raw.normalize("NFC").replace(/\s+/gu, " ").trim();
  if ([...text].length > TRANSCRIPT_MAX_CHARS) text = [...text].slice(0, TRANSCRIPT_MAX_CHARS).join("").trim();
  return { ok: true, text };
}
