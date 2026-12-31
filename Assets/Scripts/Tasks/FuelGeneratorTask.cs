using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Fuel generator station (starter / full hook): a Survivor carries the Jerrycan from the Cafeteria to the
    /// Maintenance room, holds E to refuel, and the generator completes the station for that player.
    /// Contamination is inherited from TaskStation: a Cursed Imposter contaminates with Q, and a Healthy survivor
    /// who completes the contaminated generator takes the station's infection risk once per Healthy streak.
    /// Completion is recorded per player (PlayerTaskProgress) so the station can credit one task like any other.
    /// </summary>
    public class FuelGeneratorTask : TaskStation, IHoldInteractable
    {
        private const string PromptRefuel = "Hold [E] Refuel generator";
        private const string PromptNeedsFuel = "Generator is dry — find the Jerrycan";
        private const string PromptComplete = "Generator is running";

        [Header("Fuel generator")]
        [Tooltip("Seconds E must be held to finish refuelling.")]
        [SerializeField] private float refuelHoldDuration = 2.5f;

        public float HoldDuration => Mathf.Max(0.05f, refuelHoldDuration);

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null || !player.CanCompleteTasks) return InteractionPrompt.None;

            if (player.Tasks != null && player.Tasks.HasCompleted(StationId))
            {
                return new InteractionPrompt(PromptComplete, false);
            }

            if (player.Inventory == null || !player.Inventory.Has(CarryItemType.Jerrycan))
            {
                return new InteractionPrompt(PromptNeedsFuel, false);
            }

            return new InteractionPrompt(PromptRefuel, true);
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
            // Route the refuel through the authority so the same credit/risk path a server will run is used.
            if (player != null) GameAuthority.Current.RefuelGenerator(player.PlayerId, StationId);
        }

        /// <summary>
        /// Player-based refuel used by the authority (<see cref="RefuelGenerator"/>). Same guards and side
        /// effects as the interactor path: credit first, then Jerrycan consumption + contamination risk.
        /// Returns true when the refuel was accepted.
        /// </summary>
        public bool TryRefuelFor(PlayerState player)
        {
            if (player == null || !player.CanCompleteTasks) return false;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return false;
            if (player.Tasks == null || player.Inventory == null) return false;
            if (player.Tasks.HasCompleted(StationId)) return false;
            if (!player.Inventory.Has(CarryItemType.Jerrycan)) return false;

            // Credit first, then risk (same order as CodeTask / WireTask / FruitTree): a completion that reaches
            // the task goal settles CrewWon first, and the risk helper skips post-outcome mutation.
            if (!player.Tasks.RecordCompletion(StationId)) return false;
            player.Inventory.RemoveItem(CarryItemType.Jerrycan);
            ApplyContaminatedCompletionRisk(player);

            if (player.IsLocalPlayer) Sfx.Play(SfxId.ItemPickup, 0.9f, 0.8f);
            Debug.Log($"[FuelGeneratorTask] {player.DisplayName} refuelled {name}.");
            return true;
        }

        protected override void OnContaminated(PlayerState by)
        {
            Debug.Log($"[FuelGeneratorTask] {name} fuel contaminated.");
        }
    }
}
