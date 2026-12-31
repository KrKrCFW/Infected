using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// One vent in the school-wide graph. Only the Cursed Imposter can enter (E).
    /// Connections are explicit references so the graph is inspectable and easy to rebuild per map.
    /// </summary>
    public class VentNode : MonoBehaviour, IInteractable
    {
        [Header("Identity")]
        [SerializeField] private string ventId = "";
        [SerializeField] private string displayName = "Vent";

        [Header("Poses")]
        [Tooltip("Camera pose while the player is inside this vent (position + rotation).")]
        [SerializeField] private Transform ventAnchor;
        [Tooltip("Ground position + facing used when exiting this vent. Player root is placed here.")]
        [SerializeField] private Transform exitPoint;

        [Header("Graph")]
        [SerializeField] private List<VentNode> connections = new List<VentNode>();

        [Header("Audio hooks (optional)")]
        [SerializeField] private AudioSource audioSource;
        [SerializeField] private AudioClip enterClip;
        [SerializeField] private AudioClip travelClip;
        [SerializeField] private AudioClip exitClip;

        public string VentId => string.IsNullOrEmpty(ventId) ? name : ventId;
        public string DisplayName => string.IsNullOrEmpty(displayName) ? name : displayName;
        public Transform VentAnchor => ventAnchor != null ? ventAnchor : transform;
        public Transform ExitPoint => exitPoint != null ? exitPoint : transform;
        public bool HasVentAnchor => ventAnchor != null;
        public bool HasExitPoint => exitPoint != null;
        public IReadOnlyList<VentNode> Connections => connections;

        /// <summary>False when VentNetwork.Rebuild found this node outside the registry (orphan or duplicate id).</summary>
        public bool IsRegistered => isRegistered;

        /// <summary>Monotonic graph revision; bumped on every edge mutation so prompt caches can detect replaced neighbours.</summary>
        public static int Revision { get; private set; }

        private bool isRegistered = true;

        private void Awake()
        {
            if (string.IsNullOrEmpty(ventId)) ventId = name;
            if (string.IsNullOrEmpty(displayName)) displayName = name;
            if (connections == null) connections = new List<VentNode>();
            if (audioSource == null) audioSource = GetComponent<AudioSource>();
        }

        internal static void BumpRevision()
        {
            unchecked { Revision++; }
        }

        internal void SetNetworkRegistered(bool registered)
        {
            isRegistered = registered;
        }

        public void AddConnection(VentNode other)
        {
            if (other == null || other == this) return;
            if (connections == null) connections = new List<VentNode>();
            if (!connections.Contains(other))
            {
                connections.Add(other);
                BumpRevision();
            }
        }

        public void RemoveConnection(VentNode other)
        {
            if (other == null || connections == null) return;
            if (connections.Remove(other)) BumpRevision();
        }

        internal void PruneConnections(HashSet<VentNode> validNodes)
        {
            if (connections == null) return;
            bool changed = false;
            for (int i = connections.Count - 1; i >= 0; i--)
            {
                VentNode other = connections[i];
                if (other == null || ReferenceEquals(other, this) || validNodes == null ||
                    !validNodes.Contains(other) || connections.IndexOf(other) != i)
                {
                    connections.RemoveAt(i);
                    changed = true;
                }
            }
            if (changed) BumpRevision();
        }

        internal void ClearConnections()
        {
            if (connections == null || connections.Count == 0) return;
            connections.Clear();
            BumpRevision();
        }

        public InteractionPrompt GetPrompt(PlayerInteractor interactor)
        {
            if (!isRegistered) return InteractionPrompt.None;
            if (interactor == null || interactor.PlayerState == null) return InteractionPrompt.None;

            PlayerVentController controller = interactor.GetComponent<PlayerVentController>();
            if (controller == null || !controller.CanEnterVent(this)) return InteractionPrompt.None;
            return new InteractionPrompt("[" + interactor.PrimaryKey + "] Enter Vent", true);
        }

        public void Interact(PlayerInteractor interactor)
        {
            if (!isRegistered) return;
            if (interactor == null || interactor.PlayerState == null) return;

            PlayerVentController controller = interactor.GetComponent<PlayerVentController>();
            PlayerState player = interactor.PlayerState;
            // Route the vent entry through the authority (which delegates to the eased controller entry and
            // records the authority session). The prompt gate already checked CanEnterVent.
            if (controller != null && player != null && controller.CanEnterVent(this))
            {
                GameAuthority.Current.VentEnter(player.PlayerId, VentId);
            }
        }

        // --- Animation / sound hooks -------------------------------------------------------------
        // Swap these for Animator triggers, Timeline, particles, or networked RPCs when integrating multiplayer.

        public void PlayEnterCue()
        {
            if (!TryPlayClip(enterClip)) Sfx.Play(SfxId.VentEnter);
        }

        public void PlayTravelCue()
        {
            if (!TryPlayClip(travelClip)) Sfx.Play(SfxId.VentTravel);
        }

        public void PlayExitCue()
        {
            if (!TryPlayClip(exitClip)) Sfx.Play(SfxId.VentExit);
        }

        // Authored AudioSource + clip wins when wired; otherwise fall back to the procedural SFX cue.
        private bool TryPlayClip(AudioClip clip)
        {
            if (clip == null || audioSource == null || !audioSource.isActiveAndEnabled) return false;
            audioSource.PlayOneShot(clip);
            return true;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.35f, 0.85f, 0.9f);
            Gizmos.DrawWireSphere(transform.position, 0.25f);

            if (connections == null) return;
            for (int i = 0; i < connections.Count; i++)
            {
                VentNode other = connections[i];
                if (other == null) continue;
                Gizmos.DrawLine(transform.position, other.transform.position);
                Vector3 dir = (other.transform.position - transform.position).normalized;
                Gizmos.DrawSphere(other.transform.position - dir * 0.6f, 0.08f);
            }
        }
#endif
    }
}
