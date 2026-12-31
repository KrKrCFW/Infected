using System;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Per-player identity, role, infection risk and references to this player's own progress components.
    /// Everything on this component is owned by ONE player. Global rules (day cycle, round outcome, task plans)
    /// live in GameManager / DayCycleManager / DataTaskManager / FruitTaskManager instead.
    /// </summary>
    [RequireComponent(typeof(PlayerInventory))]
    [RequireComponent(typeof(PlayerTaskProgress))]
    [RequireComponent(typeof(PlayerDataTaskProgress))]
    [RequireComponent(typeof(PlayerFruitProgress))]
    public class PlayerState : MonoBehaviour
    {
        [Header("Identity (per player)")]
        [SerializeField] private bool isLocalPlayer = true;
        [SerializeField] private int playerId = 0;
        [SerializeField] private string displayName = "Player";

        [Header("Starting state")]
        [SerializeField] private PlayerRole startingRole = PlayerRole.Healthy;
        [SerializeField] private float infectionThreshold = 100f;

        [Header("Debug (local testing)")]
        [Tooltip("Cycles Healthy -> Infected -> CursedImposter -> Exiled.")]
        [SerializeField] private KeyCode debugCycleRoleKey = KeyCode.F2;
        [SerializeField] private bool enableDebugRoleHotkey = true;

        /// <summary>Convenience reference to the local client's player for HUD / input. Never used for game state.</summary>
        public static PlayerState LocalPlayer { get; private set; }

        public bool IsLocalPlayer => isLocalPlayer;
        public int PlayerId => playerId;
        public string DisplayName => displayName;
        public PlayerRole Role { get; private set; }
        /// <summary>
        /// Monotonic count of transitions into Healthy (never reset to 0). TaskStation stores this in the
        /// charge record so a player who leaves Healthy and returns gets a fresh charge (V07 F2, fix F03).
        /// </summary>
        public int HealthyEpoch { get; private set; }
        public float InfectionRisk { get; private set; }
        public float InfectionThreshold => Mathf.Max(1f, infectionThreshold);
        public float InfectionNormalized => Mathf.Clamp01(InfectionRisk / InfectionThreshold);

        public PlayerInventory Inventory { get; private set; }
        public PlayerTaskProgress Tasks { get; private set; }
        public PlayerDataTaskProgress DataProgress { get; private set; }
        public PlayerFruitProgress FruitProgress { get; private set; }

        public bool IsImposter => Role == PlayerRole.CursedImposter;
        public bool IsSurvivor => Role == PlayerRole.Healthy || Role == PlayerRole.Infected;
        public bool IsAlive => Role != PlayerRole.Exiled;

        /// <summary>Survivors (Healthy or already Infected) may complete crew tasks. Imposters and Exiled may not.</summary>
        public bool CanCompleteTasks => IsSurvivor;

        /// <summary>(state, previousRole, newRole)</summary>
        public event Action<PlayerState, PlayerRole, PlayerRole> RoleChanged;
        /// <summary>(state, currentRisk, threshold)</summary>
        public event Action<PlayerState, float, float> InfectionRiskChanged;
        /// <summary>(state) — fired after a Healthy player's risk reached the threshold and they became Infected.</summary>
        public event Action<PlayerState> BecameInfected;
        /// <summary>(state) — forwarded from PlayerTaskProgress for GameManager / HUD.</summary>
        public event Action<PlayerState> TaskProgressChanged;

        private bool suppressRoleSfx;

        private void Awake()
        {
            Inventory = GetComponent<PlayerInventory>();
            Tasks = GetComponent<PlayerTaskProgress>();
            DataProgress = GetComponent<PlayerDataTaskProgress>();
            FruitProgress = GetComponent<PlayerFruitProgress>();

            if (startingRole == PlayerRole.Exiled)
            {
                Debug.LogError("[PlayerState] Exiled is not a valid startingRole; falling back to Healthy.", this);
                startingRole = PlayerRole.Healthy;
            }
            Role = startingRole;
            InfectionRisk = 0f;
            if (Role == PlayerRole.Infected) InfectionRisk = InfectionThreshold;

            if (isLocalPlayer)
            {
                LocalPlayer = this;
            }

            Tasks.Changed += HandleTaskProgressChanged;
        }

        private void Start()
        {
            if (GameManager.Instance != null)
            {
                GameManager.Instance.RegisterPlayer(this);
            }
        }

        private void OnDestroy()
        {
            if (Tasks != null) Tasks.Changed -= HandleTaskProgressChanged;
            if (GameManager.Instance != null) GameManager.Instance.UnregisterPlayer(this);
            if (LocalPlayer == this) LocalPlayer = null;
        }

        private void Update()
        {
            // Debug F2 role cycle: gated so it never fires in a networked session or a shipping build.
            if (!isLocalPlayer || !enableDebugRoleHotkey || !DebugCommandGate.AllowDebugHotkeys) return;
            // No post-outcome role mutation (audit A07 M2). F2 stays live during an open round.
            if (IsRoundOverNow || PauseMenu.IsPaused) return;
            // No role hotkey while the opening flow is still deploying / handing out first tasks.
            if (!RoundFlowDirector.AbilitiesUnlocked) return;
            if (Input.GetKeyDown(debugCycleRoleKey) && !PlayerControlLock.IsAnyLockHeld())
            {
                // Route through the authority so the same role-change path the server will use is exercised.
                GameAuthority.Current.SetRole(PlayerId, GetNextDebugRole(Role));
                Debug.Log($"[PlayerState] Debug role switched to {Role}", this);
            }
        }

        private static bool IsRoundOverNow => GameManager.Instance != null && GameManager.Instance.IsRoundOver;

        private void HandleTaskProgressChanged(PlayerTaskProgress progress)
        {
            TaskProgressChanged?.Invoke(this);
        }

        public static PlayerRole GetNextDebugRole(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Healthy: return PlayerRole.Infected;
                case PlayerRole.Infected: return PlayerRole.CursedImposter;
                case PlayerRole.CursedImposter: return PlayerRole.Exiled;
                // Exiled is terminal in the debug cycle (D17 E5 / V10 R6): progress is kept, so cycling back
                // to Healthy would let a stored task ledger settle CrewWon. F5 restores startingRole.
                case PlayerRole.Exiled: return PlayerRole.Exiled;
                default: return PlayerRole.Healthy;
            }
        }

        /// <summary>
        /// Networked session: assigns the host-issued roster identity (playerId + display name) to the
        /// local player replica so authority commands carry the same id the host resolved.
        /// </summary>
        public void SetNetworkIdentity(int networkPlayerId, string networkDisplayName)
        {
            if (!isLocalPlayer) return;
            playerId = Mathf.Max(0, networkPlayerId);
            if (!string.IsNullOrEmpty(networkDisplayName)) displayName = networkDisplayName;
        }

        /// <summary>
        /// Client reconciliation from the host's core-state broadcast: role is host-authoritative and the
        /// healthy infection risk is mirrored. Inert when values already match.
        /// </summary>
        public void ApplyNetworkState(PlayerRole networkRole, float networkInfectionRisk)
        {
            if (Role != networkRole) SetRole(networkRole);
            if (networkRole == PlayerRole.Healthy)
            {
                SetInfectionRisk(networkInfectionRisk);
            }
        }

        /// <summary>Server-authoritative role change hook. Keeps risk consistent when returning to Healthy or entering Infected.</summary>
        public void SetRole(PlayerRole newRole)
        {
            if (Role == newRole) return;

            PlayerRole previous = Role;
            Role = newRole;
            if (newRole == PlayerRole.Healthy && previous != PlayerRole.Healthy) HealthyEpoch++;

            if (newRole == PlayerRole.Healthy && InfectionRisk != 0f)
            {
                InfectionRisk = 0f;
                InfectionRiskChanged?.Invoke(this, InfectionRisk, InfectionThreshold);
            }
            else if (newRole == PlayerRole.Infected && InfectionRisk < InfectionThreshold)
            {
                // Infected always reads as fully infected; direct role switches (F2 / server) must not leave risk below threshold (audit A07 L3).
                InfectionRisk = InfectionThreshold;
                InfectionRiskChanged?.Invoke(this, InfectionRisk, InfectionThreshold);
            }

            RoleChanged?.Invoke(this, previous, newRole);
            if (isLocalPlayer && !suppressRoleSfx) Sfx.Play(SfxId.RoleSwitch);
        }

        /// <summary>
        /// Adds infection risk from completing a contaminated task. Only Healthy players can build risk.
        /// Reaching the threshold converts the player to Infected. Inert once the round is over (audit A07 M2).
        /// </summary>
        public void AddInfectionRisk(float amount)
        {
            if (float.IsNaN(amount) || float.IsInfinity(amount) || amount <= 0f || Role != PlayerRole.Healthy) return;
            if (IsRoundOverNow) return;

            InfectionRisk = Mathf.Clamp(InfectionRisk + amount, 0f, InfectionThreshold);
            InfectionRiskChanged?.Invoke(this, InfectionRisk, InfectionThreshold);

            if (InfectionRisk >= InfectionThreshold)
            {
                ConvertToInfected();
            }
        }

        /// <summary>Debug / server reset helper.</summary>
        public void SetInfectionRisk(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            if (IsRoundOverNow) return;
            if (Role != PlayerRole.Healthy) return;
            float clamped = Mathf.Clamp(value, 0f, InfectionThreshold);
            if (Mathf.Approximately(clamped, InfectionRisk))
            {
                if (clamped >= InfectionThreshold)
                {
                    ConvertToInfected();
                }
                return;
            }
            InfectionRisk = clamped;
            InfectionRiskChanged?.Invoke(this, InfectionRisk, InfectionThreshold);

            if (InfectionRisk >= InfectionThreshold)
            {
                ConvertToInfected();
            }
        }

        private void ConvertToInfected()
        {
            SetRole(PlayerRole.Infected);
            BecameInfected?.Invoke(this);
            Debug.Log($"[PlayerState] {displayName} became Infected.", this);
        }

        /// <summary>Resets this player for a fresh round (role, risk, inventory and all per-player task progress).</summary>
        public void ResetForNewRound()
        {
            Inventory.Clear();
            DataProgress.ResetProgress();
            FruitProgress.ResetProgress();
            Tasks.ResetProgress();

            if (InfectionRisk != 0f)
            {
                InfectionRisk = 0f;
                InfectionRiskChanged?.Invoke(this, InfectionRisk, InfectionThreshold);
            }

            bool wasHealthy = Role == PlayerRole.Healthy;

            suppressRoleSfx = true;
            try
            {
                SetRole(startingRole);
            }
            finally
            {
                suppressRoleSfx = false;
            }

            // A fresh round for a player who was already Healthy is a new Healthy epoch even though SetRole
            // early-returned; SetRole already counted the non-Healthy -> Healthy transition above.
            if (Role == PlayerRole.Healthy && wasHealthy) HealthyEpoch++;

            // SetRole early-returns when the role was already the starting role (e.g. Infected -> Infected);
            // keep the Infected risk invariant after the reset zeroed it (audit A07 L3).
            if (Role == PlayerRole.Infected && InfectionRisk < InfectionThreshold)
            {
                InfectionRisk = InfectionThreshold;
                InfectionRiskChanged?.Invoke(this, InfectionRisk, InfectionThreshold);
            }
        }
    }
}
