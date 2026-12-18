// /speak and /listen: checks, limits (real Durable Object) and replies, with Workers AI
// replaced by a fake. No network, no Cloudflare login, no neurons.
import { env } from "cloudflare:workers";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { createWorker, type ProxyEnv } from "../src/index";
import { parseSpeakBody, parseWav, STT_MODEL, TTS_MODEL, type AiRunner } from "../src/speech";

const baseEnv = env as unknown as ProxyEnv;
let n = 0;

const MP3 = new Uint8Array(256).map((_, i) => (i === 0 ? 0xff : i === 1 ? 0xfb : i % 251));

interface AiCall { model: string; inputs: Record<string, unknown> }

function fakeAi(reply: (call: AiCall) => unknown | Promise<unknown> = (c) =>
  c.model === TTS_MODEL ? new Response(MP3).body : { text: "  the causes of   World War One. " }) {
  const calls: AiCall[] = [];
  const ai: AiRunner = {
    async run(model, inputs) {
      const call = { model, inputs };
      calls.push(call);
      return reply(call);
    },
  };
  return { ai, calls };
}

function setup(opts: { ai?: ReturnType<typeof fakeAi> | null; env?: Partial<ProxyEnv> } = {}) {
  const fake = opts.ai === undefined ? fakeAi() : opts.ai;
  const worker = createWorker({ ai: fake?.ai, limiterName: `speech-${++n}-${Math.random()}` });
  const e = { ...baseEnv, AI: undefined, ...opts.env } as ProxyEnv;
  const call = (req: Request) => worker.fetch!(req as Request<unknown, IncomingRequestCfProperties>, e, {} as ExecutionContext);
  return { fake, call };
}

function speakReq(body: unknown, headers: Record<string, string> = {}, ip = "203.0.113.20") {
  return new Request("https://proxy.test/speak", {
    method: "POST",
    headers: { "content-type": "application/json", "cf-connecting-ip": ip, ...headers },
    body: typeof body === "string" ? body : JSON.stringify(body),
  });
}

/** A 16-bit PCM WAV of `seconds` of near-silence. */
function wav(seconds: number, rate = 16000, channels = 1, bits = 16, format = 1): Uint8Array {
  const dataBytes = Math.round(seconds * rate) * channels * (bits / 8);
  const buf = new ArrayBuffer(44 + dataBytes);
  const v = new DataView(buf);
  const put = (at: number, s: string) => [...s].forEach((c, i) => v.setUint8(at + i, c.charCodeAt(0)));
  put(0, "RIFF"); v.setUint32(4, 36 + dataBytes, true); put(8, "WAVE");
  put(12, "fmt "); v.setUint32(16, 16, true); v.setUint16(20, format, true); v.setUint16(22, channels, true);
  v.setUint32(24, rate, true); v.setUint32(28, rate * channels * (bits / 8), true); v.setUint16(32, channels * (bits / 8), true);
  v.setUint16(34, bits, true); put(36, "data"); v.setUint32(40, dataBytes, true);
  for (let i = 44; i < 44 + dataBytes; i += 2) v.setInt16(i, (i % 7) - 3, true);
  return new Uint8Array(buf);
}

