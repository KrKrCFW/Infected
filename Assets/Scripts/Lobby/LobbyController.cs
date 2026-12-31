using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Waiting-lobby host: students join one by one until the roster is full (local player + 5 bots),
    /// then Enter or E on the deployment console starts a short countdown and loads the school map.
    /// </summary>
    [DisallowMultipleComponent]
    public class LobbyController : MonoBehaviour
    {
        [Header("Roster")]
        [SerializeField] private LobbyActor[] actors = new LobbyActor[0];
        [SerializeField] private Transform playerSpawn;

        [Header("Wiring")]
        [SerializeField] private LobbyHud hud;
        [SerializeField] private LobbyStartConsole startConsole;

        [Header("Timing")]
        [Tooltip("Seconds before the first bot joins.")]
        [SerializeField] private float firstJoinDelay = 0.9f;
        [Tooltip("Seconds between bot joins.")]
        [SerializeField] private float joinInterval = 0.75f;
        [Tooltip("Countdown before the school scene loads.")]
        [SerializeField] private float countdownSeconds = 3f;

        [Header("Input")]
        [SerializeField] private KeyCode startKey = KeyCode.Return;
        [SerializeField] private KeyCode altStartKey = KeyCode.KeypadEnter;
        [SerializeField] private KeyCode cancelKey = KeyCode.Escape;
        [SerializeField] private KeyCode roleToggleKey = KeyCode.R;

        private int nextActorIndex;
        private int joinedCount = 1;
        private float joinTimer;
        private float countdownRemaining;
        private bool countdownActive;
        private bool deploying;

        public int JoinedCount => joinedCount;
        public int TotalCount => 1 + (actors != null ? actors.Length : 0);
        public bool AllJoined => actors == null || actors.Length == 0 || nextActorIndex >= actors.Length;
        public bool CountdownActive => countdownActive;
        public float CountdownRemaining => Mathf.Max(0f, countdownRemaining);
        public bool IsDeploying => deploying;
        public float CountdownSeconds => Mathf.Max(0.1f, countdownSeconds);
        public LobbyActor[] Actors => actors;

        private void Awake()
        {
            RuntimeUi.EnsureEventSystem();
        }

        private void Start()
        {
            if (playerSpawn != null && PlayerState.LocalPlayer != null)
            {
                Transform player = PlayerState.LocalPlayer.transform;
                CharacterController cc = player.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                player.position = playerSpawn.position;
                player.rotation = playerSpawn.rotation;
                if (cc != null) cc.enabled = true;
                FirstPersonController fps = player.GetComponent<FirstPersonController>();
                if (fps != null) fps.SyncLookFromTransform();
            }

            joinedCount = 1;
            nextActorIndex = 0;
            joinTimer = Mathf.Max(0.1f, firstJoinDelay);
            countdownActive = false;
            deploying = false;

            if (actors != null)
            {
                for (int i = 0; i < actors.Length; i++)
                {
                    if (actors[i] != null) actors[i].gameObject.SetActive(false);
                }
            }
            Debug.Log($"[Lobby] Waiting for students ({joinedCount}/{TotalCount}).");
        }

        private void Update()
        {
            // Networked client replica: R / Enter / Esc are forwarded to the host and the countdown is
            // driven by host LobbyState broadcasts; single-player and host run the normal path below.
            if (NetworkedLobbyBridge.ClientActive)
            {
                NetworkedLobbyBridge.TickClient(this);
                return;
            }

            if (deploying) return;

            // Role preference is locked while the deployment countdown runs; cancelling unlocks it again.
            if (!countdownActive && Input.GetKeyDown(roleToggleKey)) ToggleRolePreference();

            if (!AllJoined)
            {
                joinTimer -= Time.deltaTime;
                if (joinTimer <= 0f) JoinNext();
            }

            if (countdownActive)
            {
                countdownRemaining -= Time.deltaTime;
                if (Input.GetKeyDown(cancelKey))
                {
                    countdownActive = false;
                    Sfx.Play(SfxId.UiClose, 0.7f);
                    Debug.Log("[Lobby] Deployment cancelled.");
                    return;
                }
                if (countdownRemaining <= 0f)
                {
                    deploying = true;
                    countdownActive = false;
                    Sfx.Play(SfxId.VentTravel, 0.85f, 0.7f);
                    Debug.Log("[Lobby] Deploying to school.");
                    LobbySession.DeployToSchool();
                }
                return;
            }

            if (AllJoined && (Input.GetKeyDown(startKey) || Input.GetKeyDown(altStartKey)))
            {
                RequestStart();
            }
        }

        private void JoinNext()
        {
            if (actors == null || nextActorIndex >= actors.Length)
            {
                joinedCount = TotalCount;
                return;
            }

            LobbyActor actor = actors[nextActorIndex];
            nextActorIndex++;
            if (actor != null)
            {
                actor.Join();
                joinedCount = Mathf.Min(TotalCount, joinedCount + 1);
                Debug.Log($"[Lobby] {actor.DisplayName} joined ({joinedCount}/{TotalCount}).");
            }
            else
            {
                joinedCount = Mathf.Min(TotalCount, joinedCount + 1);
            }

            joinTimer = Mathf.Max(0.05f, joinInterval);
            if (AllJoined)
            {
                Sfx.Play(SfxId.TaskComplete, 0.5f, 1.15f);
                Debug.Log($"[Lobby] All students ready ({TotalCount}/{TotalCount}). Press Enter or use the deployment console.");
            }
        }

        /// <summary>Called by Enter or by the deployment console (E).</summary>
        public void RequestStart()
        {
            if (deploying || countdownActive) return;
            if (!AllJoined)
            {
                Sfx.Play(SfxId.ErrorBuzz, 0.6f);
                return;
            }
            countdownActive = true;
            countdownRemaining = Mathf.Max(0.1f, countdownSeconds);
            Sfx.Play(SfxId.UiOpen, 0.8f, 1.05f);
            Debug.Log($"[Lobby] Deployment countdown started ({countdownSeconds:0.0}s).");
        }

        /// <summary>Flips the lobby role preference: bot imposter (classic) vs local player infected.</summary>
        public void ToggleRolePreference()
        {
            LobbySession.PreferLocalInfected = !LobbySession.PreferLocalInfected;
            Sfx.Play(SfxId.RoleSwitch, 0.7f);
            Debug.Log($"[Lobby] Role preference: {(LobbySession.PreferLocalInfected ? "local player infected" : "one bot infected")}.");
        }

        /// <summary>Cancels an active countdown (used by the host when a client sends the cancel action).</summary>
        public void CancelCountdown()
        {
            if (!countdownActive) return;
            countdownActive = false;
            Sfx.Play(SfxId.UiClose, 0.7f);
            Debug.Log("[Lobby] Deployment cancelled.");
        }

        /// <summary>Client replica: mirrors the host's lobby countdown/join state.</summary>
        public void ApplyNetworkState(bool active, float remaining, int joined)
        {
            if (deploying) return;
            joinedCount = Mathf.Clamp(joined, 1, TotalCount);
            countdownActive = active;
            countdownRemaining = Mathf.Max(0f, remaining);
        }

        /// <summary>Host helper: per-slot ready flags for the LobbyState broadcast (actors that have joined).</summary>
        public bool[] GetActorReadyFlags()
        {
            if (actors == null) return new bool[0];
            bool[] flags = new bool[actors.Length];
            for (int i = 0; i < actors.Length; i++)
            {
                flags[i] = actors[i] != null && actors[i].Joined;
            }
            return flags;
        }

        /// <summary>
        /// Client replica: mirrors host lobby actor ready flags so the waiting lobby populates in step
        /// with the host instead of the client running its own local join timers. Idempotent per slot.
        /// </summary>
        public void ApplyNetworkReadyFlags(bool[] flags)
        {
            if (flags == null || actors == null) return;
            for (int i = 0; i < actors.Length && i < flags.Length; i++)
            {
                LobbyActor actor = actors[i];
                if (actor == null) continue;
                if (flags[i] && !actor.Joined) actor.Join();
            }
        }

        /// <summary>Client replica: host broadcast the scene load; deploy together.</summary>
        public void NetworkDeployNow()
        {
            if (deploying) return;
            deploying = true;
            countdownActive = false;
            Sfx.Play(SfxId.VentTravel, 0.85f, 0.7f);
            Debug.Log("[Lobby] Deploying to school (network sync).");
            LobbySession.DeployToSchool();
        }

        public LobbyActor ActorFor(int playerId)
        {
            if (actors == null) return null;
            for (int i = 0; i < actors.Length; i++)
            {
                if (actors[i] != null && actors[i].PlayerId == playerId) return actors[i];
            }
            return null;
        }
    }
}
