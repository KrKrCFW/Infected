using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace Infected
{
    public enum MeetingTrigger
    {
        ScheduledPhase = 0,
        EmergencyButton = 1
    }

    public enum VoteOutcomeKind
    {
        NoVote = 0,
        Exiled = 1,
        Tie = 2,
        AllAbstained = 3,
        NoEligibleVoters = 4
    }

    /// <summary>Result of one ResolveVotes pass. Plain data so it can be sent over a network layer verbatim.</summary>
    public readonly struct VoteResult
    {
        /// <summary>Ballot value meaning "abstain". Player ids are never negative.</summary>
        public const int AbstainTargetId = -1;

        public static readonly VoteResult None = new VoteResult(VoteOutcomeKind.NoVote, -1, string.Empty, 0, 0, 0);

        public readonly VoteOutcomeKind Kind;
        public readonly int TargetPlayerId;
        public readonly string TargetDisplayName;
        public readonly int TargetVotes;
        public readonly int BallotsCast;
        public readonly int EligibleVoters;

        public VoteResult(VoteOutcomeKind kind, int targetPlayerId, string targetDisplayName, int targetVotes, int ballotsCast, int eligibleVoters)
        {
            Kind = kind;
            TargetPlayerId = targetPlayerId;
            TargetDisplayName = targetDisplayName ?? string.Empty;
            TargetVotes = targetVotes;
            BallotsCast = ballotsCast;
            EligibleVoters = eligibleVoters;
        }

        public bool ExiledSomeone => Kind == VoteOutcomeKind.Exiled;

        public string Summary
        {
            get
            {
                switch (Kind)
                {
                    case VoteOutcomeKind.Exiled:
                        return $"{TargetDisplayName} exiled with {TargetVotes} vote(s) of {BallotsCast} ballot(s) cast, {EligibleVoters} eligible voter(s).";
                    case VoteOutcomeKind.Tie:
                        return $"Tie at {TargetVotes} vote(s) — no one exiled.";
                    case VoteOutcomeKind.AllAbstained:
                        return $"No exile — {BallotsCast} of {EligibleVoters} eligible voter(s) abstained.";
                    case VoteOutcomeKind.NoEligibleVoters:
                        return "No eligible voters — no one exiled.";
                    default:
                        return "No vote held.";
                }
            }
        }
    }

    /// <summary>
    /// Authority for the Meeting &amp; Vote flow. Owns the session, the ballot table and the exile resolution.
    /// Lives on the Managers object beside DayCycleManager and GameManager.
    /// Single local player: the one registered PlayerState is the only voter; self-votes are rejected, so the
    /// only ballot available is abstain. Multiplayer: CastVote (client -> server) and ResolveVotes / ConcludeMeeting
    /// (server authority) are the RPC boundary; nothing in here reads PlayerState.LocalPlayer.
    /// </summary>
    public class VotingManager : MonoBehaviour
    {
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private GameManager gameManager;

        public static VotingManager Instance { get; private set; }

        private readonly List<PlayerState> eligibleVoters = new List<PlayerState>();
        private readonly Dictionary<int, int> ballots = new Dictionary<int, int>(); // voterPlayerId -> targetPlayerId (-1 abstain)

        private bool meetingActive;
        private bool resolved;
        private bool pendingEmergency;
        private string pendingReason = string.Empty;
        private MeetingTrigger activeTrigger;
        private string activeReason = string.Empty;
        private int lastEmergencyDay;
        private int lastDayUsedForEmergency;
        private VoteResult lastResult = VoteResult.None;

        // Additive integration bridge to DayCycleManager (current tree has no public "jump to Meeting" API).
        private bool bridgeSearched;
        private MethodInfo beginMeetingMethod;
        private MethodInfo setPhaseMethod;

        /// <summary>
        /// Additive integration seam for emergency meetings. Assign an action that moves the day cycle into
        /// GamePhase.Meeting, e.g. () =&gt; { dayCycle.BeginMeeting(); return dayCycle.CurrentPhase == GamePhase.Meeting; }.
        /// When left null, RequestEmergencyMeeting reflects for a public parameterless DayCycleManager.BeginMeeting()
        /// (preferred) or SetPhase(GamePhase) so the button starts working as soon as that additive hook lands.
        /// </summary>
        public Func<bool> EnterMeetingPhase { get; set; }

        public bool IsMeetingActive => meetingActive;
        public bool IsResolved => resolved;
        public MeetingTrigger ActiveTrigger => activeTrigger;
        public string ActiveReason => activeReason;
        public VoteResult LastResult => lastResult;
        public int EligibleVoterCount => eligibleVoters.Count;
        public int BallotsCast => ballots.Count;
        public IReadOnlyList<PlayerState> EligibleVoters => eligibleVoters;
        public bool HasUsedEmergencyToday => lastEmergencyDay > 0 && dayCycle != null && lastEmergencyDay == dayCycle.CurrentDay;

        /// <summary>True when a jump-to-Meeting bridge exists (assigned delegate, DayCycleManager.BeginMeeting or SetPhase).</summary>
        public bool HasEmergencyPhaseBridge
        {
            get
            {
                if (EnterMeetingPhase != null) return true;
                EnsureBridgeLookup();
                return beginMeetingMethod != null || setPhaseMethod != null;
            }
        }

        /// <summary>Raised after the session exists and before the panel renders. Server -> clients broadcast point.</summary>
        public event Action MeetingStarted;
        /// <summary>(voterPlayerId, targetPlayerId). targetPlayerId == VoteResult.AbstainTargetId for abstain.</summary>
        public event Action<int, int> VoteCast;
        /// <summary>Raised once per session when the tally is applied. Server -> clients broadcast point.</summary>
        public event Action<VoteResult> VotesResolved;
        /// <summary>Raised whenever the session ends: phase left, concluded, round reset or outcome set.</summary>
        public event Action MeetingEnded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
        }

        private void Awake()
        {
            Instance = this;
            if (dayCycle == null) dayCycle = GetComponent<DayCycleManager>();
            if (gameManager == null) gameManager = GetComponent<GameManager>();
        }

        private void Start()
        {
            if (dayCycle == null) dayCycle = DayCycleManager.Instance != null ? DayCycleManager.Instance : FindObjectOfType<DayCycleManager>();
            if (gameManager == null) gameManager = GameManager.Instance != null ? GameManager.Instance : FindObjectOfType<GameManager>();

            if (dayCycle != null)
            {
                dayCycle.PhaseChanged += HandlePhaseChanged;
                dayCycle.DayChanged += HandleDayChanged;
                dayCycle.CycleCompleted += HandleCycleCompleted;
            }
            if (gameManager != null) gameManager.OutcomeChanged += HandleOutcomeChanged;
        }

        private void OnDestroy()
        {
            if (dayCycle != null)
            {
                dayCycle.PhaseChanged -= HandlePhaseChanged;
                dayCycle.DayChanged -= HandleDayChanged;
                dayCycle.CycleCompleted -= HandleCycleCompleted;
            }
            if (gameManager != null) gameManager.OutcomeChanged -= HandleOutcomeChanged;
            if (Instance == this) Instance = null;
        }

        // Pre-expiry tally guard: DayCycleManager advances out of the Meeting phase when its timer hits 0.
        // Resolve while the meeting is still open so a silent table still produces a tally of the ballots received.
        private const float PreExpiryTallySeconds = 0.5f;

        private void Update()
        {
            if (!meetingActive || resolved) return;
            if (gameManager != null && (gameManager.IsRoundOver || gameManager.IsRestarting)) return;
            if (dayCycle == null || dayCycle.CurrentPhase != GamePhase.Meeting) return;
            if (PauseMenu.IsPaused) return;
            if (dayCycle.PhaseTimeRemaining <= PreExpiryTallySeconds) ResolveVotes();
        }

        // RPC boundary (server): a client asks the host to jump the cycle into Meeting.
        /// <summary>Authority hook for the emergency button. Returns true when the meeting actually started.</summary>
        public bool RequestEmergencyMeeting(PlayerState caller)
        {
            if (caller == null || dayCycle == null || gameManager == null) return false;
            if (meetingActive || gameManager.IsRoundOver) return false;
            if (RoundFlowDirector.OpeningInProgress) return false;
            if (dayCycle.CurrentPhase == GamePhase.Meeting) return false;
            if (!caller.IsAlive || !IsRegistered(caller)) return false;
            if (HasUsedEmergencyToday) return false;
            if (!HasEmergencyPhaseBridge)
            {
                Debug.LogWarning("[VotingManager] RequestEmergencyMeeting refused: DayCycleManager has no BeginMeeting()/SetPhase() hook yet and EnterMeetingPhase is not assigned.", this);
                return false;
            }

            pendingEmergency = true;
            pendingReason = $"Emergency meeting called by {caller.DisplayName}.";
            TryEnterMeetingPhase();

            if (meetingActive)
            {
                lastDayUsedForEmergency = dayCycle.CurrentDay;
                lastEmergencyDay = lastDayUsedForEmergency;
                return true;
            }

            pendingEmergency = false;
            pendingReason = string.Empty;
            return false;
        }

        private void TryEnterMeetingPhase()
        {
            if (dayCycle == null) return;

            Func<bool> transition = EnterMeetingPhase;
            if (transition != null)
            {
                try
                {
                    transition();
                }
                catch (Exception e)
                {
                    Debug.LogError($"[VotingManager] EnterMeetingPhase delegate failed: {e.GetType().Name}: {e.Message}", this);
                }
                return;
            }

            EnsureBridgeLookup();
            try
            {
                if (beginMeetingMethod != null)
                {
                    beginMeetingMethod.Invoke(dayCycle, null);
                }
                else if (setPhaseMethod != null)
                {
                    setPhaseMethod.Invoke(dayCycle, new object[] { GamePhase.Meeting });
                }
            }
            catch (Exception e)
            {
                Debug.LogError($"[VotingManager] Meeting phase bridge failed: {e.GetType().Name}: {e.Message}", this);
            }
        }

        private void EnsureBridgeLookup()
        {
            if (bridgeSearched) return;
            bridgeSearched = true;

            Type type = typeof(DayCycleManager);
            beginMeetingMethod = type.GetMethod(
                "BeginMeeting",
                BindingFlags.Public | BindingFlags.Instance,
                null,
                Type.EmptyTypes,
                null);
            if (beginMeetingMethod == null)
            {
                setPhaseMethod = type.GetMethod(
                    "SetPhase",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    new[] { typeof(GamePhase) },
                    null);
            }
        }

        // RPC boundary (client -> server). Server calls this with the sender's player id, never a client-supplied id.
        /// <summary>
        /// Records one ballot. targetPlayerId == VoteResult.AbstainTargetId abstains.
        /// Rejects: no session, already resolved, voter not eligible or dead, voter already voted,
        /// self-vote (always, regardless of voter count), target not an eligible (living) player.
        /// </summary>
        public bool CastVote(int voterPlayerId, int targetPlayerId)
        {
            if (!meetingActive || resolved) return false;

            PlayerState voter = FindEligible(voterPlayerId);
            if (voter == null || !voter.IsAlive) return false;
            if (ballots.ContainsKey(voterPlayerId)) return false;

            if (targetPlayerId != VoteResult.AbstainTargetId)
            {
                if (targetPlayerId == voterPlayerId) return false;
                PlayerState target = FindEligible(targetPlayerId);
                if (target == null || !target.IsAlive) return false;
            }

            ballots[voterPlayerId] = targetPlayerId;
            Debug.Log($"[VotingManager] Ballot: voter {voterPlayerId} -> {(targetPlayerId == VoteResult.AbstainTargetId ? "ABSTAIN" : "target " + targetPlayerId)} ({ballots.Count}/{eligibleVoters.Count}).");
            VoteCast?.Invoke(voterPlayerId, targetPlayerId);

            if (ballots.Count >= eligibleVoters.Count) ResolveVotes();
            return true;
        }

        // RPC boundary (server authority). Called automatically when the last eligible voter votes,
        // and callable by the host at meeting-timer expiry to force a tally of the ballots received so far.
        /// <summary>
        /// Tallies the ballots and applies the exile (SetRole(Exiled), which raises RoleChanged and makes
        /// GameManager re-evaluate both win conditions). Idempotent: a second call returns the first result.
        /// Plurality wins; a tie for the top count or zero non-abstain ballots exiles no one.
        /// </summary>
        public VoteResult ResolveVotes()
        {
            if (!meetingActive) return VoteResult.None;
            if (resolved) return lastResult;

            resolved = true;

            int voters = eligibleVoters.Count;
            int ballotsCast = 0;
            bool anyNonAbstain = false;

            foreach (KeyValuePair<int, int> ballot in ballots)
            {
                ballotsCast++;
                if (ballot.Value != VoteResult.AbstainTargetId) anyNonAbstain = true;
            }

            PlayerState topTarget = null;
            int topVotes = 0;
            bool tie = false;

            for (int i = 0; i < eligibleVoters.Count; i++)
            {
                PlayerState candidate = eligibleVoters[i];
                if (candidate == null) continue;

                int votes = 0;
                foreach (KeyValuePair<int, int> ballot in ballots)
                {
                    if (ballot.Value == candidate.PlayerId) votes++;
                }
                if (votes == 0) continue;

                if (votes > topVotes)
                {
                    topVotes = votes;
                    topTarget = candidate;
                    tie = false;
                }
                else if (votes == topVotes)
                {
                    tie = true;
                }
            }

            VoteResult result;
            if (voters == 0)
            {
                result = new VoteResult(VoteOutcomeKind.NoEligibleVoters, -1, string.Empty, 0, 0, 0);
            }
            else if (!anyNonAbstain || topTarget == null)
            {
                result = new VoteResult(VoteOutcomeKind.AllAbstained, -1, string.Empty, 0, ballotsCast, voters);
            }
            else if (tie)
            {
                result = new VoteResult(VoteOutcomeKind.Tie, -1, string.Empty, topVotes, ballotsCast, voters);
            }
            else
            {
                result = new VoteResult(VoteOutcomeKind.Exiled, topTarget.PlayerId, topTarget.DisplayName, topVotes, ballotsCast, voters);
            }

            lastResult = result;

            // Apply the exile before raising VotesResolved. SetRole -> RoleChanged -> GameManager.EvaluateOutcome;
            // if that ends the round, OutcomeChanged ends this meeting and the HUD outcome banner supersedes the card.
            if (result.ExiledSomeone && topTarget != null && topTarget.IsAlive)
            {
                topTarget.SetRole(PlayerRole.Exiled);
            }

            Debug.Log($"[VotingManager] Votes resolved: {result.Summary}");
            VotesResolved?.Invoke(result);
            return result;
        }

        // RPC boundary (server): the Continue button asks the host to end the Meeting phase.
        /// <summary>Ends the Meeting phase (AdvancePhase -> next day Morning or cycle wrap), or just ends the session.</summary>
        public void ConcludeMeeting()
        {
            if (!meetingActive) return;

            if (dayCycle != null && dayCycle.CurrentPhase == GamePhase.Meeting)
            {
                dayCycle.AdvancePhase(); // PhaseChanged -> HandlePhaseChanged -> EndMeeting
            }

            if (meetingActive) EndMeeting();
        }

        /// <summary>Round reset hook (GameManager.RestartRound): drops any open session and the once-per-day emergency use.</summary>
        public void ResetForRound()
        {
            pendingEmergency = false;
            pendingReason = string.Empty;
            lastEmergencyDay = 0;
            lastDayUsedForEmergency = 0;
            resolved = false;
            lastResult = VoteResult.None;

            bool wasActive = meetingActive;
            meetingActive = false;
            eligibleVoters.Clear();
            ballots.Clear();
            if (wasActive) MeetingEnded?.Invoke();
        }

        /// <summary>True when the given player is one of the voters captured when the meeting opened.</summary>
        public bool IsEligibleVoter(PlayerState player)
        {
            if (player == null) return false;
            for (int i = 0; i < eligibleVoters.Count; i++)
            {
                if (ReferenceEquals(eligibleVoters[i], player)) return true;
            }
            return false;
        }

        public bool HasVoted(int voterPlayerId) => ballots.ContainsKey(voterPlayerId);

        /// <summary>Number of ballots currently recorded for a target player id; abstain ballots are ignored.</summary>
        public int VotesFor(int targetPlayerId)
        {
            if (targetPlayerId < 0) return 0;
            int count = 0;
            foreach (KeyValuePair<int, int> ballot in ballots)
            {
                if (ballot.Key == targetPlayerId) continue;
                if (ballot.Value == targetPlayerId) count++;
            }
            return count;
        }

        private void HandlePhaseChanged(GamePhase previous, GamePhase next)
        {
            if (next == GamePhase.Meeting)
            {
                if (gameManager != null && gameManager.IsRoundOver) return;

                MeetingTrigger trigger = pendingEmergency ? MeetingTrigger.EmergencyButton : MeetingTrigger.ScheduledPhase;
                int day = dayCycle != null ? dayCycle.CurrentDay : 0;
                string reason = pendingReason;
                pendingEmergency = false;
                pendingReason = string.Empty;
                if (string.IsNullOrEmpty(reason)) reason = $"Scheduled meeting — end of Day {day}.";

                StartMeeting(trigger, reason);
                return;
            }

            EndMeeting();
        }

        // DayChanged fires on every day advance, cycle wrap and F5 RestartCycle (including Day 1 -> Day 1),
        // so this also clears the emergency once-per-day use before GameManager.RestartRound wires ResetForRound.
        private void HandleDayChanged(int previousDay, int newDay)
        {
            lastEmergencyDay = 0;
            lastDayUsedForEmergency = 0;
        }

        private void HandleOutcomeChanged(GameOutcome outcome)
        {
            if (outcome == GameOutcome.None) return;
            EndMeeting();
        }

        // Non-looping cycle completed (Day 7 Meeting expired): close the session so the card cannot stay stuck (V09 M1).
        private void HandleCycleCompleted(int lastDay)
        {
            EndMeeting();
        }

        private void StartMeeting(MeetingTrigger trigger, string reason)
        {
            if (meetingActive) EndMeeting();

            eligibleVoters.Clear();
            ballots.Clear();
            lastResult = VoteResult.None;
            resolved = false;
            meetingActive = true;
            activeTrigger = trigger;
            activeReason = reason ?? string.Empty;

            if (gameManager != null)
            {
                IReadOnlyList<PlayerState> players = gameManager.Players;
                for (int i = 0; i < players.Count; i++)
                {
                    PlayerState p = players[i];
                    if (p == null || !p.IsAlive) continue;
                    if (FindEligible(p.PlayerId) != null)
                    {
                        Debug.LogError($"[VotingManager] Duplicate PlayerId {p.PlayerId} on '{p.name}': ballots are keyed by PlayerId, so this player is skipped. PlayerId must be unique per registered player.", p);
                        continue;
                    }
                    eligibleVoters.Add(p);
                }
            }

            Debug.Log($"[VotingManager] Meeting started ({trigger}): {activeReason} Eligible voters: {eligibleVoters.Count}.");

            MeetingStarted?.Invoke();

            // Nobody alive can vote: resolve at once so the card opens straight into the Result view.
            if (eligibleVoters.Count == 0) ResolveVotes();
        }

        private void EndMeeting()
        {
            if (!meetingActive) return;
            meetingActive = false;
            eligibleVoters.Clear();
            ballots.Clear();
            MeetingEnded?.Invoke();
        }

        private PlayerState FindEligible(int playerId)
        {
            for (int i = 0; i < eligibleVoters.Count; i++)
            {
                PlayerState p = eligibleVoters[i];
                if (p != null && p.PlayerId == playerId) return p;
            }
            return null;
        }

        private bool IsRegistered(PlayerState player)
        {
            if (gameManager == null) return false;
            IReadOnlyList<PlayerState> players = gameManager.Players;
            for (int i = 0; i < players.Count; i++)
            {
                if (ReferenceEquals(players[i], player)) return true;
            }
            return false;
        }
    }
}
