using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Lobby waiting-bench rest spot: hold-E flavour object, not a task (no credit, no round state).
    /// Sits on a trigger box in front of the bench so it never blocks movement.
    /// </summary>
    [DisallowMultipleComponent]
    public class BenchRestInteractable : MonoBehaviour, IHoldInteractable
    {
        private const string PromptRest = "Hold [E] Rest on the bench";
        private const float RestCooldownSeconds = 8f;

        [SerializeField] private float restHoldDuration = 1.4f;

        private float nextReadyTime;

        public float HoldDuration => Mathf.Max(0.05f, restHoldDuration);

        private bool CoolingDown => Time.unscaledTime < nextReadyTime;

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (CoolingDown) return new InteractionPrompt("Already rested — stretch your legs first", false);
            return new InteractionPrompt(PromptRest, true);
        }

        // Hold-only: PlayerInteractor fills the ring and calls OnHoldCompleted.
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
            if (CoolingDown) return;
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.IsLocalPlayer) return;

            nextReadyTime = Time.unscaledTime + RestCooldownSeconds;
            Sfx.Play(SfxId.UiClose, 0.55f, 0.85f);
            if (FeedbackToastHud.Instance != null)
            {
                FeedbackToastHud.Instance.Show("Rested on the waiting bench — ready to deploy", new Color(0.55f, 0.9f, 0.95f), "bench");
            }
            Debug.Log($"[BenchRestInteractable] {player.DisplayName} rested on the waiting bench.");
        }
    }
}
