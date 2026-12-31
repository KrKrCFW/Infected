# Infected — Networking / Authority Contract

Reference for plugging in Netcode for GameObjects, Mirror, or Photon Fusion. It documents every authority command on `IGameAuthority`, who may send it, what state replicates back, and how the single-player `LocalGameAuthority` behaves today so a transport adapter can mirror it server-side.

Source of truth: `Assets/Scripts/Networking/IGameAuthority.cs` (interface + `AuthorityVerdict` + `AuthorityResult`), `Assets/Scripts/Networking/AuthorityCommands.cs` (request POCOs + `AuthorityReply`), `Assets/Scripts/Networking/LocalGameAuthority.cs` (trust-local implementation), `Assets/Scripts/Networking/GameAuthority.cs` (static locator), `Assets/Scripts/Networking/DebugCommandGate.cs` (debug hotkey gate).

---

## 1. Architecture

```
Gameplay MonoBehaviours / inputs
              │  (never mutate shared singletons directly)
              ▼
        GameAuthority.Current            static locator (Networking/GameAuthority.cs)
              │  lazy default
              ▼
   IGameAuthority  (single call path for every state-changing gameplay action)
      │                          │
      │ implemented today       │ implemented later by a
      ▼                         ▼
 LocalGameAuthority      Netcode/Mirror/Photon adapter
 (trust-local, offline)  (registers itself on the server,
                          a stub on clients)
```

**`GameAuthority.Current`** — static locator, locked against concurrent access. Reading it before anything is registered lazily constructs a `LocalGameAuthority`; assigning `null` restores the local default; `ResetToLocal()` swaps in a fresh `LocalGameAuthority`. A Netcode/Mirror/Photon adapter sets `Current` to its own server-side `IGameAuthority` (and to client stubs that route commands to the server). A `[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]` hook clears the cached authority so stale per-session state cannot leak across play sessions without a domain reload.

**`IGameAuthority`** — the interface every state-changing gameplay action goes through: task completion and progress credit, contamination / infection conversion, vent travel, meetings / votes / exile, role dealing / round reset / win-outcome transitions. Every command takes the acting player's **server-resolved playerId** (never `PlayerState.LocalPlayer`). Implementations are expected to re-validate role, phase, round state, distance, cooldown and progress preconditions before mutating anything.

**`LocalGameAuthority`** — the offline / trust-local implementation. It re-resolves the player from `GameManager.Players` by `PlayerId`, applies the same re-validation a server will apply, then **delegates the actual mutation to the existing gameplay primitives** so no rules are duplicated:

- Station completion → station `Try*`/`CompleteBy` methods (`CodeTask.CompleteBy`, `WireTask.CompleteBy`, `DataTaskStation.TryCompleteFor`, `FruitTree.TryPickFor`, `FuelGeneratorTask.TryRefuelFor`, `FirstTaskStation.TryCompleteFor`).
- Infection → `ProximityInfection.TryInfect` (the shared gate for both local hold and bot sabotage).
- Voting → `VotingManager.CastVote` / `RequestEmergencyMeeting` / `ResolveVotes` / `ConcludeMeeting`.
- Round/phase → `GameManager.DealImposterNow`, `DayCycleManager.AdvancePhase`, `GameManager.RestartRound`.

Every successful state mutation that can settle a win calls `GameManager.EvaluateOutcome()`. Round restarts reset authority bookkeeping (vent sessions, restart cooldown) through the `GameManager.RoundRestarted` subscription (`BindTo` / `HandleRoundRestarted` / `ResetRoundState`).

**`DebugCommandGate.AllowDebugHotkeys`** — gates debug/cheat hotkeys (F1 phase skip, F2 role cycle, F3 state overlay, F5 round reset, F9 proximity dummy). Returns `false` whenever a transport adapter sets `DebugCommandGate.NetworkedSession = true`, and always `false` in non-Editor non-`DEVELOPMENT_BUILD` player builds. Gameplay hotkey sites check this instead of reaching for `Input` directly, so disabling cheats in multiplayer is one flag (or a build flag) rather than a sweep.

---

## 2. Command table

One row per `IGameAuthority` method. Request struct names come from `AuthorityCommands.cs`. "Server-only" means host / match loop authority only; "Client-authorized" means a client may send it and the server re-validates. Today `LocalGameAuthority` accepts everything because there is one process; the sender column is the contract a transport adapter must enforce.

