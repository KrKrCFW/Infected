namespace Infected
{
    /// <summary>Result of asking an interactable what it wants to show on the crosshair HUD.</summary>
    public struct InteractionPrompt
    {
        /// <summary>Text shown under the crosshair. Empty hides the line.</summary>
        public string Text;

        /// <summary>True when the primary action (E) can be performed right now.</summary>
        public bool Available;

        public static InteractionPrompt None => new InteractionPrompt(string.Empty, false);

        public InteractionPrompt(string text, bool available)
        {
            Text = text ?? string.Empty;
            Available = available;
        }
    }

    /// <summary>Anything the player can look at and press E on (or hold E on via IHoldInteractable).</summary>
    public interface IInteractable
    {
        InteractionPrompt GetPrompt(PlayerInteractor interactor);
        void Interact(PlayerInteractor interactor);
    }

    /// <summary>
    /// Tactile interactions that require holding E while a progress ring fills on the crosshair
    /// (USB data download/upload, fruit plucking, future fuel generator, ...).
    /// </summary>
    public interface IHoldInteractable : IInteractable
    {
        /// <summary>Seconds the player must hold E. Values &lt;= 0 are treated as instant.</summary>
        float HoldDuration { get; }

        /// <summary>Called every frame while holding, with progress in 0..1.</summary>
        void OnHoldProgress(PlayerInteractor interactor, float progress);

        /// <summary>Called once when the ring fills.</summary>
        void OnHoldCompleted(PlayerInteractor interactor);

        /// <summary>Called if the player releases E, looks away, a modal lock interrupts the hold, or the round resets.</summary>
        void OnHoldCancelled(PlayerInteractor interactor);
    }

    /// <summary>
    /// Sabotage hook shared by task stations. The Cursed Imposter contaminates with Q;
    /// a Survivor completing a contaminated station receives infection risk.
    /// </summary>
    public interface IContaminatable
    {
        bool IsContaminated { get; }
        /// <summary>True when Contaminate(player) would actually be accepted right now (role, state, station availability).</summary>
        bool CanContaminate(PlayerState player);
        void Contaminate(PlayerState by);
    }
}
