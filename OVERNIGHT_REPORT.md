# Overnight Build Report — Infected (Unity 2022.3.50f1)

> **Later addendum — Visual & Atmosphere Polish Pass (2026-12-30, 17:31 build):** `Logs/scene-polish.log` → `Logs/validate-polish.log` (17 stations, 8 vents, 6 players, 0 reference errors) → `Logs/build-polish.log` (74.9 MB, 0 errors/warnings). Added `Assets/Resources/Shaders/AtmospherePostFx.shader` + `Assets/Scripts/Core/AtmospherePostFx.cs` on `PlayerCamera`; lowered `DayCycleManager` ambient/fog and room/corridor fixture intensities; warmed the flashlight and added a runtime soft radial cookie in `PlayerFlashlight`; widened `BotNavigator` separation and narrowed its doorway no-push band; added idle look-around + distance-faded nameplates in `BotController`; muted Day/Task panels in `DayCycleHud`. Live built-player run (`Screenshots/32-polish-start.png` … `41-polish-night.png`) logged 0 errors/stalls. See README "Visual & Atmosphere Polish Pass" for details.

Snapshot: 2026-12-30, overnight build 10:25 (`Logs/build-natural-bots-8.log`, 74.8 MB, `Assembly-CSharp.dll` 287,232 bytes 10:25:21). Scene rebuilt 10:21 (`Logs/scene-fuel-f3.log`), validated 10:21 (`Logs/validate-natural-bots-7.log`).

The prototype was already feature-complete for Phases 1–6 before this overnight pass. This pass audited the full project against the overnight plan, closed the two remaining gaps (F3 state overlay, Fuel Generator task), re-ran scene rebuild → validate → build → live launch, and wrote this report.

---

## 1. Scripts created / modified (whole build, by phase)

### Phase 1 — State separation & lock architecture (existing, audited this pass)
| File | Role |
|---|---|
| `Assets/Scripts/Core/PlayerState.cs` | Per-player identity, role, `InfectionRisk`, `HealthyEpoch`, `AddInfectionRisk`, `SetRole`, `ResetForNewRound`, F2 debug cycle |
| `Assets/Scripts/Core/PlayerRole.cs`, `GamePhase.cs`, `GameOutcome.cs`, `CarryItemType.cs` | Role / phase / outcome enums, carry item enum + display names |
| `Assets/Scripts/Core/PlayerInventory.cs`, `PlayerTaskProgress.cs`, `PlayerDataTaskProgress.cs`, `PlayerFruitProgress.cs` | Per-player inventory + task progress components |
| `Assets/Scripts/Core/PlayerControlLock.cs`, `ControlLockFlags.cs` | Centralized counted locks for Movement / Look / Interaction / CursorFree / ModalTask |
| `Assets/Scripts/Core/GameManager.cs` | Global round state: registration, outcome, round restart (resets players, `TaskStation`s, `ItemPickup`s, data/fruit plans) |
| `Assets/Scripts/Core/GameSettings.cs` | Sensitivity, invert Y, FOV, SFX volume |
| `Assets/Scripts/Networking/*` | `IGameAuthority` / `GameAuthority` / `LocalGameAuthority` seam (unused by gameplay; prepared for transport) |
| `Assets/Scripts/Interaction/IInteractable.cs` | `InteractionPrompt`, `IInteractable`, `IHoldInteractable`, `IContaminatable` |
| `Assets/Scripts/Player/PlayerInteractor.cs` | Raycast interaction, E press/hold, Q contamination, G drop, hold ring state, abort on lock/round reset |
| `Assets/Scripts/Player/PlayerFlashlight.cs`, `FirstPersonController.cs` | Movement, camera, flashlight |

### Phase 2 — Roles, illness & debug (F3 added this pass)
| File | Status | Notes |
|---|---|---|
| `Assets/Scripts/Core/PlayerState.cs` | existing | Healthy/Infected/CursedImposter/Exiled, risk 0–100, F2 cycles roles |
| `Assets/Scripts/UI/DebugStateOverlay.cs` | **NEW** | F3 toggles a read-only IMGUI panel: player, role, risk, tasks, carried item, day/phase, alive count, outcome, paused. Self-contained `OnGUI`, never touches `PlayerControlLock`, cursor or any UGUI panel |
| `Assets/Scripts/UI/ControlsHelpHud.cs` | modified | Added the `F3 — Debug: toggle state overlay` row (RowCount 17→18, card height 596→624) |
| `Assets/Editor/InfectedSceneBuilder.World.cs` | modified | Attaches `DebugStateOverlay` to `HUD_Root` |

