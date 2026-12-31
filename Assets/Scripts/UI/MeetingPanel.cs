using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Modal Meeting &amp; Vote card. View + input only: opens on VotingManager.MeetingStarted, renders from
    /// VotingManager state, forwards clicks to CastVote / ConcludeMeeting, closes on MeetingEnded.
    /// Canvas sorting order 32 sits above CodeTaskPanel / WirePanel (30) so a meeting that starts while a task
    /// modal is open covers it; the lock is per-owner so both leases coexist and each releases its own.
    /// </summary>
    public class MeetingPanel : MonoBehaviour
    {
        private const float PanelWidth = 880f;
        private const float PanelHeight = 640f;
        private const int NoSelection = -1;
        private const int MeetingSortingOrder = 32;
        // Ballot rows live inside BallotArea (820x240 at y -304). Up to 4 rows keep the original 50 px look;
        // 5..12 rows compress their pitch and font to fit the same band (V09 M4).
        private const int MaxBallotTargets = 12;
        private const float BallotAreaHeight = 240f;
        private const float RowPitchMax = 58f;
        private const float RowHeightMax = 50f;
        private const float RowHeightPad = 4f;
        private const float RowHeightMin = 14f;

        private static readonly Color RowIdle = new Color(0.15f, 0.18f, 0.24f, 1f);
        private static readonly Color RowSelected = new Color(0.16f, 0.45f, 0.34f, 1f);
        private static readonly Color ConfirmColor = new Color(0.45f, 0.16f, 0.18f, 1f);
        private static readonly Color AbstainColor = new Color(0.48f, 0.32f, 0.12f, 1f);
        private static readonly Color ContinueColor = new Color(0.16f, 0.45f, 0.34f, 1f);

        [Header("Scene references (auto-resolved if empty)")]
        [SerializeField] private VotingManager votingManager;
        [SerializeField] private DayCycleManager dayCycle;

        private enum ViewState
        {
            Hidden,
            Ballot,
            BallotCast,
            Observer,
            Result
        }

        private class BallotRow
        {
            public GameObject Root;
            public Button Button;
            public Image Background;
            public int TargetPlayerId;
        }

        private Canvas canvas;
        private Text timerText;
        private Text subtitleText;
        private Text summaryText;
        private Text statusText;
        private Text resultText;
        private RectTransform ballotArea;
        private Button confirmButton;
        private Button abstainButton;
        private Button continueButton;

        private readonly List<BallotRow> ballotRows = new List<BallotRow>();
        private PlayerControlLock activeLock;
        private ViewState viewState = ViewState.Hidden;
        private int pendingTargetId = NoSelection;
        private int cachedTimerSeconds = -1;
        private PlayerState cachedLocalPlayer;
        private PlayerRole cachedLocalRole;
        private bool cachedLocalAlive;
        private bool isOpen;
        private bool built;
        private bool subscribed;

        private void Awake()
        {
            EnsureBuilt();
        }

        private void Start()
        {
            ResolveSceneReferences();
            Subscribe();
        }

        private void OnDisable()
        {
            if (isOpen) ForceClose();
        }

        private void OnDestroy()
        {
            Unsubscribe();
        }

        private void ResolveSceneReferences()
        {
            if (votingManager == null) votingManager = VotingManager.Instance;
            if (votingManager == null) votingManager = FindObjectOfType<VotingManager>();
            if (dayCycle == null) dayCycle = DayCycleManager.Instance;
            if (dayCycle == null) dayCycle = FindObjectOfType<DayCycleManager>();
        }

        private void Subscribe()
        {
            if (subscribed || votingManager == null) return;
            votingManager.MeetingStarted += HandleMeetingStarted;
            votingManager.VotesResolved += HandleVotesResolved;
            votingManager.MeetingEnded += HandleMeetingEnded;
            subscribed = true;
        }

        private void Unsubscribe()
        {
            if (!subscribed || votingManager == null) return;
            votingManager.MeetingStarted -= HandleMeetingStarted;
            votingManager.VotesResolved -= HandleVotesResolved;
            votingManager.MeetingEnded -= HandleMeetingEnded;
            subscribed = false;
        }

        // ------------------------------------------------------------------ Build

        private void EnsureBuilt()
        {
            if (built) return;
            built = true;

            canvas = RuntimeUi.CreateOverlayCanvas("MeetingCanvas", MeetingSortingOrder);
            canvas.gameObject.SetActive(false);

            Image dim = RuntimeUi.CreateImage(canvas.transform, "Dim", new Color(0f, 0f, 0f, 0.78f), true);
            RuntimeUi.Stretch(dim.rectTransform);

            Image panel = RuntimeUi.CreateImage(canvas.transform, "MeetingCard", RuntimeUi.PanelBackground, true);
            RuntimeUi.Place(panel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(PanelWidth, PanelHeight));
            Transform p = panel.transform;

            Image header = RuntimeUi.CreateImage(p, "HeaderStrip", new Color(0.12f, 0.16f, 0.22f, 1f), false);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.pivot = new Vector2(0.5f, 1f);
            header.rectTransform.offsetMin = new Vector2(0f, -64f);
            header.rectTransform.offsetMax = new Vector2(0f, 0f);

            RuntimeUi.CreateText(p, "Title", "MEETING & VOTE", 26, RuntimeUi.TextPrimary, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(520f, 36f), FontStyle.Bold);

            timerText = RuntimeUi.CreateText(p, "TimerText", "00:20", 20, RuntimeUi.TextMuted, TextAnchor.MiddleRight,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-22f, -18f), new Vector2(110f, 28f));

            subtitleText = RuntimeUi.CreateText(p, "Subtitle", string.Empty, 16, RuntimeUi.TextMuted, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -72f), new Vector2(820f, 24f));

            Image summaryCard = RuntimeUi.CreateImage(p, "SummaryCard", new Color(0.04f, 0.05f, 0.07f, 0.85f), false);
            RuntimeUi.Place(summaryCard.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -104f), new Vector2(820f, 150f));

            summaryText = RuntimeUi.CreateText(summaryCard.transform, "SummaryText", string.Empty, 16, RuntimeUi.TextPrimary,
                TextAnchor.UpperLeft, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -8f), new Vector2(784f, 136f));

            statusText = RuntimeUi.CreateText(p, "StatusText", string.Empty, 20, RuntimeUi.Accent, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -266f), new Vector2(820f, 30f), FontStyle.Bold);

            RectTransform ballotRt = RuntimeUi.CreateUiObject("BallotArea", p);
            RuntimeUi.Place(ballotRt, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -304f), new Vector2(820f, 240f));
            ballotArea = ballotRt;

            resultText = RuntimeUi.CreateText(p, "ResultText", string.Empty, 19, RuntimeUi.TextPrimary, TextAnchor.UpperCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -304f), new Vector2(820f, 226f));

            confirmButton = RuntimeUi.CreateButton(p, "ConfirmButton", "CONFIRM EXILE", ConfirmColor, RuntimeUi.TextPrimary, 20,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(-130f, 24f), new Vector2(250f, 52f), OnConfirmClicked, out _);

            abstainButton = RuntimeUi.CreateButton(p, "AbstainButton", "ABSTAIN", AbstainColor, RuntimeUi.TextPrimary, 20,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(130f, 24f), new Vector2(250f, 52f), OnAbstainClicked, out _);

            continueButton = RuntimeUi.CreateButton(p, "ContinueButton", "CONTINUE", ContinueColor, RuntimeUi.TextPrimary, 20,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(260f, 52f), OnContinueClicked, out _);

            confirmButton.gameObject.SetActive(false);
            abstainButton.gameObject.SetActive(false);
            continueButton.gameObject.SetActive(false);
            ballotArea.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ VotingManager events

        private void HandleMeetingStarted()
        {
            Open();
        }

        private void HandleVotesResolved(VoteResult result)
        {
            if (isOpen) RefreshView();
        }

        private void HandleMeetingEnded()
        {
            if (isOpen) ForceClose();
        }

        // ------------------------------------------------------------------ Open / close

        private void Open()
        {
            EnsureBuilt();
            ResolveSceneReferences();
            Subscribe();

            if (isOpen) ForceClose();
            if (votingManager == null) return;

            PlayerState local = PlayerState.LocalPlayer;
            if (local == null)
            {
                Debug.LogWarning("[MeetingPanel] No local PlayerState; meeting card not shown.", this);
                return;
            }

            PlayerControlLock controlLock = local.GetComponent<PlayerControlLock>();
            if (controlLock == null)
            {
                Debug.LogError("[MeetingPanel] Local player has no PlayerControlLock; refusing to open.", this);
                return;
            }

            // The meeting card is modal: release any pause overlay sitting on top of it first.
            if (PauseMenu.IsPaused) PauseMenu.ForceResumeIfOpen();

            activeLock = controlLock;
            activeLock.Acquire(this, ControlLockFlags.ModalTask);

            RuntimeUi.EnsureEventSystem();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);

            pendingTargetId = NoSelection;
            cachedTimerSeconds = -1;
            CaptureLocalSnapshot(local);

            RebuildBallotRows();
            RefreshSummary();
            RefreshView();

            isOpen = true;
            canvas.gameObject.SetActive(true);
            Sfx.Play(SfxId.UiOpen);
        }

        /// <summary>True while the meeting card is showing (used by PauseMenu modal arbitration).</summary>
        public bool IsOpen => isOpen;

        /// <summary>
        /// Unconditional teardown: releases this panel's lock lease, drops dynamic rows and hides the canvas.
        /// Silent by construction — forced closes (F5 reset, round over, role/cycle reset, disable) never play a cue.
        /// </summary>
        public void ForceClose()
        {
            isOpen = false;
            viewState = ViewState.Hidden;
            pendingTargetId = NoSelection;
            cachedLocalPlayer = null;

            if (activeLock != null)
            {
                activeLock.Release(this);
                activeLock = null;
            }

            ClearBallotRows();
            if (canvas != null && canvas.gameObject.activeSelf) canvas.gameObject.SetActive(false);
        }

        /// <summary>
        /// Player-initiated close (Continue button, result-card Enter/Esc): plays UiClose once if the card was
        /// open, then tears down. The only path allowed to emit the close cue.
        /// </summary>
        public void CloseFromPlayer()
        {
            if (!isOpen) return;
            Sfx.Play(SfxId.UiClose);
            ForceClose();
        }

        private void CaptureLocalSnapshot(PlayerState local)
        {
            cachedLocalPlayer = local;
            if (local == null) return;
            cachedLocalRole = local.Role;
            cachedLocalAlive = local.IsAlive;
        }

        private void ClearBallotRows()
        {
            for (int i = 0; i < ballotRows.Count; i++)
            {
                GameObject root = ballotRows[i].Root;
                if (root == null) continue;
                root.SetActive(false);
                if (Application.isPlaying) Destroy(root);
                else DestroyImmediate(root);
            }
            ballotRows.Clear();
        }

        private void RebuildBallotRows()
        {
            ClearBallotRows();
            if (ballotArea == null || votingManager == null) return;

            IReadOnlyList<PlayerState> voters = votingManager.EligibleVoters;
            PlayerState local = PlayerState.LocalPlayer;

            // Self-votes are always rejected (VotingManager.CastVote), so the local player never gets a target row.
            int targetCount = 0;
            for (int i = 0; i < voters.Count; i++)
            {
                if (voters[i] != null && !ReferenceEquals(voters[i], local)) targetCount++;
            }
            int shown = Mathf.Min(targetCount, MaxBallotTargets);
            if (shown == 0) return;

            // Up to 4 rows keep the original 50 px look; more compress pitch/height/font to fit BallotAreaHeight.
            float pitch = Mathf.Min(RowPitchMax, BallotAreaHeight / shown);
            float rowHeight = pitch >= RowPitchMax ? RowHeightMax : Mathf.Max(RowHeightMin, pitch - RowHeightPad);
            int fontSize = pitch >= 50f ? 20 : pitch >= 40f ? 18 : pitch >= 30f ? 16 : pitch >= 24f ? 14 : 12;

            int rowIndex = 0;
            for (int i = 0; i < voters.Count && rowIndex < shown; i++)
            {
                PlayerState target = voters[i];
                if (target == null || ReferenceEquals(target, local)) continue;

                int targetId = target.PlayerId;
                string label = target.DisplayName;

                Button button = RuntimeUi.CreateButton(ballotArea, $"Target_{targetId}_{rowIndex}", label, RowIdle, RuntimeUi.TextPrimary, fontSize,
                    new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -(rowIndex * pitch)), new Vector2(760f, rowHeight), null, out _);
                button.onClick.AddListener(() => SelectTarget(targetId));

                ballotRows.Add(new BallotRow
                {
                    Root = button.gameObject,
                    Button = button,
                    Background = button.targetGraphic as Image,
                    TargetPlayerId = targetId
                });
                rowIndex++;
            }
        }

        // ------------------------------------------------------------------ Rendering

        private ViewState ComputeState()
        {
            if (votingManager == null) return ViewState.Hidden;
            if (!votingManager.IsMeetingActive || votingManager.IsResolved) return ViewState.Result;

            PlayerState local = PlayerState.LocalPlayer;
            if (local == null || !local.IsAlive || !votingManager.IsEligibleVoter(local)) return ViewState.Observer;
            if (votingManager.HasVoted(local.PlayerId)) return ViewState.BallotCast;
            return ViewState.Ballot;
        }

        private void RefreshSummary()
        {
            if (summaryText == null || votingManager == null) return;

            int day = dayCycle != null ? dayCycle.CurrentDay : 0;
            string triggerLabel = votingManager.ActiveTrigger == MeetingTrigger.EmergencyButton ? "EMERGENCY MEETING" : "SCHEDULED MEETING";
            if (subtitleText != null) subtitleText.text = $"DAY {day} / {DayCycleManager.DaysInCycle}  —  {triggerLabel}  —  {votingManager.ActiveReason}";

            int registered = 0;
            int alive = 0;
            GameManager gm = GameManager.Instance;
            if (gm != null)
            {
                IReadOnlyList<PlayerState> players = gm.Players;
                registered = players.Count;
                for (int i = 0; i < players.Count; i++)
                {
                    if (players[i] != null && players[i].IsAlive) alive++;
                }
            }

            int eligible = votingManager.EligibleVoterCount;
            PlayerState local = PlayerState.LocalPlayer;

            int targetCount = 0;
            IReadOnlyList<PlayerState> voters = votingManager.EligibleVoters;
            for (int i = 0; i < voters.Count; i++)
            {
                if (voters[i] != null && !ReferenceEquals(voters[i], local)) targetCount++;
            }
            bool localEligible = local != null && local.IsAlive && votingManager.IsEligibleVoter(local);

            string youLine = "You: no local player";
            if (local != null)
            {
                string roleLabel = RoleLabel(local.Role);
                int done = local.Tasks != null ? Mathf.Min(local.Tasks.TasksCompleted, local.Tasks.TasksRequired) : 0;
                int required = local.Tasks != null ? local.Tasks.TasksRequired : 0;
                string carried = local.Inventory != null ? CarryItemInfo.GetDisplayName(local.Inventory.CarriedItem) : "Empty hands";
                youLine = $"You: {local.DisplayName} — {roleLabel}    Tasks: {done}/{required}    Carrying: {carried}";
            }

            string ballotHint;
            if (eligible == 0)
                ballotHint = "No living registered player can vote — this meeting resolves without a ballot.";
            else if (targetCount == 0)
                ballotHint = localEligible
                    ? "You are the only eligible voter: self-votes are not allowed — abstain to conclude without an exile."
                    : "No other eligible player can be targeted — abstain to conclude without an exile.";
            else if (targetCount > MaxBallotTargets)
                ballotHint = $"Select a living player below (first {MaxBallotTargets} of {targetCount} shown), then confirm. Plurality exiles; a tie exiles no one.";
            else if (localEligible)
                ballotHint = "Select another living player below (you cannot vote for yourself), then confirm. Plurality exiles; a tie exiles no one.";
            else
                ballotHint = "Select a living player below, then confirm. Plurality exiles; a tie exiles no one.";

            summaryText.text =
                youLine + "\n" +
                $"Players registered: {registered}    Alive: {alive}    Eligible voters: {eligible}\n" +
                "Scope: local prototype — no remote players are simulated.\n" +
                "Voters and suspects are the PlayerStates registered in GameManager.\n" +
                ballotHint;
        }

        private static string RoleLabel(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Healthy: return "HEALTHY SURVIVOR";
                case PlayerRole.Infected: return "INFECTED SURVIVOR";
                case PlayerRole.CursedImposter: return "CURSED IMPOSTER";
                case PlayerRole.Exiled: return "EXILED";
                default: return role.ToString().ToUpperInvariant();
            }
        }

        private void RefreshView()
        {
            if (votingManager == null) return;

            viewState = ComputeState();
            RefreshSummary();

            bool showBallot = viewState == ViewState.Ballot;

            if (ballotArea != null && ballotArea.gameObject.activeSelf != showBallot)
                ballotArea.gameObject.SetActive(showBallot);

            if (confirmButton != null)
            {
                if (confirmButton.gameObject.activeSelf != showBallot) confirmButton.gameObject.SetActive(showBallot);
                confirmButton.interactable = showBallot && pendingTargetId != NoSelection;
            }

            if (abstainButton != null && abstainButton.gameObject.activeSelf != showBallot)
                abstainButton.gameObject.SetActive(showBallot);

            bool showContinue = viewState == ViewState.Result;
            if (continueButton != null && continueButton.gameObject.activeSelf != showContinue)
                continueButton.gameObject.SetActive(showContinue);

            for (int i = 0; i < ballotRows.Count; i++)
            {
                if (ballotRows[i].Button != null) ballotRows[i].Button.interactable = showBallot;
            }
            ApplyRowHighlight();

            PlayerState local = PlayerState.LocalPlayer;
            VoteResult result = votingManager.LastResult;

            switch (viewState)
            {
                case ViewState.Ballot:
                    SetStatus("YOUR BALLOT", RuntimeUi.Accent);
                    SetResultText(string.Empty);
                    break;

                case ViewState.BallotCast:
                    SetStatus("VOTE RECORDED", RuntimeUi.Accent);
                    SetResultText("Your ballot is in.\nWaiting for the remaining players to vote...");
                    break;

                case ViewState.Observer:
                    SetStatus("MEETING IN PROGRESS", RuntimeUi.TextMuted);
                    SetResultText(local != null && !local.IsAlive
                        ? "You are exiled and cannot vote.\nWaiting for the remaining players to vote..."
                        : "You are not an eligible voter in this meeting.\nWaiting for the remaining players to vote...");
                    break;

                case ViewState.Result:
                    bool localExiled = result.ExiledSomeone && local != null && result.TargetPlayerId == local.PlayerId;
                    switch (result.Kind)
                    {
                        case VoteOutcomeKind.Exiled:
                            SetStatus(localExiled ? "YOU WERE EXILED" : $"{result.TargetDisplayName.ToUpperInvariant()} WAS EXILED",
                                localExiled ? RuntimeUi.Danger : RuntimeUi.Accent);
                            SetResultText(localExiled
                                ? $"{result.TargetVotes} vote(s) of {result.BallotsCast} ballot(s) cast — {result.EligibleVoters} eligible voter(s).\nYou can no longer complete tasks, use vents, or vote.\nContinue resumes the day cycle."
                                : $"{result.TargetVotes} vote(s) of {result.BallotsCast} ballot(s) cast — {result.EligibleVoters} eligible voter(s).\nContinue resumes the day cycle.");
                            break;

                        case VoteOutcomeKind.Tie:
                            SetStatus("TIE VOTE — NO EXILE", RuntimeUi.TextPrimary);
                            SetResultText($"Top count was {result.TargetVotes} vote(s), shared by more than one suspect — no one is exiled.\nContinue resumes the day cycle.");
                            break;

                        case VoteOutcomeKind.AllAbstained:
                            SetStatus("NO EXILE — ABSTAINED", RuntimeUi.TextPrimary);
                            SetResultText($"{result.BallotsCast} of {result.EligibleVoters} eligible voter(s) abstained — no one is exiled.\nContinue resumes the day cycle.");
                            break;

                        case VoteOutcomeKind.NoEligibleVoters:
                            SetStatus("NO ELIGIBLE VOTERS", RuntimeUi.TextPrimary);
                            SetResultText("No living registered player could vote — no one is exiled.\nContinue resumes the day cycle.");
                            break;

                        default:
                            SetStatus("NO VOTE", RuntimeUi.TextPrimary);
                            SetResultText("No vote was held.\nContinue resumes the day cycle.");
                            break;
                    }
                    break;
            }
        }

        private void ApplyRowHighlight()
        {
            for (int i = 0; i < ballotRows.Count; i++)
            {
                BallotRow row = ballotRows[i];
                if (row.Background == null) continue;
                row.Background.color = row.TargetPlayerId == pendingTargetId ? RowSelected : RowIdle;
            }
        }

        private void SetStatus(string text, Color color)
        {
            if (statusText == null) return;
            statusText.text = text ?? string.Empty;
            statusText.color = color;
        }

        private void SetResultText(string text)
        {
            if (resultText == null) return;
            resultText.text = text ?? string.Empty;
            resultText.gameObject.SetActive(!string.IsNullOrEmpty(text));
        }

        // ------------------------------------------------------------------ Input

        private void SelectTarget(int targetPlayerId)
        {
            if (!isOpen || viewState != ViewState.Ballot) return;
            pendingTargetId = targetPlayerId;
            ApplyRowHighlight();
            if (confirmButton != null) confirmButton.interactable = true;
        }

        private void OnConfirmClicked()
        {
            if (!isOpen || viewState != ViewState.Ballot || pendingTargetId == NoSelection) return;

            PlayerState local = PlayerState.LocalPlayer;
            if (local == null || votingManager == null) return;

            // Single-player: CastVote resolves inside this call and VotesResolved refreshes the view to Result.
            // A rejection (self-vote, exiled voter/target, already voted) drops the selection, re-renders from
            // authority state and leaves a visible rejection line instead of silently doing nothing (V09 M4).
            // Route the ballot through the authority (which delegates to VotingManager.CastVote), so the
            // same vote path a server will run is exercised.
            bool recorded = GameAuthority.Current.ReportVote(local.PlayerId, pendingTargetId).IsOk;
            if (!recorded) pendingTargetId = NoSelection;
            if (isOpen) RefreshView();
            if (!recorded && isOpen) SetStatus("That vote is not allowed.", RuntimeUi.Danger);
        }

        private void OnAbstainClicked()
        {
            if (!isOpen || viewState != ViewState.Ballot) return;

            PlayerState local = PlayerState.LocalPlayer;
            if (local == null || votingManager == null) return;

            GameAuthority.Current.ReportVote(local.PlayerId, VoteResult.AbstainTargetId);
            if (isOpen) RefreshView();
        }

        private void OnContinueClicked()
        {
            if (!isOpen || viewState != ViewState.Result) return;

            CloseFromPlayer(); // player input: plays UiClose once and closes; MeetingEnded that follows is a no-op
            // Route the continue through the authority so the same conclude path a server will run is used.
            GameAuthority.Current.ConcludeMeeting(); // ends via PhaseChanged -> MeetingEnded -> ForceClose
            if (isOpen) ForceClose();                 // safety net if the phase event did not fire (silent)
        }

        private void Update()
        {
            if (!isOpen) return;

            // Re-assert the modal lease if the lock owner was reset while the card stayed open.
            if (activeLock == null)
            {
                ForceClose();
                return;
            }
            if (!activeLock.HasLock(this))
            {
                activeLock.Acquire(this, ControlLockFlags.ModalTask);
            }

            // Round over (e.g. an exile in a networked lobby completed a win condition): outcome banner wins.
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver)
            {
                ForceClose();
                return;
            }

            // Non-looping cycle finished (Day 7 meeting expired without a phase advance): never leave the card stuck (V09 M1).
            if (dayCycle != null && dayCycle.CycleFinished)
            {
                ForceClose();
                return;
            }

            // Role / alive changes while open (debug role switch, exile from authority) must re-render the ballot
            // or Observer view; polling these two fields is allocation-free and survives missed events (V03 F4).
            PlayerState local = PlayerState.LocalPlayer;
            if (!ReferenceEquals(cachedLocalPlayer, local)
                || (local != null && (local.Role != cachedLocalRole || local.IsAlive != cachedLocalAlive)))
            {
                CaptureLocalSnapshot(local);
                RefreshView();
            }

            if (dayCycle != null && timerText != null)
            {
                int seconds = Mathf.Max(0, Mathf.CeilToInt(dayCycle.PhaseTimeRemaining));
                if (seconds != cachedTimerSeconds)
                {
                    cachedTimerSeconds = seconds;
                    timerText.text = $"{seconds / 60:00}:{seconds % 60:00}";
                }
            }

            if (viewState == ViewState.Result)
            {
                if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
                {
                    OnContinueClicked();
                    return;
                }

                if (Input.GetKeyDown(KeyCode.Escape))
                {
                    // Result-card Esc closes the meeting; tell PauseMenu this Esc was consumed by a modal.
                    PauseMenu.NotifyModalClosedByEscape();
                    OnContinueClicked();
                }
            }
        }
    }
}
