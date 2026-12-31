# Infected — Mechanics and Core Loop Blueprint

> Source: product blueprint supplied 2026-12-30. Preserved verbatim in intent; a status appendix at the end maps it against the current prototype. Existing approved decisions in `README.md`, `OVERNIGHT_REPORT.md` and `INSPECTOR_SETUP.md` remain in force.

## Game descriptor

Infected is a cooperative horror, survival and social deduction game set inside a dark, interconnected abandoned school at night, with eerie hallways, dormitories, a computer lab, infirmary, fruit courtyard, and a hidden ventilation network crawling behind the walls. The player lives the fantasy of a trapped student or survivor trying to finish daily tasks with their team while feeling constant paranoia, tension, and distrust — never knowing which teammate is secretly infected — while trying to complete all realistic 3D survival tasks around the school (fixing wires, inserting USB drives, harvesting fruit, refueling generators) or figure out who carries the illness and vote them out before Day 7 ends. The central pressure is a strict 7-day survival countdown, limited visibility with flashlights in dark corridors, and one hidden Cursed/Infected imposter who secretly contaminates tasks, water fountains, and vents to spread the illness to the rest of the team. The defining twist is that instead of killing players instantly, the imposter spreads a creeping infection through everyday tasks and crawls through hidden vents — turning any healthy teammate you trust into a potential threat over the 7-day sleep/wake cycle.

## Core fantasy

Make the player feel like a trapped student or survivor trying to finish daily tasks with their team while feeling constant paranoia, tension, and distrust — never knowing which teammate is secretly infected. Their choices can overcome a strict 7-day survival countdown, limited visibility with flashlights in dark corridors, and one hidden Cursed/Infected imposter who secretly contaminates tasks, water fountains, and vents to spread the illness to the rest of the team.

## Core verbs

Inserting USB Drives → Rewiring Breaker Boxes → Harvesting Fruit At Night → Refueling Generators

## Design pillars

- **Live the fantasy:** Every major system should reinforce the feeling of a trapped student or survivor trying to finish daily tasks with their team while feeling constant paranoia, tension, and distrust — never knowing which teammate is secretly infected.
- **Make pressure create decisions:** Use a strict 7-day survival countdown, limited visibility with flashlights in dark corridors, and one hidden Cursed/Infected imposter who secretly contaminates tasks, water fountains, and vents to spread the illness to the rest of the team to force prioritization and adaptation rather than passive waiting.
- **Protect the defining twist:** Make the creeping infection through everyday tasks and hidden vents — turning any healthy teammate you trust into a potential threat over the 7-day sleep/wake cycle — affect timing, position, resources, information, or risk throughout play.

## Mechanics

- **Primary interaction system:** Connect the four core verbs to visible progress toward the primary goal, with clear state changes after every action.
- **Signature mechanic:** Turn the creeping infection through everyday tasks and hidden vents into a rule the player feels every few moments and must make decisions around.
- **Pressure and escalation:** Represent the 7-day survival countdown, limited visibility, and hidden imposter with readable states, thresholds, or behavior changes that intensify as the loop repeats.
- **Trade-off system:** Make at least two valid actions compete for time, safety, position, information, or another constrained resource.
- **Progression and rewards:** Players gather better clues from diagnostic scans, unlock access to locked supply chests and rooms, and learn each teammate's movement patterns and habits across the 7 days. Rewards should deepen the core decisions instead of bypassing the central pressure.
- **Feedback and readability:** Use immediate visual and audio feedback to show intent, cost, success, failure, danger, and the next available decision.

## Moment-to-moment core loop

1. **Read the situation:** Assess the opportunity, the path toward completing all realistic 3D survival tasks around the school, and the danger created by the 7-day countdown, limited visibility, and the hidden imposter.
2. **Inserting USB Drives:** Use the first core action to create position, information, resources, or momentum.
3. **Rewiring Breaker Boxes:** Commit to an action that advances the objective and exposes the player to a meaningful cost or response.
4. **Make the defining trade-off:** Respond to the creeping infection by choosing what to prioritize, risk, delay, spend, or abandon.
5. **Harvesting Fruit At Night:** Adapt to the result, protect the plan, or recover from the consequence of the previous decision.
6. **Refueling Generators:** Convert preparation and execution into measurable progress toward completing the task goal or exiling the illness before Day 7 ends.
7. **Reward, escalate, repeat:** Players gather better clues, unlock supply chests and rooms, and learn each teammate's patterns across the 7 days; then the pressure transforms so the next cycle asks a harder version of the same question.

## Session loop

