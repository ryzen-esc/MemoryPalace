// Abuse limits, kept in one SQLite-backed Durable Object so the counts are exact and
// global (the Workers Rate Limiting binding only offers 10 s / 60 s windows and counts
// per Cloudflare location; KV is eventually consistent). Traffic is tiny, so a single
// instance is plenty, and each take() runs without awaiting, so it is atomic.

import { DurableObject } from "cloudflare:workers";

export interface Limits {
  /** Requests per client per rolling hour. */
  perClientPerHour: number;
  /** Requests for everyone per UTC day. 0 switches live rooms off. */
  dailyCap: number;
}

export type Decision =
  | { ok: true; clientRemaining: number; dailyRemaining: number }
  | { ok: false; reason: "rate_limited" | "daily_cap_reached"; retryAfterSeconds: number };

export const HOUR_MS = 3_600_000;
const DAY_MS = 86_400_000;

export const DEFAULT_LIMITS: Limits = { perClientPerHour: 5, dailyCap: 100 };

export function utcDay(nowMs: number): string {
  return new Date(nowMs).toISOString().slice(0, 10);
}

export function secondsUntilNextUtcDay(nowMs: number): number {
  return Math.ceil((DAY_MS - (nowMs % DAY_MS)) / 1000);
}

/**
 * The rule itself, without storage. `clientHits` are this client's request times (ms)
 * inside the last hour, oldest first; `dailyCount` is today's total.
 */
export function decide(clientHits: number[], dailyCount: number, limits: Limits, nowMs: number): Decision {
  if (clientHits.length >= limits.perClientPerHour) {
    // The slot frees up when the oldest counted request leaves the rolling hour.
    const oldest = clientHits[clientHits.length - limits.perClientPerHour]!;
    return { ok: false, reason: "rate_limited", retryAfterSeconds: Math.max(1, Math.ceil((oldest + HOUR_MS - nowMs) / 1000)) };
  }
  if (dailyCount >= limits.dailyCap) {
    return { ok: false, reason: "daily_cap_reached", retryAfterSeconds: secondsUntilNextUtcDay(nowMs) };
  }
  return {
    ok: true,
    clientRemaining: limits.perClientPerHour - clientHits.length - 1,
    dailyRemaining: limits.dailyCap - dailyCount - 1,
  };
}

/** Reads a numeric var; anything missing or not a whole number falls back to the default. */
export function parseLimit(value: unknown, fallback: number, min: number, max: number): number {
  const n = typeof value === "number" ? value : typeof value === "string" && value.trim() !== "" ? Number(value) : NaN;
  if (!Number.isInteger(n)) return fallback;
  return Math.min(max, Math.max(min, n));
}

export function limitsFromEnv(env: { PER_IP_PER_HOUR?: unknown; DAILY_CAP?: unknown }): Limits {
  return {
    perClientPerHour: parseLimit(env.PER_IP_PER_HOUR, DEFAULT_LIMITS.perClientPerHour, 1, 100),
    dailyCap: parseLimit(env.DAILY_CAP, DEFAULT_LIMITS.dailyCap, 0, 5000),
  };
}

/** What a request is counted as. Each bucket has its own limits. */
export type Bucket = "palace" | "speak" | "listen";

/**
 * Narrations (Aura-1, about $0.0026 or 234 of the 10,000 free daily neurons each) and
 * transcriptions (Whisper, under 12 neurons each). The defaults keep a typical day inside
 * Workers AI's free daily allocation.
 */
export const DEFAULT_SPEAK_LIMITS: Limits = { perClientPerHour: 60, dailyCap: 30 };
export const DEFAULT_LISTEN_LIMITS: Limits = { perClientPerHour: 20, dailyCap: 100 };

