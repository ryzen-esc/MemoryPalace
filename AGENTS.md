# Memory Palace — PICO Space Program entry

AI memory palace for PICO headsets: say a topic, the AI picks its key ideas, each idea becomes
a vivid object on a plinth along a walking route, you walk the room to learn, then a recall
test hides the objects and lights each plinth green/red as you name them.

## Hackathon (Build with AI – PICO Space Program, Devpost)
- Deadline: **Feb 1, 2027, 3:00pm EST**. Submissions opened Nov 18, 2026.
- Track: **Unity** (judged with C#/Unity; Godot also allowed). New project → eligible for 1st/runner-up.
- Award categories to enter: **Best Use of Frontier Models** (Codex powers the palace) and
  **Best Use of Agentic Workflow** (built with Codex + pico-cli). Demo video must then
  explain how the AI agent was used; keep notes of tools/models used.
- Must run in the **official PICO emulator** (no headset needed); judges install the APK.
- Submit: GitHub repo (source, build/run instructions, license in About; if private add
  `picospaceprogram-judge` read-only), installable APK as a release (unchanged until winners
  announced), testing instructions, **YouTube demo < 3 min** with real emulator footage (no
  AI-generated footage), Devpost form (inspiration, how built, AI tools/models, track, plans).
- Judging, 25% each: Innovation & Creativity (use of spatial: passthrough, hands, eye input,
  scene understanding), Spatial Experience Design, Technical Implementation, Polish & Presentation.
- Rules: public PICO tools only; English materials; follow PICO content guidelines.
- Perks portal app.picospaceprogram.com (GitHub sign-in): points → badges. Pilot (140 pts +
  verified project + social post) = Tripo ~$100 credits (~400 models, only 200 codes — claim early)
  or Visko $100. Captain 250 / Commander 600 = Codex Pro month or more credits. +5/day for
  commits to a verified repo, +70 project started, +30 Discord, +30 Devpost registration.
  Devpost also mentions a Mac Mini; portal doesn't say how — ask on PICO Discord.

## Demo (under 3 minutes, four beats)
1. **Hook** — empty room, say a topic everyone knows: "the causes of World War One".
2. **Build** — room fills in; each idea pops onto its plinth (rope knot = alliances, crown = imperialism…).
3. **Walk** — look at / grab an object, AI explains the idea briefly in your ear.
4. **Payoff** — recall test: objects vanish, name each station, plinths light up. Shows the
   memory trick works. This beat matters most.

## Design decisions
- **AI chooses content, Unity owns layout.** Codex returns ideas, order, object, wording and
  recall answers as JSON (`design/palace.schema.json`); Unity places station N at a fixed spot on
  an arc around the player, walked clockwise from the "door" on the left. Fixed route = easier to
  remember, and no LLM-guessed coordinates.
- 5–7 ideas per palace (schema allows 3–8).
- Model: Codex via Messages API with structured output; `Codex-sonnet-5-5` for speed,
  `Codex-opus-5-5` if quality matters more than latency. Prompt in `design/prompt.md`.
- **3D objects**: library of ~48 ready-made models keyed in `design/object-library.json`,
  generated ahead of time with Tripo (sponsor; or PICO's own SGS generation via pico-cli) plus
  CC0 packs (Kenney, Quaternius, Poly Pizza); cleaned by scripted Blender (decimate, rescale,
  convert to GLB). Live text-to-3D only as fallback when nothing fits, cached. Until a model
  exists, a tinted primitive placeholder is used so a room always builds.
- Voice: speech-to-text for the topic and recall answers, text-to-speech for explanations (TBD).
- API keys (Codex, Tripo) are entered by the user into an untracked config file — never committed.
- Hands-only interaction (no controllers): pinch to grab/select, poke for buttons.
- Demo content: `design/samples/causes-of-ww1.json` (7 stations, validates against the schema);
  also the offline fallback.

## Environment (all under ~/SpaceProgram)
- Mode: **PICO XR Mode** (`picoxr` template), PICO OS 6, PICO Unity SDK 6.x (`com.bytedance.pico.xr`,
  namespace `ByteDance.PICO.XR`). NOT the legacy PICO Unity Integration SDK / `Unity.XR.PXR`.
- Unity Editor **6000.3.31f1 LTS** (arm64) + Android module, in `~/SpaceProgram/editors`. 6000.6.12f1 is
  also installed but NOT usable: XR Interaction Toolkit 3.4 and PICO Spatial Adapter (main = 6.3.0) fail to
  compile on 6.6 (CS0619 EntityId/GetInstanceID obsolete-as-error). User chose 6000.3 LTS, the version
  PICO's template targets. The 6.6 attempt is in `~/SpaceProgram/projects/_backup-unity66-attempt`.
- Unity CLI 1.3.0: `source ~/SpaceProgram/unity-cli/env` then `unity …` (signed in).
- pico-cli 1.0.0: `~/SpaceProgram/tools/pico-cli/node_modules/.bin/pico-cli` (region `us`).
  PICO plugin for Codex installed (`pico-general-agentic-tools`: knowledge MCP, Unity MCP
  relay, SGS 3D generation, emulator skills).
- PICO Emulator 6.3.1 at `~/Library/PICO/sdk/6.3/emulator`; PICO_HOME = `~/Library/PICO/sdk`.
- Setup notes/state: `~/SpaceProgram/SETUP-UNITY-RESUME.md`; logs in `~/SpaceProgram/logs`.
- Host: MacBook Pro M4, 24 GB, macOS 27; built-in webcam (for emulator webcam hand tracking).

## Working rules
- PICO `pico-unity-init` is complete (`.pico-cli/config.json`: picoxr, 6000.3.31f1, PICO Space Pro, toC).
  Our code lives in `Assets/MemoryPalace/` (Scripts/, Palaces/). Design docs stay in `design/`.
- Drive the open Editor with Unity Pipeline: run `unity command …` from this folder (e.g.
  `unity command script recompile` then `script recompile_status`).
- After init, change packages only through the PICO `pico_xr_package` MCP tool, not by editing
  `Packages/manifest.json`.
- Use documented PICO/Unity APIs only; look them up with the PICO knowledge MCP rather than guessing.
- Drive the Editor via Unity CLI + Pipeline package; computer use only for the emulator UI
  (e.g. enabling webcam hand tracking) and visual checks.
- Ask before accepting any license/EULA or passing `--yes`/`--accept-*` flags (one `--yes` on
  `pico-cli emulator install` silently accepted the PICO Emulator license; user later agreed).

## Status (2026-12-17)
- Done: toolchain installed, Unity signed in + Personal license, emulator 6.3.1 installed, palace schema + library +
  prompt + demo topic, core C# (PalaceData, ObjectLibrary, PalaceBuilder, PalaceStation, RecallTest;
  not yet compiled).
- Unity Personal license active (user accepted terms 2026-12-17).
- PICO init done; scripts moved to Assets/MemoryPalace and compile with 0 errors (2026-12-17).
- Unity MCP Server agreement accepted by user (2026-12-17); bridge running, all 11 pico_xr_* tools enabled
  (no pico_xr_origin in this version). Background clicks don't reach Unity: drive it with
  `unity command script eval` instead.
- Next: reconnect unity-mcp in the host (/mcp → Reconnect, or new session) so pico_xr_* tools appear; XR Origin + hand tracking + grab via pico-unity-buildingblocks; scene with PalaceBuilder; build
  first room with the WWI sample, run APK in emulator, enable webcam hands, then git + GitHub repo
  and add it on the perks portal.

<!-- pico-cli:plugin-context:pico-unity-agentic-tools:start -->
@./PICO-UNITY-AGENTIC-TOOLS.AGENTS.md
<!-- pico-cli:plugin-context:pico-unity-agentic-tools:end -->
