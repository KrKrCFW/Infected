using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Corridor drinking fountain. A Cursed Imposter contaminates it with Q (inherited from TaskStation);
    /// a Healthy survivor who holds E to drink while it is contaminated gains infection risk once per round.
    /// Pure infection vector: never records a task completion.
    /// </summary>
    public class WaterFountain : TaskStation, IHoldInteractable
    {
        private const string PromptDrink = "Hold [E] Drink water";
        private const string PromptAlreadyDrank = "Water tastes off — you've had enough";

        [Header("Water fountain")]
        [Tooltip("Seconds E must be held to finish drinking.")]
        [SerializeField] private float drinkHoldDuration = 1.2f;

        public float HoldDuration => Mathf.Max(0.05f, drinkHoldDuration);

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return InteractionPrompt.None;

            // Only the player who already paid the risk at a contaminated fountain sees the lockout.
            // An uncontaminated or not-yet-charged player sees the plain prompt (no contamination reveal).
            if (IsContaminated && HasCharged(player)) return new InteractionPrompt(PromptAlreadyDrank, false);

            return new InteractionPrompt(PromptDrink, true);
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
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return;

            if (IsContaminated && HasCharged(player)) return;

            if (IsContaminated)
            {
                // Base guards: contaminated, Role == Healthy, once per player per round.
                ApplyContaminatedCompletionRisk(player);
                Debug.Log($"[WaterFountain] {player.DisplayName} drank from contaminated {name} (risk now {player.InfectionRisk:0.#}).");
            }
            else
            {
                Debug.Log($"[WaterFountain] {player.DisplayName} drank from {name}.");
            }

            // Deliberately no player.Tasks.RecordCompletion(...) — this station never counts toward TaskProgress.
        }

        protected override void OnContaminated(PlayerState by)
        {
            // Hook for networked VFX/audio broadcast; base already toggled contaminationVisual.
            Debug.Log($"[WaterFountain] {name} water supply contaminated.");
        }
    }
}
