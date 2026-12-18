// The one Claude call the proxy makes. Same request as the Unity app's
// ClaudePalaceClient: model, effort, structured output schema, prompts and server-side
// fallback. Only the topic comes from the client; everything else is fixed here.

import Anthropic from "@anthropic-ai/sdk";
import { PALACE_SCHEMA, SYSTEM_PROMPT, USER_PROMPT_TEMPLATE } from "./generated/palace-prompt";
import { fail, type Failure } from "./http";
import { checkPalace, type Palace } from "./palace";

export const MODEL = "claude-sonnet-5-5";
export const EFFORT = "low";
/** Output cap per palace (thinking included). A palace is ~1-2.5K tokens; this bounds the worst case. */
export const MAX_TOKENS = 8000;
export const FALLBACK_BETA = "server-side-fallback-2026-07-01";
/** One attempt, no SDK retries, so the app hears back within this time. */
export const UPSTREAM_TIMEOUT_MS = 55_000;
const API_BASE_URL = "https://api.anthropic.com";

export type PalaceParams = Anthropic.Beta.Messages.MessageCreateParamsNonStreaming;

export function buildPalaceParams(topic: string): PalaceParams {
  return {
    model: MODEL,
    max_tokens: MAX_TOKENS,
    system: SYSTEM_PROMPT,
    // Function replacer: a topic like "$&" must be inserted literally.
    messages: [{ role: "user", content: USER_PROMPT_TEMPLATE.replace("{{TOPIC}}", () => topic) }],
    output_config: { effort: EFFORT, format: { type: "json_schema", schema: PALACE_SCHEMA } },
    // If a safety classifier declines, the API re-runs the request on Anthropic's default
    // fallback model for that category, inside the same call.
    betas: [FALLBACK_BETA],
    fallbacks: "default",
  };
}

export type PalaceResult = { ok: true; palace: Palace; model: string } | Failure;

export interface RequestOptions {
  /** Replaces fetch (tests). */
  fetch?: typeof fetch;
  /** Replaces UPSTREAM_TIMEOUT_MS (tests). */
  timeoutMs?: number;
}

export async function requestPalace(topic: string, apiKey: string, options: RequestOptions = {}): Promise<PalaceResult> {
  const client = new Anthropic({
    apiKey,
    baseURL: API_BASE_URL, // fixed: ignore any ANTHROPIC_BASE_URL in the environment
    timeout: options.timeoutMs ?? UPSTREAM_TIMEOUT_MS,
    maxRetries: 0,
    logLevel: "off", // the SDK never logs here, so request headers can't reach the logs
    ...(options.fetch ? { fetch: options.fetch } : {}),
  });

  let message: Anthropic.Beta.Messages.BetaMessage;
  try {
    message = await client.beta.messages.create(buildPalaceParams(topic));
  } catch (error) {
    return { ...describeError(error), ...withDetail(error) };
  }

  if (message.stop_reason === "refusal")
    return fail(422, "topic_refused", "Claude declined this topic; try another one");
  if (message.stop_reason === "max_tokens")
    return fail(502, "palace_cut_off", "Claude's reply was cut off");

  const text = message.content.find((b): b is Anthropic.Beta.Messages.BetaTextBlock => b.type === "text" && b.text !== "")?.text;
  if (text === undefined) return fail(502, "bad_palace", "Claude's reply had no text");

  let parsed: unknown;
  try {
    parsed = JSON.parse(text);
  } catch {
    return fail(502, "bad_palace", "Claude's reply was not valid JSON");
  }
  const checked = checkPalace(parsed, topic);
  if (!checked.ok) return fail(502, "bad_palace", checked.reason);
  return { ok: true, palace: checked.palace, model: message.model };
}

/** Maps SDK errors to contract codes. Messages never include the key or request headers. */
export function describeError(error: unknown): Failure {
  // Most specific first: the timeout error is a kind of connection error.
  if (error instanceof Anthropic.APIConnectionTimeoutError)
    return fail(504, "upstream_timeout", "Claude took too long; try again");
  if (error instanceof Anthropic.APIConnectionError)
    return fail(502, "upstream_unreachable", "could not reach Claude");
  if (error instanceof Anthropic.AuthenticationError || error instanceof Anthropic.PermissionDeniedError)
    return fail(502, "upstream_auth", "the proxy's API key was not accepted");
  if (error instanceof Anthropic.RateLimitError)
    return fail(503, "upstream_busy", "Claude is rate limited; try again shortly", retryAfter(error, 30));
  if (error instanceof Anthropic.APIError && (error.status === 529 || error.status === 503))
    return fail(503, "upstream_busy", "Claude is overloaded; try again shortly", retryAfter(error, 30));
  if (error instanceof Anthropic.BadRequestError || error instanceof Anthropic.PaymentRequiredError)
    return fail(502, "upstream_rejected", "Claude rejected the request");
  if (error instanceof Anthropic.APIError)
    return fail(502, "upstream_error", `Claude API error${error.status ? ` ${error.status}` : ""}`);
  return fail(500, "internal_error", "unexpected error");
}

function retryAfter(error: InstanceType<typeof Anthropic.APIError>, fallbackSeconds: number): number {
  const seconds = Number(error.headers?.get("retry-after"));
  return Number.isFinite(seconds) && seconds > 0 ? Math.min(seconds, 300) : fallbackSeconds;
}

/** For the operator's log only: status, error type and request id; never bodies or headers. */
function withDetail(error: unknown): { detail?: string } {
  if (!(error instanceof Anthropic.APIError) || error.status === undefined) return {};
  const type = (error.error as { error?: { type?: unknown } } | undefined)?.error?.type;
  const parts = [String(error.status), typeof type === "string" ? type : "", error.requestID ?? ""];
  return { detail: parts.filter(Boolean).join(" ") };
}