function listenReq(body: Uint8Array | string, headers: Record<string, string> = {}, ip = "203.0.113.30") {
  return new Request("https://proxy.test/listen", {
    method: "POST",
    headers: { "content-type": "audio/wav", "cf-connecting-ip": ip, ...headers },
    body,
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

describe("parseSpeakBody", () => {
  it("accepts exactly {text} and normalizes whitespace", () => {
    expect(parseSpeakBody(JSON.stringify({ text: "  Militarism.\n Europe's   armies grew. " }))).toEqual({ ok: true, text: "Militarism. Europe's armies grew." });
  });
  it("refuses other shapes and bad text", () => {
    const code = (b: string) => { const r = parseSpeakBody(b); return r.ok ? "ok" : r.code; };
    expect(code("{nope")).toBe("invalid_request");
    expect(code(JSON.stringify({ text: "hi", voice: "zeus" }))).toBe("invalid_request");
    expect(code(JSON.stringify({ text: 5 }))).toBe("invalid_text");
    expect(code(JSON.stringify({ text: " ... " }))).toBe("invalid_text");
    expect(code(JSON.stringify({ text: "x".repeat(361) }))).toBe("invalid_text");
    expect(code(JSON.stringify({ text: "x".repeat(360) }))).toBe("ok");
    expect(code(JSON.stringify({ text: "hidden​char" }))).toBe("invalid_text");
  });
});

describe("parseWav", () => {
  it("reads 16-bit PCM WAV and its length", () => {
    expect(parseWav(wav(2))).toEqual({ ok: true, sampleRate: 16000, channels: 1, seconds: 2 });
  });
  it("refuses other formats, lengths and junk", () => {
    const code = (b: Uint8Array) => { const r = parseWav(b); return r.ok ? "ok" : r.message; };
    expect(code(new TextEncoder().encode("not a wav file at all, just some text bytes here"))).toMatch(/WAV/);
    expect(code(wav(1, 16000, 1, 8))).toMatch(/16-bit/);
    expect(code(wav(1, 16000, 1, 16, 3))).toMatch(/16-bit/);
    expect(code(wav(0.1))).toMatch(/at least/);
    expect(code(wav(16))).toMatch(/at most/);
    expect(code(wav(1, 4000))).toMatch(/sample rate/);
  });
});

describe("POST /speak", () => {
  it("returns MP3 from Aura-1 with the configured voice", async () => {
    const { call, fake } = setup({ env: { TTS_SPEAKER: "Orion" } });
    const res = await call(speakReq({ text: "Militarism. Europe's great powers raced to build bigger armies." }));
    expect(res.status).toBe(200);
    expect(res.headers.get("content-type")).toBe("audio/mpeg");
    expect(res.headers.get("cache-control")).toBe("no-store");
    expect(res.headers.get("x-ratelimit-remaining")).toBe("59");
    expect(new Uint8Array(await res.arrayBuffer())).toEqual(MP3);
    expect(fake!.calls).toEqual([{ model: TTS_MODEL, inputs: { text: "Militarism. Europe's great powers raced to build bigger armies.", speaker: "orion", encoding: "mp3" } }]);
  });

  it("uses athena for an unknown voice and accepts base64 replies", async () => {
    const b64 = fakeAi(() => ({ audio: btoa(String.fromCharCode(...MP3)) }));
    const { call, fake } = setup({ ai: b64, env: { TTS_SPEAKER: "nobody" } });
    const res = await call(speakReq({ text: "Alliances." }));
    expect(new Uint8Array(await res.arrayBuffer())).toEqual(MP3);
    expect(fake!.calls[0]!.inputs.speaker).toBe("athena");
  });

  it("refuses bad requests before counting them or calling the model", async () => {
    const { call, fake } = setup({ env: { SPEAK_PER_IP_PER_HOUR: "1" } });
    const cases: [Request, string][] = [
      [speakReq({ text: "" }), "400 invalid_text"],
      [speakReq({ text: "hello", speaker: "zeus" }), "400 invalid_request"],
      [speakReq({ text: "hello" }, { "content-type": "text/plain" }), "415 unsupported_media_type"],
      [speakReq({ text: "x".repeat(5000) }), "413 body_too_large"],
      [speakReq({ text: "hello" }, { origin: "https://evil.example" }), "403 origin_not_allowed"],
    ];
    for (const [req, expected] of cases) expect(await errorCode(await call(req))).toBe(expected);
    expect(fake!.calls).toHaveLength(0);
    expect((await call(speakReq({ text: "hello" }))).status).toBe(200);
  });

  it("says not_configured without the AI binding", async () => {
    const { call } = setup({ ai: null });
    expect(await errorCode(await call(speakReq({ text: "hello" })))).toBe("503 not_configured");
  });

  it("has its own limits, separate from rooms and spoken topics", async () => {
    const { call, fake } = setup({ env: { SPEAK_PER_IP_PER_HOUR: "2", SPEAK_DAILY_CAP: "3", PER_IP_PER_HOUR: "1" } });
    expect((await call(speakReq({ text: "one" }))).status).toBe(200);
    expect((await call(speakReq({ text: "two" }))).status).toBe(200);
    const limited = await call(speakReq({ text: "three" }));
    expect(await errorCode(limited)).toBe("429 rate_limited");
    expect(Number(limited.headers.get("retry-after"))).toBeGreaterThan(3500);
    expect((await call(speakReq({ text: "three" }, {}, "198.51.100.9"))).status).toBe(200);
    expect(await errorCode(await call(speakReq({ text: "four" }, {}, "198.51.100.10")))).toBe("503 daily_cap_reached");
    // Spoken topics still have their own allowance.
    expect((await call(listenReq(wav(1)))).status).toBe(200);
    expect(fake!.calls.map((c) => c.model)).toEqual([TTS_MODEL, TTS_MODEL, TTS_MODEL, STT_MODEL]);
  });

  it("SPEAK_DAILY_CAP 0 switches narration off", async () => {
    const { call, fake } = setup({ env: { SPEAK_DAILY_CAP: "0" } });
    expect(await errorCode(await call(speakReq({ text: "hello" })))).toBe("503 daily_cap_reached");
    expect(fake!.calls).toHaveLength(0);
  });

  it("turns model failures into contract codes", async () => {
    const quota = fakeAi(() => { throw new Error("4006: you have used up your daily free allocation of 10,000 neurons"); });
    expect(await errorCode(await setup({ ai: quota }).call(speakReq({ text: "hello" })))).toBe("503 daily_cap_reached");
    const broken = fakeAi(() => { throw new Error("InferenceUpstreamError: boom"); });
    expect(await errorCode(await setup({ ai: broken }).call(speakReq({ text: "hello" })))).toBe("502 upstream_error");
    const empty = fakeAi(() => ({}));
    expect(await errorCode(await setup({ ai: empty }).call(speakReq({ text: "hello" })))).toBe("502 upstream_error");
  });

  it("never logs the text or the address", async () => {
    const broken = fakeAi(() => { throw new Error("boom"); });
    await setup({ ai: broken }).call(speakReq({ text: "a very private narration" }, {}, "192.0.2.77"));
    await setup().call(speakReq({ text: "another private narration" }, {}, "192.0.2.78"));
    const all = logs.join("\n");
    expect(all).not.toContain("private narration");
    expect(all).not.toContain("192.0.2.7");
    expect(all).toContain('"path":"/speak"');
  });
});

describe("POST /listen", () => {
  it("returns Whisper's text, trimmed", async () => {
    const { call, fake } = setup();
    const audio = wav(1.5);
    const res = await call(listenReq(audio));
    expect(res.status).toBe(200);
    expect(await res.json()).toEqual({ text: "the causes of World War One." });
    expect(fake!.calls[0]!.model).toBe(STT_MODEL);
    expect(fake!.calls[0]!.inputs).toMatchObject({ task: "transcribe", language: "en", vad_filter: true });
    // The audio went over as base64 of the exact bytes.
    expect(atob(fake!.calls[0]!.inputs.audio as string).length).toBe(audio.byteLength);
  });

  it("refuses bad audio before counting it", async () => {
    const { call, fake } = setup({ env: { LISTEN_PER_IP_PER_HOUR: "1" } });
    const cases: [Request, string][] = [
      [listenReq(wav(1), { "content-type": "application/json" }), "415 unsupported_media_type"],
      [listenReq("hello there, not audio at all, not even close to it"), "400 invalid_audio"],
      [listenReq(wav(0.1)), "400 invalid_audio"],
      [listenReq(wav(17)), "413 body_too_large"],
      [listenReq(wav(1), { origin: "https://evil.example" }), "403 origin_not_allowed"],
    ];
    for (const [req, expected] of cases) expect(await errorCode(await call(req))).toBe(expected);
    expect(fake!.calls).toHaveLength(0);
    expect((await call(listenReq(wav(1)))).status).toBe(200);
    expect(await errorCode(await call(listenReq(wav(1))))).toBe("429 rate_limited");
  });

  it("returns empty text when nothing was understood", async () => {
    const silent = fakeAi(() => ({ text: "" }));
    const res = await setup({ ai: silent }).call(listenReq(wav(1)));
    expect(await res.json()).toEqual({ text: "" });
  });

  it("says not_configured without the AI binding", async () => {
    expect(await errorCode(await setup({ ai: null }).call(listenReq(wav(1))))).toBe("503 not_configured");
  });
});
