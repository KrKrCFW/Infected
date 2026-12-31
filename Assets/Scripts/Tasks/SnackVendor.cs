using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Vending-machine snack grab: a hold-E flavour object, not a task station (no credit, never gated
    /// by the opening flow). Each machine has a short cooldown so it stays a small interaction.
    /// </summary>
    [DisallowMultipleComponent]
    public class SnackVendor : MonoBehaviour, IHoldInteractable
    {
        [SerializeField] private float grabHoldDuration = 1.1f;
        [SerializeField] private float cooldownSeconds = 12f;

        private float nextReadyTime;

        public float HoldDuration => Mathf.Max(0.05f, grabHoldDuration);

        private bool CoolingDown => Time.unscaledTime < nextReadyTime;

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (CoolingDown)
            {
                float left = Mathf.Max(0f, nextReadyTime - Time.unscaledTime);
                return new InteractionPrompt($"Snack machine restocking ({Mathf.CeilToInt(left)}s)", false);
            }

            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver)
            {
                return InteractionPrompt.None;
            }

            return new InteractionPrompt("Hold [E] Grab a snack", true);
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
            if (player == null || !player.IsLocalPlayer || !player.IsAlive) return;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return;

            nextReadyTime = Time.unscaledTime + Mathf.Max(0.5f, cooldownSeconds);
            Sfx.Play(SfxId.ItemPickup, 0.8f, 1.08f);
            if (FeedbackToastHud.Instance != null)
            {
                FeedbackToastHud.Instance.Show("Snack grabbed from the vending machine", new Color(0.55f, 0.9f, 0.95f), "snack");
            }
            Debug.Log($"[SnackVendor] {player.DisplayName} grabbed a snack at {name}.");
        }
    }
}