| Command | Request struct | Allowed Sender | Replicated-back state / Effects | Notes |
|---|---|---|---|---|
| `SubmitCode(playerId, stationId, code)` | `SubmitCodeRequest` | Client-authorized | `RecordCompletion` on the player's task set, single contamination risk charge, `CodeTask.CurrentCode` regenerated on any wrong entry. `EvaluateOutcome` on success. | Wrong code burns and regenerates the code (every peer must be told the new `CurrentCode`). |
| `SubmitWire(playerId, stationId, bool matched)` | `SubmitWireRequest` | Client-authorized | `RecordCompletion`, contamination risk, `EvaluateOutcome`. | Bare `bool` cannot prove the mapping was solved — transport adapters should prefer the mapping overload. |
| `SubmitWire(playerId, stationId, int[] slotToWireIndex)` | `SubmitWireMappingRequest` | Client-authorized | As `SubmitWire(bool)`. | Preferred wire shape. `slotToWireIndex[slot]` is the left wire the client says sits in right slot `slot`; every slot must equal the server-held `WireTask.rightOrder` (`GetRightWireIndexAtSlot`). |
| `CompleteHold(playerId, stationId)` | `CompleteHoldRequest` | Client-authorized | `DataTaskStation.TryCompleteFor`: `RecordDownload`; on upload the atomic `TryCommitUpload` (latch + USB consumption + task credit, rolled back on refusal) plus the single contamination risk charge for the whole data chain. `EvaluateOutcome`. | Delegates the station-owned download/upload rules; authority owns range/role/task-window and outcome re-eval. |
| `PickFruit(playerId, treeIndex)` | `PickFruitRequest` | Client-authorized | `FruitTree.TryPickFor`: `RegisterPick`; only the final tree credits `fruit_round`, then the single contamination risk charge from that tree's state (unless the round outcome is already committed). `EvaluateOutcome`. | `treeIndex` must equal the expected step tree (planned instance, duplicate-index guarded). |
| `RefuelGenerator(playerId, stationId)` | `RefuelGeneratorRequest` | Client-authorized | `FuelGeneratorTask.TryRefuelFor`: `RecordCompletion` + inventory Jerrycan consumption + contamination risk (credit-before-risk order). `EvaluateOutcome`. | Delegates Jerrycan/already-done/credit/consume/risk logic; authority owns role/task-window/range. |
| `CompleteFirstTask(playerId, stationId)` | `CompleteFirstTaskRequest` | Client-authorized | `FirstTaskStation.TryCompleteFor` → `RoundFlowDirector.NotifyFirstTaskCompleted` → reveal when all first tasks are done. No `EvaluateOutcome` (outcome cannot settle during opening). | `stationId` must match the player's assigned first-task station (or be empty → resolved server-side). |
| `Contaminate(playerId, stationId)` | `ContaminateRequest` | Client-authorized | `TaskStation.Contaminate(player)` → `isContaminated = true`. | Requires `Role == CursedImposter`, `AbilitiesUnlocked` (reveal done), round open, in range, active download-terminal rule for `DataTaskStation.Download` terminals. |
| `ApplyInfection(actorPlayerId, targetPlayerId, riskAmount)` | `ApplyInfectionRequest` | Client-authorized | `ProximityInfection.TryInfect(actor, target, riskAmount)`: target infection risk; conversion to `Infected` on threshold. `EvaluateOutcome`. | The single gate AND apply (role incl. server `infectedCanInfect` toggle, range, vertical, LOS, immunity, actor cooldown). Bot-to-player / bot-to-bot conversions use `TrySabotageInfect` via `BotSaboteur` and do NOT come through here. |
| `VentEnter(playerId, ventId)` | `VentEnterRequest` | Client-authorized | `PlayerVentController.TryEnterVent(node)` + an authority vent session created (`VentSession`). | Requires imposter, round open, `AbilitiesUnlocked`, not already in a vent. Entering is not a travel; the first hop is immediately permitted once inside. |
| `VentTravelRequest(playerId, fromNode, toNode)` | `VentTravelRequest` | Client-authorized (reserved server-validation surface — see §3) | Authority session advances `VentId` to `toNode`, travel-cooldown timestamp updated. Presentation travel remains client-driven. | NOT called from the player's D/A travel input (see §3). Validates adjacency in `VentNetwork`, session at `fromNode`, controller at `fromNode`, cooldown elapsed. |
| `VentExit(playerId)` | `VentExitRequest` | Client-authorized | Ends the authority vent session, aborts controller state, places the player root on the exited node's `ExitPoint`, syncs look. | Allowed regardless of role so a stranded session can always close. Prefers the controller's eased `RequestExit`; falls back to `ForceExitImmediate` for states that cannot ease (entering/travelling/stranded). |
| `PickupItem(playerId, pickupId)` | `PickupItemRequest` | Client-authorized | First valid claim wins: `ItemPickup.Interact` deactivates the pickup and gives the carried item. | `pickupId` is the GameObject **name** (the wire key; `ItemPickup` has no serialized id). Requires alive, round open, empty carry slot, in range, pickup still active. |
| `SetRole(playerId, role)` | `SetRoleRequest` | **Server-only** | `PlayerState.SetRole(role)`; dropping `CursedImposter` also closes the player's vent session; `EvaluateOutcome`. | Validates role enum range (`Healthy`..`Exiled`), round open. |
| `AdvancePhase()` | `AdvancePhaseRequest` | **Server-only** | `DayCycleManager.AdvancePhase()` to the next phase. | Observes the state transition to avoid reporting a refused/no-op call as `Ok`. |
| `DealRole()` | `DealRoleRequest` | **Server-only** | `GameManager.DealImposterNow()` deals the `CursedImposter` role (respects `LobbySession.PreferLocalInfected`, one rotating bot); `EvaluateOutcome`. | Runs exactly once per round at round start / reveal. |
| `RequestRestart(playerId)` | `RequestRestartRequest` | Client-authorized | `GameManager.RestartRound()`: resets stations, pickups, plans, players, day cycle, meetings; clears authority vent sessions. | Rate-limited (cooldown ~2 s); requires a registered, living player. This is the sanctioned restart path — the debug F5 hotkey also routes through it. |
| `CallEmergencyMeeting(playerId)` | `CallEmergencyMeetingRequest` | Client-authorized | `VotingManager.RequestEmergencyMeeting` → jumps the day cycle into `GamePhase.Meeting` and opens the voting session. | Requires living registered caller, no active meeting, round running & not open-ended, phase not already `Meeting`, once per day, and a Meeting-phase bridge present. |
| `ReportVote(voterId, targetId)` | `ReportVoteRequest` | Client-authorized | `VotingManager.CastVote(voterId, targetId)` records a ballot; auto-resolves when all eligible voters have voted. | `targetId == -1` (`VoteResult.AbstainTargetId`) is an abstain. Self-vote / eligibility / duplicate-ballot rules live in `VotingManager.CastVote`, mapped to `AlreadyDone` / `PreconditionFailed`. Returns `WrongPhase` when no voting session is active. |
| `ResolveVotes()` | `ResolveVotesRequest` | **Server-only** | `VotingManager.ResolveVotes()`: forces a tally of ballots received so far (meeting-timer expiry), applies exile via `SetRole(Exiled)`, raises `VotesResolved`. | Idempotent; a second call returns the first result. Plurality wins; tie or all-abstain exiles no one. |
| `ConcludeMeeting()` | `ConcludeMeetingRequest` | **Server-only** | `VotingManager.ConcludeMeeting()`: ends the Meeting phase and session (Continue button). | Requires an active meeting session. |