export function speechLimitsFromEnv(env: {
  SPEAK_PER_IP_PER_HOUR?: unknown; SPEAK_DAILY_CAP?: unknown; LISTEN_PER_IP_PER_HOUR?: unknown; LISTEN_DAILY_CAP?: unknown;
}): { speak: Limits; listen: Limits } {
  return {
    speak: {
      perClientPerHour: parseLimit(env.SPEAK_PER_IP_PER_HOUR, DEFAULT_SPEAK_LIMITS.perClientPerHour, 1, 1000),
      dailyCap: parseLimit(env.SPEAK_DAILY_CAP, DEFAULT_SPEAK_LIMITS.dailyCap, 0, 100000),
    },
    listen: {
      perClientPerHour: parseLimit(env.LISTEN_PER_IP_PER_HOUR, DEFAULT_LISTEN_LIMITS.perClientPerHour, 1, 1000),
      dailyCap: parseLimit(env.LISTEN_DAILY_CAP, DEFAULT_LISTEN_LIMITS.dailyCap, 0, 100000),
    },
  };
}

/**
 * The key a client is counted under: its IPv4 address, or the /64 prefix of its IPv6
 * address (one home or phone usually gets a whole /64), hashed so no address is stored.
 */
export async function clientKey(ip: string | null): Promise<string> {
  const bucket = ip ? ipBucket(ip) : "unknown";
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(`memory-palace:${bucket}`));
  return [...new Uint8Array(digest).slice(0, 16)].map((b) => b.toString(16).padStart(2, "0")).join("");
}

export function ipBucket(ip: string): string {
  const s = ip.trim().toLowerCase();
  if (!s.includes(":")) return s; // IPv4
  const mapped = s.match(/^::ffff:(\d{1,3}(?:\.\d{1,3}){3})$/);
  if (mapped) return mapped[1]!;
  const [head = "", tail] = s.split("::");
  const headParts = head ? head.split(":") : [];
  const tailParts = tail !== undefined && tail !== "" ? tail.split(":") : [];
  const missing = tail === undefined ? 0 : 8 - headParts.length - tailParts.length;
  const groups = [...headParts, ...Array<string>(Math.max(0, missing)).fill("0"), ...tailParts];
  return groups.slice(0, 4).map((g) => (g.replace(/^0+/, "") || "0")).join(":") + "::/64";
}

export class Limiter extends DurableObject<Env> {
  constructor(ctx: DurableObjectState, env: Env) {
    super(ctx, env);
    const sql = ctx.storage.sql;
    sql.exec("CREATE TABLE IF NOT EXISTS hits (client TEXT NOT NULL, at INTEGER NOT NULL)");
    sql.exec("CREATE INDEX IF NOT EXISTS hits_by_client ON hits (client, at)");
    sql.exec("CREATE TABLE IF NOT EXISTS days (day TEXT PRIMARY KEY, count INTEGER NOT NULL)");
  }

  /**
   * Counts one request for `client` if both limits allow it. Each `bucket` (palace rooms,
   * narrations, transcriptions) has its own hourly and daily counts; rows of other buckets
   * are stored under "<bucket>:" / "|<bucket>" suffixed keys, palace rows under the plain ones.
   */
  take(client: string, limits: Limits, nowMs: number = Date.now(), bucket: Bucket = "palace"): Decision {
    const sql = this.ctx.storage.sql;
    const today = utcDay(nowMs);
    const clientKey = bucket === "palace" ? client : `${bucket}:${client}`;
    const dayKey = bucket === "palace" ? today : `${today}|${bucket}`;
    sql.exec("DELETE FROM hits WHERE at <= ?", nowMs - HOUR_MS);
    sql.exec("DELETE FROM days WHERE substr(day, 1, 10) <> ?", today);

    const hits = sql
      .exec<{ at: number }>("SELECT at FROM hits WHERE client = ? ORDER BY at", clientKey)
      .toArray()
      .map((r) => r.at);
    const dailyCount = sql.exec<{ count: number }>("SELECT count FROM days WHERE day = ?", dayKey).toArray()[0]?.count ?? 0;

    const decision = decide(hits, dailyCount, limits, nowMs);
    if (decision.ok) {
      sql.exec("INSERT INTO hits (client, at) VALUES (?, ?)", clientKey, nowMs);
      sql.exec("INSERT INTO days (day, count) VALUES (?, 1) ON CONFLICT(day) DO UPDATE SET count = count + 1", dayKey);
    }
    return decision;
  }
}
