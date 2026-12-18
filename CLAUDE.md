# Memory Palace — PICO Space Program entry

AI memory palace for PICO headsets: say a topic, the AI picks its key ideas, each idea becomes
a vivid object on a plinth along a walking route, you walk the room to learn, then a recall
test hides the objects and lights each plinth green/red as you name them.

## Hackathon (Build with AI – PICO Space Program, Devpost)
- Deadline: **Feb 1, 2027, 3:00pm EST**. Submissions opened Nov 18, 2026.
- Track: **Unity** (judged with C#/Unity; Godot also allowed). New project → eligible for 1st/runner-up.
- Award categories to enter: **Best Use of Frontier Models** (Claude powers the palace) and
  **Best Use of Agentic Workflow** (built with Claude Code + pico-cli). Demo video must then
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
  or Visko $100. Captain 250 / Commander 600 = Claude Pro month or more credits. +5/day for
  commits to a verified repo, +70 project started, +30 Discord, +30 Devpost registration.
  Devpost also mentions a Mac Mini; portal doesn't say how — ask on PICO Discord.

## Demo (under 3 minutes, four beats)
1. **Hook** — empty room, say a topic everyone knows: "the causes of World War One".
2. **Build** — room fills in; each idea pops onto its plinth (rope knot = alliances, crown = imperialism…).
3. **Walk** — look at / grab an object, AI explains the idea briefly in your ear.
4. **Payoff** — recall test: objects vanish, name each station, plinths light up. Shows the
   memory trick works. This beat matters most.

## Design decisions
- **AI chooses content, Unity owns layout.** Claude returns ideas, order, object, wording and
  recall answers as JSON (`design/palace.schema.json`); Unity places station N at a fixed spot on
  an arc around the player, walked clockwise from the "door" on the left. Fixed route = easier to
  remember, and no LLM-guessed coordinates.
- 5–7 ideas per palace (schema allows 3–8).
- Model: Claude via Messages API with structured output; `claude-sonnet-5-5` for speed,
  `claude-opus-5-5` if quality matters more than latency. Prompt in `design/prompt.md`.
- **3D objects**: library of ~48 ready-made models keyed in `design/object-library.json`,
  generated ahead of time with Tripo (sponsor; or PICO's own SGS generation via pico-cli) plus
  CC0 packs (Kenney, Quaternius, Poly Pizza); cleaned by scripted Blender (decimate, rescale,
  convert to GLB). Live text-to-3D only as fallback when nothing fits, cached. Until a model
  exists, a tinted primitive placeholder is used so a room always builds.
- Voice: speech-to-text for the topic and recall answers, text-to-speech for explanations (TBD).
- API keys (Claude, Tripo) are entered by the user into an untracked config file — never committed.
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
  PICO plugin for Claude Code installed (`pico-general-agentic-tools`: knowledge MCP, Unity MCP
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

## Roadmap to submission (approved by user 2026-12-17)
Target: feature-complete Jan 18, submission package ready Jan 25 (deadline Feb 1, 2027). Full plan:
`~/.claude/plans/cached-weaving-pretzel-of-18aa6b8b-fae4-477d-9e70-04ee367a055d.md`.
User decisions: **virtual hall, NOT passthrough** (user doesn't want their real room shown, ever); judges get
live rooms through a **small capped proxy** (Cloudflare Worker; user creates accounts, secrets and an Anthropic
spend limit themselves); voice = **narration on grab + spoken topic** (recall answers stay pinch choices);
license **MIT**; package id **com.ryzenesc.memorypalace**.
- Phase 0 hygiene: DONE 2026-12-17 (package id, `logRenderCheck` off, 7 safe PICO validation fixes, LICENSE,
  README skeleton). Keystore / Project Key / teleport-layer validation items deliberately skipped.
- Phase 1: virtual hall (CC0 kits, URP lighting, panels moved off stations 3/5, stronger current-station glow)
  + real models for the 28 palace keys, then all 48 (CC0 -> Tripo perk credits -> PICO SGS; scripted Blender
  -> GLB in `art/models/`, `art/CREDITS.md`; import via `com.plattar.unitygltf` into `ObjectLibrary`).
- Phase 2: proxy in `proxy/` (POST /palace {topic}; per-IP + daily caps) and a proxy mode in
  `ClaudePalaceClient` (URL in config, no secrets in the APK).
- Phase 3: voice spike (PICO on-device TTS/ASR? emulator mic?), then narration + spoken topic. DONE 2026-12-17
  (uncommitted; see Status "PHASE 3").
- Phase 4: first-run flow, SFX, hover-colour fix, webcam hands, playtest.
- Phase 5: README (build/run + judge script), GitHub release APK, <3 min demo video (real emulator footage),
  Devpost form.

## Status (2026-12-17)
- Done: toolchain installed, Unity signed in + Personal license, emulator 6.3.1 installed, palace schema + library +
  prompt + demo topic, core C# (PalaceData, ObjectLibrary, PalaceBuilder, PalaceStation, RecallTest;
  not yet compiled).
- Unity Personal license active (user accepted terms 2026-12-17).
- PICO init done; scripts moved to Assets/MemoryPalace and compile with 0 errors (2026-12-17).
- Unity MCP Server agreement accepted by user (2026-12-17); bridge running, all 11 pico_xr_* tools enabled
  (no pico_xr_origin in this version). Background clicks don't reach Unity: drive it with
  `unity command script eval` instead.
- pico_xr_* tools visible in a fresh session (2026-12-17). The Editor had an untitled scene open:
  always check the active scene is `Assets/Scenes/SampleScene.unity` before editing.
- SampleScene set up (2026-12-17), verified with pico_xr_status (runtime native, hand + grab installed,
  1 active camera) and saved:
  - `[PICO_MCP] XR Origin (XR Rig)` replaced the template `XR Origin (VR)` (the MCP layer removes it by design).
    Controllers hidden, Locomotion off: hands only.
  - Hands: `[PICO_MCP] Hand Left/Right` + `Hand Interactor L/R`. MCP Extensions 0.1.2 mounts the PICO
    `PXR_Hand` models (not the XR Hands visualizer) and has no `model_source=pico_mesh` / `configure_weights`
    actions, so the skill's hand-mesh/skin-weight recommendations can't be run with this version.
    User chose (2026-12-17): keep the PICO hands; leave Quality Skin Weights unchanged.
  - Grab: interaction broker + `[PICO_MCP] Grab Marker`. PalaceBuilder (`grabbableObjects`, default on) gives each
    spawned station object what `make_grabbable` gives scene objects: collider, kinematic no-gravity Rigidbody,
    XRGrabInteractable (throwOnDetach off) + `ReturnToPlinth` (glides back after release, snaps home when
    hidden). Play-mode check: 7/7 stations have them; RecallTest hide/show OK. Not yet tried with real hands.
  - Imported samples: XRI Starter Assets + Hands Interaction Demo, XR Hands HandVisualizer, TMP Essentials
    (labels need a font).
  - `Memory Palace` GameObject: PalaceBuilder (fallback `causes-of-ww1.json`) + RecallTest. Compiles with 0 errors;
    a Play-mode check in the Editor built all 7 WWI stations.
- APK (2026-12-17): build in the open Editor with `unity command build run --output-path … --confirm true`
  (`unity build` spawns a batch Editor that can't share the project). First build failed at Gradle (couldn't
  resolve AGP 9.1.1; likely a network blip); the rebuild succeeded: `Builds/MemoryPalace-20261217-161518.apk`,
  58 MB. A failed build leaves an off-screen "OK" alert that blocks every `unity command`: dismiss it (window
  at x≈4550). Package id renamed to `com.ryzenesc.memorypalace` (2026-12-17, user choice).
  Play mode under `script eval isPlaying=true` freezes at frame 2 when the Editor is in the background; use
  `unity command editor.playmode start`.
- Emulator: AVD `PICO_Emulator_6_3` (emulator-5554). APK installed and launched; first launch shows PICO's
  "Access Hand Tracking Data?" prompt; user approved Allow (2026-12-17), permission granted. Screenshot
  (`Builds/emulator-palace-162142.png`): title + station labels rendered, but plinths and objects were
  invisible. Material fields were empty, so runtime primitives used URP's package `Lit.mat`. The Lit shader
  and that material were in the APK, so the exact cause is unproven (most likely URP stripped the variants
  needed when no scene material uses Lit).
  Fix (2026-12-17): `Assets/MemoryPalace/Materials/Plinth.mat` (URP Lit, `_EMISSION` on with black emission so
  the recall green/red glow variant ships) and `Placeholder.mat` (URP Lit, white; per-station tint via the
  existing per-instance copy), assigned on `Memory Palace`. Rebuilt `Builds/MemoryPalace-20261217-162504.apk`:
  all 7 plinths + tinted objects render (`Builds/emulator-palace-all-stations.png`, left/front/right views).
  `PalaceBuilder.logRenderCheck` (on) logs one "[MemoryPalace] render check" line ~4 s after building; turn it
  off before submission.
- Always save the scene BEFORE `build run`: a dirty scene raises a modal "Scene(s) Have Been Modified" dialog
  that blocks the Editor.
- Hand/grab test in emulator (2026-12-17): webcam hands are OFF in our AVD (`~/.pico/avd/PICO_Emulator_6_3.avd`:
  `hw.handtracking.enable = false`, `hw.camera.front = emulated`; PICO's template AVD uses `webcam0`). Turning
  them on needs those AVD changes + emulator restart + macOS camera permission (user's) + the Experimental
  "Hand Tracking" switch in emulator settings. Camera-free alternative: `pico-cli emulator input drag
  @path.json --source eye_hand` (synthetic pinching hand; hold-after max 2000 ms; leaves mode = eye_hand).
  Result: Host completed the drag, but the red cube did NOT move (`Builds/grab-test-pair.png`).
  ROOT CAUSE (2026-12-17): wrong test, not a broken rig. `eye_hand` mode emulates PICO's eye-hand
  interaction (gaze targets, pinch confirms), which per PICO docs needs Eye Tracking on PXR_Manager + the
  PICO Interaction Demo/Pack (`ENABLE_PICO_INTERACTION_PACK`) + XRI Hand Interaction. We have no
  eye tracking / Interaction Pack, so gaze targeting does nothing; our XRI hand interactors aim with the
  hand. The "giant hand" was the eye_hand synthetic resting hand near the eyes, left frozen by PXR_Hand
  (it never hides on tracking loss) because the drag ended without a no-hand frame.
  Rig checked and fine: Select binds `<PicoHandInteraction>{RightHand}/pinchTouched|graspFirm`, Aim/Pinch
  poses bind PicoHandInteraction pointer/pinchPose, NearFar layer 1, attach follows Aim Pose.
  WORKING TEST: emulator Test Server synthetic hand placed ON the object
  (`python3 -I ~/Library/PICO/sdk/6.3/emulator/skills/emulator-test-server-client/client.py call @seq.json`,
  `op: inject_hand_sequence`, right hand, x/y = object's normalized screen pos, depthMeters ≈ 1.62 for a
  station 1.6 m away (range 0.05–2.0), open → pinch → move → release). Red cube lifted, carried, and
  glided back to its plinth (`Builds/grab2-test.png`). That pass was luck: see the release race below.
- Eye-hand (gaze+pinch) attempt, 2026-12-17 — REVERTED the same day (user chose revert). Kept in git
  as commit 862c565 (was b6147c9 before the author rewrite) / local branch `eye-hand-attempt`. (User approved the define + eye tracking; user gave
  the Allow approval for the Eye Tracking consent prompt directly in this session.)
  - Changes: imported `PICO Interaction Demo` sample (pico_xr_package); Android define
    `ENABLE_PICO_INTERACTION_PACK` (via `PXR_Utils.SetDefineSymbols`; the sample's own delayCall setup didn't
    run with the Editor in background); `PXR_ProjectSetting.eyeTracking = 1` + `PXR_Manager.eyeTracking`;
    scene, per hand, copied from the sample rig: Aim Pose -> "PICO Interaction Utilities" aim actions,
    Select Input -> `PXR_ReleaseThresholdButtonReader` (0.75/0.65), SphereInteractionCaster + attach ->
    Pinch Grab Pose; added `PICO.Interaction` (PXR_InteractorManager, AimInteractor + gaze cursor, Left/Right
    PXR_PinchInteractor -> our Near-Far interactors). New `HideHandWhenUntracked.cs` on both PXR hands.
    APK `Builds/MemoryPalace-20261217-165637.apk`.
  - Results in emulator: gaze grab FAILED (`Builds/gaze2-test.png`): app gets no valid eye pose
    (`[EyeGazeInteraction] GetEyeGazeLocation failed to locate space or invalid pose` every frame, even with
    Test Server synthetic gaze); the red gaze cursor sits at view centre. Hand-on-object grab left the
    cube floating after release (`Builds/hand2-test.png`), but the reverted build did the same, so that
    was the release race below, not the eye-hand change.
  - The "giant hand" is the emulator's own eye_hand-mode idle hand (appears as soon as mode = eye_hand,
    reported as tracked), not a frozen stale pose; HideHandWhenUntracked correctly leaves it visible.
  - Emulator gotchas: relaunching the app resets input mode to controller (re-run
    `pico-cli emulator input mode eye_hand`); the Interaction Pack starts eye tracking only once.
- Revert (2026-12-17, main): scene hand rig restored to the pre-eye-hand wiring (Aim Pose = `XRI {L,R}/Aim
  Position|Rotation|Tracking State`; Select = XRI sample `ReleaseThresholdButtonReader` 1.0/0.9 copied from
  `XR Origin Hands (XR Rig).prefab`; sphere + curve casters and attach on Aim Pose; `PICO.Interaction`
  removed); define removed; `eyeTracking` 0 in PXR_ProjectSetting and PXR_Manager; `Assets/Samples/PICO XR`
  deleted (its editor script re-adds `ENABLE_PICO_INTERACTION_PACK` whenever it's missing; files are on
  the `eye-hand-attempt` branch). `HideHandWhenUntracked` kept (renderers only; unverified on device).
- RELEASE RACE (root cause of objects stuck in mid-air): PICO's `PXRHandSubsystemProvider` only calls
  `PicoHandInteraction.UpdateHand` while `jointLocations.isActive != 0`, so when a hand goes inactive the
  pinch device keeps its last state (pinch pressed, tracked) forever. If the app misses the release frames,
  the grab never ends. Fix in our code: `ReturnToPlinth` cancels the selection
  (`XRInteractionManager.CancelInteractableSelection`) when the holding hand's `XRHandSubsystem` hand is
  untracked for `releaseWhenHandLostAfter` (0.3 s); the normal glide-home then runs. The hand's ray can still
  stay frozen on screen after a hand is lost (cosmetic, not fixed).
- An incremental build kept the old `EYE_TRACKING` permission: PXR_BuildProcessor's native branch adds it
  but never removes it, and the Gradle project in `Library/Bee` persists. Build with
  `--options '["CleanBuildCache","DetailedBuildReport"]'` after removing a PICO capability.
- Hand-on-object grab test passed twice in a row on `Builds/MemoryPalace-20261217-172814.apk`: lift, carry,
  glide back (`Builds/fix-test.png`, `Builds/fix2-test.png`).
- LIVE CLAUDE ROOMS (2026-12-17, committed 81277c8):
  - `Topic Panel` (scene root, NOT under `Memory Palace`, whose children `PalaceBuilder.Clear()` destroys) at
    (0.24, 1.33, 0.60), in the gap between stations 4 and 5, inside the emulator's default forward view and
    within reach (a lower "lectern" spot was out of view, and the Test Server synthetic hand can only be
    placed inside the default view; it ignores `pico-cli capture camera` turns). Components:
    `ClaudePalaceClient` (raw HTTP via UnityWebRequest: POST /v1/messages, `anthropic-version: 2026-10-21`,
    model `claude-sonnet-5-5`, effort `low`, `output_config.format` json_schema, `fallbacks: "default"` +
    `anthropic-beta: server-side-fallback-2026-07-01`, 60 s timeout; checks the schema limits structured
    outputs can't enforce), `PalaceDirector` (topic -> Claude or offline palace; status text), `TopicPanel`
    (5 runtime 3D buttons with BoxCollider + XRSimpleInteractable: pinch near/ray or poke).
  - Key: `<persistentDataPath>/claude_key.txt` on device (push with pico-cli files push, see
    `docs/API_KEY.md`); Editor: `.secrets/claude_key.txt` or ANTHROPIC_API_KEY. Gitignored; never in the APK.
  - Offline palaces for all 5 preset topics in `design/samples/` (WWI + water cycle, vaccines, French
    Revolution, photosynthesis; written by Claude in-session, schema-valid). `python3 -I
    design/sync_app_data.py` validates them and regenerates `Assets/MemoryPalace/Data/` (system/user prompt,
    library keys, API schema without min/max/pattern) + copies palaces to `Assets/MemoryPalace/Palaces/`.
  - Verified: 0 compile errors; Editor Play mode: button -> offline room with no key; a dummy key reached
    the API and got 401 -> offline room + reason on the panel. Emulator (`Builds/MemoryPalace-20261217-175007.apk`,
    INTERNET + HAND_TRACKING): panel visible, synthetic-hand pinch on "The water cycle" built that offline room
    (`Builds/topic-panel-test.png`). NOT verified: a real live generation (no key set up; the API's acceptance
    of the json_schema body is untested because the 401 comes first).
  - Known: the panel hides part of station 5; a hovered button can stay highlighted after the hand vanishes.
  - Open decision (user): how judges get live rooms (their APK has no key): key-entry screen vs a small proxy.
  - Gotcha: the scene can be marked modified again right after a save; check `isDirty` immediately before
    `build run` or the "Scene(s) Have Been Modified" dialog blocks the build (window ~260x356, press Save).
- Git: PUBLIC repo https://github.com/ryzen-esc/MemoryPalace (created 2026-12-17, user chose public). `main`
  pushed (e5e7364); `eye-hand-attempt` stays local only. Repo-local git identity is `ryzen-esc` +
  GitHub noreply email (user chose this; never commit with the school email). Still needs a license
  (hackathon wants it in the repo About) and build/run instructions before submission. Add the repo on
  the perks portal.
- RECALL TEST, demo beat 4 (2026-12-17, uncommitted, on top of 81277c8). Works in Editor Play mode and in
  the emulator (all presses by synthetic-hand pinch): "Test me" on `Recall Panel` (-0.24, 1.38, 0.60, left
  gap, mirrors `Topic Panel` now at (0.24, 1.38, 0.60)) hides every object, labels show only numbers; walks
  stations 1..N, the current plinth glows; 3 pinchable choices (right title + 2 other titles from the same
  palace, shuffled); green/red plinth + object pops back + "Right!" / "It was: X" for 1.6 s; end screen
  "S / M remembered" + "Try again" / "Show room again". New topic cancels a running test.
  - Code: `RecallTest.cs` rewritten (`Begin`, `ChoicesFor`, `SubmitChoice`, `Advance`, `Finished`,
    `ResetRoom`, `Cancel`; `Submit(spoken)` kept for voice), `PalaceStation.SetHidden/SetHighlight`,
    shared `PanelKit.cs` + `PanelButton.cs` (XRSimpleInteractable; pinch near/ray or poke), `RecallPanel.cs`.
  - Evidence: APK `Builds/MemoryPalace-20261217-181401.apk`, sheet `Builds/recall-test-emulator.png`
    (6 / 7 run with one wrong answer).
  - Unverified: current-station glow is too subtle to see in screenshots; a button can keep its hover colour;
    panels partly hide stations 3 and 5; live (Claude) palaces untested (no key).
- Judge access to live rooms: STILL OPEN (user deferred). A key-entry screen was started by mistake and
  shelved as a patch in the parent session's side notes (`key-entry-deferred/`); not in the project.
- `ProjectSettings.asset` shows modified after every build (XR Plug-in Management churn on preloaded assets);
  not a real change.
- PHASE 1 (Unity) + PHASE 2 (app) DONE 2026-12-17, uncommitted (user decides on commit), on top of c407ac4:
  - Models: `Assets/MemoryPalace/Editor/LibraryModelImporter.cs` (menu Memory Palace > Import Library Models)
    imports `art/models/<key>.glb` with `com.plattar.unitygltf` into `Assets/MemoryPalace/Models/<key>/`. That
    old importer makes built-in **Standard** materials (pink under URP): the tool rewrites them in place to URP
    Lit (base colour/texture, metallic, smoothness, emission keyword). Fills `Assets/MemoryPalace/ObjectLibrary.asset`
    (48 keys from design/object-library.json, 45 prefabs; eagle/lion/bear = placeholder). Before this the
    scene's `library` was EMPTY, so every station was a cube. Re-run the menu after art changes.
  - PalaceBuilder: objects placed by rendered bounds (bottom 4 mm above the plinth top, any pivot); real models
    not tinted; BoxCollider from model bounds, min side `minGrabSize` 0.08 m (thin key/flag/ladder stay
    pinchable); label just above the object; title on the far-wall plaque (auto-size); plinth = `plinthMesh`.
  - Hall: `Assets/MemoryPalace/Editor/HallBuilder.cs` (menu Memory Palace > Build Hall; rebuilds `Hall` in
    SampleScene, keeps GUIDs, saves the scene). All generated, no downloads: 16-sided rotunda r 3.6 m, marble
    checker floor + compass star, gold route inlay (door -> inner ring r 1.11 -> clockwise past every station,
    arrowheads), panelled red walls, columns, 8 emissive sconces, starry dome + glowing oculus, ENTRANCE doorway
    at yaw 225 (just left of station 1) with a glowing vestibule, turned-stone plinths. Assets in
    `Assets/MemoryPalace/Hall/` (Meshes, Materials, Textures), label outline font material
    `Materials/LabelOutline.mat` (OUTLINE_ON is a shader_feature, so it must be a real asset).
  - Lighting: fully realtime + cheap: the one Directional Light (3600 K, x1.5, hard shadows, rot 58/18/0) is
    the only pixel light; Trilight ambient; emissive accents; one baked box-projected reflection probe.
    Unity 6 updates ambient/reflection ONLY on a bake: HallBuilder runs `Lightmapping.Bake()` (no GI
    contributors -> 0 lightmaps, writes `Assets/Scenes/SampleScene/LightingData.asset` + probe). Re-bake after
    any environment change. `Mobile_RPAsset` shadow distance 50 -> 10 m (sharper shadows in a 7 m hall).
  - Panels: EMULATOR DEFAULT VIEW IS ONLY ~+-36 deg VERTICAL (eye ~1.62 m) and the synthetic hand can't follow
    camera turns, so a low lectern can't work. Both panels sit side by side on a floating reading stand at eye
    level, 0.95 m ahead, 7 deg up, facing the eye (Recall left, Topic right as a 2-column grid), above all
    objects and labels; title plaque above them. Panel layouts are now parameterised (headerHeight, columns...).
  - Recall highlight: current plinth pulses gold, a gold light column (`Beacon`: open tube mesh + additive URP
    Unlit `Hall/Materials/Beacon.mat`) and a gold "N ?" label. Fixed: the green/red glow was wiped by
    `SetHighlight(false)` on Advance; verdict emission is now kept.
  - Proxy mode: `PalaceServiceConfig` asset `Assets/MemoryPalace/PalaceService.asset` (proxyUrl EMPTY by
    default, timeout 70 s, min 65) on the Topic Panel's `ClaudePalaceClient.config`. Order: proxy URL ->
    developer key file -> offline. POST `<url>/palace` `{"topic":...}` only, Content-Type JSON, no Origin;
    200 -> `PalaceData.FromJson` + `Check`; non-200 -> `error.code` (ErrorBody has `code`) mapped to the
    contract's short texts (`DescribeProxyError`, public) -> offline palace with that reason on the panel.
  - Verified: 0 compile/console errors. Editor Play mode: all 5 palaces, 35/35 objects 4 mm above their plinths
    (`Builds/palaces-editor-sheet.png`; water-cycle has 2 `none` keys -> tinted cube, by design). Proxy: empty URL
    -> "Offline palace (live rooms not set up)"; dead host / nothing listening / malformed URL -> clean offline
    fallback + reason; against the real proxy code run locally (`wrangler dev`, no key, nothing deployed):
    503 not_configured -> "Live rooms are offline", 2-char topic -> 400 invalid_topic -> "Try a different topic".
    Emulator, APK `Builds/MemoryPalace-20261217-200913.apk` (60.7 MB): hall start/left/right/door
    (`Builds/emu-hall-sheet.png`), synthetic-hand grab of the flag: lifted, held in view, glided back
    (`Builds/emu-grab-pair.png`), recall: Test me -> station 1 gold beacon -> pick "Militarism" -> "Right!",
    green plinth, cannon back, beacon on station 2 (`Builds/emu-recall-sheet.png`).
  - Synthetic-hand recipe for the new panels (default view, mode eye_hand): "Test me" / first recall choice at
    normalized (0.365, 0.456), depthMeters 0.935; flag on station 4 at (0.515, 0.71), depth 1.62.
  - Unverified / known: no real headset (no FPS check; MSAA is OFF in Mobile_RPAsset, worth 4x for VR, not
    changed); label outline is faint at a distance; hover colour can stick; the hand's ray can stay frozen
    after release (cosmetic); proxy never tested against a deployed Worker or with a real palace reply (user
    deploys per proxy/README.md, then sets the URL in PalaceService.asset).
- PHASE 3 VOICE (2026-12-17, uncommitted, on top of 31dca0d; user decides on commit):
  - Spike (`Builds/voice-probe-log.txt`, probe APK `Builds/VoiceProbe-20261217-202153.apk`; probe script deleted):
    PICO emulator image (swan_oversea, Android 16/API 36) has NO TTS engine (`TextToSpeech` onInit = -1, 0
    engines) and NO speech recognizer (`SpeechRecognizer.isRecognitionAvailable` and on-device = false, no
    RECOGNIZE_SPEECH activity, no RecognitionService/TTS packages). PICO Platform `SpeechService` ASR is
    "temporarily available only in Chinese mainland" (+ developer-platform app ID); PICO docs have no TTS.
    Mic WORKS: AVD launched with `-allow-host-audio`; RECORD_AUDIO is a PICO VR system prompt (user allowed it
    via an injected controller tap they approved); Unity `Microphone` records 16 kHz mono from the Mac mic.
    `Microphone.devices` is empty before the permission. Real headset: untested.
  - User decisions: voice through the existing proxy on Workers AI (no new account/key). TTS = Deepgram
    **Aura-1** (MeloTTS is cheaper but Cloudflare marks it deprecated since 2026-11-20), ~$0.0026 (~234 neurons)
    per narration; STT = Whisper large-v3-turbo, ~$0.00003 per spoken topic. 10,000 free neurons/day; Free
    plan refuses beyond that (never bills). Preset rooms ship pre-made clips (one-time ~8,200 neurons).
  - Proxy: `POST /speak {"text"}` -> audio/mpeg (voice `TTS_SPEAKER`, default athena), `POST /listen` (16-bit
    PCM WAV, 0.3-15 s, <= 512 KiB) -> `{"text"}`; own limiter buckets (`speak` 60/h/IP + 30/day, `listen`
    20/h/IP + 100/day; palace counts unchanged); `/health` adds `voice`. `src/speech.ts`, `test/speech.test.ts`,
    `"ai": {"binding": "AI"}` in wrangler.jsonc, vitest `remoteBindings: false` (AI is remote-only: needs
    login, costs neurons). 74 tests pass, typecheck clean. CONTRACT.md + README.md updated (step 8).
    `npm run narration [-- --dry-run|--force]` (`scripts/make-narration.mjs`, wrangler `getPlatformProxy` remote
    AI binding with the user's `wrangler login`, bypasses the proxy caps) writes
    `Assets/MemoryPalace/Resources/Narration/<key>.mp3` for the 35 preset ideas. NOT RUN (needs the user's
    Cloudflare login); the folder doesn't exist yet.
  - Unity: `VoiceService` (on Memory Palace; config = PalaceService.asset; Speak -> temp file ->
    UnityWebRequestMultimedia MPEG; Transcribe; `EncodeWav`), `Narrator` (on Memory Palace: hooks each station's
    XRGrabInteractable select; card "N. Title" + summary placed just above the held object as seen, at 0.55-0.8 m
    so it is always in front of the reading stand (0.95 m), constant apparent size; 2D AudioSource "in your
    ear"; audio from bundled clip `Resources/Narration/<key>` -> clip fetched earlier this room -> proxy /speak
    -> card only; stops on another grab, `RecallTest.Began` (new event), new room, mute; grabs during a test are
    ignored; mute persisted in PlayerPrefs), `MicCapture` (on Topic Panel: permission on first press, looping
    16 kHz capture, endpointing: sustained voice = 3 loud 100 ms windows in 0.5 s, stop after 1.1 s quiet or 8 s,
    ignores the opening click, waits through dead air and restarts the mic after 1.5 s of digital silence).
    `TopicPanel`: "Say a topic" = 6th grid cell (3 rows still, so the lectern fits; HallBuilder counts it),
    red "Listening... (stop)" while recording, "Voice on/off" toggle top-right of the header.
    `PalaceDirector.ChooseSpoken`: strips lead-ins ("teach me about..."), preset match by content words
    (WW1/war I -> world war one; >= 60% of a preset's words -> open that preset at once, so the WWI demo is
    instant and narrated offline), else live (proxy -> dev key), else/on failure the nearest preset with any
    overlap, else "Live rooms need a connection". Narration text = "<title>. <summary>"; key = first 16 hex of
    SHA-256(UTF-8 text), identical in C# and the script (checked: WWI #1 2ab5d4cb1f6b3453, #4 1355b2fe33dc0ee1).
  - Dev override (never shipped): a file with just a URL wins over `proxyUrl`: device
    `<persistentDataPath>/proxy_url.txt` (adb push), Editor `.secrets/proxy_url.txt`. HTTP to 127.0.0.1 works on
    the emulator with insecureHttpOption NotAllowed (tested via `adb reverse tcp:8787 tcp:8787`).
  - Verified (local stand-in server mimicking /speak (fixed MP3) + /listen (fixed transcript) + /palace 503):
    0 compile errors/warnings; Editor Play mode: narration fetch + MP3 decode + play (33 s test clip), card,
    stop on `RecallTest.Begin`, mute toggle (label Voice off/on, no audio while muted), bundled-clip path with no
    proxy, spoken flow x3 (preset match -> WWI; "Russian Revolution" -> /palace 503 -> closest French Revolution;
    "Quantum computing" -> message, room kept). Emulator, APK `Builds/MemoryPalace-20261217-205752.apk` (built
    from the final code): synthetic-hand grab of the flag -> /speak in 0.6 s -> "Narration playing ... from proxy";
    Test Server `audio_output_metrics_v1`: silent before (RMS 0), RMS ~0.002 / peak 0.02 during; card screenshot
    `Builds/emu-narration-held.png`; no proxy: card only (`Builds/emu-narration-noproxy.png`), mic button says
    spoken topics need a live connection. Mic: user spoke; 2.6 s WAV with speech reached /listen ->
    "photosynthesis" -> Photosynthesis room (`Builds/emu-mic-result.png`, listening state `emu-mic-listening.png`).
  - Emulator mic quirks: right after app start the mic can give a short loud burst then exact zeros for 7-13 s
    (seen 3 times, but one fresh start worked at once); a later recording session works. The auto-restart on
    dead air never triggered in testing: UNVERIFIED that it fixes the dead start. Speech was loud (5% clipped).
  - NOT verified: real Aura-1 / Whisper output (no deployed Worker); Whisper accuracy; real narration clips
    (script not run); MP3 bytes from Aura on Android (tested with a system MP3); real headset; the test voice
    audio level is low (probe RMS 0.002). Synthetic-hand coordinates move a little between launches (re-aim
    from a screenshot): "Say a topic" was (0.699, 0.525) once and (0.705, 0.556) after later relaunches, depth 0.95.
- Next: deploy the proxy (README steps 4-7), set its URL in `PalaceService.asset`, run `npm run narration` (step 8)
  and rebuild; then check real narration/transcripts; webcam hands / how judges drive a hands-only app in the
  emulator; MSAA decision; perks portal; optionally retry eye-hand once it's clear whether the emulator gives
  apps eye data (ask on PICO Discord).

<!-- pico-cli:plugin-context:pico-unity-agentic-tools:start -->
@./PICO-UNITY-AGENTIC-TOOLS.AGENTS.md
<!-- pico-cli:plugin-context:pico-unity-agentic-tools:end -->
