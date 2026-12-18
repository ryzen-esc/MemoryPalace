import { describe, expect, it } from "vitest";
import { buildPalaceParams, EFFORT, FALLBACK_BETA, MAX_TOKENS, MODEL, requestPalace } from "../src/claude";
import { PALACE_SCHEMA, SYSTEM_PROMPT } from "../src/generated/palace-prompt";
import { apiError, FAKE_KEY, fakeFetch, messageBody, okPalace, SAMPLE_PALACE } from "./helpers";

describe("the Claude request", () => {
  it("matches the Unity client: model, effort, schema, prompts, fallback", () => {
    const p = buildPalaceParams("the water cycle");
    expect(p.model).toBe("claude-sonnet-5-5");
    expect(p.max_tokens).toBe(8000);
    expect(p.output_config).toEqual({ effort: "low", format: { type: "json_schema", schema: PALACE_SCHEMA } });
    expect(p.system).toBe(SYSTEM_PROMPT);
    expect(p.messages).toEqual([{ role: "user", content: "Build a memory palace for: the water cycle" }]);
    expect(p.fallbacks).toBe("default");
    expect(p.betas).toEqual(["server-side-fallback-2026-07-01"]);
    expect(p).not.toHaveProperty("thinking");
    expect(p).not.toHaveProperty("temperature");
  });

  it("fills the library keys and strips schema keywords structured outputs reject", () => {
    expect(SYSTEM_PROMPT).toContain("Library keys: crown, rope-knot,");
    expect(SYSTEM_PROMPT).not.toContain("{{");
    const json = JSON.stringify(PALACE_SCHEMA);
    for (const k of ["minItems", "maxItems", "maxLength", "minimum", "maximum", "pattern", "default", "$schema", "$id"])
      expect(json).not.toContain(`"${k}"`);
    expect(PALACE_SCHEMA).toMatchObject({ type: "object", required: ["topic", "title", "ideas"], additionalProperties: false });
  });

  it("inserts the topic literally, even with $ patterns", () => {
    const content = (t: string) => buildPalaceParams(t).messages[0]!.content;
    expect(content("$& and $1 and $$")).toBe("Build a memory palace for: $& and $1 and $$");
    expect(content("{{TOPIC}}")).toBe("Build a memory palace for: {{TOPIC}}");
  });

  it("sends that request to api.anthropic.com with the key in a header only", async () => {
    const fake = okPalace();
    const r = await requestPalace("the causes of World War One", FAKE_KEY, { fetch: fake.fetch });
    expect(r.ok).toBe(true);
    expect(fake.calls).toHaveLength(1);
    const call = fake.calls[0]!;
    expect(call.method).toBe("POST");
    expect(call.url).toBe("https://api.anthropic.com/v1/messages");
    expect(call.headers.get("anthropic-version")).toBe("2026-10-21");
    expect(call.headers.get("anthropic-beta")).toBe(FALLBACK_BETA);
    expect(call.headers.get("authorization")).toBe(`Bearer ${FAKE_KEY}`);
    expect(call.body).toMatchObject({
      model: MODEL,
      max_tokens: MAX_TOKENS,
      output_config: { effort: EFFORT, format: { type: "json_schema" } },
      fallbacks: "default",
    });
    expect(call.body).not.toHaveProperty("betas"); // the SDK moves betas into the header
    expect(JSON.stringify(call.body)).not.toContain(FAKE_KEY);
  });
});

describe("requestPalace results", () => {
  const run = (reply: () => Response | Promise<Response>, timeoutMs?: number) =>
    requestPalace("the causes of World War One", FAKE_KEY, { fetch: fakeFetch(reply).fetch, timeoutMs });
  const code = async (reply: () => Response | Promise<Response>, timeoutMs?: number) => {
    const r = await run(reply, timeoutMs);
    return r.ok ? "ok" : `${r.status} ${r.code}`;
  };

  it("returns the checked palace and the model that answered", async () => {
    const r = await run(() => Response.json(messageBody(JSON.stringify(SAMPLE_PALACE), { model: "claude-sonnet-5" })));
    expect(r.ok).toBe(true);
    if (r.ok) {
      expect(r.palace.title).toBe(SAMPLE_PALACE.title);
      expect(r.model).toBe("claude-sonnet-5");
    }
  });

  it("maps a refusal, a cut-off reply and an unusable reply", async () => {
    expect(await code(() => Response.json(messageBody("", { content: [], stop_reason: "refusal", stop_details: { type: "refusal", category: "cyber", explanation: "x" } })))).toBe("422 topic_refused");
    expect(await code(() => Response.json(messageBody('{"topic": "x", "ide', { stop_reason: "max_tokens" })))).toBe("502 palace_cut_off");
    expect(await code(() => Response.json(messageBody("not json")))).toBe("502 bad_palace");
    expect(await code(() => Response.json(messageBody(JSON.stringify({ topic: "x", title: "y", ideas: [] }))))).toBe("502 bad_palace");
    expect(await code(() => Response.json(messageBody("", { content: [] })))).toBe("502 bad_palace");
  });

  it("maps API errors to contract codes", async () => {
    expect(await code(() => apiError(401, "authentication_error"))).toBe("502 upstream_auth");
    expect(await code(() => apiError(403, "permission_error"))).toBe("502 upstream_auth");
    expect(await code(() => apiError(400, "invalid_request_error"))).toBe("502 upstream_rejected");
    expect(await code(() => apiError(429, "rate_limit_error"))).toBe("503 upstream_busy");
    expect(await code(() => apiError(529, "overloaded_error"))).toBe("503 upstream_busy");
    expect(await code(() => apiError(500, "api_error"))).toBe("502 upstream_error");
  });

  it("passes Retry-After through for busy errors and logs only status, type and request id", async () => {
    const r = await run(() => apiError(429, "rate_limit_error", { "retry-after": "12" }));
    expect(r).toMatchObject({ ok: false, code: "upstream_busy", retryAfterSeconds: 12, detail: "429 rate_limit_error req_test" });
  });

  it("does not retry: one upstream call per palace", async () => {
    const fake = fakeFetch(() => apiError(529, "overloaded_error"));
    await requestPalace("abc", FAKE_KEY, { fetch: fake.fetch });
    expect(fake.calls).toHaveLength(1);
  });

  it("maps network failures and timeouts", async () => {
    expect(await code(() => Promise.reject(new TypeError("network down")))).toBe("502 upstream_unreachable");
    // A fetch that never answers but, like the real one, rejects when the SDK aborts it.
    const hanging = ((_input: RequestInfo | URL, init?: RequestInit) =>
      new Promise<Response>((_resolve, reject) => {
        init?.signal?.addEventListener("abort", () => reject(new DOMException("aborted", "AbortError")));
      })) as typeof fetch;
    const r = await requestPalace("abc", FAKE_KEY, { fetch: hanging, timeoutMs: 50 });
    expect(r.ok ? "ok" : `${r.status} ${r.code}`).toBe("504 upstream_timeout");
  });
});
