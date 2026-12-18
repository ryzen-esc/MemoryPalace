#!/usr/bin/env node
// Pre-makes the narration audio for the offline (preset) palaces, so those rooms speak with
// no network and no per-use cost. Run once after `npx wrangler login` (and again after
// editing a preset palace's titles or summaries), then re-open Unity so it imports the clips:
//
//   node scripts/make-narration.mjs --dry-run   # list what is missing and the cost, no calls
//   node scripts/make-narration.mjs             # make the missing clips (~$0.0026 each)
//
// Reads   Assets/MemoryPalace/Palaces/*.json (the palaces the app ships)
// Writes  Assets/MemoryPalace/Resources/Narration/<key>.mp3
// where <key> is the first 16 hex digits of SHA-256(narration text), the same key the app's
// Narrator computes (Narrator.KeyFor), so a clip is found only while its text is unchanged.
//
// Uses this Worker's own Workers AI binding through wrangler (remote binding, your login):
// the same model and voice as POST /speak, but not counted against the proxy's daily caps.
// Aura-1 costs 1,363.64 neurons per 1,000 characters; the 35 preset narrations are about
// 6,000 characters (~8,200 neurons, inside one day's 10,000 free neurons).

import { createHash } from "node:crypto";
import { existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

// Keep in step with src/speech.ts (TTS_MODEL, DEFAULT_SPEAKER, SPEAKERS).
const TTS_MODEL = "@cf/deepgram/aura-1";
const SPEAKERS = ["angus", "asteria", "arcas", "orion", "orpheus", "athena", "luna", "zeus", "perseus", "helios", "hera", "stella"];
const DEFAULT_SPEAKER = "athena";
const NEURONS_PER_1K_CHARS = 1363.64;

const here = dirname(fileURLToPath(import.meta.url));
const proxyDir = join(here, "..");
const repo = join(proxyDir, "..");
const palacesDir = join(repo, "Assets/MemoryPalace/Palaces");
const outDir = join(repo, "Assets/MemoryPalace/Resources/Narration");

const args = new Set(process.argv.slice(2));
const dryRun = args.has("--dry-run");
const force = args.has("--force");

/** The narration for one idea. Must match Narrator.NarrationText in the app. */
export function narrationText(idea) {
  const clean = (s) => String(s ?? "").replace(/\s+/g, " ").trim();
  const title = clean(idea.title), summary = clean(idea.summary);
  if (!summary) return title;
  if (!title) return summary;
  return /[.!?]$/.test(title) ? `${title} ${summary}` : `${title}. ${summary}`;
}

/** Must match Narrator.KeyFor in the app. */
export function narrationKey(text) {
  return createHash("sha256").update(text, "utf8").digest("hex").slice(0, 16);
}

function speakerFromConfig() {
  const raw = readFileSync(join(proxyDir, "wrangler.jsonc"), "utf8");
  const m = raw.match(/"TTS_SPEAKER"\s*:\s*"([^"]*)"/);
  const s = (m?.[1] ?? "").trim().toLowerCase();
  return SPEAKERS.includes(s) ? s : DEFAULT_SPEAKER;
}

async function toBytes(value) {
  if (value instanceof Uint8Array) return value;
  if (value instanceof ArrayBuffer) return new Uint8Array(value);
  if (value && typeof value.getReader === "function") return new Uint8Array(await new Response(value).arrayBuffer());
  if (value && typeof value.audio === "string") return new Uint8Array(Buffer.from(value.audio, "base64"));
  throw new Error("unexpected reply from " + TTS_MODEL);
}

const jobs = [];
for (const file of readdirSync(palacesDir).filter((f) => f.endsWith(".json")).sort()) {
  const palace = JSON.parse(readFileSync(join(palacesDir, file), "utf8"));
  for (const idea of palace.ideas ?? []) {
    const text = narrationText(idea);
    const key = narrationKey(text);
    jobs.push({ file, order: idea.order, text, key, path: join(outDir, `${key}.mp3`) });
  }
}
const todo = jobs.filter((j) => force || !existsSync(j.path));
const chars = todo.reduce((n, j) => n + j.text.length, 0);
const neurons = (chars * NEURONS_PER_1K_CHARS) / 1000;
console.log(`${jobs.length} narrations in ${palacesDir}`);
console.log(`${todo.length} to make: ${chars} characters, ~${Math.round(neurons)} neurons (~$${((neurons / 1000) * 0.011).toFixed(3)} beyond the free 10,000/day)`);
for (const j of todo) console.log(`  ${j.key}  ${j.file} #${j.order}  ${j.text.slice(0, 70)}${j.text.length > 70 ? "..." : ""}`);
if (dryRun || todo.length === 0) process.exit(0);

const speaker = speakerFromConfig();
const { getPlatformProxy } = await import("wrangler");
const proxy = await getPlatformProxy({ configPath: join(proxyDir, "wrangler.jsonc"), remoteBindings: true, persist: false });
try {
  if (!proxy.env.AI) throw new Error("no AI binding: check \"ai\" in wrangler.jsonc");
  mkdirSync(outDir, { recursive: true });
  let made = 0;
  for (const j of todo) {
    const audio = await toBytes(await proxy.env.AI.run(TTS_MODEL, { text: j.text, speaker, encoding: "mp3" }));
    if (audio.byteLength < 64) throw new Error(`empty audio for ${j.file} #${j.order}`);
    writeFileSync(j.path, audio);
    made++;
    console.log(`made ${j.key}.mp3 (${audio.byteLength} bytes, voice ${speaker})`);
  }
  console.log(`Done: ${made} clips in ${outDir}. Switch to Unity so it imports them.`);
} finally {
  await proxy.dispose();
}
