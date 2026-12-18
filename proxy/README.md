# Memory Palace proxy (Cloudflare Worker)

A small relay so judges get **live Claude-built palaces** from the public APK, without an API
key in the APK. The app sends a topic; the Worker adds the fixed prompt, calls Claude with
your key (kept in a Cloudflare secret), checks the reply and returns the palace. If anything
fails, the app builds an offline palace as it does today.

```
APK ── POST /palace {"topic": "..."} ──▶ Worker ── Claude Messages API (your key)
    ◀── palace JSON / error code ──────        (limits, fixed prompt, fixed model)
```

- Endpoint contract for the Unity side: [CONTRACT.md](CONTRACT.md)
- Code: `src/index.ts` (routing), `src/validate.ts` (topic rules), `src/limiter.ts`
  (rate limits), `src/claude.ts` (the Claude call), `src/palace.ts` (reply checks)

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
fake Claude (no network, no key, no cost). Expected: `Tests  58 passed`.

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

Expected: `{"ok":true,"configured":true}`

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

### 7. Give the URL to the app

The URL is not a secret (it ships in the APK). The Unity proxy mode follows
[CONTRACT.md](CONTRACT.md).

## Running it

| Task | Command / place |
|---|---|
| Watch live requests | `npx wrangler tail` (one JSON line each: path, status, code, ms; never the key, topic or IP) |
| Change limits | Edit `vars` in `wrangler.jsonc`, then `npx wrangler deploy` |
| Switch live rooms off now | Set `DAILY_CAP` to `"0"`, then `npx wrangler deploy` |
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
`not_configured`. To try live rooms locally, put `ANTHROPIC_API_KEY=...` in `proxy/.dev.vars`
(gitignored); that spends real credits.

Wrangler sends anonymous usage telemetry by default; `npx wrangler telemetry disable` turns it
off.

## Tests

`npm test` runs 58 tests with Vitest inside the Workers runtime (Cloudflare's
`@cloudflare/vitest-plugin`), using the real Durable Object and a fake Claude:

- `test/validate.test.ts`: topic rules, body shape (no extra keys), content type, body size, UTF-8
- `test/limiter.test.ts`: per-network hourly limit, daily cap and reset at 00:00 UTC, IPv6 /64
  grouping, address hashing, refused requests not counted
- `test/claude.test.ts`: the exact request (model, effort, schema, prompts, fallback, API
  version `2026-10-21`, key only in the `Authorization` header), reply handling, error mapping,
  timeout, no retries
- `test/palace.test.ts`: reply checks and normalization
- `test/worker.test.ts`: the whole endpoint, limits end to end, no CORS, and that logs never
  contain the key, topic or address

`npm run typecheck` type-checks source and tests (it generates `src/worker-configuration.d.ts`
first).