**Sender enforcement summary.** Server-only: `SetRole`, `AdvancePhase`, `DealRole`, `ResolveVotes`, `ConcludeMeeting`. Client-authorized (server re-validates): `SubmitCode`, `SubmitWire` (bool + mapping overloads), `CompleteHold`, `PickFruit`, `RefuelGenerator`, `CompleteFirstTask`, `Contaminate`, `ApplyInfection`, `VentEnter`, `VentTravelRequest`, `VentExit`, `PickupItem`, `RequestRestart`, `CallEmergencyMeeting`, `ReportVote`.

---

## 3. Venting special case

Venting splits into **authoritative entry/exit** and **client-driven travel presentation**.

**Entry** routes through authority `VentEnter(playerId, ventId)`, which:
1. re-validates imposter / round open / abilities unlocked / not already in a vent / `VentNetwork` node exists / controller rig can enter;
2. calls `PlayerVentController.TryEnterVent(node)` (the eased controller entry);
3. records an **authority vent session** (`VentSession { VentId, LastTravelTime }`).

**Travel** (D/A while inside a vent) stays client-driven presentation: the controller animates the hop directly. `VentTravelRequest(playerId, fromNode, toNode)` is the **reserved server-validation surface** — it validates session position, adjacency, and the travel cooldown, and advances the authority session — but it is **NOT** called from the player's D/A travel input, because routing every hop through it would impose the travel cooldown on single-player and change its feel. For a transport adapter:

> **Replay the accepted travel client-side.** In a networked session the client owns the travel presentation exactly as in single-player. `VentTravelRequest` becomes the server-side validation used when the host needs to enforce/prove vent position (e.g. for kill range, exit placement, or anti-cheat) — the server records the hop in the authority session and the client replays it. It is a request a *player travel* does not send every time; it is a surface a server adapter may invoke or replicate.

**Exit** (interactive `E` while inside) routes through authority `VentExit(playerId)`, which:
1. removes the authority vent session (returns `AlreadyDone` if the player was neither tracked nor in a vent);
2. if the controller is inside a vent, prefers the eased `RequestExit()` (`-> BeginExit`) so the single-player feel is unchanged;
3. falls back to `ForceExitImmediate()` for states that cannot ease (entering / travelling / stranded).

Both paths place the player root on the exited node's `ExitPoint` and sync look. Transport adapters replay the accepted travel client-side and call `VentExit` for authoritative exits; `ForceExitImmediate` is also the reset path used by `GameManager.RestartRound` for every controller.

---

## 4. Static singletons → networked session objects

These singletons / static session holders are the remaining shared state a transport must move to per-session (server-owned) state, replicated to clients.