1. Prepare a goal, plan, loadout, or starting state for a 15–30 minute session.
2. Enter a challenge that quickly establishes the 7-day countdown, limited visibility, and the hidden imposter threat.
3. Repeat the Inserting USB Drives → Rewiring Breaker Boxes → Harvesting Fruit At Night → Refueling Generators loop while the signature mechanic changes the available choices.
4. Reach a climax where the player must commit what they learned, gathered, positioned, or built during the session.
5. Resolve progress toward completing the tasks or exiling the illness before Day 7 ends, grant the progression rewards (clues, supply chests, room access, pattern knowledge), and create a reason to begin the next session with a different plan.

## Core playtest question

> Is it fun to insert USB drives and rewire breaker boxes while under a strict 7-day survival countdown, limited visibility with flashlights, and one hidden Cursed/Infected imposter contaminating tasks, water fountains, and vents — especially when the imposter spreads a creeping infection that turns trusted teammates into potential threats over the 7-day sleep/wake cycle?

## Scope rules

- Add a mechanic only when it strengthens a core verb or makes the signature trade-off more interesting.
- Do not let progression remove the pressure that gives the game its identity.
- Validate the smallest playable version of the loop before expanding content, metaprogression, or visual scope.

## Documentation update

This file is the saved blueprint (`docs/game-design/mechanics-and-core-loop.md`). Approved decisions already documented in `README.md`, `OVERNIGHT_REPORT.md`, and `INSPECTOR_SETUP.md` — 7-day cycle, 5-task goal, centralized control locks, per-player vs global state split, `Q` contamination, hold-`E` ring, Cursed-only player vents, 5 named bots `bot_1`…`bot_5`, `F1`/`F2`/`F3`/`F5` debug keys, `DataPanel` raycast rule — remain unchanged and take precedence where this blueprint is aspirational. The two-map lobby → school round flow (below) sits in front of the round and does not alter any of those rules.

---

## Appendix — prototype mapping (snapshot 2026-12-30, two-map lobby → school flow)

Approved decisions that remain in force: 7-day cycle, `tasksRequired = 5` for the local player, infection math, bots `bot_1`…`bot_5`, `F1`/`F2`/`F3`/`F5`, `DataPanel` raycast rule and `PlayerControlLock` untouched by the lobby/school flow pass.

### Already live

