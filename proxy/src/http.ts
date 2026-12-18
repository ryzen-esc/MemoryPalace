// Response helpers and the error codes of the contract (see CONTRACT.md).

export type ErrorCode =
  | "not_found"
  | "method_not_allowed"
  | "origin_not_allowed"
  | "unsupported_media_type"
  | "body_too_large"
  | "invalid_request"
  | "invalid_topic"
  | "invalid_text"
  | "invalid_audio"
  | "rate_limited"
  | "daily_cap_reached"
  | "not_configured"
  | "topic_refused"
  | "palace_cut_off"
  | "bad_palace"
  | "upstream_busy"
  | "upstream_timeout"
  | "upstream_unreachable"
  | "upstream_auth"
  | "upstream_rejected"
  | "upstream_error"
  | "internal_error";

export interface Failure {
  ok: false;
  status: number;
  code: ErrorCode;
  message: string;
  retryAfterSeconds?: number;
  /** Logged for the operator, never sent to the client. */
  detail?: string;
}

export function fail(status: number, code: ErrorCode, message: string, retryAfterSeconds?: number): Failure {
  return { ok: false, status, code, message, ...(retryAfterSeconds !== undefined ? { retryAfterSeconds } : {}) };
}

const BASE_HEADERS: Record<string, string> = {
  "content-type": "application/json; charset=utf-8",
  "cache-control": "no-store",
  "x-content-type-options": "nosniff",
  // No Access-Control-* headers anywhere: browsers on other sites cannot read replies.
};

export function jsonResponse(status: number, body: unknown, extra: Record<string, string> = {}): Response {
  return new Response(JSON.stringify(body), { status, headers: { ...BASE_HEADERS, ...extra } });
}

export function errorResponse(f: Failure): Response {
  const extra: Record<string, string> = {};
  if (f.retryAfterSeconds !== undefined) extra["retry-after"] = String(Math.max(1, Math.ceil(f.retryAfterSeconds)));
  if (f.status === 405) extra["allow"] = "POST";
  return jsonResponse(f.status, { error: { code: f.code, message: f.message } }, extra);
}