### Phase 3 — 7-day cycle (existing, live-verified)
| File | Role |
|---|---|
| `Assets/Scripts/Core/DayCycleManager.cs` | `currentDay` 1–7, phases Morning/Day/Dusk/Night/Meeting, phase durations, lighting profiles, F1 phase skip, `RestartCycle` |
| `Assets/Scripts/UI/DayCycleHud.cs` | `DAY X / 7`, phase, timer, lighting shift, role/risk readout |
| `Assets/Scripts/UI/ZoneHud.cs`, `ObjectiveTrackerHud.cs`, `CrosshairHud.cs`, `ProgressRingGraphic.cs` | Location, task list, crosshair + Hold [E] ring, role/infection panel |
| `Assets/Scripts/UI/FeedbackToastHud.cs` | Toasts for infection risk, contamination, role changes |

### Phase 4 — Vents (existing, live-verified)
| File | Role |
|---|---|
| `Assets/Scripts/Vents/VentNode.cs`, `VentNetwork.cs` | 8-node ring across rooms + Science Lab ↔ Computer Room chord; derives ring order, bidirectional links |
| `Assets/Scripts/Vents/PlayerVentController.cs` | Cursed-only state machine Normal → Entering → Inside ↔ Traveling → Exiting; A/D or arrows walk the ring, E/Enter exit |

### Phase 5 — Contamination on tasks (existing + Fuel Generator added this pass)
| File | Status | Notes |
|---|---|---|
| `Assets/Scripts/Tasks/TaskStation.cs` | existing | Abstract base: `stationId`, `isContaminated`, `Contaminate`, `ClearContamination`, `ApplyContaminatedCompletionRisk` (once per Healthy streak), `AnyContaminated` static event |
| `Assets/Scripts/Tasks/CodeTask.cs`, `WireTask.cs`, `DataTaskStation.cs`, `FruitTree.cs`, `WaterFountain.cs` | existing | All implement `IContaminatable` through the base; Healthy completion while contaminated adds risk |
| `Assets/Scripts/Tasks/FuelGeneratorTask.cs` | **NEW** | `TaskStation, IHoldInteractable`. Prompt logic: `Generator is dry — find the Jerrycan` (not carrying), `Hold [E] Refuel generator` (carrying Jerrycan), `Generator is running` (completed). 2.5 s hold; `OnHoldCompleted` records the station credit per player, removes the Jerrycan, applies contaminated-completion risk. Q contamination, reset and bots' saboteur loop (through `TaskStation`) work automatically |
| `Assets/Scripts/Tasks/ItemPickup.cs` | existing | Jerrycan pickup in Cafeteria, restored on round reset |
| `Assets/Editor/InfectedSceneBuilder.World.cs` | modified | `BuildFuelGenerator`: `FuelGenerator_Maintenance` at `(22.2, 0, -6.2)`, yaw 0, 1.1×1.35×0.8 root collider, housing/tank/panel primitives, contamination orb, `stationId = fuel_generator_maintenance`, `refuelHoldDuration = 2.5`, `infectionRiskOnComplete = 25` |
| `Assets/Editor/InfectedSceneBuilder.cs` | modified | Validation requires at least one `FuelGeneratorTask` and its `contaminationVisual` reference |

### Phase 6 — Hold [E] ring + meeting/voting hooks (existing)
| File | Role |
|---|---|
| `Assets/Scripts/UI/ProgressRingGraphic.cs` | Radial fill used by the crosshair hold ring |
| `Assets/Scripts/UI/CrosshairHud.cs` | Draws prompt + hold ring for `IHoldInteractable` |
| `Assets/Scripts/UI/MeetingPanel.cs` | Meeting & vote UI (ballots, confirm, abstain, timer) |
| `Assets/Scripts/Voting/EmergencyButton.cs`, `VotingManager.cs` | Emergency button, ballot tally, exile, timer/expiry handling |

