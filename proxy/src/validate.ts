// Request checks: the client may send a topic and nothing else.

import { fail, type Failure } from "./http";

export const TOPIC_MIN_CHARS = 3;
export const TOPIC_MAX_CHARS = 80;
/** Bytes. A topic of 80 characters is at most ~1 KB even fully \u-escaped. */
export const MAX_BODY_BYTES = 2048;

// Letters, combining marks, digits, punctuation, symbols and plain spaces (any script).
// Excludes control and format characters (zero-width, bidi overrides), private use,
// unassigned code points and line/paragraph separators.
export const PRINTABLE = /^[\p{L}\p{M}\p{N}\p{P}\p{S}\p{Zs}]+$/u;
export const HAS_WORD = /[\p{L}\p{N}]/u;

export type TopicResult = { ok: true; topic: string } | Failure;

/** Trims, collapses inner whitespace to single spaces, then checks length and characters. */
export function validateTopic(raw: unknown): TopicResult {
  if (typeof raw !== "string") return fail(400, "invalid_topic", "topic must be a string");
  const topic = raw.normalize("NFC").replace(/\s+/gu, " ").trim();
  const length = [...topic].length; // code points, not UTF-16 units
  if (length < TOPIC_MIN_CHARS) return fail(400, "invalid_topic", `topic must be at least ${TOPIC_MIN_CHARS} characters`);
  if (length > TOPIC_MAX_CHARS) return fail(400, "invalid_topic", `topic must be at most ${TOPIC_MAX_CHARS} characters`);
  if (!PRINTABLE.test(topic)) return fail(400, "invalid_topic", "topic may contain printable text only");
  if (!HAS_WORD.test(topic)) return fail(400, "invalid_topic", "topic must contain a letter or a digit");
  return { ok: true, topic };
}

/** Parses the JSON body: exactly one key, "topic". */
export function parseBody(text: string): TopicResult {
  let value: unknown;
  try {
    value = JSON.parse(text);
  } catch {
    return fail(400, "invalid_request", "body must be JSON: {\"topic\": \"...\"}");
  }
  if (value === null || typeof value !== "object" || Array.isArray(value))
    return fail(400, "invalid_request", "body must be a JSON object: {\"topic\": \"...\"}");
  const keys = Object.keys(value);
  if (keys.length !== 1 || keys[0] !== "topic")
    return fail(400, "invalid_request", "body must contain only \"topic\"");
  return validateTopic((value as { topic: unknown }).topic);
}

export function isJsonContentType(header: string | null): boolean {
  return (header ?? "").split(";")[0]!.trim().toLowerCase() === "application/json";
}

/** Reads the raw body, stopping as soon as it passes maxBytes. */
export async function readBytesCapped(request: Request, maxBytes: number): Promise<{ ok: true; bytes: Uint8Array } | Failure> {
  const tooLarge = fail(413, "body_too_large", `body must be at most ${maxBytes} bytes`);
  const declared = request.headers.get("content-length");
  if (declared !== null && Number(declared) > maxBytes) return tooLarge;
  if (!request.body) return { ok: true, bytes: new Uint8Array(0) };
  const reader = request.body.getReader();
  const chunks: Uint8Array[] = [];
  let total = 0;
  for (;;) {
    const { done, value } = await reader.read();
    if (done) break;
    total += value.byteLength;
    if (total > maxBytes) {
      await reader.cancel();
      return tooLarge;
    }
    chunks.push(value);
  }
  const bytes = new Uint8Array(total);
  let offset = 0;
  for (const c of chunks) {
    bytes.set(c, offset);
    offset += c.byteLength;
  }
  return { ok: true, bytes };
}

/** Reads the body as UTF-8, stopping as soon as it passes maxBytes. */
export async function readBodyCapped(request: Request, maxBytes: number): Promise<{ ok: true; text: string } | Failure> {
  const body = await readBytesCapped(request, maxBytes);
  if (!body.ok) return body;
  try {
    return { ok: true, text: new TextDecoder("utf-8", { fatal: true, ignoreBOM: false }).decode(body.bytes) };
  } catch {
    return fail(400, "invalid_request", "body must be UTF-8");
  }
}
