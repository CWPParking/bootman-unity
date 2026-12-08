# The Bootman — Unity + Firebase development status
Updated 2026-12-08. Status words are strict: **Tested** means an automated test or build actually ran and passed.
Unity verification on Chris's PC (Unity 6000.6.12f1, URP 17.6.0, Input System only), 2026-12-08: 0 compile errors; EditMode 20/20; PlayMode full-job smoke test 1/1 (54.7 s); rigged model imports as valid Humanoid, height 1.946 m.

## Environment found
- Cloud build workspace: Linux, no Unity Editor (Unity cannot be licensed here without Chris's sign-in). Node 22, Java 21, .NET 8 SDK (installed for rule tests), Firebase CLI 15.38.1.
- Chris's PC (Chris-Omen, `C:\Users\chris\Downloads\Bootman Game\Bootman Game`): toolchain inventory requested; results pending.
- Firebase: no project selected. Emulator project `demo-bootman` only. Nothing deployed; bootman.app and CWP/ParkAI untouched.
- `Bootman_Claude_Code_Master_Prompt.txt` is not in the package; `CLAUDE_CODE_PROMPT.md` (same master prompt per START_HERE.md) is the spec.

## Existing web game (baseline, unchanged)
`reference-web/` = release 83 JavaScript/Three.js game, its Cloudflare Worker and 558 tests. Used as the specification only.

## Implemented (Unity C#, `unity/BootmanSource/Assets/Bootman`)
- Domain rules (engine-free, ported from engine.js/installation.js/removal.js/traffic.js/dialogue.js): 15 inspection evidence profiles; front lot data (10 marked bays + fire-lane spot); inspect → install exactly two driver-side boots (8-boot stock) → 12s/20s removal call → upset-customer greeting (every 5th) / 60s late remark → one atomic 7.5 payment returning both boots, tip every 10th paid, Level 2 at 20 / Level 3 at 100; 15s idle arrivals that always bring a violation; next patrol round refill; shift clock; operation-id duplicate protection; save validation rejecting tampered/malformed state; dialogue catalogues generated verbatim from dialogue.js.
- Walking/driving routes round the U-shaped aisle with obstacle checks.
- Presentation: landing screen (title, tagline, continue/new game), front lot per the approved layout image (centred two-column block, accessible + reserved top row with hatched access aisle, U red fire lane with stencils, cafe/patio at top, two-way entrance, pay station and signs), placeholder cars by body type, yellow clamps with black rubber tips and keyed base, Bootman's hatchback with 8-clamp trunk rack, placeholder Bootman in canonical uniform (navy cap with emblem, navy polo with blue-green emblem, khaki cargo pants, brown boots, belt/pouch/yellow tool/keys/watch, two arms), drivers who walk out of the cafe, UI Toolkit HUD (stats, vehicle sheet with evidence, chips, toasts, shift end), install animation (walk to trunk, pick up two, carry, kneel front, fit, rear, fit) and removal animation (kneel/unlock front then rear, carry both back to trunk), car arrivals/departures, checksummed local save with backup copy, editor auto-setup of scene and UI settings.
- Chris's 2D art (2026-12-08) in `Resources/Art`: Bootman full-body cutout on the landing screen beside the title; clamp-on-alloy-wheel close-up on the vehicle sheet when a violation is confirmed; sedan-with-two-driver-side-clamps on the sheet while a car is booted. The turnaround sheet is a model/texture QA reference only (not shipped). Cafe awnings/sign/umbrellas recoloured brown/orange so the cafe doesn't copy a coffee chain's look. PlayMode asserts the art loads. Verified on the PC: EditMode 21/21, PlayMode 1/1, 0 warnings (batch screenshots show only the 3D view, not the UI).
- Shared contracts (`Runtime/Contracts`, engine-free): ISaveService, IEconomy, IGameClock, IPauseService (TimeScalePauseService), IMiniGame/IMiniGameHost/MiniGameResult, IBackendService. Worker threads build against these.
- Unity Firebase client (`Runtime/Backend`, engine-free): FirebaseRestBackend over Firebase REST (anonymous Auth sign-up + token refresh, callable Functions protocol), OfflineBackend. Unity side (`Runtime/Game/CloudServices.cs`): UnityWebRequest transport, refresh token in PlayerPrefs, optional `Resources/BootmanBackend.json` (absent = offline-only, the default), CloudBackedSaveStore (local save first, then CAS upload with stable operation ids, offline backoff, conflicts reported, never merged). The patrol uses it automatically when a backend is configured.
- Firebase (`firebase-starter/functions`): callable Functions for nickname, compare-and-swap private saves, loadGame, topLeaderboard, disclosed welcome promotion (spin 1 holiday set, spin 2 Fast Pass fee waived), once-only grant claims, leaderboard join/leave, rate-limited collection reports.

## Tested
- `unity/DomainTests`: `dotnet test` → 20/20 passed (economy, two-boot stock, legal/unknown never bootable, tips, call waits, upset/late dialogue gates, shift clock, duplicate op ids, arrivals, tampered saves, install/removal timelines, unobstructed walking/driving routes, layout).
- `unity/CompileCheck`: Bootman.Domain + Bootman.Game compile with 0 errors/0 warnings against UnityEngine 2021.3 reference assemblies. Unity 6 compile is NOT yet verified.
- `unity/BackendTests`: 5/5 passed, including 2 end-to-end tests of the C# client against the real Auth + Functions + Firestore emulators (anonymous sign-in, identity restored from the refresh token, private save/load, replayed operation, CAS conflict, welcome spins, grant claimed once, nickname, leaderboard opt-in/leave, demo progress not ranked, offline never throws). Unity's UnityWebRequest transport is compile-checked only.
- Unity on Chris's PC, main e85afcd (run 18, latest): Derby v2 (balls/strikes rules, pitch location, power lock, derby-v2 bests) + QaDerbyPauseTests. EditMode 83/83, PlayMode 6/6 (flow A, beer pong 2, derby, QA pause tests for beer pong and derby: patrol state unchanged after exit). Run 17 windowed: power lock dims correctly, bat on ball, results card clean. Open look gaps (with mini-games): pitcher shows no windup or ball in hand, no balls/strikes HUD, fireworks barely visible, stray second trail line, SOUND/EXIT cover the left fence sign.
- Unity on Chris's PC, main 2bc06a7 (run 15): EditMode 82/82, PlayMode batch 5/5, windowed Derby+BeerPong 3/3 with the UI Toolkit HUD captured (ScreenCapture in windowed runs). Derby bat now holds at contact for the whole flight; HOME RUN banner, results card and both HUDs render. Open look items handed to mini-games (8230d4b, run 16 pending): fence sign text clipped, stale banners behind result cards, beer pong hint over the neon and aim panel over the hand.
- Unity on Chris's PC, main 51f6d1f: EditMode 81/81 (incl. Derby 11, Arcade quests 6, core 34), PlayMode 5/5 — flow A with a clean black booted car, flow B pause test, BeerPongSmokeTests 2/2, DerbySmokeTests (bat 0.6–1.4 m). No LogError. Landing colours correct (0 magenta). Known visual: derby batting stance not a real stance yet; beer pong arc start slightly ahead of the hand; black-car side glass very dark.
- Unity on Chris's PC, main 9baada6 (core c6d06c7 + art/UI): EditMode 60/60, PlayMode 4/4 — flow A (FrontLotSmokeTests, 51 s), flow B (QaBeerPongPauseTests: patrol state byte-identical while in the tavern, replay during flight, exit, clock and removal call resume), BeerPongSmokeTests 2/2. Uniform blotches fixed. Open visual bugs: magenta taillights/identical cars on the landing view, stray dark triangles on roofs, inspection camera does not move, close-ups cut Bootman off, clamp arm on sidewall.
- Unity on Chris's PC, main d88ca98 (beer pong merged): EditMode 30/30; PlayMode BeerPongSmokeTests 2/2 (full round, records once, replay, abandon; ten shots and buzzer shot) and patrol flow A pass; QA flow-B pause test failed on its own timing (fixed, re-run pending). Known visual issues: Bootman's uniform texture shows grey blotches; throw pose and arc start not at the hand yet.
- Unity 6000.6.12f1 on Chris's PC, main 59eadcd + asmdef fix: Contracts/Backend assemblies compile with 0 warnings; EditMode 21/21, PlayMode 1/1 (flow A); with no BootmanBackend.json the game uses OfflineBackend + LocalSaveStore.
- `firebase-starter/functions`: `npm run test:emulators` → 19/19 passed (owner-only reads, all client writes denied, CAS saves/conflicts/replays, malformed saves, idempotent/concurrent spins, single grant claim, nickname rules, opt-in board, rate limit + demo exclusion, hosting 404 for missing wasm/data/js, wasm MIME). Functions emulator loads all 7 functions.

## Character model
- Chris's rigged Bootman (Blender first pass, 52 deform bones, 1.85 m) is in `Resources/Characters/Bootman_Rigged.fbx`, imported as Humanoid by `BootmanModelImport`. `RiggedBootman` drives gameplay poses (walk, kneel, reach, carry, pickup) procedurally on the humanoid bones; the primitive figure is only a fallback. Unity import is not yet verified (pending license). Authored walk/kneel/install clips are still needed.

## Tested outside Unity only (dotnet)
- Core rules: Alex (hire, coaching, own boots, commission, crash hand-off), shop, equipment tiers and real-time upgrades, energy boost, crash timelines (19th customer, fee 15), appeals, rival queue, community donations, daily tally, boredom clock, lot unlock order, Fast Pass grant once, lasting replay protection, save schema 2 upgrade. Rules without UI: shop, equipment, Alex, rival, community, boredom.

## Placeholder (not final)
- All 3D art is primitive geometry. Bootman's face/body are a stand-in for the final rigged model. See ASSET_REQUESTS.md.
- Crash scene presentation is narrated only. Generated clamp/car models and procedural tavern are first-pass art. Beer pong sounds are synthesized placeholders; throw is a procedural pose.
- No sound in the patrol yet. Crash events (every 20th customer) are not ported; those customers behave as ordinary customers for now.

## Blocked / not started
- Android/iOS builds: Android/iOS modules not installed on Chris's PC. Web build not yet attempted. Interactive tap/touch input not yet verified by a person (project uses Input System only).
- Firebase in a real project: needs Chris to create/select a dedicated Bootman dev Firebase project (Auth anonymous sign-in enabled, Functions deployed). Cloud-save choices (CloudSaveUi): restore a cloud save on a device with no local save, and keep-this-device / use-cloud on a conflict; compile-checked only, not yet exercised against a live backend in Unity.
- Not started: beer pong, derby, other mini games, other lots/town, shop/equipment, Alex, appeals, crashes, rival/cat/community/secret events, tickets, wardrobe, messages, payments/store adapters.

## Run
- Rules tests: `cd unity/DomainTests && dotnet test`
- Firebase: `cd firebase-starter/functions && npm install && npm run test:emulators`
- Unity: see `unity/BootmanSource/README.md`.