### Other existing systems (audited, unchanged this pass)
- **Data/Fruit/Code/Wire task flow:** `DataTaskManager`, `DataTaskUI` (root Image Raycast Target off; only `PanelContent` toggles), `CodeTaskPanel`, `WirePanel`, `WireEndpoint`, `FruitTaskManager`, `TaskStation` counts.
- **UI shell:** `RuntimeUi`, `PauseMenu`, `ControlsHelpHud`, `FeedbackToastHud`, `MeetingPanel`.
- **Audio:** `Sfx`, `SfxDirector`, `SfxId`, `SfxSynth` (procedural clips).
- **Bots:** `BotController.cs` (Dex visual via `dexDriver`, stick-rig fallback, role tint, name tag, vent hide/emerge), `BotNavigator.cs` (portal-graph paths, final-leg separation fix), `BotTaskAgent.cs` (static `StationClaims` per station, work timers, data/fruit chains), `BotSaboteur.cs` (station contamination, proximity hunt, vent travel), `BotMind.cs` (action gate, perception/suspicion, emergency calls, voting), `InfectedMapLayout.cs` (room ring, portals, use spots).
- **Character:** `Assets/Characters/Dex/*` (`Dex.fbx`, `Dex.prefab`, `Dex.controller`, `Materials/`), `Assets/Editor/DexAssetBuilder.cs`, `Assets/Scripts/Characters/DexCharacterDriver.cs`, `DexShowcase.cs`, `Assets/Scenes/DexShowcase.unity`.
- **Editor tooling:** `InfectedSceneBuilder.cs`, `InfectedSceneBuilder.World.cs`, `InfectedSceneBuilder.Dressing.cs`, `InfectedBuild.cs`.

### Docs modified
- `README.md` — Dex + station-claim pass, verification table, live-check bullets, known limits, fuel generator / F3.
- `INSPECTOR_SETUP.md` — Dex wiring, validator branch, fuel generator and F3 notes.
- `OVERNIGHT_REPORT.md` — this file.

---

## 2. Bugs / issues found and fixed during self-review

| Area | Issue | Fix |
|---|---|---|
| Bot station double-claim | Two bots could target the same station (observed `data_dl_lab_4`); final-leg separation push cancelled both approaches → nav stall, dropped task | Static `StationClaims` in `BotTaskAgent` (`IsClaimedByOther` skip in `IsCandidate`, claim in `SetTarget`, release in `Reset` / `FinishTarget` / `ClearTarget`, `CancelActive` from `BotMind` Cursed and `!CanCompleteTasks` branches) |
| Bot final approach | Separation push still nudged bots off the use spot at the last step | `BotNavigator.Tick` zeroes separation push when `finalLeg && dist < SeparationRadius` |
| Bot visuals | Stick-rig bots replaced by the authored Dex character | `BuildDexBotVisual` instantiates `Dex.prefab`, wires `dexDriver`, `ValidateRoster` accepts `dexDriver` or fallback rig |
| F3 state inspection | No F3 overlay existed | `DebugStateOverlay` added to `HUD_Root`, controls card row added, verified live |
| Fuel Generator | Jerrycan pickup existed but no generator to consume it | `FuelGeneratorTask` + `BuildFuelGenerator` in Maintenance, validator check, scene rebuilt (17 stations) |
| Overlay placement | First overlay draft overlapped the controls help card; first draft also referenced non-existent `GameManager.AliveCount` / `TasksRequired` | Moved to right side under the task panel; switched to `GameManager.Players` alive count and `PlayerTaskProgress.TasksCompleted/TasksRequired` (compile caught the API mismatch) |
| Crosshair / HUD / task locking | Audited: lock counting via `PlayerControlLock`, hold cancel on lock/round reset, abort on aim change — unchanged (existing behaviour verified by build + live run) | — |

---

## 3. Verification evidence

| Step | Command / Log | Result |
|---|---|---|
| Scene rebuild | `InfectedSceneBuilder.RebuildDemoScene` → `Logs/scene-fuel-f3.log` | exit 0; `Bots built: 5 (bot_1, bot_2, bot_3, bot_4, bot_5)`; `Dressing built: 353 decorative objects on layer 2, no colliders`; `Exiting batchmode successfully now!` |
| Validate | `InfectedSceneBuilder.ValidateDemoScene` → `Logs/validate-natural-bots-7.log` | exit 0; `Validation — task stations: 17, vents: 8, players: 6 (1 local + 5 bots), cameras: 1, reference errors: 0.` |
| Build | `InfectedBuild.BuildWindowsPlayer` → `Logs/build-natural-bots-8.log` | exit 0; `Build Finished, Result: Success.`; `Windows build succeeded ... (74.8 MB, 2.8 s)`; 0 `error CS` / `warning CS`; `Assembly-CSharp.dll` 287,232 bytes 10:25:21 |
| Live launch (final build) | `Builds/Windows/Infected.exe`, `Player.log` | 61+ lines, 0 `Exception` / `NullReference` / `Error`, 0 `BotNav` / `stuck`; bots completing wire/data tasks; `F3` overlay captured in `Screenshots/31-f3-debug-overlay.png` showing `Role: Healthy · Risk: 0 / 100 (0%) · Tasks: 0 / 5 · Carried: none · DAY 1 / 7 · Morning · Alive: 6/6 · Outcome: None · Paused: no` |
| Earlier live checks (same code paths, previous build) | `Player.log` session recorded in README | Dex bots visible with name tags; local Cursed `Q`-hold converted `bot_3` (`[PlayerState] bot_3 became Infected.` with no proximity line); meeting → `bot_2 exiled 4-of-5`; pause/resume `[PauseMenu] Paused.` / `Resumed (ToggleKey).`; 0 errors |

