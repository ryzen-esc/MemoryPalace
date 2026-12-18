import { env } from "cloudflare:workers";
import { describe, expect, it } from "vitest";
import {
  clientKey,
  decide,
  HOUR_MS,
  ipBucket,
  limitsFromEnv,
  parseLimit,
  secondsUntilNextUtcDay,
  type Limiter,
} from "../src/limiter";

const T0 = Date.UTC(2027, 0, 20, 12, 0, 0); // noon UTC
const LIMITS = { perClientPerHour: 5, dailyCap: 100 };

describe("decide", () => {
  it("allows up to the per-client limit, then refuses until the oldest leaves the hour", () => {
    const hits = [T0 - 50 * 60_000, T0 - 40 * 60_000, T0 - 30 * 60_000, T0 - 20 * 60_000];
    const fifth = decide(hits, 10, LIMITS, T0);
    expect(fifth).toEqual({ ok: true, clientRemaining: 0, dailyRemaining: 89 });

    const sixth = decide([...hits, T0], 11, LIMITS, T0);
    expect(sixth).toEqual({ ok: false, reason: "rate_limited", retryAfterSeconds: 10 * 60 });
  });

  it("refuses everyone once the daily cap is reached, until 00:00 UTC", () => {
    const d = decide([], 100, LIMITS, T0);
    expect(d).toEqual({ ok: false, reason: "daily_cap_reached", retryAfterSeconds: 12 * 3600 });
  });

  it("treats a daily cap of 0 as off", () => {
    expect(decide([], 0, { perClientPerHour: 5, dailyCap: 0 }, T0)).toMatchObject({ ok: false, reason: "daily_cap_reached" });
  });
});

describe("limits from vars", () => {
  it("parses whole numbers and clamps them", () => {
    expect(parseLimit("7", 5, 1, 100)).toBe(7);
    expect(parseLimit("0", 5, 1, 100)).toBe(1);
    expect(parseLimit("100000", 5, 1, 100)).toBe(100);
  });
  it("falls back to the default for missing or junk values", () => {
    for (const v of [undefined, "", " ", "five", "2.5", "NaN", null]) expect(parseLimit(v, 5, 1, 100)).toBe(5);
  });
  it("reads the wrangler vars", () => {
    expect(limitsFromEnv({ PER_IP_PER_HOUR: "5", DAILY_CAP: "100" })).toEqual({ perClientPerHour: 5, dailyCap: 100 });
    expect(limitsFromEnv({})).toEqual({ perClientPerHour: 5, dailyCap: 100 });
    expect(limitsFromEnv({ DAILY_CAP: "0" }).dailyCap).toBe(0);
  });
  it("computes seconds to the next UTC day", () => {
    expect(secondsUntilNextUtcDay(Date.UTC(2027, 0, 20, 23, 59, 30))).toBe(30);
  });
});

describe("client buckets", () => {
  it("keeps IPv4 addresses whole", () => {
    expect(ipBucket("203.0.113.7")).toBe("203.0.113.7");
    expect(ipBucket("::ffff:203.0.113.7")).toBe("203.0.113.7");
  });
  it("groups IPv6 addresses by /64", () => {
    const a = ipBucket("2001:db8:abcd:12:1:2:3:4");
    expect(a).toBe("2001:db8:abcd:12::/64");
    expect(ipBucket("2001:0db8:abcd:0012:ffff::1")).toBe(a);
    expect(ipBucket("2001:db8::1")).toBe("2001:db8:0:0::/64");
    expect(ipBucket("2001:db8:abcd:13::1")).not.toBe(a);
  });
  it("hashes the bucket, so no address is stored", async () => {
    const k = await clientKey("203.0.113.7");
    expect(k).toMatch(/^[0-9a-f]{32}$/);
    expect(k).not.toContain("203");
    expect(await clientKey("203.0.113.7")).toBe(k);
    expect(await clientKey("203.0.113.8")).not.toBe(k);
    expect(await clientKey("2001:db8:abcd:12::1")).toBe(await clientKey("2001:db8:abcd:12::2"));
  });
});

describe("Limiter Durable Object (SQLite, real runtime)", () => {
  const stub = (name: string) => {
    const ns = (env as unknown as { LIMITER: DurableObjectNamespace<Limiter> }).LIMITER;
    return ns.get(ns.idFromName(name));
  };

  it("counts per client over a rolling hour", async () => {
    const lim = stub("rolling-hour");
    for (let i = 0; i < 5; i++) expect((await lim.take("alice", LIMITS, T0 + i * 60_000)).ok).toBe(true);

    const refused = await lim.take("alice", LIMITS, T0 + 10 * 60_000);
    expect(refused).toEqual({ ok: false, reason: "rate_limited", retryAfterSeconds: 50 * 60 });

    // Another client is not affected.
    expect((await lim.take("bob", LIMITS, T0 + 10 * 60_000)).ok).toBe(true);

    // Once the first request is an hour old, one slot opens again.
    expect((await lim.take("alice", LIMITS, T0 + HOUR_MS + 1)).ok).toBe(true);
    expect((await lim.take("alice", LIMITS, T0 + HOUR_MS + 2)).ok).toBe(false);
  });

  it("caps everyone per UTC day and resets at midnight", async () => {
    const lim = stub("daily-cap");
    const limits = { perClientPerHour: 5, dailyCap: 3 };
    expect((await lim.take("a", limits, T0)).ok).toBe(true);
    expect((await lim.take("b", limits, T0)).ok).toBe(true);
    expect(await lim.take("c", limits, T0)).toMatchObject({ ok: true, dailyRemaining: 0 });
    expect(await lim.take("d", limits, T0)).toEqual({ ok: false, reason: "daily_cap_reached", retryAfterSeconds: 12 * 3600 });

    const tomorrow = Date.UTC(2027, 0, 21, 0, 0, 1);
    expect(await lim.take("d", limits, tomorrow)).toMatchObject({ ok: true, dailyRemaining: 2 });
  });

  it("does not count refused requests", async () => {
    const lim = stub("refused-not-counted");
    const limits = { perClientPerHour: 1, dailyCap: 2 };
    expect((await lim.take("a", limits, T0)).ok).toBe(true);
    for (let i = 0; i < 10; i++) expect((await lim.take("a", limits, T0 + i)).ok).toBe(false);
    // The daily total is still 1, so another client gets the last slot.
    expect(await lim.take("b", limits, T0 + 20)).toMatchObject({ ok: true, dailyRemaining: 0 });
  });
});