| Blueprint element | Current implementation |
|---|---|
| Two-scene lobby → school session start | `WaitingLobby.unity` (build index 0, startup) → `SchoolPrototype.unity` (build index 1). Lobby: local player spawns at `(0, 0.05, 2.2)` yaw 0 facing the deployment console at `(0, 0, 8.05)` yaw 180; five `LobbyActor`s (`bot_1`…`bot_5`) join one by one (builder `firstJoinDelay = 0.8` s, `joinInterval = 0.65` s) to a 6/6 roster; `E` on the console or `Enter`/`Numpad Enter` starts a 3 s countdown, `Esc` cancels; `R` toggles `LobbySession.PreferLocalInfected`. No `PauseMenu` in the lobby. Countdown zero → `LobbySession.DeployToSchool()` loads the school |
| Opening flow: deploy → first task → reveal | `RoundFlowDirector` stages `Deploying` (2.4 s, `ModalTask` lock, day cycle held, everyone teleported to their room spawn) → `FirstTasks` (each of the 6 players gets one `FirstTaskStation` in their room: local holds `E` 1.8 s, bots walk and work theirs) → `Revealed` (all 6 done: `GameManager.DealImposterNow()`, day cycle resumes, abilities unlock). Rooms: Main Hall (local), Classroom A (`bot_1`), Science Lab (`bot_2`), Greenhouse (`bot_3`), Maintenance (`bot_4`), Computer Room (`bot_5`). While pending: clock held, F1/F2/`Q` contamination/vents/proximity infection/emergency meetings gated, the local player's interaction raycast ignores regular `TaskStation`s until their own first task is done (`PlayerInteractor.GateByOpening`; all unlock at `Revealed`), bots skip regular task/sabotage logic. Opening HUD is live: `RoundFlowHud` on the school `HUD_Root` (deploy card, top-center first-task tracker with `YOU`/`B1`..`B5` dots and local task line, reveal card). `PreferLocalInfected` gives the local player `CursedImposter` at the reveal; otherwise one bot gets it. `F5` replays the opening. Full table and gates in `README.md` |
| Returning to the lobby | School `PauseMenu` button `LEAVE TO WAITING LOBBY` saves `GameSettings` and calls `LobbySession.ReturnToLobby()` (force-resume, timeScale 1, audio unpaused, loads `WaitingLobby` single) |
| 7-day survival countdown | `DayCycleManager` — 7 days × 5 phases (Morning 30 s, Day 90 s, Dusk 30 s, Night 60 s, Meeting 20 s) ≈ 27 min full session; F1 skips a phase (blocked while the opening flow is pending and `!RoundFlowDirector.AbilitiesUnlocked`) |
| USB drive task | `DataTaskManager` / `DataTaskStation` — download 3 terminals → USB drive → upload station |
| Rewiring breaker boxes | `WireTask` + `WirePanel`; code keypad variants via `CodeTask` |
| Harvesting fruit | `FruitTree` / `FruitTaskManager` — ordered 4-tree harvest in Greenhouse |
| Refueling generator | `FuelGeneratorTask` — Jerrycan from Cafeteria → Maintenance generator, hold E |
| Creeping infection | `TaskStation` contamination (`Q` for Cursed), `WaterFountain`, `ProximityInfection`, per-player `InfectionRisk` 0–100 → Infected at threshold |
| Hidden vent network | `VentNetwork` / `VentNode` / `PlayerVentController` (Cursed-only for the player; bots path through vents via `BotSaboteur`) |
| Meeting / vote to exile | `EmergencyButton`, `VotingManager`, `MeetingPanel`; 6 voters (player + 5 bots) |
| Flashlight in dark corridors | `PlayerFlashlight` + `AtmospherePostFx` + lowered `DayCycleManager` profiles (visual polish pass) |
| Teammates behaving naturally | `BotController`, `BotNavigator`, `BotMind`, `BotTaskAgent`, `BotSaboteur` for `bot_1`…`bot_5` |
| Diagnostic scans yielding clues | `DiagnosticScanStation` — Science Lab terminal at `(12.95, 0, 4.3)` yaw 270; hold `E` 2.5 s once per player per day: reports contaminated `TaskStation` count (up to 2 ids named) and nearest living bot's risk band `STEADY` / `ELEVATED` / `FEVERISH` (Healthy always `STEADY`, Cursed bot reads `STEADY` too — never a direct role reveal; the band tracks `InfectionNormalized` risk). No task credit. Code + scene/validator/build verified (`Logs/validate-ab.log`, `Logs/build-ab.log`); not walked up to in the live smoke test |
| Locked supply chests | `SupplyChest` — `SupplyChest_Maintenance` `(15.6, 0, -4.6)` unlocks Day 2, `SupplyChest_Dormitory` `(12.85, 0, -12)` yaw 270 unlocks Day 3; Healthy-only with infection risk > 0, `E` to open, one use per chest per round, removes 25 infection risk (clamped at 0), toggles `OpenedVisual`; refuses at 0 risk so the dose never goes to waste. No task credit; no key economy yet. Code + scene/validator/build verified; not live-tested |
| Dorm rest / sleep action | `DormRestInteractable` — cot at `(9.8, 0, -6.8)` yaw 90; Night-only hold `E` 2.0 s for the alive local crew-side player (`IsLocalPlayer` + `CanCompleteTasks`; Cursed/Exiled/bots cannot trigger it) calls `DayCycleManager.AdvancePhase()` (Night → Meeting), skipping remaining night task time as the trade-off. No new `Sleep` phase; the existing 5-phase cycle stays. Code + scene/validator/build verified; not live-tested |
| Readable map / room identity | Procedural textures (tiled floor/ceiling, two-tone wainscot walls, wood, brushed metal), 8 zone-accent colours, coloured door-wash / corridor fill / emergency lights, open wood door leaves, corridor pipes, lockers, notice boards, plants, and **16 room-name plaques** (corridor + room face on all 8 doorways: Main Hall, Classroom A, Science Lab, Greenhouse, Cafeteria, Computer Room, Dormitory, Maintenance) rendered with a depth-tested world-text shader; bot nameplates share the same depth-tested material. Verified by scene logs/validator/build and a live spawn-view screenshot; corridor-side signs not walked through live |
| Tuned movement feel | `FirstPersonController` Celeste-style motor: `Vector3.MoveTowards` planar velocity, `groundAcceleration` 60 / `groundDeceleration` 75 / `airAcceleration` 30 / `airDeceleration` 12 / `maxFallSpeed` 25, `coyoteTime` 0.10 s, `jumpBufferTime` 0.12 s, `jumpCutMultiplier` 0.45; walk 4.2, sprint 6.0, gravity −19.6, jumpHeight 0.85 unchanged; `SetBlocked`, `SyncLookFromTransform`, `GameSettings` hook preserved. Live-checked in the A+B smoke run (walk/jump/sprint/corridor) |
| Low-poly character & prop art | Editor-imported packs used by the scene builders: Quaternius Modular Men/Women (`Assets/Characters/Students/`, 8 FBX; base cast on `bot_1`…`bot_5` and `LobbyActor_1`…`LobbyActor_5`, alternate reserve cast `Student_Suit`/`Student_WomanWorker`/`Student_WomanSuit` baked under the same `CastRoot` and selected per lobby session by `StudentCastSelector`, normalized to 1.85 m, `StudentCharacterVisual` procedural idle/walk, Dex/stick fallback) and Grab3D props (`Assets/Models/Props/Grab3D/`, 9 FBX + builder-authored `low-poly-tree.prefab` placed in the Greenhouse at `(21.9, 0, 10.6)`, no collider; cafeteria tables, serving counter, vending machine, lockers, chalkboard, bookshelves, desks/chairs/monitors placed in lobby + Greenhouse/Cafeteria/Computer Room with fitted colliders on furniture). Both saved scenes were rebuilt after the asset pass and reference the FBX GUIDs; rebuild again after builder art changes |

