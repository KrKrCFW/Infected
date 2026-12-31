# Infected — Two-Part Split (Part 1 done here · Part 2 for another chat)

Project: `D:\ProjectsKrKr\Games_Lab\Infected` — Unity 2022.3.50f1, C# scripts on Unity's C++ engine, built-in render pipeline, Standard shader, scenes built by editor scripts. No git repo.

---

## Part 1 — DONE in this chat (do not redo; fix only if it blocks Part 2)

**Core game (earlier passes, all live-verified on the shipped exe)**
- Two maps: `Assets/Scenes/WaitingLobby.unity` (index 0) → `Assets/Scenes/SchoolPrototype.unity` (index 1); `LobbySession.DeployToSchool / ReturnToLobby`.
- Waiting lobby: player + 5 students join one by one, `6/6` ready; `Enter` or E console starts 3 s countdown; `R` flips local-infected preference (locked during countdown); `Esc` cancels; pause-menu `LEAVE TO WAITING LOBBY`.
- Deploy: 6 separate rooms (Main Hall, Classroom A, Science Lab, Greenhouse, Maintenance, Computer Room), 6 hold-E `FirstTaskStation` terminals (1.8 s), bots finish theirs, reveal only when all 6 finish; role dealt at reveal (`GameManager.DealImposterNow`); Infected abilities and regular task stations unlock at `Revealed`.
- Opening HUD (`RoundFlowHud`): deploy card, top-center `FIRST TASKS n/6` tracker (`YOU`, `B1`..`B5`), reveal card.
- Gating: `PlayerInteractor.GateByOpening` blocks regular `TaskStation` targets until the player's own first task is done.
- Students: 8 Quaternius FBX in `Assets/Characters/Students/`; `bot_1` Casual, `bot_2` Hoodie, `bot_3` WomanCasual, `bot_4` Worker, `bot_5` Punk; reserve `Student_Suit`, `Student_WomanWorker`, `Student_WomanSuit`.
- Props: 9 Grab3D FBX in `Assets/Models/Props/Grab3D/`; 14 lobby + 18 school instances.
- Door plaques on both faces of all 8 doors; lighting/atmosphere pass; terminal and lobby beacon glare fixes.

**Part 1 additions (this chat, built and validated)**
- `Assets/Scripts/Tasks/SnackVendor.cs` — new hold-E vending-machine object (1.1 s hold, 12 s cooldown, toast + pickup sound, **no task credit**, not a `TaskStation`, never gated by the opening flow). Attached to the vending machines in the lobby and school Cafeteria in `InfectedSceneBuilder.PropModels.cs`.
- `Assets/Scripts/Lobby/BenchRestInteractable.cs` + `InfectedSceneBuilder.Lobby.cs` — hold-E rest spot on the waiting bench (1.4 s hold, 8 s cooldown, toast + sound, trigger-only collider so it never blocks movement, no task credit). Scene rebuilt, validated, built.
- `LobbyController.cs` — `R` no longer toggles during the deployment countdown (live-verified: extra `R` press during countdown logged nothing).
- `PlayerDataTaskProgress.cs` — zero-candidate data plan keeps `RequiredDownloads == 0` instead of clamping to 1 (`RemainingDownloads`, `HandlePlanChanged`, `ApplyRequiredDownloads`).
- `CrosshairHud.cs` — missing `interactor` / `ventController` retries throttled to 0.5 s instead of every `LateUpdate`.
- `RoundFlowDirector.cs` — reads `LobbySession.LaunchedFromLobby` and logs `[RoundFlow] Entry: from waiting lobby` / `direct school scene`.
- `README.md` — accurate Demo content line; `docs/HANDOFF.md` is this file.

