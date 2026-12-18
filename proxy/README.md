# Memory Palace proxy (Cloudflare Worker)

A small relay so judges get **live Claude-built palaces** from the public APK, without an API
key in the APK. The app sends a topic; the Worker adds the fixed prompt, calls Claude with
your key (kept in a Cloudflare secret), checks the reply and returns the palace. If anything
fails, the app builds an offline palace as it does today.

```
APK ── POST /palace {"topic": "..."} ──▶ Worker ── Claude Messages API (your key)
    ◀── palace JSON / error code ──────        (limits, fixed prompt, fixed model)
APK ── POST /speak {"text": "..."} ───▶ Worker ── Workers AI: Deepgram Aura-1 (narration MP3)
APK ── POST /listen <WAV> ────────────▶ Worker ── Workers AI: Whisper large-v3-turbo (spoken topic)
```

The voice endpoints exist because PICO OS (and its emulator) has no on-device text-to-speech
or speech recognizer an app can use, and PICO's own speech SDK is China-only. They run on
your Cloudflare account's Workers AI: no other account and no key.

- Endpoint contract for the Unity side: [CONTRACT.md](CONTRACT.md)
- Code: `src/index.ts` (routing), `src/validate.ts` (topic rules), `src/limiter.ts`
  (rate limits), `src/claude.ts` (the Claude call), `src/palace.ts` (reply checks),
  `src/speech.ts` (voice: `/speak`, `/listen`)

## What stops abuse and runaway spend

| Protection | How |
|---|---|
| Key never leaves the server | Worker secret `ANTHROPIC_API_KEY`; never logged, never returned (`/health` only says whether it is set) |
| No prompt pass-through | The body may contain only `topic` (3–80 printable characters). Model, prompt, schema, effort and `max_tokens` are fixed in code |
| Per-network limit | 5 rooms per IP address (IPv6: per /64) per rolling hour |
| Global daily cap | 100 rooms per UTC day for everyone together; `DAILY_CAP=0` switches live rooms off |
| Bounded cost per call | `claude-sonnet-5-5`, effort `low`, `max_tokens` 8000, one attempt, 55 s timeout |
| No browser use | No CORS headers; preflights get 405; any request with an `Origin` header gets 403 |
| Hard ceiling | A monthly spend limit on the Anthropic workspace that owns the key (step 2 below) |
| Voice limits | Own counters: narrations 60 per network per hour and 30 per UTC day for everyone; spoken topics 20 per hour and 100 per day; text at most 360 characters, recordings at most 15 s |
| Voice ceiling | On the Workers **Free** plan, Workers AI stops (never bills) after 10,000 neurons a day; the app then shows text only |

Limits are exact and global: they live in one SQLite-backed Durable Object (available on the
Workers Free plan). Cloudflare's built-in Rate Limiting binding was not used because it only
counts per 10 s or 60 s and per Cloudflare location (approximate), and KV counters are
eventually consistent, so neither can enforce "5 per hour" or a strict daily cap.

## Cost per palace (estimate)

Claude Sonnet 5.5 costs $2 per million input tokens and $10 per million output tokens.

| | Tokens (estimate) | Cost |
|---|---|---|
| Input: system prompt, library keys, output schema, topic | ~1,000–2,000 | $0.002–0.004 |
| Output: palace JSON (~3.7 KB, like the samples) + brief thinking at effort `low` | ~1,000–2,500 | $0.010–0.025 |
| **Typical palace** | | **about $0.02–0.03** |
| Worst case (reply runs into the 8,000-token cap) | 8,000 out | about $0.09 |

So with the default cap of 100 rooms a day, a full day costs about $2–3 (at most about $9).

### Voice (Workers AI)

| | Price (Cloudflare, Dec 2026) | Typical use | Cost |
|---|---|---|---|
| Narration, `@cf/deepgram/aura-1` | $0.015 per 1,000 characters (1,363.64 neurons) | one idea, ~170 characters | ~$0.0026 (~234 neurons) |
| Spoken topic, `@cf/openai/whisper-large-v3-turbo` | $0.0005 per audio minute (46.63 neurons) | ~3 s | ~$0.00003 (~2 neurons) |

