using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Natural-player brain for one bot. Owns the shared action gate (pause, meeting, round over,
    /// round restart, finished cycle), drives task work through BotTaskAgent or waypoint wandering,
    /// keeps a suspicion ledger fed only by observable events (witnessed contamination, witnessed
    /// infection that converted a target), calls an emergency meeting on strong evidence, and votes
    /// from evidence, bandwagon and per-bot temperament. Never reads another player's Role.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BotMind : MonoBehaviour
    {
        private const int MaxTrackedPlayers = 16;
        private const float SuspicionDecayPerSecond = 0.012f;
        private const float MaxSuspicion = 3f;
        private const float WitnessRange = 6.5f;
        private const float InfectionWitnessRange = 7f;
        private const float EvidenceVoteThreshold = 0.6f;
        private const float LateSuspicionThreshold = 0.35f;
        private const int MaxBotEmergencyCallsPerRound = 1;
        private const float EmergencyCallChance = 0.65f;
        private const float EmergencyCallDelay = 2.5f;

        private static int botEmergencyCallsThisRound;
        private static readonly int WorldLosMask = Physics.DefaultRaycastLayers;

        private PlayerState state;
        private BotController controller;
        private BotTaskAgent taskAgent;
        private BotSaboteur saboteur;
        private GameManager gameManager;
        private VotingManager voting;
        private DayCycleManager dayCycle;

        private readonly float[] suspicion = new float[MaxTrackedPlayers];
        private int wanderIndex;
        private float pauseRemaining;
        private bool subscribed;

        private bool meetingSeen;
        private bool ballotCast;
        private float meetingStartTime;
        private float earlyVoteDelay;
        private float lateVoteDelay;
        private int voteStage;
        private float retryAt;

        private float pendingEmergencyCall;

        // Opening flow (RoundFlowDirector): one first task in the bot's deployment room before the reveal.
        private FirstTaskStation firstTaskStation;
        private int firstTaskPhase; // 0 = choose/go, 1 = walking, 2 = working, 3 = done
        private float firstTaskTimer;
        private float firstTaskWorkDuration;

        public void Bind(PlayerState playerState, BotController botController)
        {
            state = playerState;
            controller = botController;
            taskAgent = new BotTaskAgent(playerState, botController);
            saboteur = new BotSaboteur(playerState, botController);
        }

        /// <summary>Drops an in-flight vent trip when the bot loses the Cursed role outside a round reset.</summary>
        public void CancelSabotageVent()
        {
            if (saboteur != null) saboteur.CancelVent();
        }

        /// <summary>Clears in-flight decisions when the bot returns from Exiled outside a round reset.</summary>
        public void NotifyRevived()
        {
            if (taskAgent != null) taskAgent.Reset();
            if (saboteur != null) saboteur.NotifyRevived();
            meetingSeen = false;
            ballotCast = false;
            voteStage = 0;
            pendingEmergencyCall = 0f;
        }

        private void Start()
        {
            SyncServices();
            if (gameManager != null)
            {
                gameManager.RoundRestarted += HandleRoundRestarted;
                subscribed = true;
            }
            TaskStation.AnyContaminated += HandleAnyContaminated;
            ProximityInfection.InfectionApplied += HandleInfectionApplied;

            Vector3[] waypoints = controller != null ? controller.Waypoints : null;
            wanderIndex = waypoints != null && waypoints.Length > 1 ? 1 : 0;
            pauseRemaining = 0f;
        }

        private void OnDestroy()
        {
            if (subscribed && gameManager != null) gameManager.RoundRestarted -= HandleRoundRestarted;
            subscribed = false;
            TaskStation.AnyContaminated -= HandleAnyContaminated;
            ProximityInfection.InfectionApplied -= HandleInfectionApplied;
        }

        private void SyncServices()
        {
            if (gameManager == null) gameManager = GameManager.Instance;
            if (voting == null) voting = VotingManager.Instance != null ? VotingManager.Instance : FindObjectOfType<VotingManager>();
            if (dayCycle == null)
            {
                dayCycle = DayCycleManager.Instance;
                if (dayCycle == null && gameManager != null) dayCycle = gameManager.DayCycle;
            }
            if (!subscribed && gameManager != null)
            {
                gameManager.RoundRestarted += HandleRoundRestarted;
                subscribed = true;
            }
        }

        private void HandleRoundRestarted()
        {
            botEmergencyCallsThisRound = 0;
            if (taskAgent != null) taskAgent.Reset();
            if (saboteur != null) saboteur.Reset();
            for (int i = 0; i < suspicion.Length; i++) suspicion[i] = 0f;
            Vector3[] waypoints = controller != null ? controller.Waypoints : null;
            wanderIndex = waypoints != null && waypoints.Length > 1 ? 1 : 0;
            pauseRemaining = 0f;
            meetingSeen = false;
            ballotCast = false;
            voteStage = 0;
            pendingEmergencyCall = 0f;
            ResetFirstTask();
        }

        private void ResetFirstTask()
        {
            firstTaskStation = null;
            firstTaskPhase = 0;
            firstTaskTimer = 0f;
            firstTaskWorkDuration = 0f;
        }

        // ------------------------------------------------------------------ tick

        public void Tick(float dt)
        {
            if (state == null || controller == null) return;
            // Networked client replica: bots are host-only; the client never runs bot cognition or relays.
            if (NetcodeStateSync.IsClientReplica)
            {
                if (controller.HasGoal) controller.CancelGoal();
                controller.SetWorking(false);
                return;
            }
            SyncServices();

            DecaySuspicion(dt);
            TickVoting();

            bool canAct = state.IsAlive
                && !PauseMenu.IsPaused
                && (gameManager == null || (!gameManager.IsRoundOver && !gameManager.IsRestarting))
                && (voting == null || !voting.IsMeetingActive)
                && (dayCycle == null || (dayCycle.CurrentPhase != GamePhase.Meeting && !dayCycle.CycleFinished));

            if (!canAct)
            {
                if (controller.HasGoal) controller.CancelGoal();
                controller.SetWorking(false);
                controller.ClearFace();
                return;
            }

            // Opening flow: stand on the deployment spot, then walk to this bot's first-task station
            // and work it. Regular tasks, sabotage and meetings stay off until RoundFlowDirector reveals.
            RoundFlowDirector director = RoundFlowDirector.Instance;
            if (director != null && !director.IsRevealed)
            {
                TickOpening(director, dt);
                return;
            }

            if (state.Role == PlayerRole.CursedImposter && saboteur != null)
            {
                // Cursed bots run the sabotage loop (contaminate stations, then hunt Healthy players);
                // when nothing is available they fall back to the waypoint wander loop.
                if (taskAgent != null && taskAgent.HasActiveTarget) taskAgent.CancelActive();
                IReadOnlyList<PlayerState> roster = gameManager != null ? gameManager.Players : null;
                if (saboteur.Tick(dt, roster)) return;
                TickWander(dt);
                return;
            }

            if (!state.CanCompleteTasks)
            {
                // Exiled cannot act. Converted Infected bots keep working like crew via taskAgent below.
                if (taskAgent != null && taskAgent.HasActiveTarget) taskAgent.CancelActive();
                if (controller.HasGoal) controller.CancelGoal();
                controller.SetWorking(false);
                controller.ClearFace();
                return;
            }

            if (pendingEmergencyCall > 0f)
            {
                pendingEmergencyCall -= dt;
                if (pendingEmergencyCall <= 0f) TryCallEmergencyMeeting();
            }

            taskAgent.Tick(dt);
            if (taskAgent.HasActiveTarget || taskAgent.IsBusy) return;

            TickWander(dt);
        }

        private void TickOpening(RoundFlowDirector director, float dt)
        {
            if (director.Stage != RoundFlowStage.FirstTasks)
            {
                // Deploying (or transitioning): hold position, no goal, no work pose.
                if (controller.HasGoal) controller.CancelGoal();
                controller.SetWorking(false);
                controller.ClearFace();
                return;
            }

            if (director.IsFirstTaskDone(state.PlayerId))
            {
                if (controller.HasGoal) controller.CancelGoal();
                controller.SetWorking(false);
                if (firstTaskStation != null) controller.Face(firstTaskStation.LookPoint);
                return;
            }

            if (firstTaskStation == null || firstTaskStation.AssignedPlayerId != state.PlayerId)
            {
                firstTaskStation = director.StationFor(state.PlayerId);
                firstTaskPhase = 0;
                firstTaskTimer = 0f;
                if (firstTaskStation == null)
                {
                    // No station authored for this bot: never deadlock the reveal.
                    director.NotifyFirstTaskCompleted(state);
                    return;
                }
                firstTaskWorkDuration = 1.5f + 0.35f * Mathf.Abs(state.PlayerId % 5);
            }

            switch (firstTaskPhase)
            {
                case 0:
                    if (!controller.HasGoal && !controller.GoTo(firstTaskStation.UsePoint))
                    {
                        // Unreachable station: stand facing it and let the timer complete the task.
                        firstTaskPhase = 2;
                        firstTaskTimer = 1.2f;
                        controller.Face(firstTaskStation.LookPoint);
                    }
                    else
                    {
                        firstTaskPhase = 1;
                    }
                    break;

                case 1:
                    if (controller.Arrived)
                    {
                        firstTaskPhase = 2;
                        firstTaskTimer = firstTaskWorkDuration;
                        controller.SetWorking(true);
                        controller.Face(firstTaskStation.LookPoint);
                    }
                    else if (controller.GoalFailed)
                    {
                        controller.CancelGoal();
                        firstTaskPhase = 2;
                        firstTaskTimer = 1.2f;
                        controller.Face(firstTaskStation.LookPoint);
                    }
                    break;

                case 2:
                    controller.Face(firstTaskStation.LookPoint);
                    firstTaskTimer -= dt;
                    if (firstTaskTimer <= 0f)
                    {
                        firstTaskPhase = 3;
                        controller.SetWorking(false);
                        director.NotifyFirstTaskCompleted(state);
                    }
                    break;

                default:
                    controller.SetWorking(false);
                    break;
            }
        }

        private void DecaySuspicion(float dt)
        {
            if (dt <= 0f) return;
            if (voting != null && voting.IsMeetingActive) return;
            float step = SuspicionDecayPerSecond * dt;
            for (int i = 0; i < suspicion.Length; i++)
            {
                if (suspicion[i] > 0f) suspicion[i] = Mathf.Max(0f, suspicion[i] - step);
            }
        }

        private void TickWander(float dt)
        {
            Vector3[] waypoints = controller.Waypoints;
            if (waypoints == null || waypoints.Length == 0) return;

            if (pauseRemaining > 0f)
            {
                pauseRemaining -= dt;
                if (pauseRemaining <= 0f) pauseRemaining = 0f;
                return;
            }

            if (controller.Arrived)
            {
                wanderIndex = (wanderIndex + 1) % waypoints.Length;
                pauseRemaining = Random.Range(controller.MinPause, controller.MaxPause);
                controller.CancelGoal();
                controller.SetWorking(false);
                controller.ClearFace();
                return;
            }

            if (controller.GoalFailed)
            {
                controller.CancelGoal();
                wanderIndex = (wanderIndex + 1) % waypoints.Length;
                pauseRemaining = Random.Range(controller.MinPause, controller.MaxPause);
                controller.SetWorking(false);
                return;
            }

            if (!controller.HasGoal)
            {
                wanderIndex = ((wanderIndex % waypoints.Length) + waypoints.Length) % waypoints.Length;
                if (!controller.GoTo(waypoints[wanderIndex]))
                {
                    wanderIndex = (wanderIndex + 1) % waypoints.Length;
                }
            }
        }

        // ------------------------------------------------------------------ perception

        private void HandleAnyContaminated(TaskStation station, PlayerState by)
        {
            if (station == null || by == null || state == null) return;
            if (ReferenceEquals(by, state) || !by.IsAlive || !state.IsAlive) return;
            if (state.Role == PlayerRole.CursedImposter) return;
            if (voting != null && voting.IsMeetingActive) return;

            Vector3 origin = transform.position;
            Vector3 target = station.transform.position;
            float dx = target.x - origin.x;
            float dz = target.z - origin.z;
            if (dx * dx + dz * dz > WitnessRange * WitnessRange) return;

            Vector3 eye = origin + Vector3.up * 1.5f;
            Vector3 focus = new Vector3(target.x, 1.0f, target.z);
            if (Physics.Linecast(eye, focus, out RaycastHit hit, WorldLosMask, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == null || !hit.collider.transform.IsChildOf(station.transform)) return;
            }

            AddSuspicion(by, 1.0f, "sabotage");
            ConsiderEmergencyMeeting(by);
        }

        private void HandleInfectionApplied(PlayerState actor, PlayerState target)
        {
            if (actor == null || target == null || state == null) return;
            if (ReferenceEquals(actor, state) || !actor.IsAlive || !state.IsAlive) return;
            if (state.Role == PlayerRole.CursedImposter) return;
            if (voting != null && voting.IsMeetingActive) return;

            Vector3 origin = transform.position;
            Vector3 culprit = actor.transform.position;
            float dx = culprit.x - origin.x;
            float dz = culprit.z - origin.z;
            if (dx * dx + dz * dz > InfectionWitnessRange * InfectionWitnessRange) return;

            Vector3 eye = origin + Vector3.up * 1.5f;
            Vector3 chest = culprit + Vector3.up * 1.1f;
            if (Physics.Linecast(eye, chest, WorldLosMask, QueryTriggerInteraction.Ignore)) return;

            AddSuspicion(actor, 1.5f, "infection");
            ConsiderEmergencyMeeting(actor);
        }

        private void AddSuspicion(PlayerState suspect, float amount, string reason)
        {
            if (suspect == null) return;
            int id = suspect.PlayerId;
            if (id < 0 || id >= MaxTrackedPlayers) return;
            suspicion[id] = Mathf.Min(MaxSuspicion, suspicion[id] + amount);
            Debug.Log($"[Bot] {state.DisplayName} noticed {suspect.DisplayName} ({reason}); suspicion {suspicion[id]:0.0}.");
        }

        // ------------------------------------------------------------------ emergency meeting

        private void ConsiderEmergencyMeeting(PlayerState suspect)
        {
            if (voting == null || dayCycle == null || suspect == null || state.Role == PlayerRole.CursedImposter) return;
            if (pendingEmergencyCall > 0f) return;
            if (botEmergencyCallsThisRound >= MaxBotEmergencyCallsPerRound) return;
            if (voting.HasUsedEmergencyToday) return;
            GamePhase phase = dayCycle.CurrentPhase;
            if (phase != GamePhase.Day && phase != GamePhase.Dusk && phase != GamePhase.Night) return;
            if (Random.value > EmergencyCallChance) return;
            pendingEmergencyCall = EmergencyCallDelay;
        }

        private void TryCallEmergencyMeeting()
        {
            if (voting == null || dayCycle == null || state == null || !state.IsAlive) return;
            if (botEmergencyCallsThisRound >= MaxBotEmergencyCallsPerRound) return;
            if (voting.HasUsedEmergencyToday) return;
            GamePhase phase = dayCycle.CurrentPhase;
            if (phase != GamePhase.Day && phase != GamePhase.Dusk && phase != GamePhase.Night) return;

            // Bot actions use the same authority seam as the player so a loopback transcript shows every command.
            if (GameAuthority.Current.CallEmergencyMeeting(state.PlayerId).IsOk)
            {
                botEmergencyCallsThisRound++;
                Debug.Log($"[Bot] {state.DisplayName} called an emergency meeting.");
            }
        }

        // ------------------------------------------------------------------ voting

        private void TickVoting()
        {
            if (voting == null || state == null) return;
            bool active = voting.IsMeetingActive && !voting.IsResolved;
            if (!active)
            {
                if (meetingSeen)
                {
                    meetingSeen = false;
                    ballotCast = false;
                    voteStage = 0;
                }
                return;
            }
            if (PauseMenu.IsPaused) return;

            if (!meetingSeen)
            {
                meetingSeen = true;
                ballotCast = voting.HasVoted(state.PlayerId);
                meetingStartTime = Time.unscaledTime;
                float minDelay = controller != null ? controller.VoteDelayMin : 0.6f;
                float maxDelay = controller != null ? Mathf.Max(minDelay, controller.VoteDelayMax) : 2.4f;
                earlyVoteDelay = Random.Range(minDelay, maxDelay) + 0.12f * Mathf.Abs(state.PlayerId);
                float duration = dayCycle != null ? Mathf.Max(4f, dayCycle.GetPhaseDuration(GamePhase.Meeting)) : 20f;
                lateVoteDelay = Mathf.Max(earlyVoteDelay + 1.5f, duration * (0.52f + 0.035f * Mathf.Abs(state.PlayerId % 5)));
                voteStage = 0;
                retryAt = 0f;
            }

            if (ballotCast || !state.IsAlive || !voting.IsEligibleVoter(state)) return;

            float elapsed = Time.unscaledTime - meetingStartTime;
            if (retryAt > 0f && Time.unscaledTime < retryAt) return;

            if (voteStage == 0 && elapsed >= earlyVoteDelay)
            {
                voteStage = 1;
                if (TryCastEvidenceBallot())
                {
                    if (voting.HasVoted(state.PlayerId)) ballotCast = true;
                    return;
                }
            }

            if (voteStage == 1 && elapsed >= lateVoteDelay)
            {
                if (CastLateBallot())
                {
                    if (voting.HasVoted(state.PlayerId)) ballotCast = true;
                    else retryAt = Time.unscaledTime + 0.25f;
                }
                else
                {
                    retryAt = Time.unscaledTime + 0.25f;
                }
            }
        }

        private bool TryCastEvidenceBallot()
        {
            int bestId = VoteResult.AbstainTargetId;
            float bestSuspicion = EvidenceVoteThreshold;
            IReadOnlyList<PlayerState> players = gameManager != null ? gameManager.Players : null;
            if (players == null) return false;

            for (int i = 0; i < players.Count; i++)
            {
                PlayerState candidate = players[i];
                if (candidate == null || ReferenceEquals(candidate, state) || !candidate.IsAlive) continue;
                if (!voting.IsEligibleVoter(candidate)) continue;
                int id = candidate.PlayerId;
                if (id < 0 || id >= MaxTrackedPlayers) continue;
                if (suspicion[id] > bestSuspicion)
                {
                    bestSuspicion = suspicion[id];
                    bestId = id;
                }
            }

            if (bestId == VoteResult.AbstainTargetId) return false;
            if (!GameAuthority.Current.ReportVote(state.PlayerId, bestId).IsOk) return false;
            Debug.Log($"[Bot] {state.DisplayName} voted for {DisplayNameOf(bestId)} (evidence {bestSuspicion:0.0}).");
            return true;
        }

        private bool CastLateBallot()
        {
            IReadOnlyList<PlayerState> players = gameManager != null ? gameManager.Players : null;
            if (players == null) return false;

            // A weaker suspicion still beats a coin flip at the deadline.
            int suspectId = VoteResult.AbstainTargetId;
            float topSuspicion = LateSuspicionThreshold;
            int bandwagonId = VoteResult.AbstainTargetId;
            int bandwagonVotes = 0;
            int randomId = VoteResult.AbstainTargetId;
            int eligibleOthers = 0;

            for (int i = 0; i < players.Count; i++)
            {
                PlayerState candidate = players[i];
                if (candidate == null || ReferenceEquals(candidate, state) || !candidate.IsAlive) continue;
                if (!voting.IsEligibleVoter(candidate)) continue;
                int id = candidate.PlayerId;
                if (id < 0 || id >= MaxTrackedPlayers) continue;
                eligibleOthers++;
                if (suspicion[id] > topSuspicion)
                {
                    topSuspicion = suspicion[id];
                    suspectId = id;
                }
                int votes = voting.VotesFor(id);
                if (votes > bandwagonVotes)
                {
                    bandwagonVotes = votes;
                    bandwagonId = id;
                }
                if (Random.Range(0, eligibleOthers) == 0) randomId = id;
            }

            if (eligibleOthers == 0) return CastBallot(VoteResult.AbstainTargetId, "no candidates");

            if (state.IsImposter)
            {
                // Impostor-side bots never abstain while someone else can be exiled.
                int target = bandwagonVotes > 0 ? bandwagonId : randomId;
                return CastBallot(target, "framing");
            }

            if (suspectId != VoteResult.AbstainTargetId)
            {
                return CastBallot(suspectId, "suspicion");
            }

            if (bandwagonVotes > 0)
            {
                float abstain = controller != null ? Mathf.Clamp01(controller.HealthyAbstainChance) : 0.2f;
                float joinChance = Mathf.Clamp01((1f - abstain) * 0.6f);
                if (Random.value <= joinChance) return CastBallot(bandwagonId, "bandwagon");
            }

            return CastBallot(VoteResult.AbstainTargetId, "no evidence");
        }

        private bool CastBallot(int targetId, string reason)
        {
            if (!GameAuthority.Current.ReportVote(state.PlayerId, targetId).IsOk) return false;
            if (targetId == VoteResult.AbstainTargetId) Debug.Log($"[Bot] {state.DisplayName} abstained ({reason}).");
            else Debug.Log($"[Bot] {state.DisplayName} voted for {DisplayNameOf(targetId)} ({reason}).");
            return true;
        }

        private string DisplayNameOf(int playerId)
        {
            IReadOnlyList<PlayerState> players = gameManager != null ? gameManager.Players : null;
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i] != null && players[i].PlayerId == playerId) return players[i].DisplayName;
                }
            }
            return playerId.ToString();
        }
    }
}
