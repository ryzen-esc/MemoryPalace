// Memory Palace proxy: POST /palace {"topic": "..."} -> palace JSON built by Claude,
// POST /speak {"text": "..."} -> MP3 narration, POST /listen <WAV> -> {"text": "..."}
// (voice on Workers AI). The API key stays in a Worker secret; the public APK only knows
// this URL. Contract: CONTRACT.md. Setup: README.md.

import { MODEL, requestPalace } from "./claude";
import { errorResponse, fail, jsonResponse, type Failure } from "./http";
import { clientKey, limitsFromEnv, speechLimitsFromEnv, type Bucket, type Limiter, type Limits } from "./limiter";
import {
  isWavContentType, LISTEN_MAX_BYTES, parseSpeakBody, parseWav, SPEAK_MAX_BODY_BYTES, speakerFromEnv, synthesize,
  transcribe, TTS_MODEL, STT_MODEL, type AiRunner,
} from "./speech";
import { isJsonContentType, MAX_BODY_BYTES, parseBody, readBodyCapped, readBytesCapped } from "./validate";

export { Limiter } from "./limiter";

export interface ProxyEnv {
  /** Worker secret. Never logged, never returned. */
  ANTHROPIC_API_KEY?: string;
  PER_IP_PER_HOUR?: string;
  DAILY_CAP?: string;
  /** Workers AI binding for /speak and /listen. Missing: both answer 503 not_configured. */
  AI?: AiRunner;
  /** Aura-1 voice for /speak (default athena). */
  TTS_SPEAKER?: string;
  SPEAK_PER_IP_PER_HOUR?: string;
  SPEAK_DAILY_CAP?: string;
  LISTEN_PER_IP_PER_HOUR?: string;
  LISTEN_DAILY_CAP?: string;
  LIMITER: DurableObjectNamespace<Limiter>;
}

export interface WorkerDeps {
  /** Replaces fetch for the Claude call (tests). */
  fetch?: typeof fetch;
  /** Durable Object instance name (tests use a fresh one each). */
  limiterName?: string;
  /** Clock (tests). */
  now?: () => number;
  /** Replaces the Workers AI binding (tests). */
  ai?: AiRunner;
}

type Outcome = { response: Response; code: string; failure?: Failure };

export function createWorker(deps: WorkerDeps = {}): ExportedHandler<ProxyEnv> {
  return {
    async fetch(request, env): Promise<Response> {
      const started = Date.now();
      let outcome: Outcome;
      try {
        outcome = await route(request, env, deps);
      } catch {
        const f = fail(500, "internal_error", "unexpected error");
        outcome = { response: errorResponse(f), code: f.code, failure: f };
      }
      // One line per request: no key, no topic text, no IP.
      console.log(
        JSON.stringify({
          path: new URL(request.url).pathname,
          status: outcome.response.status,
          code: outcome.code,
          ms: Date.now() - started,
          ...(outcome.failure?.detail ? { upstream: outcome.failure.detail } : {}),
        }),
      );
      return outcome.response;
    },
  };
}

export default createWorker();

function failed(f: Failure): Outcome {
  return { response: errorResponse(f), code: f.code, failure: f };
}

async function route(request: Request, env: ProxyEnv, deps: WorkerDeps): Promise<Outcome> {
  const { pathname } = new URL(request.url);
  const ai = deps.ai ?? env.AI;

  if (pathname === "/health") {
    if (request.method !== "GET") return failed(fail(405, "method_not_allowed", "use GET"));
    // Says whether a key and the voice binding are set, never what the key is. Costs nothing.
    return { response: jsonResponse(200, { ok: true, configured: Boolean(env.ANTHROPIC_API_KEY), voice: Boolean(ai) }), code: "ok" };
  }
  if (pathname !== "/palace" && pathname !== "/speak" && pathname !== "/listen")
    return failed(fail(404, "not_found", "endpoints: POST /palace, POST /speak, POST /listen"));
  // CORS is off: no preflight answers and no Access-Control-* headers, and requests from
  // web pages (which always carry Origin) are refused before anything is counted.
  if (request.method !== "POST") return failed(fail(405, "method_not_allowed", "use POST"));
  if (request.headers.has("origin")) return failed(fail(403, "origin_not_allowed", "browser requests are not allowed"));
  if (pathname === "/speak") return speak(request, env, deps, ai);
  if (pathname === "/listen") return listen(request, env, deps, ai);

  if (!isJsonContentType(request.headers.get("content-type")))
    return failed(fail(415, "unsupported_media_type", "send Content-Type: application/json"));

  const body = await readBodyCapped(request, MAX_BODY_BYTES);
  if (!body.ok) return failed(body);
  const parsed = parseBody(body.text);
  if (!parsed.ok) return failed(parsed);

  const apiKey = env.ANTHROPIC_API_KEY?.trim();
  if (!apiKey) return failed(fail(503, "not_configured", "live rooms are not set up on this server"));

  const decision = await take(request, env, deps, limitsFromEnv(env), "palace");
  if (!decision.ok) return failed(decision.failure);

  const result = await requestPalace(parsed.topic, apiKey, { fetch: deps.fetch });
  if (!result.ok) return failed(result);
  return {
    response: jsonResponse(200, result.palace, {
      "x-palace-model": result.model || MODEL,
      "x-ratelimit-remaining": String(decision.clientRemaining),
    }),
    code: "ok",
  };
}

