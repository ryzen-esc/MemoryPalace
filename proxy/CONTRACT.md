# Memory Palace proxy: endpoint contract

For the Unity app's "proxy mode" in `ClaudePalaceClient`. The proxy builds the same Claude
request the app builds today (same prompts, schema, model and effort), so the app only sends a
topic and reads back a palace. The APK holds no API key and no secret: the proxy URL is
public and safe to put in the app's config.

Base URL: `https://memory-palace-proxy.<subdomain>.workers.dev`. The user gets the
subdomain when they deploy (see README). Local test server: `http://127.0.0.1:8787`.

## `POST /palace`

### Request

| Part | Value |
|---|---|
| Method | `POST` |
| Path | `/palace` |
| Header `Content-Type` | `application/json` (required; `; charset=utf-8` is fine) |
| Header `Origin` | **must not be sent** (requests that carry one are refused: no browser use) |
| Auth | none |
| Body | `{"topic": "<text>"}`: exactly this one key, at most 2048 bytes |

Topic rules (checked after the proxy trims the ends and turns runs of whitespace into one space):

- 3 to 80 characters (Unicode code points)
- printable text only: letters (any script), digits, punctuation, symbols and spaces; no
  control or invisible format characters
- at least one letter or digit

Any other key (`system`, `model`, `max_tokens`, a prompt...) makes the request invalid. The
proxy never passes anything from the client to Claude except the topic.

Example:

```http
POST /palace HTTP/1.1
Content-Type: application/json

{"topic": "the causes of World War One"}
```

### Success: `200 OK`

Body: one palace, the same JSON shape as `design/palace.schema.json` and the offline palaces
in `design/samples/`, so `PalaceData.FromJson(body)` reads it directly.

```json
{
  "topic": "the causes of World War One",
  "title": "Why World War One Began",
  "ideas": [
    {
      "order": 1,
      "title": "Militarism",
      "summary": "Europe's great powers raced to build bigger armies ...",
      "object": {
        "libraryKey": "cannon",
        "why": "a cannon by the door: armies built up and ready to fire",
        "generatePrompt": "old bronze cannon on wooden wheels, stylised",
        "tint": "#8A6A3B",
        "scale": 1
      },
      "recall": { "answers": ["militarism", "arms race", "military", "armies"] }
    }
  ]
}
```

Guarantees (the proxy checks and normalizes the reply before sending it, like
`ClaudePalaceClient.Check`):

| Field | Guarantee |
|---|---|
| `ideas` | 3 to 8 entries, sorted by `order` |
| `order` | renumbered `1..n`, no gaps or repeats, in Claude's sequence |
| `title`, `summary` (idea) | non-empty strings |
| `topic`, `title` (palace) | non-empty; an empty title becomes the topic |
| `object.libraryKey` | a string; `"none"` when empty (it may still be a key the library lacks) |
| `object.why`, `object.generatePrompt` | strings (may be empty) |
| `object.tint` | present only when it matches `#RRGGBB` |
| `object.scale` | always present, clamped to 0.2–2.0 (missing or ≤ 0 → 1) |
| `recall.answers` | 1 to 5 lower-case, trimmed, de-duplicated strings |
| other fields | none: unknown fields are dropped |

Not enforced: the `maxLength` limits in the schema (titles, summaries) and the library-key list.

Response headers on success:

| Header | Meaning |
|---|---|
| `X-Palace-Model` | The model that wrote the palace: `claude-sonnet-5-5`, or the fallback model if a safety classifier sent the request there |
| `X-RateLimit-Remaining` | Rooms this network can still ask for in the current rolling hour |
| `Cache-Control: no-store` | Don't cache |

### Errors

Every error is JSON with the same shape; `code` is stable, `message` is human-readable and may
change:

```json
{ "error": { "code": "rate_limited", "message": "too many rooms from this network; try again later" } }
```

**The app's rule: any status other than 200 → build the offline palace** (as it does today on
any failure), and show a short reason based on `code`.