| Static today | What it holds | Networked replacement |
|---|---|---|
| `GameManager.Instance` | Global round coordinator: player registry (`Players`), `CurrentImposter`, `Outcome`, round reset, role deal. Holds NO per-player state (that lives on `PlayerState`). | Server-owned roster + outcome + round state. Roster becomes the connection-derived player list; `RegisterPlayer`/`UnregisterPlayer` wire to connection join/leave; `RestartRound` becomes a replicated reset sequence. |
| `DayCycleManager.Instance` | Day/phase clock (`CurrentPhase`, `CurrentDay`, `PhaseTimeRemaining`, `AutoAdvance`), phase transitions. | Server-owned clock; `PhaseChanged` / `DayChanged` / `CycleCompleted` replicate as authoritative state broadcasts. `AdvancePhase()` stays server-only. |
| `DataTaskManager.Instance` | `RequiredDownloads`, `RerollPlan()` per-round download plan, download-terminal activity. | Server-owned plan; `RerollPlan()` runs on the server, and the seed/plan replicates via `ApplyRequiredDownloads`. |
| `FruitTaskManager.Instance` | Per-round fruit pick order / plan (`IsPlanReady`, `TreeCount`, `GetTreeIndexAtStep`, `IsExpectedTree`), `RerollOrder()`. | Server-owned order; replicate via the existing host-replication hook `FruitTaskManager.ApplyNetworkOrder(seed/array)` so every peer sees the same planned tree sequence. |
| `VotingManager.Instance` | Voting session: eligible voters, ballot table (`ballots`), resolution, exile. | Server-owned session. `CastVote` (client→server) and `ResolveVotes` / `ConcludeMeeting` (server authority) are already the documented RPC boundary; broadcast via `MeetingStarted`, `VoteCast`, `VotesResolved`, `MeetingEnded`. |
| `RoundFlowDirector.Instance` | Opening flow stage, first-task tracking, deploy/teleport, reveal. | Server-owned opening state; `StageChanged`, `FirstTaskCompleted`, `InfectedRevealed` broadcast. `CompleteFirstTask` replicates the per-player first-task bit. |
| `VentNetwork.Instance` | Static vent graph (`GetNode`, connections). | Networked topology / snapshot of node adjacency + per-player vent session (position, cooldown). |
| `SfxDirector.Instance` | Global audio triggering (`Sfx.Play`). | Deterministic client-side playback; audio cues ride along with the replicated gameplay event rather than being their own RPC (or replicate via a fire-and-forget SFX RPC). |
| `PlayerState.LocalPlayer` | Static handle to the local player object. | Per-connection `PlayerState`; `LocalPlayer` resolves to the owner's connection instead of a shared static. Server resolves players by `playerId` (already how the authority works). |
| `PauseMenu.Instance` (private static) | Pause state (`IsPaused`, `ForceResumeIfOpen`). | Per-client UI state only; the host controls pause in a networked session. |
| `LobbySession` statics (`PreferLocalInfected`, `LaunchedFromLobby`, `CastRotation`) | Lobby-time choices that seed role dealing and scene entry. | Server-owned session config replicated at session start; role deal reads the networked `PreferLocalInfected` rather than a local static. |