**Not live-exercised on the final build**
- Walking the full Jerrycan → Maintenance → 2.5 s hold loop (blind injected-input driving reached the Cafeteria but the pointer-lock/injection path did not reliably land on the pickup spot). The generator script compiles, is in the rebuilt scene, passes validation (station count 17, reference errors 0), and shares the same `TaskStation` / per-player completion / contamination base path as the live-verified stations. The `FuelGeneratorTask` prompt logic, hold completion, Jerrycan removal and risk hook were code-reviewed, not driven end-to-end in the running build.
- Fresh Dex showcase scene run (`DexShowcase.unity`) — the prefab itself is live-verified through the bots.

---

## 4. Unity Inspector setup checklist

> The generated scene (`Assets/Scenes/SchoolPrototype.unity`) is built by **Infected → Rebuild Demo Scene** and requires no manual wiring. Use this list only for a hand-built scene. Full detail in `INSPECTOR_SETUP.md`.

### Project settings
- Unity 2022.3.50f1, Built-in Render Pipeline, legacy Input Manager.
- Layers: `2 = Ignore Raycast` used for player and bots (excluded from interaction raycasts). `PlayerInteractor` casts on `Default` layers.

### Hierarchy
```
Managers
  GameManager (dealOneBotImposter = true, tasksRequired = 5, enableDebugRestart = true)
  DayCycleManager (phaseDurations[5], lightingProfiles[5], enableDebugSkip = true)
  DataTaskManager (downloadCandidates[], uploadStation, requiredDownloads = 3)
  FruitTaskManager (treeCount = 4, fruitsPerTree = 4)
  VentNetwork (auto-collects VentNodes)
  VotingManager, SfxDirector
Player (Layer 2 recursive)
  CharacterController (h 1.8, r 0.3, center 0,0.9,0, step 0.3, slope 45, skin 0.03)
  FirstPersonController, PlayerInteractor, PlayerControlLock, PlayerInventory,
  PlayerTaskProgress, PlayerDataTaskProgress, PlayerFruitProgress, PlayerState
    (isLocalPlayer = true, playerId = 0, startingRole = Healthy, infectionThreshold = 100,
     debugCycleRoleKey = F2, enableDebugRoleHotkey = true)
  PlayerVentController, PlayerFlashlight (on CameraPivot/PlayerCamera/Flashlight)
  ProximityInfection (mode HoldToInfect, key Q, range 2.5, hold 1.5, risk 35, cooldown 5, immunity 8)
  CameraPivot (eye 1.62) → PlayerCamera (Camera, AudioListener, MainCamera tag) → Flashlight
Bots (Layer 2, no colliders)
  bot_1 … bot_5
    PlayerState (isLocalPlayer = false, playerId 1–5, displayName = bot_N, startingRole = Healthy)
    PlayerInventory, PlayerTaskProgress, PlayerDataTaskProgress, PlayerFruitProgress
    BotController (visualRoot, dexDriver ← Dex prefab instance, bodyRenderers for fallback, waypoints ≥ 4)
    BotNavigator, BotMind   (runtime only, added by BotController.Awake)
    Visual/   → instance of Assets/Characters/Dex/Dex.prefab (Animator + DexCharacterDriver:
                MoveSpeed float, Working bool; states Idle/Walk/Run/Work)
    NameLabel (runtime TextMesh)
TaskStations (Default layer, root BoxCollider each)
  CodeTask_ClassroomA (-2, 0, 7) yaw 180 · CodeTask_Maintenance (19, 0, -10.5) yaw 0
  WireTask_ClassroomA (1, 0, 8.5) yaw 180 · WireTask_ComputerA (-5, 0, -10.5) · WireTask_ComputerB (0.5, 0, -10.5)
  DataTask_Download_1..5 (5.2/6.9/8.6/10.3/12.0, 0, 11.5) yaw 180 (3 active per round)
  DataTask_Upload_ComputerRoom (-2, 0, -10.5) yaw 0
  FruitTree_1..4 (15.5/18/20.5/23, 0, 10.5) treeIndex 1–4
  WaterFountain_Corridor (-6.5, 0, 1.58) yaw 180
  FuelGenerator_Maintenance (22.2, 0, -6.2) yaw 0, stationId "fuel_generator_maintenance",
    refuelHoldDuration 2.5, infectionRiskOnComplete 25, contaminationVisual wired
  ItemPickup_Jerrycan (-13.5, 0.25, -8) itemType Jerrycan
  Every station: unique non-empty stationId, contaminationVisual object, infectionRiskOnComplete
Vents (8, y 1.25): MainHall(-10,+2.2) → ClassroomA(2.5,+2.2) → ScienceLab(12.5,+2.2) →
  Greenhouse(23.5,+2.2) → Maintenance(22.5,-2.2) → Dormitory(12.4,-2.2) →
  ComputerRoom(2.5,-2.2) → Cafeteria(-10,-2.2) → MainHall, plus ScienceLab ↔ ComputerRoom chord.
  Each: BoxCollider 1.05×1.0×0.25 at z=±2.2, VentNode (ventId, exitPoint, connections), VentAnchor/ExitPoint.
EmergencyButton at (-15.6, 0, 2.11)
Lights: SunLight, MoonLight directional, 8 room point lights, 4 corridor bay point lights, 16 fixture housings
HUD_Root: DayCycleHud, ZoneHud, ObjectiveTrackerHud, CrosshairHud, DataTaskUI, CodeTaskPanel,
  WirePanel, MeetingPanel, PauseMenu, ControlsHelpHud, FeedbackToastHud, DebugStateOverlay
EventSystem (EventSystem + StandaloneInputModule)
```

