using System;
using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Opening flow for a school round: deploy every student into their own room, hand each one a first
    /// task, and only when all six first tasks are done deal the CursedImposter role and switch infected
    /// play on. Sits beside the approved rules without changing them: 7-day cycle (clock is held, then
    /// resumes), tasksRequired = 5, infection math, bots, F1/F2/F3/F5.
    ///
    /// When no director exists in the scene every static gate here reads as "unlocked" so older scenes
    /// keep their original behaviour.
    /// </summary>
    [DisallowMultipleComponent]
    public class RoundFlowDirector : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private GameManager gameManager;
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private PlayerControlLock controlLock;
        [SerializeField] private FirstTaskStation[] firstTaskStations = new FirstTaskStation[0];

        [Header("Deployment (index = playerId: 0 local, 1..5 bots)")]
        [SerializeField] private Vector3[] spawnPositions = new Vector3[0];
        [SerializeField] private float[] spawnYaws = new float[0];
        [SerializeField] private string[] roomNames = new string[0];

        [Header("Timing")]
        [Tooltip("Seconds the black deploy card holds before the first task is handed out.")]
        [SerializeField] private float deploySeconds = 2.4f;

        private readonly Dictionary<int, bool> firstTaskDone = new Dictionary<int, bool>(8);
        private bool pendingBegin;
        private float deployTimer;
        private bool holdingDayCycle;
        private bool autoAdvanceBeforeHold;

        // Networked client replica: host owns stage transitions, first-task ledger, reveal and outcome.
        // The replica never runs BeginDeployment locally; it mirrors ApplyNetworkState snapshots and only
        // performs local presentation (control lock, own-spawn teleport, station visuals, HUD events).
        private bool clientReplica;
        private bool clientStateApplied;

        public static RoundFlowDirector Instance { get; private set; }

        public RoundFlowStage Stage { get; private set; } = RoundFlowStage.Deploying;
        public bool IsRevealed => Stage == RoundFlowStage.Revealed;
        public int FirstTasksTotal => firstTaskStations != null ? firstTaskStations.Length : 0;
        public int FirstTasksCompleted { get; private set; }
        public float DeploySeconds => Mathf.Max(0.1f, deploySeconds);
        public float DeploySecondsRemaining => Mathf.Max(0f, deployTimer);
        /// <summary>The player who holds the CursedImposter role after the reveal (null before reveal).</summary>
        public PlayerState Imposter { get; private set; }

        /// <summary>(new stage)</summary>
        public event Action<RoundFlowStage> StageChanged;
        /// <summary>(player who finished their first task)</summary>
        public event Action<PlayerState> FirstTaskCompleted;
        /// <summary>(the player dealt CursedImposter, or null when no deal happened)</summary>
        public event Action<PlayerState> InfectedRevealed;

        /// <summary>True unless a director exists and the infected role has not been revealed yet.</summary>
        public static bool AbilitiesUnlocked => Instance == null || Instance.IsRevealed;

        /// <summary>True while a director exists and the round is still in its opening phase.</summary>
        public static bool OpeningInProgress => Instance != null && !Instance.IsRevealed;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            if (gameManager == null) gameManager = GameManager.Instance;
            if (dayCycle == null && gameManager != null) dayCycle = gameManager.DayCycle;
            if (dayCycle == null) dayCycle = DayCycleManager.Instance;
            if (controlLock == null && PlayerState.LocalPlayer != null)
            {
                controlLock = PlayerState.LocalPlayer.GetComponent<PlayerControlLock>();
            }
            if (gameManager != null) gameManager.RoundRestarted += HandleRoundRestarted;

            clientReplica = NetcodeStateSync.IsClientReplica;
            if (clientReplica)
            {
                // Host-only round flow: no local deployment, station reset, bot timing or role deal.
                pendingBegin = false;
                Debug.Log("[RoundFlow] Client replica: host owns deployment/first-task/reveal; local RoundFlowDirector simulation suppressed.");
                return;
            }

            Debug.Log($"[RoundFlow] Entry: {(LobbySession.LaunchedFromLobby ? "from waiting lobby" : "direct school scene")}.");
            pendingBegin = true;
        }

        private void OnDestroy()
        {
            if (gameManager != null) gameManager.RoundRestarted -= HandleRoundRestarted;
            if (holdingDayCycle && dayCycle != null) dayCycle.AutoAdvance = autoAdvanceBeforeHold;
            holdingDayCycle = false;
            if (Instance == this) Instance = null;
        }

        private void HandleRoundRestarted()
        {
            // RestartRound fires after every player and station reset. Roles are back to startingRole
            // (Healthy), so the opening flow runs again from the top on the next LateUpdate.
            Stage = RoundFlowStage.Deploying;
            Imposter = null;
            pendingBegin = true;
        }

        private void LateUpdate()
        {
            if (clientReplica) return;
            if (pendingBegin)
            {
                pendingBegin = false;
                BeginDeployment();
                return;
            }

            if (Stage == RoundFlowStage.Deploying)
            {
                deployTimer -= Time.deltaTime;
                if (deployTimer <= 0f) BeginFirstTasks();
            }
        }

        // ------------------------------------------------------------------ networked client replica

        /// <summary>
        /// Client replica: mirrors the host's authoritative opening/round flow snapshot. Rebuilds the
        /// first-task ledger and station visuals from the completed player ids, switches stage, and on a
        /// fresh Deploying snapshot teleports the local player to its host-issued spawn slot and holds input
        /// until FirstTasks. Raises the same StageChanged / InfectedRevealed events the local host path does.
        /// </summary>
        public void ApplyNetworkState(int networkStage, int networkFirstTasksCompleted, int[] completedPlayerIds,
            int infectedPlayerId, float deployRemaining)
        {
            if (!clientReplica) return;

            RoundFlowStage nextStage = (RoundFlowStage)Mathf.Clamp(networkStage, (int)RoundFlowStage.Deploying, (int)RoundFlowStage.Revealed);
            bool firstEntry = !clientStateApplied;
            bool stageChanged = nextStage != Stage;
            clientStateApplied = true;

            // First-task ledger + station visuals are rebuilt from the host array, so a missed snapshot can
            // never leave stale "done" flags on the replica.
            firstTaskDone.Clear();
            int completedCount = 0;
            if (firstTaskStations != null)
            {
                for (int i = 0; i < firstTaskStations.Length; i++)
                {
                    FirstTaskStation station = firstTaskStations[i];
                    if (station == null) continue;
                    bool done = completedPlayerIds != null && ContainsId(completedPlayerIds, station.AssignedPlayerId);
                    firstTaskDone[station.AssignedPlayerId] = done;
                    station.SetCompleted(done);
                    if (done) completedCount++;
                }
            }
            FirstTasksCompleted = Mathf.Clamp(networkFirstTasksCompleted > 0 ? networkFirstTasksCompleted : completedCount, 0, FirstTasksTotal);
            deployTimer = Mathf.Max(0f, deployRemaining);

            if (nextStage == RoundFlowStage.Revealed && infectedPlayerId >= 0)
            {
                PlayerState resolved = FindPlayerById(infectedPlayerId);
                if (resolved != null) Imposter = resolved;
            }

            if (!firstEntry && !stageChanged) return;

            Stage = nextStage;
            if (nextStage == RoundFlowStage.Deploying)
            {
                Imposter = null;
                if (controlLock == null && PlayerState.LocalPlayer != null)
                {
                    controlLock = PlayerState.LocalPlayer.GetComponent<PlayerControlLock>();
                }
                if (controlLock != null) controlLock.Acquire(this, ControlLockFlags.ModalTask);
                TeleportLocalReplica();
                Sfx.Play(SfxId.VentTravel, 0.75f, 0.78f);
            }
            else
            {
                if (controlLock != null) controlLock.Release(this);
                if (nextStage == RoundFlowStage.FirstTasks)
                {
                    Sfx.Play(SfxId.UiOpen, 0.7f, 1.1f);
                }
                else if (nextStage == RoundFlowStage.Revealed)
                {
                    Sfx.Play(SfxId.ContaminationStab, 0.9f);
                }
            }

            Debug.Log($"[RoundFlow] Client replica stage -> {Stage} (first tasks {FirstTasksCompleted}/{FirstTasksTotal}).");
            StageChanged?.Invoke(Stage);
            if (nextStage == RoundFlowStage.Revealed) InfectedRevealed?.Invoke(Imposter);
        }

        /// <summary>Host helper: copies the player ids whose first task the host has accepted.</summary>
        public void CopyCompletedPlayerIds(List<int> buffer)
        {
            if (buffer == null) return;
            buffer.Clear();
            if (firstTaskStations == null) return;
            for (int i = 0; i < firstTaskStations.Length; i++)
            {
                FirstTaskStation station = firstTaskStations[i];
                if (station == null) continue;
                if (IsFirstTaskDone(station.AssignedPlayerId)) buffer.Add(station.AssignedPlayerId);
            }
        }

        private static bool ContainsId(int[] ids, int value)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                if (ids[i] == value) return true;
            }
            return false;
        }

        private static PlayerState FindPlayerById(int playerId)
        {
            if (playerId < 0) return null;
            GameManager gm = GameManager.Instance;
            if (gm != null)
            {
                IReadOnlyList<PlayerState> players = gm.Players;
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i] != null && players[i].PlayerId == playerId) return players[i];
                }
            }
            PlayerState local = PlayerState.LocalPlayer;
            return local != null && local.PlayerId == playerId ? local : null;
        }

        private void TeleportLocalReplica()
        {
            PlayerState local = PlayerState.LocalPlayer;
            if (local == null || spawnPositions == null || spawnPositions.Length == 0) return;
            int id = local.PlayerId;
            NetcodeStateSync sync = NetcodeStateSync.Instance;
            if (sync != null && sync.OwnPlayerId >= 0) id = sync.OwnPlayerId;
            int index = Mathf.Clamp(id, 0, spawnPositions.Length - 1);
            float yaw = spawnYaws != null && spawnYaws.Length > 0
                ? spawnYaws[Mathf.Clamp(index, 0, spawnYaws.Length - 1)]
                : 0f;
            TeleportLocal(local, spawnPositions[index], yaw);
        }

        // ------------------------------------------------------------------ stages

        private void BeginDeployment()
        {
            firstTaskDone.Clear();
            FirstTasksCompleted = 0;
            Imposter = null;
            for (int i = 0; i < firstTaskStations.Length; i++)
            {
                if (firstTaskStations[i] != null) firstTaskStations[i].ResetForRound();
            }

            bool configured = firstTaskStations.Length > 0 && spawnPositions.Length > 0 && gameManager != null;
            if (!configured)
            {
                // Misconfigured or legacy scene: never leave the round stuck in the opening phase.
                Debug.LogWarning("[RoundFlow] Missing first-task stations or spawn slots; skipping to reveal.", this);
                Stage = RoundFlowStage.Revealed;
                if (gameManager != null) GameAuthority.Current.DealRole();
                StageChanged?.Invoke(Stage);
                return;
            }

            HoldDayCycle();
            TeleportRoster();

            if (controlLock != null) controlLock.Acquire(this, ControlLockFlags.ModalTask);
            deployTimer = DeploySeconds;
            Stage = RoundFlowStage.Deploying;
            Sfx.Play(SfxId.VentTravel, 0.75f, 0.78f);
            Debug.Log($"[RoundFlow] Deploying {FirstTasksTotal} students to separate rooms.");
            StageChanged?.Invoke(Stage);
        }

        private void BeginFirstTasks()
        {
            if (controlLock != null) controlLock.Release(this);
            Stage = RoundFlowStage.FirstTasks;
            Sfx.Play(SfxId.UiOpen, 0.7f, 1.1f);
            Debug.Log("[RoundFlow] First tasks handed out. Infected role stays hidden until all six are done.");
            StageChanged?.Invoke(Stage);
        }

        /// <summary>Called by FirstTaskStation (local player) and BotMind (bots) when a room task is finished.</summary>
        public void NotifyFirstTaskCompleted(PlayerState player)
        {
            if (player == null || Stage != RoundFlowStage.FirstTasks) return;
            int id = player.PlayerId;
            bool already;
            if (firstTaskDone.TryGetValue(id, out already) && already) return;

            firstTaskDone[id] = true;
            FirstTasksCompleted = CountCompleted();
            FirstTaskStation station = StationFor(id);
            if (station != null) station.SetCompleted(true);

            Sfx.Play(SfxId.TaskComplete, 0.85f);
            Debug.Log($"[RoundFlow] First task complete: {player.DisplayName} ({FirstTasksCompleted}/{FirstTasksTotal}).");
            FirstTaskCompleted?.Invoke(player);

            if (AllFirstTasksDone()) RevealInfected();
        }

        private void RevealInfected()
        {
            if (controlLock != null) controlLock.Release(this);
            Stage = RoundFlowStage.Revealed;
            ReleaseDayCycle();

            PlayerState imposter = null;
            if (gameManager != null && GameAuthority.Current.DealRole().IsOk) imposter = gameManager.CurrentImposter;
            Imposter = imposter;
            Sfx.Play(SfxId.ContaminationStab, 0.9f);
            Debug.Log($"[RoundFlow] All first tasks complete. Infected revealed: {(imposter != null ? imposter.DisplayName : "none")}.");
            StageChanged?.Invoke(Stage);
            InfectedRevealed?.Invoke(imposter);
        }

        // ------------------------------------------------------------------ queries

        public FirstTaskStation StationFor(int playerId)
        {
            if (firstTaskStations == null) return null;
            for (int i = 0; i < firstTaskStations.Length; i++)
            {
                FirstTaskStation station = firstTaskStations[i];
                if (station != null && station.AssignedPlayerId == playerId) return station;
            }
            return null;
        }

        public bool IsFirstTaskDone(int playerId)
        {
            bool done;
            return firstTaskDone.TryGetValue(playerId, out done) && done;
        }

        public bool IsFirstTaskDone(PlayerState player)
        {
            return player != null && IsFirstTaskDone(player.PlayerId);
        }

        /// <summary>Regular stations (the 5-credit task system) stay locked until the player's own first task is done.</summary>
        public bool CanUseRegularTasks(PlayerState player)
        {
            if (Stage == RoundFlowStage.Revealed) return true;
            if (player == null || Stage != RoundFlowStage.FirstTasks) return false;
            return IsFirstTaskDone(player.PlayerId);
        }

        public string RoomNameFor(int playerId)
        {
            if (roomNames == null || roomNames.Length == 0) return "ROOM";
            int index = Mathf.Clamp(playerId, 0, roomNames.Length - 1);
            return string.IsNullOrEmpty(roomNames[index]) ? "ROOM" : roomNames[index];
        }

        private bool AllFirstTasksDone()
        {
            if (firstTaskStations.Length == 0) return false;
            for (int i = 0; i < firstTaskStations.Length; i++)
            {
                FirstTaskStation station = firstTaskStations[i];
                if (station == null) continue;
                bool done;
                if (!firstTaskDone.TryGetValue(station.AssignedPlayerId, out done) || !done) return false;
            }
            return true;
        }

        private int CountCompleted()
        {
            int count = 0;
            for (int i = 0; i < firstTaskStations.Length; i++)
            {
                FirstTaskStation station = firstTaskStations[i];
                if (station == null) continue;
                bool done;
                if (firstTaskDone.TryGetValue(station.AssignedPlayerId, out done) && done) count++;
            }
            return count;
        }

        // ------------------------------------------------------------------ helpers

        private void HoldDayCycle()
        {
            if (dayCycle == null || holdingDayCycle) return;
            autoAdvanceBeforeHold = dayCycle.AutoAdvance;
            dayCycle.AutoAdvance = false;
            holdingDayCycle = true;
        }

        private void ReleaseDayCycle()
        {
            if (dayCycle == null) return;
            // Resume the clock; if nobody held it, make sure it runs for the reveal.
            bool resume = holdingDayCycle ? autoAdvanceBeforeHold : true;
            dayCycle.AutoAdvance = resume;
            holdingDayCycle = false;
        }

        private void TeleportRoster()
        {
            IReadOnlyList<PlayerState> players = gameManager.Players;
            for (int i = 0; i < players.Count; i++)
            {
                PlayerState player = players[i];
                if (player == null) continue;
                int index = Mathf.Clamp(player.PlayerId, 0, spawnPositions.Length - 1);
                Vector3 position = spawnPositions[index];
                float yaw = spawnYaws != null && spawnYaws.Length > 0
                    ? spawnYaws[Mathf.Clamp(index, 0, spawnYaws.Length - 1)]
                    : 0f;

                if (player.IsLocalPlayer)
                {
                    TeleportLocal(player, position, yaw);
                }
                else
                {
                    BotController bot = player.GetComponent<BotController>();
                    if (bot == null) continue;
                    bot.SetVenting(false);
                    bot.ClearFace();
                    bot.SetWorking(false);
                    bot.TeleportTo(position);
                    bot.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                }
            }
        }

        private static void TeleportLocal(PlayerState player, Vector3 position, float yaw)
        {
            CharacterController controller = player.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = false;
            player.transform.position = position;
            player.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (controller != null) controller.enabled = true;

            FirstPersonController fps = player.GetComponent<FirstPersonController>();
            if (fps != null) fps.SyncLookFromTransform();
        }
    }
}