**Part 1 verification (final logs)**
- `RebuildDemoScene` / `RebuildLobbyScene` exit 0.
- `ValidateDemoScene`: RoundFlow stations 6, spawns 6, errors 0; task stations 17, vents 8, players 6 (1 local + 5 bots), cameras 1, reference errors 0.
- `ValidateLobbyScene`: lobby controller ok, actors 5, cameras 1, errors 0; model props 14 across 9 types.
- `BuildWindowsPlayer` exit 0: `Builds/Windows/Infected.exe`, 80.5 MB, 0 compile errors, 0 warnings.
- Live launch: lobby 6/6 joined, two `R` toggles logged before countdown, third `R` during countdown logged nothing, `Deploying to school`, `[RoundFlow] Entry: from waiting lobby`, no exceptions.

---

## Part 2 — OPEN (give this to the other chat)

Scope: new content + live verification of mechanics not yet re-run on the two-map build. Keep approved numbers: 7-day cycle, local `tasksRequired = 5`, 6 players (1 local + 5 bots), `bot_1`..`bot_5`, F1/F2/F3/F5, `DataPanel` raycast rule, `PlayerControlLock`. Do not change `GateByOpening` or remove `RoundFlowHud`.

1. **Reserve students**: use `Student_Suit`, `Student_WomanWorker`, `Student_WomanSuit` (e.g. lobby cast rotation each session / alternate outfits) or remove them from `Assets/Characters/Students/`; update README counts either way.
2. **Tree prop**: greenhouse uses procedural `FruitTree` stations only. Optionally import a low-poly tree FBX into `Assets/Models/Props/Grab3D/` and place it via `PlaceGreenhouseModelProps` clear of tree colliders (`x >= 14.6`, foliage `z 7.85..8.55`); re-validate.
3. **Live-verify on the two-map build** (harness: `C:\Users\haema\AppData\Local\Temp\opencode\drive.ps1`, `shot:path`, `hold:KEY:MS`, `clickat:X:Y`, log `C:\Users\haema\AppData\LocalLow\DefaultCompany\Infected\Player.log`):
   - Local Cursed `Q` contamination prompt + contaminating a station after reveal.
   - Vent travel (`E` at a vent) after reveal.
   - Emergency meeting, bot ballots, exile, next day on the new HUD.
   - `F5` reset re-runs the opening flow from `Deploying` (log `[RoundFlow] Deploying 6 students…` again).
   - Snack vendor prompt + hold-E toast in lobby and Cafeteria.
4. **Next task/object idea** (optional): add one more non-credit interactive object (e.g. lobby bench sit, water cooler) using the same `IHoldInteractable` pattern as `SnackVendor`/`DormRestInteractable`; keep it out of the 5-credit math.
5. **Docs**: update README / INSPECTOR_SETUP / blueprint for anything Part 2 adds.

### Commands

```powershell
$unity='D:\ProjectsKrKr\Unity\Editor\2022.3.50f1\Editor\Unity.exe'
$proj='D:\ProjectsKrKr\Games_Lab\Infected'
# methods:
# Infected.EditorTools.InfectedSceneBuilder.RebuildDemoScene
# Infected.EditorTools.InfectedSceneBuilder.RebuildLobbyScene
# Infected.EditorTools.InfectedSceneBuilder.ValidateDemoScene
# Infected.EditorTools.InfectedSceneBuilder.ValidateLobbyScene
# Infected.EditorTools.InfectedBuild.BuildWindowsPlayer
$log='C:\Users\haema\AppData\Local\Temp\opencode\<name>.log'
$p = Start-Process -FilePath $unity -ArgumentList '-batchmode','-quit','-projectPath',$proj,'-executeMethod','<method>','-logFile',$log -PassThru -Wait -NoNewWindow
```

- First batch run after new scripts may report missing types; rerun once before debugging.
- Stop only `Infected.exe` processes the assistant started; never touch other apps.
- Launch: `Builds\Windows\Infected.exe -screen-fullscreen 0 -screen-width 1280 -screen-height 720`, move window to `(640,360,1280,720)`.
- After any scene rebuild run both validators and `BuildWindowsPlayer`; confirm 0 `error CS`, `reference errors: 0`, `errors: 0`.
- Keep all gameplay code in C# on Unity 2022.3.50f1.
