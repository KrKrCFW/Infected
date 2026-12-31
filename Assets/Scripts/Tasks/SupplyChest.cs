using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Locked supply chest (Maintenance / Dormitory). Opens from <see cref="unlockDay"/> onward and is a
    /// single-use, round-persistent cache: a Healthy survivor takes one antiviral dose that removes
    /// <see cref="riskRelief"/> infection risk (clamped at 0). Never grants task credit.
    /// </summary>
    public class SupplyChest : MonoBehaviour, IInteractable
    {
        [Header("Supply chest identity")]
        [Tooltip("Stable id used in logs. Falls back to GameObject name.")]
        [SerializeField] private string chestId = "";
        [Tooltip("Day (1-based) from which the chest unlocks.")]
        [SerializeField] private int unlockDay = 2;
        [Tooltip("Infection risk removed from the Healthy survivor who opens the chest.")]
        [SerializeField] private float riskRelief = 25f;
        [Tooltip("Optional child (lid, glow) shown after the chest has been opened this round.")]
        [SerializeField] private GameObject openedVisual;

        private bool opened;
        private string lockedPrompt;

        public string ChestId => string.IsNullOrEmpty(chestId) ? name : chestId;
        public bool IsOpened => opened;
        public int UnlockDay => Mathf.Clamp(unlockDay, 1, DayCycleManager.DaysInCycle);

        private static int CurrentDay
        {
            get
            {
                DayCycleManager day = DayCycleManager.Instance;
                return day != null ? day.CurrentDay : 1;
            }
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return InteractionPrompt.None;
            if (opened) return new InteractionPrompt("Supply chest — empty", false);
            if (CurrentDay < UnlockDay) return new InteractionPrompt(lockedPrompt, false);

            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || player.Role != PlayerRole.Healthy)
            {
                return new InteractionPrompt("Supply chest — Healthy survivors only", false);
            }
            if (player.InfectionRisk <= 0f)
            {
                return new InteractionPrompt("Supply chest — no infection risk to treat", false);
            }
            return new InteractionPrompt("Open supply chest", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (opened) return;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return;
            if (CurrentDay < UnlockDay) return;
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || player.Role != PlayerRole.Healthy) return;
            // Never burn a one-use chest at zero risk: the dose does not bank leftover relief.
            if (player.InfectionRisk <= 0f) return;

            opened = true;
            if (openedVisual != null) openedVisual.SetActive(true);

            float before = player.InfectionRisk;
            float relief = float.IsNaN(riskRelief) || float.IsInfinity(riskRelief) ? 0f : Mathf.Max(0f, riskRelief);
            player.SetInfectionRisk(Mathf.Max(0f, before - relief));
            float removed = Mathf.Max(0f, before - player.InfectionRisk);

            if (player.IsLocalPlayer)
            {
                Sfx.Play(SfxId.ItemPickup, 0.9f, 0.8f);
                FeedbackToastHud toast = FeedbackToastHud.Instance;
                if (toast != null)
                {
                    toast.Show("SUPPLY CACHE: risk -" + Mathf.RoundToInt(removed) + "%", new Color(0.55f, 0.95f, 0.65f), "chest");
                }
            }

            Debug.Log($"[SupplyChest] {player.DisplayName} opened {ChestId} (risk {before:0.#} -> {player.InfectionRisk:0.#}).");
        }

        /// <summary>Called by GameManager.RestartRound. Re-locks the chest for the new round.</summary>
        public void ResetForRound()
        {
            opened = false;
            if (openedVisual != null) openedVisual.SetActive(false);
        }

        private void Awake()
        {
            if (string.IsNullOrEmpty(chestId)) chestId = name;
            // Cache once: UnlockDay is fixed per chest and GetPrompt runs on the interactor's 4 Hz probe.
            lockedPrompt = "Locked supply chest — opens Day " + UnlockDay;
            if (openedVisual != null) openedVisual.SetActive(false);
        }
    }
}
