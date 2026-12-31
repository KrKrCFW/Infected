using UnityEngine;

namespace Infected
{
    /// <summary>Deployment console in the waiting lobby. E starts the countdown once all six students joined.</summary>
    [DisallowMultipleComponent]
    public class LobbyStartConsole : MonoBehaviour, IInteractable
    {
        [SerializeField] private LobbyController controller;
        [SerializeField] private Light beacon;
        [SerializeField] private Renderer beaconRenderer;
        [SerializeField] private Color waitingColor = new Color(1f, 0.62f, 0.22f, 1f);
        [SerializeField] private Color readyColor = new Color(0.32f, 0.95f, 0.72f, 1f);
        [SerializeField] private Color countdownColor = new Color(0.45f, 0.72f, 1f, 1f);

        private MaterialPropertyBlock block;

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (controller == null) return InteractionPrompt.None;
            if (controller.IsDeploying) return new InteractionPrompt("Deploying to school…", false);
            if (controller.CountdownActive)
            {
                return new InteractionPrompt($"Deploying in {Mathf.CeilToInt(controller.CountdownRemaining)}…  ([Esc] cancel)", false);
            }
            if (!controller.AllJoined)
            {
                return new InteractionPrompt($"Waiting for students ({controller.JoinedCount}/{controller.TotalCount})…", false);
            }
            return new InteractionPrompt("Press [E] Deploy to school", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (controller != null) controller.RequestStart();
        }

        private void Update()
        {
            if (controller == null || beacon == null) return;
            Color color;
            float pulse;
            if (controller.IsDeploying)
            {
                color = countdownColor;
                pulse = 1f;
            }
            else if (controller.CountdownActive)
            {
                color = countdownColor;
                pulse = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 7f));
            }
            else if (controller.AllJoined)
            {
                color = readyColor;
                pulse = 0.7f + 0.3f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 2.6f));
            }
            else
            {
                color = waitingColor;
                pulse = 0.35f + 0.25f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 1.8f));
            }

            beacon.color = color;
            // Low ceiling: a 2.2-intensity point light next to the console blew out to a white slab in the lobby.
            beacon.intensity = 0.75f * pulse;
            if (beaconRenderer != null)
            {
                if (block == null) block = new MaterialPropertyBlock();
                beaconRenderer.GetPropertyBlock(block);
                block.SetColor("_Color", color);
                block.SetColor("_EmissionColor", color * (1.2f + 2.2f * pulse));
                beaconRenderer.SetPropertyBlock(block);
            }
        }
    }
}