Workers AI includes **10,000 neurons a day free** on both plans. The default caps (30
narrations, 100 spoken topics a day) keep a typical day at about 7,000 neurons, so free.
On the Free plan, anything beyond 10,000 a day is refused, not billed; on Workers Paid it costs
$0.011 per 1,000 neurons. The 35 narrations of the five preset rooms ship inside the APK (step 8),
so they cost nothing at runtime. MeloTTS (cheaper) was not used: Cloudflare marks it
deprecated since 20 Nov 2026.
If a safety classifier declines a topic, the API retries it once on its fallback model
(Claude Sonnet 5, same prices), which can double that one call. These are estimates from the
prompt and sample sizes; the Usage page in the Claude Console shows the real numbers after
your first live rooms.

## Setup (you do these steps)

You need Node.js 20 or newer. Claude never needs your key: you type it only into wrangler's
hidden prompt in step 5.

### 1. Install and test locally

```bash
cd proxy
npm install
npm test
```

`npm test` checks the prompt copy is current and runs the tests in the Workers runtime with a
fake Claude and a fake Workers AI (no network, no key, no cost). Expected: `Tests  74 passed`.

### 2. Anthropic: a separate workspace with a hard monthly spend limit

1. In the [Claude Console](https://platform.claude.com), open
   [Workspaces](https://platform.claude.com/settings/workspaces) → **Create workspace**,
   name it e.g. `memory-palace-proxy`.
2. Open [Spend limits](https://platform.claude.com/spending/spend-limits). Under
   **Workspace limits**, pick `memory-palace-proxy`, then **Set limit** next to **Monthly spend
   limit**. Something like **$20** is plenty for judging (about 700–1,000 palaces). If offered,
   add an email notification at a lower amount.
3. Your organization also needs API credits (Console → Billing).

When the limit is reached, Claude refuses the proxy's calls and the app falls back to offline
palaces (the proxy answers with an `upstream_*` error code), so a hard cap never breaks the
demo.

### 3. Anthropic: an API key for that workspace only

On [API keys](https://platform.claude.com/keys/api-keys), click **Create key**, set
**Scope** to `memory-palace-proxy`. For **Linked account**, a service account suits an
unattended server if your Console offers one; otherwise link it to yourself. Set an expiration
**after the hackathon's winners are announced** (the APK must keep working, unchanged, until
then); an expired key turns live rooms off (`upstream_auth`).

Keep the key only in the Console's one-time display until step 5. Don't paste it into a chat,
a file in this repo, or `wrangler.jsonc`.

### 4. Cloudflare: account, login, first deploy

1. Create a free account at [dash.cloudflare.com](https://dash.cloudflare.com/sign-up).
2. Log wrangler in (opens your browser):

   ```bash
   npx wrangler login
   ```

3. Deploy:

   ```bash
   npx wrangler deploy
   ```

   On a first deploy wrangler may ask you to choose a `workers.dev` subdomain. It prints the
   URL, like `https://memory-palace-proxy.<subdomain>.workers.dev`.

   Until the key is set, `POST /palace` answers `503 not_configured` and the app uses offline
   palaces.

### 5. Store the key as a Worker secret

```bash
npx wrangler secret put ANTHROPIC_API_KEY
```

Paste the key at the hidden prompt and press Enter. Wrangler encrypts it in Cloudflare and
deploys a new version with it. It is never in a file or in the logs.

### 6. Test with curl

Replace `<url>` with the URL from step 4.

Health check (free):

```bash
curl -s https://<url>/health
```

Expected: `{"ok":true,"configured":true,"voice":true}`

One live palace (uses one room, about 2–3 cents; takes 10–30 s):

```bash
curl -s -X POST https://<url>/palace -H "content-type: application/json" --data '{"topic":"the water cycle"}'
```

Expected: a JSON palace with `topic`, `title` and 5–7 `ideas`. Add `-i` to see
`x-palace-model` and `x-ratelimit-remaining`.

A refused request (free, not counted):

```bash
curl -s -X POST https://<url>/palace -H "content-type: application/json" --data '{"topic":"ab"}'
```

Expected: `{"error":{"code":"invalid_topic","message":"topic must be at least 3 characters"}}`

One narration (about $0.003, saved as `test.mp3`; play it to hear the voice):

```bash
curl -s -X POST https://<url>/speak -H "content-type: application/json" --data '{"text":"Militarism. Europe raced to build bigger armies."}' -o test.mp3
```

### 7. Give the URL to the app

The URL is not a secret (it ships in the APK): put it in `Assets/MemoryPalace/PalaceService.asset`
(`proxyUrl`). The Unity proxy mode follows [CONTRACT.md](CONTRACT.md).

To try a URL without rebuilding, push a one-line file with it (developer override, never shipped):
`adb push proxy_url.txt /storage/emulated/0/Android/data/com.ryzenesc.memorypalace/files/`
(Editor: `.secrets/proxy_url.txt`). Delete it afterwards.

### 8. Pre-make the preset rooms' narration (once)

```bash
npm run narration -- --dry-run   # what is missing and what it costs; no calls
npm run narration                # makes the missing clips (~8,200 neurons, ~1 day's free allowance)
```

This uses your `wrangler login` (Workers AI through wrangler's remote binding, not the deployed
Worker, so it doesn't use up the proxy's daily caps) and writes
`Assets/MemoryPalace/Resources/Narration/<key>.mp3`, one per idea of the five preset palaces. Switch
to Unity so it imports them, then rebuild the APK: the preset rooms (including the WWI demo) then
speak offline at no cost. Re-run it after editing a preset palace's titles or summaries (the key
is a hash of the spoken text, so stale clips are simply not used).

## Running it

| Task | Command / place |
|---|---|
| Watch live requests | `npx wrangler tail` (one JSON line each: path, status, code, ms; never the key, topic or IP) |
| Change limits | Edit `vars` in `wrangler.jsonc`, then `npx wrangler deploy` |
| Switch live rooms off now | Set `DAILY_CAP` to `"0"`, then `npx wrangler deploy` |
| Switch narration audio off | Set `SPEAK_DAILY_CAP` to `"0"` (the app shows the text card only) |
| Change the voice | `TTS_SPEAKER` in `wrangler.jsonc` (Aura-1 voices; default `athena`), deploy, then `npm run narration -- --force` |
| Rotate the key | Create a new key (step 3), `npx wrangler secret put ANTHROPIC_API_KEY`, then delete the old key in the Console |
| After judging | `npx wrangler delete` (removes the Worker) and delete the key in the Console |

If the prompt, schema or object library in `design/` changes, run `npm run sync` (updates
`src/generated/palace-prompt.ts`) and deploy again. `npm test` fails while the copy is stale,
and warns if the Unity copies in `Assets/MemoryPalace/Data/` differ.

### Local server (optional)

```bash
npm run dev
```

Serves `http://127.0.0.1:8787` with local limits. Without a key, `/palace` answers
`not_configured`. Workers AI has no local simulation: `/speak` and `/listen` run on
Cloudflare even in `wrangler dev` (needs `wrangler login`, uses neurons). To try live rooms locally, put `ANTHROPIC_API_KEY=...` in `proxy/.dev.vars`
(gitignored); that spends real credits.

Wrangler sends anonymous usage telemetry by default; `npx wrangler telemetry disable` turns it
off.

## Tests

`npm test` runs 74 tests with Vitest inside the Workers runtime (Cloudflare's
`@cloudflare/vitest-plugin`), using the real Durable Object, a fake Claude and a fake Workers AI:

- `test/validate.test.ts`: topic rules, body shape (no extra keys), content type, body size, UTF-8
- `test/limiter.test.ts`: per-network hourly limit, daily cap and reset at 00:00 UTC, IPv6 /64
  grouping, address hashing, refused requests not counted
- `test/claude.test.ts`: the exact request (model, effort, schema, prompts, fallback, API
  version `2026-10-21`, key only in the `Authorization` header), reply handling, error mapping,
  timeout, no retries
- `test/palace.test.ts`: reply checks and normalization
- `test/worker.test.ts`: the whole endpoint, limits end to end, no CORS, and that logs never
  contain the key, topic or address
- `test/speech.test.ts`: `/speak` and `/listen`: body and WAV checks, voices, their own limits
  (separate from rooms), model failures and the free-allocation error, no text in logs

`npm run typecheck` type-checks source and tests (it generates `src/worker-configuration.d.ts`
first).