const REFUSALS: Record<Bucket, { hour: string; day: string }> = {
  palace: { hour: "too many rooms from this network; try again later", day: "today's live rooms are used up; try again tomorrow (UTC)" },
  speak: { hour: "too many narrations from this network; try again later", day: "today's narrations are used up; try again tomorrow (UTC)" },
  listen: { hour: "too many spoken topics from this network; try again later", day: "today's spoken topics are used up; try again tomorrow (UTC)" },
};

/** Counts the request in `bucket`, or says why it can't be served. */
async function take(request: Request, env: ProxyEnv, deps: WorkerDeps, limits: Limits, bucket: Bucket):
  Promise<{ ok: true; clientRemaining: number } | { ok: false; failure: Failure }> {
  const now = deps.now ? deps.now() : Date.now();
  const limiter = env.LIMITER.get(env.LIMITER.idFromName(deps.limiterName ?? "global"));
  const decision = await limiter.take(await clientKey(request.headers.get("cf-connecting-ip")), limits, now, bucket);
  if (decision.ok) return { ok: true, clientRemaining: decision.clientRemaining };
  const text = REFUSALS[bucket];
  return {
    ok: false,
    failure: decision.reason === "rate_limited"
      ? fail(429, "rate_limited", text.hour, decision.retryAfterSeconds)
      : fail(503, "daily_cap_reached", text.day, decision.retryAfterSeconds),
  };
}

async function speak(request: Request, env: ProxyEnv, deps: WorkerDeps, ai: AiRunner | undefined): Promise<Outcome> {
  if (!isJsonContentType(request.headers.get("content-type")))
    return failed(fail(415, "unsupported_media_type", "send Content-Type: application/json"));
  const body = await readBodyCapped(request, SPEAK_MAX_BODY_BYTES);
  if (!body.ok) return failed(body);
  const parsed = parseSpeakBody(body.text);
  if (!parsed.ok) return failed(parsed);
  if (!ai) return failed(fail(503, "not_configured", "voice is not set up on this server"));

  const decision = await take(request, env, deps, speechLimitsFromEnv(env).speak, "speak");
  if (!decision.ok) return failed(decision.failure);

  const result = await synthesize(ai, parsed.text, speakerFromEnv(env.TTS_SPEAKER));
  if (!result.ok) return failed(result);
  return {
    response: new Response(result.audio, {
      status: 200,
      headers: {
        "content-type": "audio/mpeg",
        "cache-control": "no-store",
        "x-content-type-options": "nosniff",
        "x-voice-model": TTS_MODEL,
        "x-ratelimit-remaining": String(decision.clientRemaining),
      },
    }),
    code: "ok",
  };
}

async function listen(request: Request, env: ProxyEnv, deps: WorkerDeps, ai: AiRunner | undefined): Promise<Outcome> {
  if (!isWavContentType(request.headers.get("content-type")))
    return failed(fail(415, "unsupported_media_type", "send Content-Type: audio/wav"));
  const body = await readBytesCapped(request, LISTEN_MAX_BYTES);
  if (!body.ok) return failed(body);
  const wav = parseWav(body.bytes);
  if (!wav.ok) return failed(wav);
  if (!ai) return failed(fail(503, "not_configured", "voice is not set up on this server"));

  const decision = await take(request, env, deps, speechLimitsFromEnv(env).listen, "listen");
  if (!decision.ok) return failed(decision.failure);

  const result = await transcribe(ai, body.bytes);
  if (!result.ok) return failed(result);
  return {
    response: jsonResponse(200, { text: result.text }, {
      "x-voice-model": STT_MODEL,
      "x-ratelimit-remaining": String(decision.clientRemaining),
    }),
    code: "ok",
  };
}