| Status | `code` | When | `Retry-After` | Suggested text in the app |
|---|---|---|---|---|
| 400 | `invalid_topic` | Topic fails the rules above | – | "Try a different topic" |
| 400 | `invalid_request` | Body is not `{"topic": "..."}` JSON, has other keys, or is not UTF-8 | – | (app bug) |
| 403 | `origin_not_allowed` | An `Origin` header was sent | – | (app bug) |
| 404 | `not_found` | Wrong path | – | (app bug / wrong URL) |
| 405 | `method_not_allowed` | Not `POST` (also every CORS preflight) | – | (app bug) |
| 413 | `body_too_large` | Body over 2048 bytes | – | (app bug) |
| 415 | `unsupported_media_type` | `Content-Type` is not `application/json` | – | (app bug) |
| 422 | `topic_refused` | Claude (and its fallback) declined the topic | – | "Claude declined this topic" |
| 429 | `rate_limited` | This network used its rooms for the hour (default 5) | seconds until a slot frees | "Live rooms used up for now" |
| 502 | `palace_cut_off` | Claude's reply hit the output cap | – | "Live room failed" |
| 502 | `bad_palace` | Reply was not a usable palace | – | "Live room failed" |
| 502 | `upstream_auth` | The proxy's API key was rejected (revoked, expired) | – | "Live rooms are offline" |
| 502 | `upstream_rejected` | Claude API refused the request (for example the spend limit is reached) | – | "Live rooms are offline" |
| 502 | `upstream_unreachable` | Proxy could not reach Claude | – | "Live room failed" |
| 502 | `upstream_error` | Other Claude API error | – | "Live room failed" |
| 503 | `daily_cap_reached` | Everyone's rooms for today (UTC) are used up (default 100), or live rooms are switched off | seconds until 00:00 UTC | "Live rooms used up for today" |
| 503 | `not_configured` | The proxy has no API key set | – | "Live rooms are offline" |
| 503 | `upstream_busy` | Claude is overloaded or rate limited | usually 30 | "Claude is busy, try again shortly" |
| 504 | `upstream_timeout` | Claude took longer than 55 s | – | "Live room timed out" |
| 500 | `internal_error` | Bug in the proxy | – | "Live room failed" |

Requests refused with 4xx before the limit check (`invalid_*`, `origin_not_allowed`,
`unsupported_media_type`, `body_too_large`, `not_found`, `method_not_allowed`) and
`not_configured` do **not** use up a room. Everything that reaches the limit check and is
allowed does, whether or not Claude then succeeds.

### Timing

- Typical: 10–30 s (one Claude call, effort `low`).
- The proxy gives Claude at most **55 s**, makes **one** attempt (no retries), then answers
  `504 upstream_timeout`.
- **Set the app's request timeout to at least 65 s** (today's direct mode uses 60 s), so the
  app hears the proxy's own error instead of timing out first.

## `POST /speak` (narration)

Turns one idea's narration into speech (Workers AI, `@cf/deepgram/aura-1`, voice from
`TTS_SPEAKER`, default `athena`). The app sends `"<title>. <summary>"` when a station object is
picked up; preset rooms use clips bundled in the APK instead (`npm run narration`).

| Part | Value |
|---|---|
| Header `Content-Type` | `application/json` |
| Header `Origin` | must not be sent |
| Body | `{"text": "<text>"}`: exactly this one key, at most 4096 bytes |
| Text rules | after trimming and collapsing whitespace: 1–360 characters, printable, at least one letter or digit |

Success: `200`, `Content-Type: audio/mpeg`, the MP3 bytes. Headers `X-Voice-Model`,
`X-RateLimit-Remaining`, `Cache-Control: no-store`.

## `POST /listen` (spoken topic)

Transcribes one short recording (Workers AI, `@cf/openai/whisper-large-v3-turbo`, English,
VAD on). Claude never receives audio: the app sends the transcript to `/palace` as a topic.

| Part | Value |
|---|---|
| Header `Content-Type` | `audio/wav` (`audio/x-wav`, `audio/wave` also accepted) |
| Header `Origin` | must not be sent |
| Body | a RIFF/WAVE file: 16-bit PCM, mono or stereo, 8–48 kHz, 0.3–15 s, at most 512 KiB (the app sends 16 kHz mono) |