### Two-map flow notes (code-checked; docs pass edited markdown only)

- **Rebuild / validate / build:** `Infected.EditorTools.InfectedSceneBuilder.RebuildLobbyScene` / `RebuildDemoScene` / `ValidateLobbyScene` / `ValidateDemoScene`; `Infected.EditorTools.InfectedBuild.BuildWindowsPlayer` (explicit build list `[WaitingLobby, SchoolPrototype]`). `ProjectSettings/EditorBuildSettings.asset` lists lobby 0, school 1.
- **Wiring notes (source-checked):** `RoundFlowHud` is wired — `BuildHud()` adds it to the school `HUD_Root` and `SchoolPrototype.unity` was rebuilt with it at 19:14, so the deploy card, top-center first-task tracker and reveal card are live. Regular task gating is wired too: `PlayerInteractor.GateByOpening` drops `TaskStation` raycast targets while `RoundFlowDirector.CanUseRegularTasks(playerState)` is false (until the local player's own first task is done; all unlock at `Revealed`), while `FirstTaskStation` is unaffected. Minor: `LobbySession.LaunchedFromLobby` is written but not read; `PreferLocalInfected` survives `ReturnToLobby()` within a Play session; `R` still toggles during the lobby countdown.
- **Unchanged round rules:** 7-day cycle, local `tasksRequired = 5`, infection math (25/task, 30 Water Fountain, 100 threshold), bots `bot_1`…`bot_5`, `F1`/`F2`/`F3`/`F5`, `DataPanel` raycast-target rule, `PlayerControlLock`.

### Blueprint elements not yet in the prototype

| Blueprint element | Gap |
|---|---|
| Unlockable rooms / key economy | Supply chests unlock by day threshold only; no key items, doors, or room unlock state exist |
| Infirmary room | Map has 8 rooms (Main Hall, Classroom A, Science Lab, Greenhouse, Maintenance, Dormitory, Computer Room, Cafeteria); no dedicated infirmary |
| Fruit courtyard | Greenhouse serves as the fruit area (4 trees) |
| Session start loadout/goal selection | The waiting lobby now chooses one role preference (`R`: one bot infected vs local player infected); no loadout, goal or difficulty selection exists, and settings only (mouse, FOV, invert Y, SFX) persist |

### Part 2 pass (2026-12-30)

- **Non-credit flavour interactions:** `SnackVendor` on the lobby and Cafeteria vending machines (hold `E` 1.1 s, 12 s cooldown, toast + pickup sound) and `WaterCooler` on new procedural coolers at the lobby east wall `(12.32, 0, 0.6)` and Cafeteria east wall `(-7.95, 0, -2.7)` (hold `E` 1.0 s, 8 s cooldown, `Cold water from the cooler` toast). Both implement `IHoldInteractable`, are never `TaskStation`s, never record credit, never charge infection risk, and are not gated by the opening flow. The 5-credit math and 17-station count are unchanged.
- **Reserve student cast:** `Student_Suit`, `Student_WomanWorker` and `Student_WomanSuit` are used on the alternate cast set; `LobbySession.CastRotation` advances on `ReturnToLobby()` and the school scene reads the same value. No character FBX was removed.
- **Greenhouse tree prop:** builder-authored low-poly tree prefab in `Assets/Models/Props/Grab3D/`, decorative only, placed clear of the fruit-tree colliders.
- **Verified:** both scenes rebuilt, both validators exit 0 with reference errors 0, Windows player rebuilt (83.5 MB, 0 compile errors). Live: lobby→school opening, first task + reveal, `F2` Cursed, bot-called meeting/vote/exile/day advance, Main Hall vent enter/travel/exit, `F5` opening reset. Not live-captured: local `Q` station contamination on this build, snack/water cooler prompts — scene/validator/code-verified.
