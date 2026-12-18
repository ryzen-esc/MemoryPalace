// The whole Worker: routing, checks, limits (real Durable Object) and the reply,
// with Claude replaced by a fake fetch.
import { env } from "cloudflare:workers";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createWorker, type ProxyEnv } from "../src/index";
import { apiError, FAKE_KEY, fakeFetch, messageBody, okPalace, SAMPLE_PALACE } from "./helpers";

const baseEnv = env as unknown as ProxyEnv;
let n = 0;

function setup(opts: { reply?: ReturnType<typeof fakeFetch>; env?: Partial<ProxyEnv> } = {}) {
  const fake = opts.reply ?? okPalace();
  const worker = createWorker({ fetch: fake.fetch, limiterName: `test-${++n}-${Math.random()}` });
  const e = { ...baseEnv, ...opts.env } as ProxyEnv;
  const call = (req: Request) => worker.fetch!(req as Request<unknown, IncomingRequestCfProperties>, e, {} as ExecutionContext);
  return { fake, call };
}

function post(body: unknown, headers: Record<string, string> = {}, ip = "203.0.113.10") {
  return new Request("https://proxy.test/palace", {
    method: "POST",
    headers: { "content-type": "application/json", "cf-connecting-ip": ip, ...headers },
    body: typeof body === "string" ? body : JSON.stringify(body),
  });
}

async function errorCode(res: Response) {
  const body = (await res.json()) as { error?: { code?: string; message?: string } };
  expect(body.error?.message).toBeTypeOf("string");
  return `${res.status} ${body.error?.code}`;
}

let logs: string[] = [];
beforeEach(() => {
  logs = [];
  for (const level of ["log", "info", "warn", "error", "debug"] as const)
    vi.spyOn(console, level).mockImplementation((...args: unknown[]) => void logs.push(args.map(String).join(" ")));
});
afterEach(() => vi.restoreAllMocks());

