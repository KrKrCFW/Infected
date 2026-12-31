using System;
using System.Collections.Generic;
using UnityEngine;

namespace Infected.Networking
{
    /// <summary>
    /// Single-player / trust-local implementation of <see cref="IGameAuthority"/>. Resolves players from
    /// GameManager.Players by PlayerId (never PlayerState.LocalPlayer), applies the same re-validation
    /// contract a server will apply, then delegates the actual mutation to the existing gameplay methods
    /// (station Try*/CompleteBy primitives, ProximityInfection, VotingManager) so no rules are duplicated.
    /// Voting delegates to <see cref="VotingManager"/>; round restarts reset authority bookkeeping through
    /// the GameManager.RoundRestarted subscription.
    /// </summary>
    public sealed class LocalGameAuthority : IGameAuthority
    {
        /// <summary>Matches PlayerInteractor's serialized default interactionRange (3.0 m); the field is private there.</summary>
        public const float DefaultInteractRange = 3.0f;

        /// <summary>Matches PlayerVentController's serialized travelDuration default (0.55 s); the field is private there.</summary>
        public const float DefaultVentTravelCooldown = 0.55f;

        /// <summary>Minimum gap between accepted RequestRestart calls.</summary>
        public const float DefaultRestartCooldown = 2.0f;

        private readonly float interactRange;
        private readonly float ventTravelCooldown;
        private readonly float restartCooldown;

        private readonly Dictionary<string, TaskStation> stationsByKey = new Dictionary<string, TaskStation>(StringComparer.Ordinal);
        private readonly Dictionary<int, FruitTree> fruitTreesByIndex = new Dictionary<int, FruitTree>();
        private readonly Dictionary<string, ItemPickup> pickupsByName = new Dictionary<string, ItemPickup>(StringComparer.Ordinal);
        private readonly Dictionary<int, VentSession> ventSessions = new Dictionary<int, VentSession>();

        private float lastRestartTime = float.NegativeInfinity;
        private GameManager boundGameManager;

        private sealed class VentSession
        {
            public string VentId;
            public float LastTravelTime;
        }

        public LocalGameAuthority(
            float interactRange = DefaultInteractRange,
            float ventTravelCooldown = DefaultVentTravelCooldown,
            float restartCooldown = DefaultRestartCooldown)
        {
            this.interactRange = interactRange > 0f ? interactRange : DefaultInteractRange;
            this.ventTravelCooldown = Mathf.Max(0f, ventTravelCooldown);
            this.restartCooldown = Mathf.Max(0f, restartCooldown);
            BindTo(GameManager.Instance);
        }

        /// <summary>
        /// Subscribes to the active GameManager's RoundRestarted event so out-of-band restarts
        /// (debug F5 or RestartRound called directly) drop per-round authority bookkeeping.
        /// Idempotent; called from the constructor and whenever a command resolves a GameManager.
        /// </summary>
        public void BindTo(GameManager gm)
        {
            if (ReferenceEquals(boundGameManager, gm)) return;
            if (boundGameManager != null) boundGameManager.RoundRestarted -= HandleRoundRestarted;
            boundGameManager = gm;
            if (boundGameManager != null) boundGameManager.RoundRestarted += HandleRoundRestarted;
        }

        private void HandleRoundRestarted()
        {
            ResetRoundState();
        }

        /// <summary>Interaction range in metres used by all range checks.</summary>
        public float InteractRange => interactRange;

        /// <summary>True while the authority holds an authoritative vent session for the player.</summary>
        public bool IsInVent(int playerId)
        {
            return ventSessions.ContainsKey(playerId);
        }

        /// <summary>
        /// Drops per-round authority bookkeeping. Call after an out-of-band GameManager.RestartRound()
        /// (for example the debug F5 hotkey) that bypassed <see cref="RequestRestart"/>.
        /// </summary>
        public void ResetRoundState()
        {
            ventSessions.Clear();
            lastRestartTime = float.NegativeInfinity;
        }

        // ------------------------------------------------------------------ Tasks

