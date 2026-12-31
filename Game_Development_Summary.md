You are a senior Unity C# developer and game systems architect. We are building a 3D first-person social deduction / light-horror game prototype in Unity (inspired by Among Us and Lethal Company, for 6–10 players).

### Game Concept & Core Loop
- **Setting:** An interconnected school map where all rooms are linked together, plus a hidden **vent network** that only the **Cursed/Infected Imposter** can crawl through to travel between rooms secretly.
- **Roles:** 
  - **Survivors (Crew):** Complete 3D physical tasks around the school to win, or identify and vote out the Infected player.
  - **Cursed / Infected (Imposter):** Secretly infect other players (via contaminated tasks, water fountains, vents, or proximity) to win.
- **7-Day Cycle:** The game runs on a 7-day cycle (Day 1/7 to Day 7/7) with a Day/Night transition where players sleep/wake up in dormitories.
- **Style:** 3D semi-realistic dark horror with atmospheric lighting and flashlights. All tasks should feel physical/tactile in 3D (e.g., holding E, dragging wires, plucking apples, inserting a USB stick) rather than flat 2D popups.

### Existing Prototype Architecture (Unity)
We already have a local playable prototype with:
- First-person player movement, camera, flashlight, and `E` key raycast interaction with a crosshair.
- `GameManager` tracking task completion (`1/5`, progress bar).
- **Code Task:** Keypad code entry.
- **Wire Task:** Two routers sharing `WirePanel`, drag-and-drop color wire matching, resets/shuffles per station.
- **Fruit Task:** 4 trees (`Tree Index 1-4`) visited in random order; player picks 4 fruits (apples/strawberries) per tree.
- **Data Task (Download/Upload):** Uses `DataTaskManager`, `DataTaskStation`, `DataTaskUI`, `PlayerDataTaskProgress`. 3 random Download stations, 1 fixed Upload station. Cancels if player walks away. Note: `DataPanel` has Raycast Target disabled on its root Image, only `PanelContent` toggles visibility.

### Your Tasks (Start with a clean, modular prototype)
Please inspect the project structure and help me build/refactor the following systems so they are **ready for Multiplayer (Netcode/Mirror/Photon later)** by strictly separating *per-player state* from *global game state*:

1. **Core Player & State Separation**
   - Create/refactor a clean `PlayerState` / `PlayerRole` component (Healthy, Infected, CursedImposter, Exiled).
   - Ensure task progress and inventory (e.g., holding a USB drive or jerrycan) are stored per-player, not in global singletons.

2. **7-Day Cycle Manager (`DayCycleManager`)**
   - Tracks `CurrentDay` (1 to 7) and phase (`Morning`, `Day`, `Dusk`, `Night`, `Meeting`).
   - Drives a simple HUD (`DAY X / 7`, phase timer, task counter) and directional light / ambient fog color shifts.
   - Includes a debug hotkey (e.g., `F1` or `N`) to skip phases for testing.

3. **Vent System for the Infected (`VentNode` & `PlayerVentController`)**
   - Connect `VentNode` objects into a graph across the interconnected school rooms.
   - Allow ONLY the `CursedImposter` role to press `E` to enter a vent, smoothly switch/move between connected vents, and exit at the destination with a short animation/sound hook.

4. **Infection / Sabotage Hook on Existing Tasks**
   - Add an `IsContaminated` boolean and `Contaminate()` method to `DataTaskStation`, `WireTask`, and `FruitTree`.
   - When the Imposter interacts with a task/station using a secondary key (e.g., `Q`), they contaminate it instead of completing it. When a Survivor completes a contaminated task, their infection risk increases.

5. **Tactile 3D Interaction Upgrade**
   - Add support for a **Hold [E]** interaction progress ring directly on the crosshair HUD (useful for the USB Data Download/Upload and future Fuel Generator task).
   - Cleanly lock/unlock player movement and cursor during active tasks without breaking other UI panels.

### Roadmap — Phase Status

| Phase | Progress | Scope | Status |
|---|---|---|---|
| **Phase 1** | 0% – 25% | **Local Playable Prototype** — FPS controller, 4 tasks, HUD, local bots, 0-error Windows build | **Completed** |
| Phase 2 | 25% – 50% | Core systems — 7-day cycle, role split, vents, contamination/infection, hold-E tactile interaction, lock architecture | Completed (see `docs/game-design/mechanics-and-core-loop.md`) |
| Phase 3 | 40% – 55% / 50% – 75% | **Tactile 3D Tasks & Characters** — stylized cast, rigs, physical USB/wire/apple/fuel interactions; two-map flow | In progress: carry viewmodel added (`PlayerCarryVisual.cs` — USB drive + Jerrycan in first-person hand, walk bob, Ignore Raycast layer, no scene refs); apples already hide per pick, fuel jerrycan exists, wire panel is UI drag; Mixamo rigs not imported (needs Mixamo login/export). Two-map flow done (`docs/HANDOFF.md` Part 1) |
| Phase 4 | 75% – 100% | Remaining content + live verification — reserve student models, tree prop, two-map mechanics live pass, extra non-credit objects | Open (`docs/HANDOFF.md` Part 2) |

#### Phase 1 verification (checked against source + final build)

- **FPS controller:** `Assets/Scripts/Player/FirstPersonController.cs` — WASD move, mouse look, sprint, jump, CharacterController capsule, `SyncLookFromTransform()`, sensitivity/FOV from `GameSettings`; wired on the local player in both scenes.
- **4 tasks:** `Assets/Scripts/Tasks/CodeTask.cs` (keypad code), `WireTask.cs` (drag-and-drop router wires), `FruitTree.cs` (4 tree rotation, pick fruits), `DataTaskStation.cs` + `DataTaskManager.cs` (3 downloads → 1 upload, USB carry) — 17 task stations validated in `SchoolPrototype.unity` (`reference errors: 0`).
- **HUD:** `HUD_Root` carries `DayCycleHud`, `ZoneHud`, `ObjectiveTrackerHud`, `CrosshairHud` (hold-E progress ring), `DataTaskUI`, `CodeTaskPanel`, `WirePanel`, `MeetingPanel`, `PauseMenu`, `ControlsHelpHud`, `FeedbackToastHud`, `RoundFlowHud`, `DebugStateOverlay`.
- **Local bots:** 5 local scripted bots `bot_1`..`bot_5` (`BotController` + `BotMind` + `BotNavigator` + `BotTaskAgent` + `BotSaboteur`) validated as 6 players (1 local + 5 bots), all with student FBX visuals.
- **0-error Windows build:** `Infected.EditorTools.InfectedBuild.BuildWindowsPlayer` exit 0 — `Builds/Windows/Infected.exe`, 83.5 MB, 0 `error CS`, 0 `warning CS`; scene validators exit 0 (`task stations: 17, vents: 8, players: 6, reference errors: 0`; lobby `errors: 0`).

### Output Requirements
- Keep scripts modular, well-commented, and Unity-ready (no missing namespaces or pseudo-code).
- List the exact Unity Inspector setup steps (required GameObjects, Colliders, Tags/Layers, and serialized references) after writing the scripts.
- Ask me before deleting or overwriting existing scripts.