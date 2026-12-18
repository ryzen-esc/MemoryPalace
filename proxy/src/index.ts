// Memory Palace proxy: POST /palace {"topic": "..."} -> palace JSON built by Claude.
// The API key stays in a Worker secret; the public APK only knows this URL.
// Contract: CONTRACT.md. Setup: README.md.

import { MODEL, requestPalace } from "./claude";
import { errorResponse, fail, jsonResponse, type Failure } from "./http";
import { clientKey, limitsFromEnv, type Limiter } from "./limiter";
import { isJsonContentType, MAX_BODY_BYTES, parseBody, readBodyCapped } from "./validate";

export { Limiter } from "./limiter";

export interface ProxyEnv {
  /** Worker secret. Never logged, never returned. */
  ANTHROPIC_API_KEY?: string;
  PER_IP_PER_HOUR?: string;
  DAILY_CAP?: string;
  LIMITER: DurableObjectNamespace<Limiter>;
}

export interface WorkerDeps {
  /** Replaces fetch for the Claude call (tests). */
  fetch?: typeof fetch;
  /** Durable Object instance name (tests use a fresh one each). */
  limiterName?: string;
  /** Clock (tests). */
  now?: () => number;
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

  if (pathname === "/health") {
    if (request.method !== "GET") return failed(fail(405, "method_not_allowed", "use GET"));
    // Says whether a key is set, never what it is. Costs nothing: no Claude call, no counter.
    return { response: jsonResponse(200, { ok: true, configured: Boolean(env.ANTHROPIC_API_KEY) }), code: "ok" };
  }
  if (pathname !== "/palace") return failed(fail(404, "not_found", "the only endpoint is POST /palace"));
  // CORS is off: no preflight answers and no Access-Control-* headers, and requests from
  // web pages (which always carry Origin) are refused before anything is counted.
  if (request.method !== "POST") return failed(fail(405, "method_not_allowed", "use POST"));
  if (request.headers.has("origin")) return failed(fail(403, "origin_not_allowed", "browser requests are not allowed"));
  if (!isJsonContentType(request.headers.get("content-type")))
    return failed(fail(415, "unsupported_media_type", "send Content-Type: application/json"));

  const body = await readBodyCapped(request, MAX_BODY_BYTES);
  if (!body.ok) return failed(body);
  const parsed = parseBody(body.text);
  if (!parsed.ok) return failed(parsed);

  const apiKey = env.ANTHROPIC_API_KEY?.trim();
  if (!apiKey) return failed(fail(503, "not_configured", "live rooms are not set up on this server"));

  const now = deps.now ? deps.now() : Date.now();
  const limiter = env.LIMITER.get(env.LIMITER.idFromName(deps.limiterName ?? "global"));
  const decision = await limiter.take(await clientKey(request.headers.get("cf-connecting-ip")), limitsFromEnv(env), now);
  if (!decision.ok) {
    return failed(
      decision.reason === "rate_limited"
        ? fail(429, "rate_limited", "too many rooms from this network; try again later", decision.retryAfterSeconds)
        : fail(503, "daily_cap_reached", "today's live rooms are used up; try again tomorrow (UTC)", decision.retryAfterSeconds),
    );
  }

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
