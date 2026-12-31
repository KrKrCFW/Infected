namespace Infected.Networking
{
    /// <summary>Outcome category of an authority command. <see cref="Ok"/> is the only success value.</summary>
    public enum AuthorityVerdict
    {
        Ok = 0,
        Rejected = 1,
        InvalidPlayer = 2,
        InvalidStation = 3,
        OutOfRange = 4,
        Cooldown = 5,
        WrongRole = 6,
        WrongPhase = 7,
        PreconditionFailed = 8,
        AlreadyDone = 9
    }

    /// <summary>Verdict plus a short machine/log-friendly reason. Plain value type; safe to serialise.</summary>
    public readonly struct AuthorityResult
    {
        public AuthorityVerdict Verdict { get; }
        public string Reason { get; }

        public AuthorityResult(AuthorityVerdict verdict, string reason = null)
        {
            Verdict = verdict;
            Reason = reason;
        }

        public bool IsOk => Verdict == AuthorityVerdict.Ok;

        public static AuthorityResult Success => new AuthorityResult(AuthorityVerdict.Ok);

        public static AuthorityResult Fail(AuthorityVerdict verdict, string reason = null)
        {
            return new AuthorityResult(verdict, reason);
        }

        public override string ToString()
        {
            return string.IsNullOrEmpty(Reason) ? Verdict.ToString() : Verdict + ": " + Reason;
        }
    }

    /// <summary>
    /// Transport-ready authority command contract. Implemented today by LocalGameAuthority (trust-local)
    /// and intended to be implemented by a Netcode/Mirror/Photon server adapter later.
    ///
    /// This is the single call path for every state-changing gameplay action: task completion and progress
    /// credit, contamination / sabotage and infection conversion, vent travel, meetings / votes / exile,
    /// and role dealing / round reset / win-outcome transitions. Gameplay MonoBehaviours submit through
    /// <see cref="GameAuthority.Current"/> instead of mutating shared singletons directly.
    ///
    /// All commands take the acting player's server-resolved playerId; implementations re-validate
    /// role, phase, round state, distance, cooldown and progress preconditions before mutating anything.
    /// Task completion rules mirror the current runtime; voting delegates to <see cref="VotingManager"/>.
    /// The full command/owner/replication matrix is documented in NETWORK_CONTRACT.md.
    /// </summary>
    public interface IGameAuthority
    {
        // --- Tasks ---

        /// <summary>
        /// Validates: round running, player can complete tasks, station exists and is not completed by player,
        /// distance &lt;= interaction range, code matches the server-held CodeTask.CurrentCode.
        /// Effects: RecordCompletion, contamination risk, regenerate code.
        /// </summary>
        AuthorityResult SubmitCode(int playerId, string stationId, string code);

        /// <summary>
        /// Validates: as SubmitCode; matched == true. The bare bool cannot prove the mapping was solved;
        /// transport adapters should prefer <see cref="SubmitWire(int,string,int[])"/>.
        /// </summary>
        AuthorityResult SubmitWire(int playerId, string stationId, bool matched);

        /// <summary>
        /// Preferred wire shape: slotToWireIndex[slot] is the left-side wire the client says sits in right-side
        /// slot 'slot'; every slot must match the server-held WireTask right order. Same validations and effects
        /// as <see cref="SubmitWire(int,string,bool)"/>.
        /// </summary>
        AuthorityResult SubmitWire(int playerId, string stationId, int[] slotToWireIndex);

        /// <summary>
        /// Data chain hold completion (Download or Upload terminal).
        /// Validates: round running, CanCompleteTasks, station range, active download / upload-station rules,
        /// USB slot rules, HasAllDownloads, CanUpload, CanCommitUpload.
        /// Effects: RecordDownload; on upload the atomic TryCommitUpload (latch + USB consumption + task credit,
        /// rolled back on refusal) followed by the single contamination risk charge for the whole data chain.
        /// </summary>
        AuthorityResult CompleteHold(int playerId, string stationId);

        /// <summary>
        /// Fruit hold completion.
        /// Validates: round running, CanCompleteTasks, treeIndex == expected step tree, planned tree instance,
        /// fruit round not complete, picked count not exhausted.
        /// Effects: RegisterPick; only the final tree credits fruit_round, then pays the single contamination
        /// risk charge (from that tree's state) unless the round outcome is already committed.
        /// </summary>
        AuthorityResult PickFruit(int playerId, int treeIndex);

        /// <summary>
        /// Fuel generator hold completion (Jerrycan refuel).
        /// Validates: round running, CanCompleteTasks, station range, carries a Jerrycan, station not completed.
        /// Effects: RecordCompletion + inventory Jerrycan consumption + contamination risk (credit-before-risk order).
        /// </summary>
        AuthorityResult RefuelGenerator(int playerId, string stationId);

        /// <summary>
        /// First-task (opening flow) hold completion.
        /// Validates: round in FirstTasks stage, station exists, station assigned to this player, not yet done.
        /// Effects: RoundFlowDirector.NotifyFirstTaskCompleted -&gt; reveal when all first tasks are done.
        /// </summary>
        AuthorityResult CompleteFirstTask(int playerId, string stationId);

        // --- Sabotage & infection ---

        /// <summary>
        /// Validates: Role == CursedImposter, station exists, not already contaminated, distance &lt;= range,
        /// active download terminal rule.
        /// Effects: station.Contaminate(player) + isContaminated = true.
        /// </summary>
        AuthorityResult Contaminate(int playerId, string stationId);

        /// <summary>
        /// One infection tick from an actor (CursedImposter, or Infected when the server allows infected
        /// conversion) against a Healthy target. Delegates the role/range/LOS/cooldown/immunity gate to
        /// ProximityInfection.TryInfect (the shared authority gate for both local hold and bot sabotage).
        /// Effects: target infection risk; conversion on threshold.
        /// </summary>
        AuthorityResult ApplyInfection(int actorPlayerId, int targetPlayerId, float riskAmount);

        // --- Vents ---

        /// <summary>
        /// Validates: Role == CursedImposter, round running, player not already in a vent, ventId exists,
        /// controller rig can enter. Effects: PlayerVentController.TryEnterVent + authority vent session.
        /// </summary>
        AuthorityResult VentEnter(int playerId, string ventId);

        /// <summary>
        /// Validates: Role == CursedImposter, round running, player tracked at fromNode, controller at fromNode,
        /// edge fromNode-&gt;toNode exists in VentNetwork, travel cooldown elapsed since last accepted travel.
        /// Effects: authority vent session advances to toNode; presentation travel remains client-driven.
        /// </summary>
        AuthorityResult VentTravelRequest(int playerId, string fromNode, string toNode);

        /// <summary>
        /// Ends the player's vent session, aborts the controller state, places the player root on the exited
        /// node's ExitPoint and syncs look. Allowed regardless of role so a stranded session can always close.
        /// </summary>
        AuthorityResult VentExit(int playerId);

        // --- Items ---

        /// <summary>
        /// Validates: alive, round running, inventory empty, pickup exists and is still active,
        /// distance &lt;= range. Effects: first valid claim wins (pickup deactivated + item carried).
        /// </summary>
        AuthorityResult PickupItem(int playerId, string pickupId);

        // --- Roles & round ---

        /// <summary>Server-only (host / match loop): assigns role and re-evaluates outcome.</summary>
        AuthorityResult SetRole(int playerId, PlayerRole role);

        /// <summary>Server-only: advances DayCycleManager to the next phase.</summary>
        AuthorityResult AdvancePhase();

        /// <summary>Host/player restart request. Rate-limited; authority checks the player is registered and alive.</summary>
        AuthorityResult RequestRestart(int playerId);

        /// <summary>Server-only: deals the CursedImposter role for the round (round start / reveal).</summary>
        AuthorityResult DealRole();

        // --- Meetings / voting ---

        /// <summary>
        /// Emergency-meeting call from a living player (button or bot). Validates: not already in a meeting,
        /// round running and not open-ended, phase not already Meeting, alive and registered, once per day,
        /// and that the day cycle has a Meeting-phase bridge. Delegates to VotingManager.RequestEmergencyMeeting.
        /// Effects: jumps the day cycle into GamePhase.Meeting and opens the voting session.
        /// </summary>
        AuthorityResult CallEmergencyMeeting(int playerId);

        /// <summary>
        /// Delegates a ballot to the live <see cref="VotingManager"/> (the voting authority surface;
        /// CastVote / ResolveVotes / ConcludeMeeting are its RPC boundary).
        /// targetId == -1 (VoteResult.AbstainTargetId) is an abstain. Returns WrongPhase when no voting
        /// session is active; self-vote, eligibility and duplicate-ballot rules are enforced by
        /// VotingManager.CastVote and mapped to AlreadyDone / PreconditionFailed on rejection.
        /// </summary>
        AuthorityResult ReportVote(int voterId, int targetId);

        /// <summary>
        /// Server-only: forces a tally of the ballots received so far (meeting-timer expiry), or concludes
        /// the Meeting phase (Continue button). Delegates to VotingManager.ResolveVotes / ConcludeMeeting.
        /// </summary>
        AuthorityResult ResolveVotes();

        /// <summary>Server-only: ends the Meeting phase and session (Continue button).</summary>
        AuthorityResult ConcludeMeeting();
    }
}