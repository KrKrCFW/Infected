using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Flavoured water-cooler break: a non-credit hold-E object like SnackVendor. Never a TaskStation,
    /// never gated by the opening flow and never touches task credit or infection risk.
    /// </summary>
    [DisallowMultipleComponent]
    public class WaterCooler : MonoBehaviour, IHoldInteractable
    {
        [SerializeField] private float drinkHoldDuration = 1.0f;
        [SerializeField] private float cooldownSeconds = 8f;

        private float nextReadyTime;

        public float HoldDuration => Mathf.Max(0.05f, drinkHoldDuration);

        private bool CoolingDown => Time.unscaledTime < nextReadyTime;

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (CoolingDown)
            {
                float left = Mathf.Max(0f, nextReadyTime - Time.unscaledTime);
                return new InteractionPrompt($"Cooler refilling ({Mathf.CeilToInt(left)}s)", false);
            }

            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver)
            {
                return InteractionPrompt.None;
            }

            return new InteractionPrompt("Hold [E] Fill a cup of water", true);
        }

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
            Sfx.Play(SfxId.ItemPickup, 0.7f, 1.2f);
            if (FeedbackToastHud.Instance != null)
            {
                FeedbackToastHud.Instance.Show("Cold water from the cooler", new Color(0.6f, 0.85f, 1f), "cooler");
            }
            Debug.Log($"[WaterCooler] {player.DisplayName} filled a cup at {name}.");
        }
    }
}