**Existing host-replication hooks to reuse:** `WireTask.BeginAttempt(seed)` (seeds the wire panel's `rightOrder`) and `FruitTaskManager.ApplyNetworkOrder(seed/array)` (replicates the fruit plan). `DataTaskManager.ApplyRequiredDownloads` is the matching data-plan hook used by the round reset. The wire task also exposes `GetRightWireIndexAtSlot(slot)` — the server-side check used by the `SubmitWireMappingRequest` path.

---

## 5. Protocol shape notes

**Request POCOs are transport-ready as-is.** Every struct in `AuthorityCommands.cs` is `[Serializable]` and contains only primitives, enums, and primitive arrays — no `UnityEngine.Object` references, no nested managed objects. Field order is stable. They serialize cleanly under Netcode for GameObjects (`[NetworkSerializable]`/RPC structs), Mirror (`NetworkMessage`), and Photon Fusion (INetworkStruct/`[Networked]` types). Concretely:

- `int playerId` — actor identity, server-resolved (never trusted from the wire when the transport can supply the connection's id).
- `string stationId` / `ventId` / `pickupId` / `fromNode` / `toNode` — scene keys. Note: `pickupId` is the GameObject **name**.
- `int[] slotToWireIndex` — wire mapping array; bounded by `WireTask.WireCount`.
- `float riskAmount` — infection tick; matches `ProximityInfection`'s per-action / per-aura-second value.
- `PlayerRole role` — enum used by `SetRoleRequest`.
- `int targetId` — `-1` (`VoteResult.AbstainTargetId`) means abstain; ids are never otherwise negative.
- `int treeIndex` — fruit tree step index.

Payload-free commands (`AdvancePhaseRequest`, `DealRoleRequest`, `ResolveVotesRequest`, `ConcludeMeetingRequest`) are empty structs — the command itself is the message.

**`AuthorityReply`** is the wire mirror of `AuthorityResult`:

```csharp
[Serializable] public struct AuthorityReply
{
    public AuthorityVerdict verdict;
    public string reason;
    public bool IsOk => verdict == AuthorityVerdict.Ok;
    public static AuthorityReply From(AuthorityResult result);  // -> wire
    public AuthorityResult ToResult();                          // <- wire
}
```

`AuthorityResult` is a readonly struct with `Verdict`, `Reason`, `IsOk`, and statics `Success` / `Fail(verdict, reason)`. A transport adapter serialises `AuthorityResult` as `AuthorityReply` (both field names are identical: `verdict` / `reason`), so the round-trip is lossless.

**`AuthorityVerdict` enum** — the single outcome vocabulary for every command (0 is the only success value):

| Value | Meaning |
|---|---|
| `Ok = 0` | Accepted and applied. Only success value. |
| `Rejected = 1` | Generic rejection. |
| `InvalidPlayer = 2` | `playerId` is not a registered player. |
| `InvalidStation = 3` | Unknown station / vent / pickup / tree key. |
| `OutOfRange = 4` | Actor beyond interaction range. |
| `Cooldown = 5` | Vent travel or restart cooldown not yet elapsed. |
| `WrongRole = 6` | Actor role cannot perform this action. |
| `WrongPhase = 7` | Round closed, cycle finished, abilities locked, no meeting session, etc. |
| `PreconditionFailed = 8` | Any other validation failure (wrong code, wrong wire mapping, wrong tree, full carry slot, refused mutation). |
| `AlreadyDone = 9` | Already completed / already claimed / already voted / already resolved / not in a vent. |

Semantics worth preserving in a transport adapter: `Cooldown` and `AlreadyDone` are idempotency-friendly (a client may retry, or the request is a no-op); `PreconditionFailed` after a *wrong code* entry has the side effect of regenerating `CodeTask.CurrentCode`, which must be replicated to every peer. `Ok` implies `GameManager.EvaluateOutcome()` may have run, so all clients should re-evaluate visible state from the replicated broadcast, not from the reply alone.

---

### Summary

- **File:** `NETWORK_CONTRACT.md`
- **Sections:** 5 (Architecture; Command table; Venting special case; Static singletons → networked session objects; Protocol shape notes)

---

## 6. Loopback verification — `NetworkTransportStub`

`Assets/Scripts/Networking/NetworkTransportStub.cs` is a zero-dependency decorator over `IGameAuthority`. It builds the plain request struct from `AuthorityCommands.cs`, forwards the call to an inner authority (`LocalGameAuthority` by default), and records the reply in invocation order.

```csharp
using Infected.Networking;

// Before a local round starts (e.g. a debug boot component or test):
NetworkTransportStub loopback = NetworkTransportStub.Install();
// ... play a full round ...
loopback.DumpTranscript();          // or read loopback.Calls / loopback.GetTranscript()
GameAuthority.ResetToLocal();       // uninstall
```

- Each `AuthorityCall` carries `Sequence`, `Command`, `Payload`, `Verdict`, `Reason`, `Time`, `IsOk`.
- Log is bounded to `NetworkTransportStub.kMaxLoggedCalls` (512); oldest entries drop first. `TotalLogged` keeps the lifetime count.
- `EchoToConsole` (default true) mirrors each call to `Debug.Log("[AuthorityLoopback] ...")`; set false and subscribe to `CallLogged` for an in-game overlay.
- The transcript is the acceptance check for a transport adapter: a full round should show `CompleteFirstTask` ×6, `DealRole`, task commands (`SubmitCode` / `SubmitWire` / `CompleteHold` / `PickFruit` / `RefuelGenerator`), `Contaminate` / `ApplyInfection`, `AdvancePhase` on every phase change, `CallEmergencyMeeting` → `ReportVote` → `ResolveVotes` / `ConcludeMeeting`, and `RequestRestart` on reset. Every command should appear with `Ok` or a deliberate rejection verdict — never `PreconditionFailed` from an internal guard.

## 7. Mutations that intentionally stay local

Audited across `Assets/Scripts` for direct writes to `GameManager.Instance`, `DayCycleManager.Instance`, `DataTaskManager.Instance`, `FruitTaskManager.Instance`, `VotingManager.Instance` (and local refs to them). Everything player- or bot-initiated now routes through `IGameAuthority`. The remaining direct writers are host/server-internal primitives, not commands:

| Site | Mutation | Why it stays direct |
|---|---|---|
| `GameManager.cs` (`DealImposterNow`, `RestartRound`, `EvaluateOutcome`) | role deal, round reset, outcome | Server-owned round loop; `LocalGameAuthority.DealRole` / `RequestRestart` are thin wrappers around these. `RoundFlowDirector` now enters via `DealRole`. |
| `GameManager.cs` (`RestartRound` body) | `VotingManager` / `DataTaskManager` / `FruitTaskManager` round resets | Teardown of the host round state; transports will call the same teardown on the server. |
| `VotingManager.cs:389,405` | `topTarget.SetRole(Exiled)`, `dayCycle.AdvancePhase()` | Inside `ResolveVotes` / `ConcludeMeeting` — the authority delegates to these methods and must not re-implement their tally rules. |
| `RoundFlowDirector.cs` (`BeginDeployment` resets, `NotifyFirstTaskCompleted`, `HoldDayCycle`/`ReleaseDayCycle`) | first-task station reset, stage transitions, day-cycle hold | Opening-flow state machine owned by the host; `CompleteFirstTask` already delegates into `NotifyFirstTaskCompleted`. |
| `PlayerState.cs:99,106` | `RegisterPlayer` / `UnregisterPlayer` | Lifecycle registration on enable/disable, not a gameplay command. |
| `ProximityInfection.cs:390,414` | per-frame `TryInfect` proximity / aura risk ticks | Continuous tick, not a discrete command. The `ApplyInfection` command wraps the same `TryInfect` for a server transport that decides to replicate ticks; `BotSaboteur` uses the static `TrySabotageInfect` twin. |
| `DayCycleManager.Update` (`autoAdvance`) | timer-driven `AdvancePhase` | Host loop timer; `IGameAuthority.AdvancePhase` wraps it for player-driven skips and is what F1 uses. |
| `WirePanel.cs:499` / `CodeTaskPanel` | `NotifyPanelClosed` local reroll flush | Client presentation side of an already-completed task; the reroll itself is replicated through `WireTask`/`CodeTask` state (host seeds via `WireTask.BeginAttempt(seed)`). |
| `DataTaskManager` / `FruitTaskManager` reads (`IsDownloadStationActive`, plans, progress) | queries only | Read-only UI / validation reads; the mutating writes are inside `DataTaskStation.TryCompleteFor` / `FruitTree.TryPickFor`, called by the authority. |

Any new direct `Instance.<mutating call>` outside this table is a regression — route it through `IGameAuthority`.

---

## 8. Netcode for GameObjects adapter

Package: `com.unity.netcode.gameobjects` **1.15.1** (resolves `com.unity.transport` 1.5.0, `com.unity.nuget.mono-cecil` 1.11.6). Single-player is untouched unless a launch flag requests a session.

Files under `Assets/Scripts/Networking/Netcode/`:

| File | Role |
|---|---|
| `NetcodeAuthorityProtocol.cs` | `AuthorityCommandNames` (one per `IGameAuthority` method) + `AuthorityCodec` (request POCO JSON serialize, command switch, named-message framing, fail-closed parsing). |
| `NetcodeAuthorityServer.cs` | Server/host listener on named message `infected.authority.cmd`; executes `AuthorityCodec.Execute` against the server authority (`LocalGameAuthority`, or a `NetworkTransportStub` wrapper when `-infectedLogAuthority`), replies with `infected.authority.reply` carrying `requestId` + `AuthorityVerdict` + `reason`. |
| `NetcodeAuthorityClient.cs` | Client `IGameAuthority` proxy; serialises each request POCO, sends it to server client id 0, returns `Success` as "accepted for server evaluation", and surfaces the authoritative reply via `ReplyReceived` / `LastReplies`. |
| `NetcodeSessionBootstrap.cs` | Runtime-composed `NetworkManager` + `UnityTransport` (no scene or prefab edits). Auto-boots only when launch flags/env request a session. Switches `GameAuthority.Current` and sets `DebugCommandGate.NetworkedSession = true` while active. Handles client-side host loss: deferred teardown, `LocalGameAuthority` restore and offline WaitingLobby reload (`NotifyHostDisconnected` / `ReturnToOfflineLobbyAfterHostLoss`). |

**Launch flags** (or env `INFECTED_NET_MODE`, `INFECTED_NET_ADDRESS`, `INFECTED_NET_PORT`):

```
Infected.exe -infectedHost [-infectedPort 7777] [-infectedAddress 127.0.0.1] [-infectedLogAuthority]
Infected.exe -infectedServer [-infectedPort 7777]
Infected.exe -infectedClient 127.0.0.1 [-infectedPort 7777]
```

With no flag, `NetcodeSessionBootstrap` does nothing and `GameAuthority.Current` remains `LocalGameAuthority`.

**Host / server flow:** `NetworkManager` (`EnableSceneManagement=false`, `ForceSamePrefabs=false`, `ConnectionApproval=false`, no player prefab) starts, `NetcodeAuthorityServer.Register()` binds the named handler, `GameAuthority.Current = LocalGameAuthority`. Client commands arrive with the client's `playerId` payload; the server validates/resolves and replies.

**Client flow:** `NetcodeAuthorityClient` becomes `GameAuthority.Current`; each `IGameAuthority` call serialises its `AuthorityCommands` POCO and sends `infected.authority.cmd` reliably sequenced to server. The reply handler logs every `Command -> Verdict`; a UI/reconciliation layer can subscribe to `ReplyReceived`.

### 8.1 State replication & networked lobby/scene sync

Files added alongside the command transport:

| File | Role |
|---|---|
| `NetcodeStateMessages.cs` | Named-message names + JSON POCO frames for roster, move snapshots, core state, phase, lobby state (incl. per-slot `actorReady`), lobby actions, scene load, round flow (`RoundFlowStateDto`), session reset (`SessionResetDto` / `SessionResetAckDto`); bounded frames, fail-closed parsing. |
| `NetcodeStateSync.cs` | Host-authoritative replication driver + client replica (roster, moves, core, phase, **round flow**, lobby/scene, **return-to-lobby resync handshake**, host-only bot suppression, match-end auto-return). Also drives `-infectedSmoke` automation. |
| `NetworkedLobbyBridge.cs` | Client lobby input bridge (R / Enter / Esc forwarded as lobby actions; inert in single-player). |
| `NetworkedSessionOverlay.cs` | Session-only OnGUI overlay: roster with playerIds, local role/risk/weakness/tasks, cycle, last authority reply. |

**Roster & ownership mapping** — host assigns `playerId 0` to itself and `1..9` (max 10 roster entries) to connecting clients in order; joins, hello (display name), leaves/disconnects broadcast full roster (`infected.roster`). A client claiming slot `playerId` disables host-side bot AI on the matching scene slot (`BotMind`, `BotNavigator`, `BotController`); the host's `PlayerState` for that slot is the authoritative core state. Clients remap their local `PlayerState` identity via `PlayerState.SetNetworkIdentity(playerId, displayName)` and keep it applied across scene loads.

**Movement/state sync** — clients upload their local transform (position, yaw, crouch, sprint, carried-item index) at 15 Hz (`infected.state.move.up`, unreliable sequenced); host merges and broadcasts all remote transforms at 15 Hz (`infected.state.move.down`); remote proxies (capsule + name label under persistent root) interpolate with exponential smoothing. Core state (role, InfectionRisk, weakness, tasksCompleted/required + completed station ids) is exchanged at 4 Hz (`infected.state.core.up` / `down`); clients reconcile their local `PlayerState` role/risk and `PlayerTaskProgress` ledger against the host (`ApplyNetworkState`, `ApplyNetworkCompleted`).

**Host-only broadcasts / reconciliation** — host broadcasts DayCycleManager day/phase/remaining/cycleFinished at 4 Hz (`infected.state.phase`); client `DayCycleManager.ApplyNetworkState` mirrors it as a non-advancing replica (timer counts down for the HUD; host alone transitions phases). Role dealing is host-only: `GameManager.DealImposterNow` returns null on client replicas. `NetcodeAuthorityClient.ReplyReceived` is wired to `NetcodeStateSync.ReportReply`; accepted replies are logged/overlayed and trigger a fresh core-state report so task completion reconciles against the host.

**Lobby & scene sync** — host runs the normal `LobbyController`; broadcasts `infected.lobby.state` (preference, countdownActive/Remaining, deploying, joined/total) every frame. Client `LobbyController` forwards R (toggle preference), Enter (start), Esc (cancel) as `infected.lobby.action` and mirrors countdown via `ApplyNetworkState`; on host deployment the host broadcasts `infected.scene.load` and clients call `LobbyController.NetworkDeployNow()` / `LobbySession.DeployToSchool()` together.

**Host-only bots on clients** — when a client replica enters `SchoolPrototype`, `NetcodeStateSync.HandleSceneLoaded` applies the host-issued roster identity first, then `ApplyClientReplicaSuppression()` disables every non-local `PlayerState` GameObject (`BotMind`/`BotNavigator`/`BotController` switched off, object deactivated before `Start()` so it never registers with the client's `GameManager`); host-driven players appear on clients only as remote avatar proxies. On the host, `DisableBotsForClaimedSlots()` re-runs on every school scene load: each remote-claimed slot's bot AI components are disabled and its renderers hidden (the slot's `PlayerState` stays registered as the host-authoritative core state). `BotMind.Tick` also early-outs on client replicas as a belt-and-braces gate.

**Host-only round flow on clients** — `RoundFlowDirector` detects `NetcodeStateSync.IsClientReplica` in `Start()`: it skips `BeginDeployment`, station resets, day-cycle hold, deploy timer and role dealing, and runs as a pure replica. The host broadcasts `infected.state.roundflow` (`RoundFlowStateDto`: stage, firstTasksCompleted, deployRemaining, `completedPlayerIds`, `infectedPlayerId`, `outcome`) at 4 Hz; client `RoundFlowDirector.ApplyNetworkState` rebuilds the first-task ledger and station visuals from the host array, mirrors the stage, teleports/control-locks the local player to its host-issued spawn slot on a fresh Deploying snapshot, and raises `StageChanged` / `InfectedRevealed` for the HUD. Client `GameManager.EvaluateOutcome` is gated off and the host's outcome is applied via `GameManager.ApplyNetworkOutcome`.

**Return-to-lobby resync handshake** — host `NetcodeStateSync.RequestSessionReset(reason)` bumps a reset epoch, resets `LobbySession.PreferLocalInfected` and roster preference flags, clears `remoteMoves`/`remoteCore`, hides avatar state, broadcasts `infected.session.reset` (`SessionResetDto { epoch, scene="WaitingLobby", reason }`) plus a refreshed `infected.roster`, and loads `WaitingLobby` itself. Each client `HandleSessionResetMessage` applies `ApplyClientSessionReset` (clears remote moves/core, preference, ready flags, own roster identity, `clientSceneLoaded`), reloads `WaitingLobby` via `LobbySession.ReturnToLobby()`, and sends `infected.session.reset.ack` (`SessionResetAckDto { epoch, clientId, loaded }`). Host `HandleSessionResetAck` / `UpdateHostReset` completes the handshake when every connected client has acked (8 s timeout, client drop removes its pending ack) and logs epoch completion. Lobby ready flags are mirrored continuously: `LobbyStateDto.actorReady` (host `LobbyController.GetActorReadyFlags()`) drives client `LobbyController.ApplyNetworkReadyFlags()` so client lobby actors pop in step with the host without local join timers. Triggers: pause-menu "LEAVE TO WAITING LOBBY" (host calls `RequestSessionReset("pause_menu")`; client forwards `return_to_lobby` lobby action to the host), client-requested return, and host match end (`UpdateHostOutcomeReturn` arms a 6 s delay after `GameManager.Outcome != None` then calls `RequestSessionReset("match_end_<Outcome>")`).

**Host disconnect on clients** — a client replica treats any `OnClientDisconnectCallback` as host loss (the host is its only remote peer) and calls `NetcodeSessionBootstrap.NotifyHostDisconnected`. The bootstrap defers to the next `Update`, then `ReturnToOfflineLobbyAfterHostLoss()` logs the reason, clears lobby statics, force-resumes pause, runs `Cleanup()` (unregisters named-message handlers, unsubscribes `sceneLoaded`, destroys remote avatars / `NetworkManager`, restores `LocalGameAuthority`, clears `DebugCommandGate.NetworkedSession`) and reloads `WaitingLobby` as a fresh offline single-player lobby.

**Two-instance smoke test (`-infectedSmoke`)** — host + client launched from `Builds\Windows` (`-batchmode -nographics -infectedHost/-infectedClient 127.0.0.1 -infectedPort <port> -infectedSmoke`). Latest run (logs `Logs\smoke_host.log`, `Logs\smoke_client.log`):
- Roster: host `roster add client 1 -> playerId 1 (2 total)`; client `roster synced: 2 player(s) -> Host#0(client 0), Player 1#1(client 1)`.
- Host-only bots: client logged `client replica: local bot simulation suppressed (5 scene bot(s) disabled; host owns bots)`; host logged `slot 1 claimed by remote client; bot AI disabled and model hidden`.
- Command flow: client `submitted CompleteFirstTask(playerId=1, station=first_task_1) -> Ok`; host `[NetcodeAuthorityServer] client 1 #1 CompleteFirstTask -> Ok`; client reply `#1 CompleteFirstTask -> Ok`; host `saw remote first task done for playerId 1`.
- Return-to-lobby resync: host `return-to-lobby resync epoch 1 started ('smoke_test')` -> client `session reset ... ack sent` + `client lobby ready after resync` + `client back in lobby after resync (preference=False, joined=1/6, roster=2)` -> host `ack from client 1 (loaded=True, 1 ack(s))` and `resync epoch 1 complete`.
- Disconnect cleanup: host `disconnecting session to exercise client host-disconnect cleanup` -> client `Host disconnected ... Returning to WaitingLobby in offline single-player mode`, `Offline state restored (authority=LocalGameAuthority, NetworkedSession=False)`, offline lobby reached (`[Lobby] Waiting for students (1/6)` -> hosts bots rejoin 6/6); both processes exit 0.

**Known limits (next iteration):**
- World objects (task stations, doors, pickups, environment state) are not yet networked entities; clients only receive first-task completion ids, core state snapshots and outcome. Bots other than remote-claimed slots live only on the host and are not rendered on clients (remote players appear as avatar proxies).
- Prediction/rollback is not implemented: clients get optimistic `Success` on submit and reconcile from `ReplyReceived` + next core snapshot.
- Phase timer and state broadcasts are 4-15 Hz snapshots, not NetworkVariables; bandwidth is fine for 2-6 players on LAN, not tuned for WAN.
- `RoundFlowDirector` client replica teleports the local player and mirrors stage/ledger/HUD events, but local world visuals of non-first-task stations (contamination orbs, fruit plans, pickups) are not yet replicated from the host.