Success: `200`, `{"text": "the causes of World War One"}` (trimmed, at most 200 characters;
`""` when nothing was understood). Headers `X-Voice-Model`, `X-RateLimit-Remaining`.

### Voice errors

Same JSON shape and app rule as `/palace` (any non-200: no audio / no transcript; the app keeps
the text card or asks the learner to pick a topic).

| Status | `code` | When | App text |
|---|---|---|---|
| 400 | `invalid_text` | `/speak` text fails the rules | "nothing to say" |
| 400 | `invalid_audio` | `/listen` body is not 16-bit PCM WAV of 0.3–15 s | "couldn't use that recording" |
| 400 | `invalid_request` | `/speak` body is not `{"text": "..."}` | (app bug) |
| 403 | `origin_not_allowed` | An `Origin` header was sent | (app bug) |
| 413 | `body_too_large` | `/speak` over 4096 bytes, `/listen` over 512 KiB | (app bug) |
| 415 | `unsupported_media_type` | Wrong `Content-Type` | (app bug) |
| 429 | `rate_limited` | This network's narrations (60/h) or spoken topics (20/h) are used up | "voice limit reached for now" |
| 503 | `daily_cap_reached` | Everyone's narrations (30/day) or spoken topics (100/day) are used up, or Workers AI's free daily neurons are (Free plan) | "voice limit reached for today" |
| 503 | `not_configured` | The Worker has no `AI` binding | "voice is not set up on the server" |
| 502 | `upstream_error` | The model failed or returned nothing | "voice failed" |
| 504 | `upstream_timeout` | The model took longer than 25 s | "voice timed out" |

Voice requests have their own counters (they never use up rooms, and rooms never use up
narrations). Refused 4xx requests and `not_configured` are not counted.

## `GET /health`

Free (no Claude call, not counted). For setup checks:

```json
{ "ok": true, "configured": true, "voice": true }
```

`configured` says whether the API key secret is set (the key itself is never returned);
`voice` whether the Workers AI binding exists.

## Limits (server settings, not part of the request)

| Setting | Default | Where |
|---|---|---|
| Rooms per network per rolling hour | 5 | `PER_IP_PER_HOUR` in `wrangler.jsonc` |
| Rooms for everyone per UTC day | 100 (`0` = live rooms off) | `DAILY_CAP` in `wrangler.jsonc` |
| Model | `claude-sonnet-5-5`, effort `low`, server-side fallback `"default"` | fixed in `src/claude.ts` |
| Output cap | 8000 tokens | fixed in `src/claude.ts` |
| Claude timeout | 55 s, no retries | fixed in `src/claude.ts` |
| Narrations per network per rolling hour / per UTC day | 60 / 30 (`0` = narration off) | `SPEAK_PER_IP_PER_HOUR`, `SPEAK_DAILY_CAP` |
| Spoken topics per network per rolling hour / per UTC day | 20 / 100 | `LISTEN_PER_IP_PER_HOUR`, `LISTEN_DAILY_CAP` |
| Voice | `athena` (Aura-1) | `TTS_SPEAKER` |
| Voice model timeout | 25 s | fixed in `src/speech.ts` |

"Network" = one IPv4 address, or one IPv6 /64 prefix (taken from Cloudflare's
`CF-Connecting-IP`, which clients can't forge). Addresses are stored only as hashes and
deleted after an hour.

## Notes for the Unity side

- Put the proxy URL in the app's config, not a secret file; it is public by design.
- `UnityWebRequest` with `UploadHandlerRaw` + `SetRequestHeader("Content-Type", "application/json")`
  works as is; Unity does not send `Origin`.
- Build the body with the existing `Json()` string escaper: `{"topic":` + Json(topic) + `}`.
  Trim the topic first so a 3-character check on the device matches the proxy's.
- On 200, pass `downloadHandler.text` straight to `PalaceData.FromJson`; keep running `Check()`
  (harmless, it is idempotent with the proxy's normalization).
- On any other status, read `error.code` with a small `[Serializable]` class (the existing
  `ErrorResponse { ErrorBody error; }` works once `ErrorBody` also has a `public string code;`)
  and fall back to the offline palace.
- Direct mode (developer key file) can stay as is for development; proxy mode is for the
  public APK.
