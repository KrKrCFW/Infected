using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Dormitory cot rest point. Only usable during Night: an alive local player holds E to sleep
    /// through the remainder of the night, which advances the phase (Night -> Meeting). Trade-off:
    /// skips night task time and leaves the vote to the coming meeting.
    /// </summary>
    public class DormRestInteractable : MonoBehaviour, IHoldInteractable
    {
        private const string PromptRest = "Hold [E] Sleep through the night";

        [Header("Dorm rest")]
        [Tooltip("Seconds E must be held to fall asleep.")]
        [SerializeField] private float restHoldDuration = 2.0f;

        public float HoldDuration => Mathf.Max(0.05f, restHoldDuration);

        private static DayCycleManager Cycle
        {
            get
            {
                DayCycleManager cycle = DayCycleManager.Instance;
                if (cycle == null && GameManager.Instance != null) cycle = GameManager.Instance.DayCycle;
                return cycle;
            }
        }

        private bool CanRest(PlayerInteractor interactor)
        {
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return false;
            DayCycleManager cycle = Cycle;
            if (cycle == null || cycle.CurrentPhase != GamePhase.Night) return false;
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            // Crew-side only: the rest action advances the global phase, so block non-local,
            // dead and non-survivor (Cursed/Exiled) players from cutting the Night window.
            if (player == null || !player.IsLocalPlayer || !player.IsAlive || !player.CanCompleteTasks) return false;
            return true;
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (!CanRest(interactor)) return InteractionPrompt.None;
            return new InteractionPrompt(PromptRest, true);
        }

        // Hold-only interaction: PlayerInteractor starts the ring on E down and calls OnHoldCompleted.
        public void Interact(PlayerInteractor interactor)
        {
        }

        public void OnHoldProgress(PlayerInteractor interactor, float progress)
        {
        }

        public void OnHoldCancelled(PlayerInteractor interactor)
        {
        }

        public void OnHoldCompleted(PlayerInteractor interactor)
        {
            if (!CanRest(interactor)) return;
            DayCycleManager cycle = Cycle;
            PlayerState player = interactor.PlayerState;

            // Route the night-skip through the authority (which delegates to DayCycleManager.AdvancePhase).
            GameAuthority.Current.AdvancePhase();

            // AdvancePhase no-ops while another phase change is in flight; only claim the sleep
            // when the phase actually moved out of Night.
            if (cycle.CurrentPhase == GamePhase.Night) return;

            if (FeedbackToastHud.Instance != null)
            {
                FeedbackToastHud.Instance.Show("You sleep through the night", new Color(0.65f, 0.7f, 0.95f), "rest");
            }
            Debug.Log($"[DormRestInteractable] {player.DisplayName} slept through the night (day {cycle.CurrentDay}, now {cycle.CurrentPhase}).");
        }
    }
}
