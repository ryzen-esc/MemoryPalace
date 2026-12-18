// Fake Claude API for tests: no network, no key.
import sample from "../../design/samples/causes-of-ww1.json";

export const SAMPLE_PALACE = sample;
export const FAKE_KEY = "test-key-not-real";

export interface CapturedRequest {
  url: string;
  method: string;
  headers: Headers;
  body: Record<string, unknown>;
}

export function messageBody(text: string, overrides: Record<string, unknown> = {}): Record<string, unknown> {
  return {
    id: "msg_test",
    type: "message",
    role: "assistant",
    model: "claude-sonnet-5-5",
    content: [{ type: "text", text }],
    stop_reason: "end_turn",
    stop_details: null,
    stop_sequence: null,
    usage: { input_tokens: 1500, output_tokens: 1400 },
    ...overrides,
  };
}

export function apiError(status: number, type: string, headers: Record<string, string> = {}): Response {
  return new Response(JSON.stringify({ type: "error", error: { type, message: `${type} (test)` } }), {
    status,
    headers: { "content-type": "application/json", "request-id": "req_test", ...headers },
  });
}

/** A fetch that records each request and answers with `reply`. */
export function fakeFetch(reply: (req: CapturedRequest) => Response | Promise<Response>) {
  const calls: CapturedRequest[] = [];
  const fn = (async (input: RequestInfo | URL, init?: RequestInit) => {
    const req = new Request(input, init);
    const captured: CapturedRequest = {
      url: req.url,
      method: req.method,
      headers: req.headers,
      body: JSON.parse(await req.text()) as Record<string, unknown>,
    };
    calls.push(captured);
    return reply(captured);
  }) as typeof fetch;
  return { fetch: fn, calls };
}

export const okPalace = (palace: unknown = SAMPLE_PALACE) =>
  fakeFetch(() => Response.json(messageBody(JSON.stringify(palace))));
