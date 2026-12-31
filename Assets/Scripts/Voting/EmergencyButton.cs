using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Wall button that lets a living player call an emergency Meeting during any non-Meeting phase.
    /// Dumb interactable: every rule (once per day, alive caller, not round over, not already in a meeting)
    /// is enforced by VotingManager.RequestEmergencyMeeting, so a networked button calls the same hook.
    /// </summary>
    public class EmergencyButton : MonoBehaviour, IInteractable
    {
        [SerializeField] private string locationLabel = "Main Hall";

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            VotingManager voting = VotingManager.Instance;
            DayCycleManager dayCycle = DayCycleManager.Instance;

            if (player == null || voting == null || dayCycle == null) return InteractionPrompt.None;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return InteractionPrompt.None;
            if (!player.IsAlive) return InteractionPrompt.None;

            if (voting.IsMeetingActive || dayCycle.CurrentPhase == GamePhase.Meeting)
                return new InteractionPrompt("Meeting already in session", false);

            if (voting.HasUsedEmergencyToday)
                return new InteractionPrompt("Emergency meeting already called today", false);

            if (!voting.HasEmergencyPhaseBridge)
                return new InteractionPrompt("Emergency meeting unavailable", false);

            return new InteractionPrompt("[" + interactor.PrimaryKey + "] Sound Emergency Meeting (" + locationLabel + ")", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            PlayerState player = interactor != null ? interactor.PlayerState : null;
            if (player == null) return;

            // Route the emergency call through the authority (which delegates to VotingManager and owns the
            // once-per-day / phase / aliveness rules server-side).
            if (GameAuthority.Current.CallEmergencyMeeting(player.PlayerId).IsOk)
            {
                Debug.Log($"[EmergencyButton] {player.DisplayName} called an emergency meeting from {locationLabel}.");
            }
        }
    }
}
