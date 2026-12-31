using System;
using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Global round coordinator: player registry, win conditions and round reset.
    /// Holds NO per-player state — every player's role, risk, tasks and inventory live on PlayerState.
    /// Debug: F5 resets the round (roles, progress, contamination, day cycle).
    /// </summary>
    public class GameManager : MonoBehaviour
    {
        public static GameManager Instance { get; private set; }

        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private bool enableDebugRestart = true;
        [SerializeField] private KeyCode debugRestartKey = KeyCode.F5;
        [Tooltip("Deal one CursedImposter bot each round (rotates through the bots). The local player stays Healthy unless F2 cycles them.")]
        [SerializeField] private bool dealOneBotImposter = true;

        private readonly List<PlayerState> players = new List<PlayerState>();
        private readonly List<PlayerState> dealBuffer = new List<PlayerState>(6);
        private bool isRestarting;
        private bool pendingEvaluate;
        private bool pendingCycleRestart;
        private bool rolesDealt;
        private int dealRotation;

        public GameOutcome Outcome { get; private set; } = GameOutcome.None;
        public bool IsRoundOver => Outcome != GameOutcome.None;
        /// <summary>True while RestartRound is resetting players, stations and the cycle (bots must not act mid-reset).</summary>
        public bool IsRestarting => isRestarting;
        public DayCycleManager DayCycle => dayCycle;
        public IReadOnlyList<PlayerState> Players => players;
        /// <summary>The player holding CursedImposter this round (null before the reveal / before the deal).</summary>
        public PlayerState CurrentImposter { get; private set; }

        /// <summary>(outcome)</summary>
        public event Action<GameOutcome> OutcomeChanged;
        public event Action<PlayerState> PlayerRegistered;
        public event Action<PlayerState> PlayerUnregistered;
        /// <summary>Raised once at the end of RestartRound, after every player/station/manager reset and Outcome is back to None.</summary>
        public event Action RoundRestarted;

        private void Awake()
        {
            Instance = this;
            if (dayCycle == null) dayCycle = GetComponent<DayCycleManager>();
            if (dayCycle != null) dayCycle.CycleCompleted += HandleCycleCompleted;
        }

        private void OnDestroy()
        {
            if (dayCycle != null) dayCycle.CycleCompleted -= HandleCycleCompleted;
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            // Debug F5 reset: gated behind the debug-command gate so it never fires in a networked session
            // or a shipping build. The local player issues it through the authority as a rate-limited request.
            if (!enableDebugRestart || !DebugCommandGate.AllowDebugHotkeys || PauseMenu.IsPaused) return;
            if (Input.GetKeyDown(debugRestartKey))
            {
                PlayerState local = PlayerState.LocalPlayer;
                if (local != null)
                {
                    AuthorityResult result = GameAuthority.Current.RequestRestart(local.PlayerId);
                    if (result.IsOk) Debug.Log("[GameManager] Round reset (F5).");
                }
            }
        }

        public void RegisterPlayer(PlayerState player)
        {
            if (player == null || players.Contains(player)) return;

            players.Add(player);
            player.TaskProgressChanged += HandlePlayerChanged;
            player.RoleChanged += HandleRoleChanged;
            PlayerRegistered?.Invoke(player);
            // Defer to LateUpdate: every Start() registers before any evaluation, so a partial
            // roster (e.g. Infected + Cursed registered before a third Healthy player) cannot
            // award CursedWon on the first frame (audit A02 finding 3).
            pendingEvaluate = true;
        }

        public void UnregisterPlayer(PlayerState player)
        {
            if (player == null) return;
            if (!players.Remove(player)) return;

            player.TaskProgressChanged -= HandlePlayerChanged;
            player.RoleChanged -= HandleRoleChanged;
            PlayerUnregistered?.Invoke(player);
            // Removing a player can change whether a win condition holds (audit A02 finding 2).
            // Skip during teardown (last player leaving or scene unloading) so no stinger fires over unload.
            if (!isRestarting && players.Count > 0 && gameObject.scene.isLoaded) EvaluateOutcome();
        }

        private void LateUpdate()
        {
            // Day 7 cycle completion is deferred out of DayCycleManager.AdvancePhase so the restart's
            // RestartCycle call runs outside the advancing guard (no queued double reset).
            if (pendingCycleRestart)
            {
                pendingCycleRestart = false;
                if (!isRestarting && Outcome == GameOutcome.None)
                {
                    // Loop mode already reset the cycle to Day 1 Morning before raising CycleCompleted.
                    bool cycleAlreadyReset = dayCycle != null && dayCycle.IsAtRoundStart;
                    RestartRound(cycleAlreadyReset);
                }
            }

            DealRolesIfNeeded();

            if (!pendingEvaluate) return;
            pendingEvaluate = false;
            EvaluateOutcome();
        }

        /// <summary>
        /// Hands the CursedImposter role to one bot once per round, rotating through the non-local roster.
        /// Runs after every Start() has registered and after RestartRound reset all players to Healthy.
        /// </summary>
        private void DealRolesIfNeeded()
        {
            if (rolesDealt || !dealOneBotImposter || isRestarting || Outcome != GameOutcome.None) return;
            if (players.Count == 0) return;
            // RoundFlowDirector holds the role deal until every student finished their first task.
            if (RoundFlowDirector.OpeningInProgress) return;
            DealImposterNow();
        }

        /// <summary>
        /// Deals the CursedImposter role now: one bot by default (rotating through the non-local roster),
        /// or the local player when chosen in the waiting lobby (LobbySession.PreferLocalInfected).
        /// Returns the player who got the role, or null when no eligible Healthy player exists.
        /// </summary>
        public PlayerState DealImposterNow()
        {
            // Networked client replica: the host owns role dealing; clients mirror the host's role state.
            if (NetcodeStateSync.IsClientReplica) return null;
            if (!dealOneBotImposter)
            {
                rolesDealt = true;
                return null;
            }
            if (rolesDealt)
            {
                return CurrentImposter;
            }
            rolesDealt = true;
            if (players.Count == 0) return null;

            if (LobbySession.PreferLocalInfected)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    PlayerState player = players[i];
                    if (player != null && player.IsLocalPlayer && player.IsAlive && player.Role == PlayerRole.Healthy)
                    {
                        player.SetRole(PlayerRole.CursedImposter);
                        CurrentImposter = player;
                        Debug.Log("[GameManager] Role deal: local player is the CursedImposter (lobby choice).");
                        return player;
                    }
                }
            }

            dealBuffer.Clear();
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState candidate = players[i];
                if (candidate != null && !candidate.IsLocalPlayer && candidate.IsAlive && candidate.Role == PlayerRole.Healthy)
                {
                    dealBuffer.Add(candidate);
                }
            }
            if (dealBuffer.Count == 0) return null;

            dealBuffer.Sort((a, b) => a.PlayerId.CompareTo(b.PlayerId));
            PlayerState cursed = dealBuffer[dealRotation % dealBuffer.Count];
            dealRotation++;
            cursed.SetRole(PlayerRole.CursedImposter);
            CurrentImposter = cursed;
            Debug.Log($"[GameManager] Role deal: {cursed.DisplayName} is the CursedImposter.");
            return cursed;
        }

        private void HandlePlayerChanged(PlayerState player)
        {
            if (isRestarting) return;
            EvaluateOutcome();
        }

        private void HandleRoleChanged(PlayerState player, PlayerRole previous, PlayerRole next)
        {
            if (isRestarting) return;
            EvaluateOutcome();
        }

        // Day 7 Meeting finished with no outcome: close the unfinished round (V10 R1).
        // Deferred to LateUpdate so RestartRound runs after DayCycleManager.AdvancePhase clears isAdvancing.
        private void HandleCycleCompleted(int lastDay)
        {
            if (isRestarting || Outcome != GameOutcome.None) return;
            pendingCycleRestart = true;
        }

        /// <summary>
        /// Client replica: applies the host's authoritative match outcome. The client never evaluates win
        /// conditions itself while connected to a host.
        /// </summary>
        public void ApplyNetworkOutcome(GameOutcome outcome)
        {
            if (!NetcodeStateSync.IsClientReplica) return;
            SetOutcome(outcome);
        }

        /// <summary>Server-side style evaluation of both win conditions. Safe to call any time.</summary>
        public void EvaluateOutcome()
        {
            if (isRestarting) return;
            // Networked client replica: the host owns win/lose evaluation; outcome arrives via ApplyNetworkOutcome.
            if (NetcodeStateSync.IsClientReplica) return;
            if (Outcome != GameOutcome.None) return;
            // No win/lose can settle before the infected role is revealed.
            if (RoundFlowDirector.OpeningInProgress) return;

            // Crew win: any living survivor completed their required tasks.
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState player = players[i];
                if (player != null && player.IsSurvivor && player.Tasks != null && player.Tasks.HasMetGoal)
                {
                    SetOutcome(GameOutcome.CrewWon);
                    return;
                }
            }

            // Cursed win: at least 2 living players, everyone alive is Infected or the Cursed,
            // with at least one converted Infected and one Cursed present.
            int alive = 0;
            int infected = 0;
            int cursed = 0;
            bool allConverted = true;

            for (int i = 0; i < players.Count; i++)
            {
                PlayerState player = players[i];
                if (player == null || !player.IsAlive) continue;

                alive++;
                if (player.Role == PlayerRole.Infected) infected++;
                if (player.Role == PlayerRole.CursedImposter) cursed++;

                if (player.Role != PlayerRole.Infected && player.Role != PlayerRole.CursedImposter)
                {
                    allConverted = false;
                }
            }

            if (alive >= 2 && allConverted && infected >= 1 && cursed >= 1)
            {
                SetOutcome(GameOutcome.CursedWon);
            }
        }

        private void SetOutcome(GameOutcome outcome)
        {
            if (Outcome == outcome) return;
            Outcome = outcome;
            OutcomeChanged?.Invoke(outcome);
            if (outcome == GameOutcome.CrewWon) Sfx.Play(SfxId.WinStinger);
            else if (outcome == GameOutcome.CursedWon) Sfx.Play(SfxId.LoseStinger);
            Debug.Log($"[GameManager] Outcome: {outcome}");
        }

        /// <summary>Resets global and per-player state for another round without reloading the scene.</summary>
        public void RestartRound()
        {
            RestartRound(false);
        }

        private void RestartRound(bool skipCycleReset)
        {
            // Re-entry guard (D17 E7): a reset listener calling RestartRound again must not nest a second reset.
            if (isRestarting) return;

            // An explicit restart consumes any deferred day-wrap restart queued for this frame; without this
            // an F5 on the same frame as the Day 7 wrap would fire RoundRestarted twice (2026-12 review).
            pendingCycleRestart = false;
            isRestarting = true;
            try
            {
                // D11: hard resume first so no reset step can run or strand under pause (V02 F3).
                PauseMenu.ForceResumeIfOpen();

                CodeTaskPanel[] codePanels = FindObjectsOfType<CodeTaskPanel>(true);
                for (int i = 0; i < codePanels.Length; i++)
                {
                    if (codePanels[i] != null) codePanels[i].ForceClose();
                }

                WirePanel[] wirePanels = FindObjectsOfType<WirePanel>(true);
                for (int i = 0; i < wirePanels.Length; i++)
                {
                    if (wirePanels[i] != null) wirePanels[i].ForceClose();
                }

                PlayerVentController[] vents = FindObjectsOfType<PlayerVentController>(true);
                for (int i = 0; i < vents.Length; i++)
                {
                    if (vents[i] != null) vents[i].ForceExitImmediate();
                }

                // Abort in-progress holds/targets/prompts so a mid-hold F5 cannot finish into the new round (audit A02 finding 1).
                PlayerInteractor[] interactors = FindObjectsOfType<PlayerInteractor>(true);
                for (int i = 0; i < interactors.Length; i++)
                {
                    if (interactors[i] != null) interactors[i].ResetForRound();
                }

                // Drop any open meeting/vote session before the cycle restarts (its PhaseChanged also ends the session).
                VotingManager voting = VotingManager.Instance;
                if (voting == null) voting = FindObjectOfType<VotingManager>();
                if (voting != null) voting.ResetForRound();

                // A looped DayCycle already sits on Day 1 Morning when CycleCompleted fires; restarting it
                // again would emit a duplicate DayChanged/PhaseChanged pair for the same round boundary.
                if (dayCycle != null && !skipCycleReset) dayCycle.RestartCycle();

                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i] != null) players[i].ResetForNewRound();
                }

                rolesDealt = false;
                CurrentImposter = null;

                TaskStation[] stations = FindObjectsOfType<TaskStation>(true);
                for (int i = 0; i < stations.Length; i++)
                {
                    if (stations[i] != null) stations[i].ResetStationForRound();
                }

                ItemPickup[] pickups = FindObjectsOfType<ItemPickup>(true);
                for (int i = 0; i < pickups.Length; i++)
                {
                    if (pickups[i] != null) pickups[i].ResetForRound();
                }

                DiagnosticScanStation[] scanStations = FindObjectsOfType<DiagnosticScanStation>(true);
                for (int i = 0; i < scanStations.Length; i++)
                {
                    if (scanStations[i] != null) scanStations[i].ResetForRound();
                }

                SupplyChest[] chests = FindObjectsOfType<SupplyChest>(true);
                for (int i = 0; i < chests.Length; i++)
                {
                    if (chests[i] != null) chests[i].ResetForRound();
                }

                DataTaskManager data = DataTaskManager.Instance;
                if (data != null)
                {
                    data.RerollPlan();
                    PlayerDataTaskProgress[] dataProgress = FindObjectsOfType<PlayerDataTaskProgress>(true);
                    for (int i = 0; i < dataProgress.Length; i++)
                    {
                        if (dataProgress[i] != null) dataProgress[i].ApplyRequiredDownloads(data.RequiredDownloads);
                    }
                }

                FruitTaskManager fruit = FruitTaskManager.Instance;
                if (fruit != null) fruit.RerollOrder();

                SetOutcome(GameOutcome.None);
            }
            finally
            {
                isRestarting = false;
            }

            // Round-restart notifications run after every reset, before the fresh-round outcome evaluation (D03).
            RoundRestarted?.Invoke();

            // The fresh-round role deal runs on the next LateUpdate (after RoundRestarted listeners settled).
            pendingEvaluate = true;
            if (Outcome == GameOutcome.None) EvaluateOutcome();

            ControlsHelpHud[] helpHuds = FindObjectsOfType<ControlsHelpHud>(true);
            for (int i = 0; i < helpHuds.Length; i++)
            {
                if (helpHuds[i] != null) helpHuds[i].NotifyRoundStarted();
            }
        }
    }
}