### Serialized references that must be wired (validator checks these)
- `PlayerInteractor` ↔ `CrosshairHud` / `DataTaskUI` / `CodeTaskPanel` / `WirePanel` (builder wires; validator counts 20 singletons and references).
- `CodeTask.panel`, `WireTask.panel`, `FruitTree.fruitVisuals ≥ 1`, every `TaskStation.contaminationVisual` on WaterFountain and FuelGeneratorTask, every `TaskStation.stationId` unique and non-empty.
- `BotController.visualRoot` non-null; either `dexDriver` non-null **or** `bodyRenderers ≥ 1` + four limb pivots; `waypoints.Length ≥ 4`.
- `Roster`: exactly 1 local `PlayerState` + exactly 5 non-local `bot_1..bot_5` with unique positive `playerId` and matching `displayName`.

### Controls quick reference
- `WASD` move · `Shift` sprint · `Space` jump · mouse look · `F` flashlight
- `E` press/hold interact (ring fills on crosshair for holds) · `Q` contaminate (Cursed) · `G` drop Jerrycan
- Vents (Cursed only): `E` enter/exit · `A/D` or arrows move · `Esc` orderly exit
- `H` toggle controls card · `F1` skip phase · `F2` cycle role (Healthy → Infected → CursedImposter → Exiled) · `F3` debug state overlay · `F5` round reset · `P`/`Esc` pause

### Build & run
```
Unity.exe -batchmode -quit -projectPath D:\ProjectsKrKr\Games_Lab\Infected ^
  -executeMethod Infected.EditorTools.InfectedSceneBuilder.RebuildDemoScene -logFile Logs\scene-fuel-f3.log
Unity.exe -batchmode -quit -projectPath D:\ProjectsKrKr\Games_Lab\Infected ^
  -executeMethod Infected.EditorTools.InfectedSceneBuilder.ValidateDemoScene -logFile Logs\validate-natural-bots-7.log
Unity.exe -batchmode -quit -projectPath D:\ProjectsKrKr\Games_Lab\Infected ^
  -executeMethod Infected.EditorTools.InfectedBuild.BuildWindowsPlayer -logFile Logs\build-natural-bots-8.log
```
Play: run `Builds\Windows\Infected.exe`.

---

## 5. Known limits (unchanged production gaps)
- Single local client only — no transport/replication; `Assets/Scripts/Networking` is a seam, not live netcode. True multiplayer needs Netcode/Mirror/Photon transport + server-authoritative roles/risk/tasks (per-player state is already split from global state to allow it).
- Dormitory sleep/wake transition is not a separate gameplay state (night → morning is driven by the day cycle).
- Art/audio are procedural/generated except the Dex character assets; vent travel is a camera lerp with no interior model.
- Debug hotkeys (`F1`, `F2`, `F3`, `F5`) are active in the local build by design; disable for a network build.
- Local Cursed `Q`-hold infection on a moving bot takes ~3 full 1.5 s holds (35 risk each, threshold 100) while it stays in the 2.5 m cone.
- Fuel Generator live playthrough not captured on the final build (see §3).
