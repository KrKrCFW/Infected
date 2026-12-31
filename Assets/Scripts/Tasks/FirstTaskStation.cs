using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// One player's orientation task in their deployment room. It is NOT a TaskStation: it never grants
    /// crew task credit, never takes contamination and never touches the 5-task win rule. It exists only
    /// to gate the infected reveal: every player (local + 5 bots) has exactly one, and when all six are
    /// complete RoundFlowDirector deals the CursedImposter role.
    /// </summary>
    [DisallowMultipleComponent]
    public class FirstTaskStation : MonoBehaviour, IHoldInteractable
    {
        [Header("Identity")]
        [SerializeField] private string stationId = "first_task";
        [Tooltip("0 = local player, 1..5 = bot_1..bot_5.")]
        [SerializeField] private int assignedPlayerId = 0;
        [SerializeField] private string title = "CHECK IN";
        [SerializeField] private string roomName = "MAIN HALL";

        [Header("Interaction")]
        [SerializeField] private float holdDuration = 1.8f;

        [Header("Visuals")]
        [Tooltip("Beacon / glow shown while the task is still pending.")]
        [SerializeField] private GameObject pendingVisual;
        [Tooltip("Green 'done' visual shown once the task is complete.")]
        [SerializeField] private GameObject completedVisual;

        [Header("Bot navigation")]
        [Tooltip("Where a bot stands to work this station. Falls back to the root position.")]
        [SerializeField] private Transform usePoint;
        [SerializeField] private Transform lookPoint;

        private bool completed;

        public string StationId => stationId;
        public int AssignedPlayerId => assignedPlayerId;
        public string Title => title;
        public string RoomName => roomName;
        public float HoldDuration => Mathf.Max(0.05f, holdDuration);
        public bool IsCompleted => completed;

        public Vector3 UsePoint => usePoint != null ? usePoint.position : transform.position;

        public Vector3 LookPoint
        {
            get
            {
                if (lookPoint != null) return lookPoint.position;
                return transform.position + Vector3.up * 1.05f;
            }
        }

        private void Awake()
        {
            RefreshVisuals();
        }

        public void ResetForRound()
        {
            completed = false;
            RefreshVisuals();
        }

        public void SetCompleted(bool value)
        {
            if (completed == value) return;
            completed = value;
            RefreshVisuals();
        }

        private void RefreshVisuals()
        {
            if (pendingVisual != null) pendingVisual.SetActive(!completed);
            if (completedVisual != null) completedVisual.SetActive(completed);
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (completed) return new InteractionPrompt($"{title} — done", false);

            PlayerState player = interactor != null ? interactor.PlayerState : null;
            RoundFlowDirector director = RoundFlowDirector.Instance;

            if (player == null || director == null) return InteractionPrompt.None;
            if (player.PlayerId != assignedPlayerId)
            {
                return new InteractionPrompt($"{title} — {roomName} first task", false);
            }

            if (director.Stage == RoundFlowStage.Deploying)
            {
                return new InteractionPrompt("Deploying…", false);
            }

            if (director.Stage != RoundFlowStage.FirstTasks)
            {
                return new InteractionPrompt("First tasks are over", false);
            }

            return new InteractionPrompt($"Hold [E] {title} ({HoldDuration:0.0}s)", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            // Hold-only interaction: PlayerInteractor fills the ring and calls OnHoldCompleted.
        }

        public void OnHoldProgress(PlayerInteractor interactor, float progress)
        {
        }

        public void OnHoldCompleted(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            // Route the first-task completion through the authority so the same reveal path a server will
            // run is exercised (the authority re-validates the opening stage, station assignment and range).
            if (player != null) GameAuthority.Current.CompleteFirstTask(player.PlayerId, StationId);
        }

        /// <summary>
        /// Player-based completion used by the authority (<see cref="CompleteFirstTask"/>). Same guards and
        /// side effects as the interactor path. Returns true when the first task was accepted.
        /// </summary>
        public bool TryCompleteFor(PlayerState player)
        {
            if (completed) return false;
            if (player == null) return false;
            RoundFlowDirector director = RoundFlowDirector.Instance;
            if (director == null) return false;
            if (player.PlayerId != assignedPlayerId) return false;
            if (director.Stage != RoundFlowStage.FirstTasks) return false;

            director.NotifyFirstTaskCompleted(player);
            return true;
        }

        public void OnHoldCancelled(PlayerInteractor interactor)
        {
        }
    }
}