        public AuthorityResult SubmitCode(int playerId, string stationId, string code)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.CanCompleteTasks) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "player cannot complete tasks");
            if (!IsTaskWindowOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round or day cycle is closed");

            CodeTask task = FindStation(stationId) as CodeTask;
            if (task == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"no CodeTask with stationId '{stationId}'");
            if (player.Tasks == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no task progress");
            if (player.Tasks.HasCompleted(task.StationId)) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "station already completed");
            if (!InRange(player, task.transform.position)) return AuthorityResult.Fail(AuthorityVerdict.OutOfRange, "player out of interaction range");

            // Compare against the server-held code before delegating; a wrong entry burns the code,
            // mirroring the keypad's wrong-attempt behaviour so every peer can be told the new code.
            if (string.IsNullOrEmpty(code) || !string.Equals(code, task.CurrentCode, StringComparison.Ordinal))
            {
                task.BurnAttempt();
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "code mismatch (code regenerated)");
            }

            if (!task.CompleteBy(player, code))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "CompleteBy rejected the submission");
            }

            gm.EvaluateOutcome();
            return AuthorityResult.Success;
        }

        public AuthorityResult SubmitWire(int playerId, string stationId, bool matched)
        {
            PlayerState player;
            WireTask task;
            GameManager gm;
            AuthorityResult pre = BeginWireSubmission(playerId, stationId, out player, out task, out gm);
            if (!pre.IsOk) return pre;

            // A bare bool cannot prove the panel was solved; server-run wire panels should call the
            // mapping overload below so rightOrder is checked slot by slot.
            if (!matched) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "wire mapping not solved");

            return CompleteWire(player, task, gm);
        }

        /// <summary>
        /// Wire completion with server-side mapping validation. slotToWireIndex[slot] is the left-side
        /// wire index the client says sits in right-side slot 'slot'; every slot must match rightOrder.
        /// </summary>
        public AuthorityResult SubmitWire(int playerId, string stationId, int[] slotToWireIndex)
        {
            PlayerState player;
            WireTask task;
            GameManager gm;
            AuthorityResult pre = BeginWireSubmission(playerId, stationId, out player, out task, out gm);
            if (!pre.IsOk) return pre;

            if (!MatchesServerMapping(task, slotToWireIndex))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "wire mapping does not match the server-held order");
            }

            return CompleteWire(player, task, gm);
        }

        public AuthorityResult CompleteHold(int playerId, string stationId)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.CanCompleteTasks) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "player cannot complete tasks");
            if (!IsTaskWindowOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round or day cycle is closed");

            DataTaskStation station = FindStation(stationId) as DataTaskStation;
            if (station == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"no DataTaskStation with stationId '{stationId}'");
            if (!InRange(player, station.transform.position)) return AuthorityResult.Fail(AuthorityVerdict.OutOfRange, "player out of interaction range");

            // The station owns the download/upload rules (active terminal, USB slot, HasAllDownloads,
            // the atomic TryCommitUpload) exactly as the pre-seam single-player path did. The authority owns
            // range / role / task-window validation and the round-outcome re-evaluation. Delegating keeps
            // the data chain's behaviour byte-for-byte while routing every hold through this seam.
            if (!station.TryCompleteFor(player))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "DataTaskStation rejected the hold");
            }
            gm.EvaluateOutcome();
            return AuthorityResult.Success;
        }

        public AuthorityResult PickFruit(int playerId, int treeIndex)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.CanCompleteTasks) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "player cannot complete tasks");
            if (!IsTaskWindowOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round or day cycle is closed");

            FruitTaskManager manager = FruitTaskManager.Instance;
            if (manager == null || !manager.IsPlanReady) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "fruit plan not ready");
            PlayerFruitProgress progress = player.FruitProgress;
            if (progress == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no fruit progress");
            if (player.Tasks == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no task progress");
            int step = progress.CurrentStep;
            if (step < 0 || step >= manager.TreeCount) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "fruit round already complete");
            if (player.Tasks.HasCompleted(FruitTaskManager.CompletionKey)) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "fruit_round already credited");

            int expectedTree = manager.GetTreeIndexAtStep(step);
            if (treeIndex != expectedTree)
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, $"tree {treeIndex} is not the expected step tree ({expectedTree})");
            }

            // Only the specific FruitTree instance that owns this step may satisfy it (duplicate-index guard).
            FruitTree tree = FindExpectedFruitTree(step, treeIndex);
            if (tree == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"no FruitTree instance owns step {step} (index {treeIndex})");
            if (!manager.IsExpectedTree(step, tree)) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, $"tree {treeIndex} is not the planned instance for step {step}");
            if (!InRange(player, tree.transform.position)) return AuthorityResult.Fail(AuthorityVerdict.OutOfRange, "player out of interaction range");

            // The station owns the fruit round's pick / credit / risk and the local visual sync (TryPickFor);
            // the authority owns role, task-window, expected-step-tree and range validation above.
            if (!tree.TryPickFor(player)) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "FruitTree rejected the pick");
            gm.EvaluateOutcome();
            return AuthorityResult.Success;
        }

        public AuthorityResult RefuelGenerator(int playerId, string stationId)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.CanCompleteTasks) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "player cannot complete tasks");
            if (!IsTaskWindowOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round or day cycle is closed");

            FuelGeneratorTask task = FindStation(stationId) as FuelGeneratorTask;
            if (task == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"no FuelGeneratorTask with stationId '{stationId}'");
            if (player.Tasks == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no task progress");
            if (player.Inventory == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no inventory");
            if (!InRange(player, task.transform.position)) return AuthorityResult.Fail(AuthorityVerdict.OutOfRange, "player out of interaction range");

            // The station owns the Jerrycan / already-done / credit / consume / risk logic (TryRefuelFor); the
            // authority owns role, task-window and range validation and the round-outcome re-evaluation.
            if (!task.TryRefuelFor(player))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "FuelGeneratorTask rejected the refuel");
            }
            gm.EvaluateOutcome();
            return AuthorityResult.Success;
        }

        public AuthorityResult CompleteFirstTask(int playerId, string stationId)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;

            RoundFlowDirector director = RoundFlowDirector.Instance;
            if (director == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "no RoundFlowDirector in scene");
            if (director.Stage != RoundFlowStage.FirstTasks) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "opening flow is not in FirstTasks");

            FirstTaskStation station = FindFirstTaskStation(playerId);
            if (station == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"no FirstTaskStation assigned to player {playerId}");
            if (!string.IsNullOrEmpty(stationId) && !string.Equals(stationId, station.StationId, StringComparison.Ordinal))
            {
                return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"stationId '{stationId}' is not this player's first-task station");
            }
            if (station.IsCompleted) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "first task already complete");

            // Proximity for the local player is enforced by the interactor raycast before OnHoldCompleted
            // fires; bots are host-authoritative and complete on a timer at their use point, so no hard range
            // gate here. The station owns the stage / assignment / reveal logic (TryCompleteFor); the authority
            // owns stage and station-assignment validation.
            if (!station.TryCompleteFor(player))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "FirstTaskStation rejected the completion");
            }
            return AuthorityResult.Success;
        }

        // ------------------------------------------------------------------ Sabotage

        public AuthorityResult Contaminate(int playerId, string stationId)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.IsImposter) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "only the CursedImposter can contaminate");
            if (!RoundFlowDirector.AbilitiesUnlocked) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "infected abilities are locked until the reveal");
            if (!IsRoundOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round is over");

            TaskStation station = FindStation(stationId);
            if (station == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"no TaskStation with stationId '{stationId}'");
            if (!InRange(player, station.transform.position)) return AuthorityResult.Fail(AuthorityVerdict.OutOfRange, "player out of interaction range");
            if (station.IsContaminated) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "station already contaminated");

            DataTaskStation data = station as DataTaskStation;
            if (data != null && data.Kind == DataStationKind.Download)
            {
                DataTaskManager manager = DataTaskManager.Instance;
                if (manager == null || !manager.IsDownloadStationActive(station.StationId))
                {
                    return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "inactive download terminal cannot be contaminated");
                }
            }

            station.Contaminate(player);
            if (!station.IsContaminated) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "Contaminate rejected");
            return AuthorityResult.Success;
        }

        public AuthorityResult ApplyInfection(int actorPlayerId, int targetPlayerId, float riskAmount)
        {
            PlayerState actor;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(actorPlayerId, out actor, out gm, out fail)) return fail;
            if (!IsRoundOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round is over");
            if (!RoundFlowDirector.AbilitiesUnlocked) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "infected abilities are locked until the reveal");

            PlayerState target = FindPlayer(targetPlayerId);
            if (target == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidPlayer, $"no registered player with id {targetPlayerId}");
            if (ReferenceEquals(actor, target)) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "cannot infect self");
            if (!actor.IsAlive) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "actor is not alive");
            if (!target.IsAlive) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "target is not alive");
            if (float.IsNaN(riskAmount) || float.IsInfinity(riskAmount) || riskAmount <= 0f)
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "invalid risk amount");
            }

            // ProximityInfection.TryInfect is the single gate AND apply (role including the server's
            // infectedCanInfect toggle, range, vertical, LOS, immunity, actor cooldown) and does the risk
            // mutation + conversion. The authority delegates to it so the local and server paths cannot drift;
            // the local player is the actor who owns a ProximityInfection rig (bot-to-player and bot-to-bot
            // conversions use the static TrySabotageInfect twin via BotSaboteur and never come through here).
            ProximityInfection source = actor.GetComponent<ProximityInfection>();
            if (source == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "actor has no ProximityInfection rig");

            if (!source.TryInfect(actor, target, riskAmount))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "infection gate rejected the tick (role/range/LOS/immunity/cooldown)");
            }
            gm.EvaluateOutcome();
            return AuthorityResult.Success;
        }

        // ------------------------------------------------------------------ Vents

        public AuthorityResult VentEnter(int playerId, string ventId)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.IsImposter) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "only the CursedImposter can use vents");
            if (!RoundFlowDirector.AbilitiesUnlocked) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "infected abilities are locked until the reveal");
            if (!IsRoundOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round is over");

            VentNetwork network = VentNetwork.Instance;
            if (network == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, "no VentNetwork in scene");
            VentNode node = network.GetNode(ventId);
            if (node == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"unknown vent '{ventId}'");

            PlayerVentController controller = player.GetComponent<PlayerVentController>();
            if (controller == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no PlayerVentController");
            if (ventSessions.ContainsKey(playerId) || controller.IsInVent)
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player is already in a vent");
            }

            // CanEnterVent still carries the local-only presentation guard; role and round are re-checked here.
            if (!controller.CanEnterVent(node)) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "vent entry blocked by controller state");

            controller.TryEnterVent(node);
            if (!controller.IsInVent) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "TryEnterVent did not take");

            ventSessions[playerId] = new VentSession
            {
                VentId = node.VentId,
                // Entering itself is not a travel; leave the first hop immediately permitted once Inside.
                LastTravelTime = Time.unscaledTime - ventTravelCooldown
            };
            return AuthorityResult.Success;
        }

        public AuthorityResult VentTravelRequest(int playerId, string fromNode, string toNode)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.IsImposter) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "only the CursedImposter can use vents");
            if (!RoundFlowDirector.AbilitiesUnlocked) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "infected abilities are locked until the reveal");
            if (!IsRoundOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round is over");

            VentNetwork network = VentNetwork.Instance;
            if (network == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, "no VentNetwork in scene");
            VentNode from = network.GetNode(fromNode);
            VentNode to = network.GetNode(toNode);
            if (from == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"unknown vent '{fromNode}'");
            if (to == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"unknown vent '{toNode}'");

            PlayerVentController controller = player.GetComponent<PlayerVentController>();
            if (controller == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no PlayerVentController");

            VentSession session;
            if (!ventSessions.TryGetValue(playerId, out session)) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no active vent session");
            if (!string.Equals(session.VentId, from.VentId, StringComparison.Ordinal))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, $"authority session is at '{session.VentId}', not '{from.VentId}'");
            }
            if (!controller.IsInVent || controller.CurrentNode != from)
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "vent controller is not at fromNode");
            }
            if (!AreAdjacent(from, to))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "nodes are not adjacent in VentNetwork");
            }

            float elapsed = Time.unscaledTime - session.LastTravelTime;
            if (elapsed < ventTravelCooldown)
            {
                return AuthorityResult.Fail(AuthorityVerdict.Cooldown, $"vent travel on cooldown ({ventTravelCooldown - elapsed:0.00}s left)");
            }

            // Authority records the hop. The presentation controller animates to the destination on Ok
            // (StartTravel is private there; the transport adapter replays the accepted hop client-side).
            session.VentId = to.VentId;
            session.LastTravelTime = Time.unscaledTime;
            return AuthorityResult.Success;
        }

        public AuthorityResult VentExit(int playerId)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;

            PlayerVentController controller = player.GetComponent<PlayerVentController>();
            if (controller == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no PlayerVentController");

            bool tracked = ventSessions.Remove(playerId);
            if (!tracked && !controller.IsInVent) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "player is not in a vent");

            // Interactive / server exit: prefer the controller's eased exit (RequestExit -> BeginExit) so the
            // single-player feel is unchanged; fall back to the immediate force for states that cannot ease
            // (entering / travelling / stranded). Both paths place the player root on the exit pose.
            if (controller.IsInVent)
            {
                if (controller.IsInsideVent) controller.RequestExit();
                else controller.ForceExitImmediate();
            }

            return AuthorityResult.Success;
        }

        // ------------------------------------------------------------------ Items

        public AuthorityResult PickupItem(int playerId, string pickupId)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.IsAlive) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "player is not alive");
            if (!IsRoundOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round is over");
            if (player.Inventory == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no inventory");
            if (player.Inventory.HasItem) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "carry slot already occupied");

            ItemPickup pickup = FindPickup(pickupId);
            if (pickup == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"no ItemPickup named '{pickupId}'");
            if (!pickup.gameObject.activeSelf) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "pickup already claimed");
            if (!InRange(player, pickup.transform.position)) return AuthorityResult.Fail(AuthorityVerdict.OutOfRange, "player out of interaction range");

            // ItemPickup keeps itemType private and exposes only Interact(PlayerInteractor); the player's own
            // interactor is the existing entry point. Range, aliveness and empty-slot rules are already checked above.
            PlayerInteractor interactor = player.GetComponent<PlayerInteractor>();
            if (interactor == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no PlayerInteractor for the pickup claim");

            pickup.Interact(interactor);
            if (pickup.gameObject.activeSelf || !player.Inventory.HasItem)
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "ItemPickup claim rejected");
            }

            return AuthorityResult.Success;
        }

        // ------------------------------------------------------------------ Roles & round

        public AuthorityResult SetRole(int playerId, PlayerRole role)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (role < PlayerRole.Healthy || role > PlayerRole.Exiled) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, $"undefined role {(int)role}");
            if (!IsRoundOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round is over");

            player.SetRole(role);
            if (role != PlayerRole.CursedImposter) ventSessions.Remove(playerId);
            gm.EvaluateOutcome();
            return AuthorityResult.Success;
        }

        public AuthorityResult DealRole()
        {
            GameManager gm = GameManager.Instance;
            BindTo(gm);
            if (gm == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "no GameManager in scene");
            if (gm.IsRoundOver) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round is over");

            // Delegates the whole deal policy (LobbySession.PreferLocalInfected, one rotating bot) to
            // GameManager.DealImposterNow; the reveal runs this exactly once per round.
            PlayerState dealt = gm.DealImposterNow();
            gm.EvaluateOutcome();
            return dealt != null
                ? AuthorityResult.Success
                : AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "no eligible Healthy player to deal the CursedImposter role");
        }

        public AuthorityResult AdvancePhase()
        {
            GameManager gm = GameManager.Instance;
            BindTo(gm);
            DayCycleManager cycle = gm != null && gm.DayCycle != null ? gm.DayCycle : DayCycleManager.Instance;
            if (cycle == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "no DayCycleManager in scene");
            if (cycle.CycleFinished) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "day cycle already finished");

            // DayCycleManager.AdvancePhase silently early-returns while isAdvancing, round over, or on an
            // invalid phase; observe the state transition so a refused/no-op call is not reported as Ok.
            GamePhase phaseBefore = cycle.CurrentPhase;
            int dayBefore = cycle.CurrentDay;
            bool finishedBefore = cycle.CycleFinished;
            cycle.AdvancePhase();

            bool changed = cycle.CurrentPhase != phaseBefore
                || cycle.CurrentDay != dayBefore
                || cycle.CycleFinished != finishedBefore;
            if (!changed)
            {
                if (gm != null && gm.IsRoundOver) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round is over");
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "phase advance was refused (transition in progress or no-op)");
            }
            return AuthorityResult.Success;
        }

        public AuthorityResult RequestRestart(int playerId)
        {
            PlayerState player;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            // Restart is a recovery action: any registered player may request it, including an exiled
            // debug-cycle state, so F5 can always escape a wrecked round.

            float now = Time.unscaledTime;
            float sinceLast = now - lastRestartTime;
            if (sinceLast < restartCooldown)
            {
                return AuthorityResult.Fail(AuthorityVerdict.Cooldown, $"restart rate-limited ({restartCooldown - sinceLast:0.00}s left)");
            }

            lastRestartTime = now;
            // RestartRound ForceExitImmediate()s every controller and resets stations, pickups, plans and players.
            ventSessions.Clear();
            gm.RestartRound();
            return AuthorityResult.Success;
        }

        // ------------------------------------------------------------------ Meetings / voting

        /// <summary>
        /// Delegates a ballot to the live <see cref="VotingManager"/> (the voting authority surface).
        /// targetId == VoteResult.AbstainTargetId (-1) is an abstain. Self-vote and per-voter eligibility
        /// rules are enforced by VotingManager.CastVote; this method only maps its result to a verdict.
        /// </summary>
        public AuthorityResult ReportVote(int voterId, int targetId)
        {
            PlayerState voter;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(voterId, out voter, out gm, out fail)) return fail;

            VotingManager voting = VotingManager.Instance;
            if (voting == null || !voting.IsMeetingActive)
            {
                return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "no active voting session");
            }
            if (!voter.IsAlive) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "voter is not alive");

            // Abstain passes through as -1; any other target must resolve to a registered, living player.
            // Self-votes are intentionally NOT pre-filtered here: VotingManager.CastVote owns that rule.
            if (targetId != VoteResult.AbstainTargetId && targetId != voterId)
            {
                PlayerState target;
                if (!TryResolvePlayer(targetId, out target, out _, out fail)) return fail;
                if (!target.IsAlive) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "vote target is not alive");
            }

            if (voting.CastVote(voterId, targetId)) return AuthorityResult.Success;

            if (voting.HasVoted(voterId)) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "voter already voted this meeting");
            if (voting.IsResolved) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "vote already resolved");
            return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "VotingManager rejected the ballot");
        }

        public AuthorityResult CallEmergencyMeeting(int playerId)
        {
            PlayerState caller;
            GameManager gm;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out caller, out gm, out fail)) return fail;
            if (!caller.IsAlive) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "caller is not alive");

            VotingManager voting = VotingManager.Instance;
            if (voting == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "no VotingManager in scene");
            if (voting.IsMeetingActive) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "a meeting is already active");

            // VotingManager.RequestEmergencyMeeting owns the remaining rules (round over, opening flow,
            // phase already Meeting, registered caller, once per day, Meeting-phase bridge present).
            if (!voting.RequestEmergencyMeeting(caller))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "emergency meeting refused by VotingManager");
            }
            return AuthorityResult.Success;
        }

        public AuthorityResult ResolveVotes()
        {
            VotingManager voting = VotingManager.Instance;
            if (voting == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "no VotingManager in scene");
            if (!voting.IsMeetingActive) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "no active voting session");

            // ResolveVotes is idempotent; a second call returns the first result. Tally may exile a player.
            voting.ResolveVotes();
            return AuthorityResult.Success;
        }

        public AuthorityResult ConcludeMeeting()
        {
            VotingManager voting = VotingManager.Instance;
            if (voting == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "no VotingManager in scene");
            if (!voting.IsMeetingActive) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "no active voting session");

            voting.ConcludeMeeting();
            return AuthorityResult.Success;
        }

        // ------------------------------------------------------------------ Helpers

        private bool TryResolvePlayer(int playerId, out PlayerState player, out GameManager gm, out AuthorityResult failure)
        {
            gm = GameManager.Instance;
            player = null;
            if (gm == null)
            {
                failure = AuthorityResult.Fail(AuthorityVerdict.InvalidPlayer, "no GameManager in scene");
                return false;
            }

            BindTo(gm);

            IReadOnlyList<PlayerState> players = gm.Players;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState candidate = players[i];
                if (candidate != null && candidate.PlayerId == playerId)
                {
                    player = candidate;
                    break;
                }
            }

            if (player == null)
            {
                failure = AuthorityResult.Fail(AuthorityVerdict.InvalidPlayer, $"no registered player with id {playerId}");
                return false;
            }

            failure = default;
            return true;
        }

        private PlayerState FindPlayer(int playerId)
        {
            GameManager gm = GameManager.Instance;
            if (gm == null) return null;
            IReadOnlyList<PlayerState> players = gm.Players;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState candidate = players[i];
                if (candidate != null && candidate.PlayerId == playerId) return candidate;
            }
            return null;
        }

        private static FirstTaskStation FindFirstTaskStation(int playerId)
        {
            RoundFlowDirector director = RoundFlowDirector.Instance;
            return director != null ? director.StationFor(playerId) : null;
        }

        private static bool IsRoundOpen(GameManager gm)
        {
            return gm != null && !gm.IsRoundOver;
        }

        /// <summary>Task work additionally stops when the 7-day cycle has finished (loopCycle disabled).</summary>
        private static bool IsTaskWindowOpen(GameManager gm)
        {
            if (gm == null || gm.IsRoundOver) return false;
            DayCycleManager cycle = gm.DayCycle;
            return cycle == null || !cycle.CycleFinished;
        }

        private bool InRange(PlayerState player, Vector3 point)
        {
            // Destroyed-but-cached Unity objects compare equal to null; fail closed instead of throwing.
            if (player == null || player.transform == null) return false;
            Vector3 delta = player.transform.position - point;
            return delta.sqrMagnitude <= interactRange * interactRange;
        }

        private AuthorityResult BeginWireSubmission(int playerId, string stationId, out PlayerState player, out WireTask task, out GameManager gm)
        {
            task = null;
            gm = null;
            AuthorityResult fail;
            if (!TryResolvePlayer(playerId, out player, out gm, out fail)) return fail;
            if (!player.CanCompleteTasks) return AuthorityResult.Fail(AuthorityVerdict.WrongRole, "player cannot complete tasks");
            if (!IsTaskWindowOpen(gm)) return AuthorityResult.Fail(AuthorityVerdict.WrongPhase, "round or day cycle is closed");

            task = FindStation(stationId) as WireTask;
            if (task == null) return AuthorityResult.Fail(AuthorityVerdict.InvalidStation, $"no WireTask with stationId '{stationId}'");
            if (player.Tasks == null) return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "player has no task progress");
            if (player.Tasks.HasCompleted(task.StationId)) return AuthorityResult.Fail(AuthorityVerdict.AlreadyDone, "station already completed");
            if (!InRange(player, task.transform.position)) return AuthorityResult.Fail(AuthorityVerdict.OutOfRange, "player out of interaction range");
            return AuthorityResult.Success;
        }

        private static AuthorityResult CompleteWire(PlayerState player, WireTask task, GameManager gm)
        {
            // WireTask.CompleteBy returns void; verify the credit landed via the per-player completed set.
            task.CompleteBy(player);
            if (!player.Tasks.HasCompleted(task.StationId))
            {
                return AuthorityResult.Fail(AuthorityVerdict.PreconditionFailed, "CompleteBy did not record completion");
            }

            gm.EvaluateOutcome();
            return AuthorityResult.Success;
        }

        private static bool MatchesServerMapping(WireTask task, int[] slotToWireIndex)
        {
            if (task == null || slotToWireIndex == null) return false;
            int count = task.WireCount;
            if (slotToWireIndex.Length != count) return false;
            for (int slot = 0; slot < count; slot++)
            {
                if (slotToWireIndex[slot] != task.GetRightWireIndexAtSlot(slot)) return false;
            }
            return true;
        }

        private static bool AreAdjacent(VentNode from, VentNode to)
        {
            if (from == null || to == null || ReferenceEquals(from, to)) return false;
            IReadOnlyList<VentNode> links = from.Connections;
            if (links == null) return false;
            for (int i = 0; i < links.Count; i++)
            {
                if (ReferenceEquals(links[i], to)) return true;
            }
            return false;
        }

        // --- Scene lookups (lazy caches; rescanned on a miss because stations can be added at runtime) ---

        private TaskStation FindStation(string stationKey)
        {
            if (string.IsNullOrEmpty(stationKey)) return null;

            TaskStation station;
            if (stationsByKey.TryGetValue(stationKey, out station) && station != null) return station;

            RefreshStations();
            if (stationsByKey.TryGetValue(stationKey, out station) && station != null) return station;
            return null;
        }

        private void RefreshStations()
        {
            stationsByKey.Clear();
            TaskStation[] stations = UnityEngine.Object.FindObjectsOfType<TaskStation>(true);
            for (int i = 0; i < stations.Length; i++)
            {
                TaskStation station = stations[i];
                if (station == null) continue;
                string key = station.StationId;
                if (string.IsNullOrEmpty(key)) continue;
                // First registered wins; duplicate ids are an authoring error handled by the scene validator.
                if (!stationsByKey.ContainsKey(key)) stationsByKey.Add(key, station);
            }
        }

        private FruitTree FindExpectedFruitTree(int step, int treeIndex)
        {
            FruitTaskManager manager = FruitTaskManager.Instance;
            if (manager == null) return null;

            FruitTree tree;
            if (fruitTreesByIndex.TryGetValue(treeIndex, out tree) && tree != null && manager.IsExpectedTree(step, tree))
            {
                return tree;
            }

            // Miss or duplicate-index mismatch: rescan the scene so the planned instance is the one found.
            RefreshFruitTrees();
            if (fruitTreesByIndex.TryGetValue(treeIndex, out tree) && tree != null && manager.IsExpectedTree(step, tree))
            {
                return tree;
            }

            FruitTree[] trees = UnityEngine.Object.FindObjectsOfType<FruitTree>(true);
            for (int i = 0; i < trees.Length; i++)
            {
                FruitTree candidate = trees[i];
                if (candidate != null && candidate.TreeIndex == treeIndex && manager.IsExpectedTree(step, candidate))
                {
                    fruitTreesByIndex[treeIndex] = candidate;
                    return candidate;
                }
            }
            return null;
        }

        private void RefreshFruitTrees()
        {
            fruitTreesByIndex.Clear();
            FruitTree[] trees = UnityEngine.Object.FindObjectsOfType<FruitTree>(true);
            for (int i = 0; i < trees.Length; i++)
            {
                FruitTree tree = trees[i];
                if (tree == null) continue;
                if (!fruitTreesByIndex.ContainsKey(tree.TreeIndex)) fruitTreesByIndex.Add(tree.TreeIndex, tree);
            }
        }

        private ItemPickup FindPickup(string pickupId)
        {
            if (string.IsNullOrEmpty(pickupId)) return null;

            ItemPickup pickup;
            if (pickupsByName.TryGetValue(pickupId, out pickup) && pickup != null) return pickup;

            RefreshPickups();
            if (pickupsByName.TryGetValue(pickupId, out pickup) && pickup != null) return pickup;
            return null;
        }

        private void RefreshPickups()
        {
            pickupsByName.Clear();
            ItemPickup[] pickups = UnityEngine.Object.FindObjectsOfType<ItemPickup>(true);
            for (int i = 0; i < pickups.Length; i++)
            {
                ItemPickup pickup = pickups[i];
                if (pickup == null) continue;
                // ItemPickup has no serialized id; the GameObject name is the wire key (could not be changed on the existing file).
                if (!pickupsByName.ContainsKey(pickup.name)) pickupsByName.Add(pickup.name, pickup);
            }
        }
    }
}