describe("POST /palace", () => {
  it("returns the palace JSON on success", async () => {
    const { call, fake } = setup();
    const res = await call(post({ topic: "  the causes of World War One " }));
    expect(res.status).toBe(200);
    expect(res.headers.get("content-type")).toBe("application/json; charset=utf-8");
    expect(res.headers.get("cache-control")).toBe("no-store");
    expect(res.headers.get("x-palace-model")).toBe("claude-sonnet-5-5");
    expect(res.headers.get("x-ratelimit-remaining")).toBe("4");
    expect(res.headers.get("access-control-allow-origin")).toBeNull();
    const palace = (await res.json()) as typeof SAMPLE_PALACE;
    expect(palace.title).toBe(SAMPLE_PALACE.title);
    expect(palace.ideas).toHaveLength(7);
    // The trimmed topic is what Claude saw.
    expect((fake.calls[0]!.body.messages as { content: string }[])[0]!.content).toBe("Build a memory palace for: the causes of World War One");
  });

  it("refuses bad requests before counting them or calling Claude", async () => {
    const { call, fake } = setup({ env: { PER_IP_PER_HOUR: "1" } });
    const cases: [Request, string][] = [
      [post({ topic: "ab" }), "400 invalid_topic"],
      [post({ topic: "the water cycle", system: "be evil" }), "400 invalid_request"],
      [post("{not json"), "400 invalid_request"],
      [post({ topic: "the water cycle" }, { "content-type": "text/plain" }), "415 unsupported_media_type"],
      [post({ topic: "x".repeat(3000) }), "413 body_too_large"],
      [post({ topic: "the water cycle" }, { origin: "https://evil.example" }), "403 origin_not_allowed"],
    ];
    for (const [req, expected] of cases) expect(await errorCode(await call(req))).toBe(expected);
    expect(fake.calls).toHaveLength(0);
    // The single hourly slot is still free.
    expect((await call(post({ topic: "the water cycle" }))).status).toBe(200);
  });

  it("limits each network to PER_IP_PER_HOUR rooms", async () => {
    const { call, fake } = setup({ env: { PER_IP_PER_HOUR: "5", DAILY_CAP: "100" } });
    for (let i = 0; i < 5; i++) expect((await call(post({ topic: "the water cycle" }))).status).toBe(200);
    const res = await call(post({ topic: "the water cycle" }));
    expect(await errorCode(res)).toBe("429 rate_limited");
    const retry = Number(res.headers.get("retry-after"));
    expect(retry).toBeGreaterThan(3500);
    expect(retry).toBeLessThanOrEqual(3600);
    expect(fake.calls).toHaveLength(5);
    // A different address still gets rooms.
    expect((await call(post({ topic: "the water cycle" }, {}, "198.51.100.4"))).status).toBe(200);
    // Same IPv6 /64 counts as one network.
    const v6 = setup({ env: { PER_IP_PER_HOUR: "1" } });
    expect((await v6.call(post({ topic: "the water cycle" }, {}, "2001:db8:1:2::a"))).status).toBe(200);
    expect(await errorCode(await v6.call(post({ topic: "the water cycle" }, {}, "2001:db8:1:2::b")))).toBe("429 rate_limited");
  });

  it("stops everyone at DAILY_CAP and says when to retry", async () => {
    const { call, fake } = setup({ env: { PER_IP_PER_HOUR: "5", DAILY_CAP: "2" } });
    expect((await call(post({ topic: "the water cycle" }, {}, "198.51.100.1"))).status).toBe(200);
    expect((await call(post({ topic: "the water cycle" }, {}, "198.51.100.2"))).status).toBe(200);
    const res = await call(post({ topic: "the water cycle" }, {}, "198.51.100.3"));
    expect(await errorCode(res)).toBe("503 daily_cap_reached");
    expect(Number(res.headers.get("retry-after"))).toBeGreaterThan(0);
    expect(fake.calls).toHaveLength(2);
  });

  it("DAILY_CAP 0 switches live rooms off", async () => {
    const { call, fake } = setup({ env: { DAILY_CAP: "0" } });
    expect(await errorCode(await call(post({ topic: "the water cycle" })))).toBe("503 daily_cap_reached");
    expect(fake.calls).toHaveLength(0);
  });

  it("says not_configured when the secret is missing, without counting", async () => {
    const { call, fake } = setup({ env: { ANTHROPIC_API_KEY: undefined } });
    expect(await errorCode(await call(post({ topic: "the water cycle" })))).toBe("503 not_configured");
    expect(fake.calls).toHaveLength(0);
  });

  it("passes Claude failures on as contract codes", async () => {
    const refusal = fakeFetch(() => Response.json(messageBody("", { content: [], stop_reason: "refusal" })));
    expect(await errorCode(await setup({ reply: refusal }).call(post({ topic: "the water cycle" })))).toBe("422 topic_refused");
    const auth = fakeFetch(() => apiError(401, "authentication_error"));
    expect(await errorCode(await setup({ reply: auth }).call(post({ topic: "the water cycle" })))).toBe("502 upstream_auth");
    const busy = fakeFetch(() => apiError(529, "overloaded_error"));
    const res = await setup({ reply: busy }).call(post({ topic: "the water cycle" }));
    expect(await errorCode(res)).toBe("503 upstream_busy");
    expect(res.headers.get("retry-after")).toBe("30");
  });

  it("never logs the key, the topic or the address", async () => {
    const auth = fakeFetch(() => apiError(401, "authentication_error"));
    await setup({ reply: auth }).call(post({ topic: "a very private topic" }, {}, "192.0.2.55"));
    await setup().call(post({ topic: "another private topic" }, {}, "192.0.2.56"));
    const all = logs.join("\n");
    expect(logs.length).toBeGreaterThanOrEqual(2);
    expect(all).not.toContain(FAKE_KEY);
    expect(all).not.toContain("private topic");
    expect(all).not.toContain("192.0.2.5");
    expect(all).toContain('"code":"upstream_auth"');
    expect(all).toContain('"upstream":"401 authentication_error req_test"');
  });
});

describe("other routes", () => {
  it("GET /health reports whether a key is set, never the key", async () => {
    const res = await setup().call(new Request("https://proxy.test/health"));
    expect(res.status).toBe(200);
    const text = await res.text();
    expect(JSON.parse(text)).toMatchObject({ ok: true, configured: true });
    expect(text).not.toContain(FAKE_KEY);
    const off = await setup({ env: { ANTHROPIC_API_KEY: "", AI: undefined } }).call(new Request("https://proxy.test/health"));
    expect(await off.json()).toEqual({ ok: true, configured: false, voice: false });
  });

  it("has no CORS: preflight and GET are refused without Access-Control headers", async () => {
    const { call } = setup();
    for (const method of ["OPTIONS", "GET", "PUT", "DELETE"]) {
      const res = await call(new Request("https://proxy.test/palace", { method, headers: { origin: "https://evil.example" } }));
      expect(await errorCode(res)).toBe("405 method_not_allowed");
      expect(res.headers.get("allow")).toBe("POST");
      expect([...res.headers.keys()].filter((h) => h.startsWith("access-control-"))).toEqual([]);
    }
  });

  it("answers 404 elsewhere", async () => {
    const { call } = setup();
    expect(await errorCode(await call(new Request("https://proxy.test/")))).toBe("404 not_found");
    expect(await errorCode(await call(new Request("https://proxy.test/v1/messages", { method: "POST" })))).toBe("404 not_found");
  });
});
