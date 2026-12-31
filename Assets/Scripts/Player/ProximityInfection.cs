using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    public enum ProximityInfectMode
    {
        HoldToInfect,
        PassiveAura
    }

    /// <summary>
    /// Proximity infection on the local player. Reads candidates from GameManager.Players (bounded),
    /// never scans the scene. One-player scene is a zero-allocation no-op. TryInfect is the single gate
    /// and is the seam a future server RPC / network authority should call.
    /// </summary>
    [RequireComponent(typeof(PlayerState))]
    public class ProximityInfection : MonoBehaviour
    {
        [Header("Mode")]
        [SerializeField] private ProximityInfectMode mode = ProximityInfectMode.HoldToInfect;
        [SerializeField] private KeyCode infectKey = KeyCode.Q;

        [Header("HoldToInfect")]
        [SerializeField] private float interactRange = 2.5f;
        [SerializeField] private float maxVerticalDelta = 1.6f;
        [SerializeField] private float holdDuration = 1.5f;
        [SerializeField] private float infectRiskPerAction = 35f;
        [SerializeField] private float actorCooldown = 5f;
        [SerializeField] private float targetImmunity = 8f;

        [Header("PassiveAura")]
        [SerializeField] private float auraRadius = 3.0f;
        [SerializeField] private float auraRiskPerSecond = 8f;
        [SerializeField] private float auraTickInterval = 0.25f;

        [Header("Rules")]
        [Tooltip("Default excludes the Ignore Raycast (Player) layer 2.")]
        [SerializeField] private LayerMask losMask = Physics.DefaultRaycastLayers;
        [SerializeField] private bool infectedCanInfect = false;
        [SerializeField] private int maxPlayersChecked = 16;

        [Header("Debug dummy (opt-in)")]
        [SerializeField] private KeyCode debugDummyKey = KeyCode.F9;
        [SerializeField] private bool enableDebugDummyHotkey = false;

        private const float TargetChestOffset = 1.2f;
        private const float PromptVerticalOffset = -140f;

        private PlayerState playerState;
        private PlayerInteractor interactor;
        private PlayerControlLock controlLock;
        private PlayerVentController ventController;
        private FirstPersonController firstPerson;

        private PlayerState holdTarget;
        private float holdProgress;
        private PlayerState currentCandidate;
        private float actorCooldownRemaining;
        private float auraTickTimer;

        private readonly Dictionary<PlayerState, float> targetImmunityUntil = new Dictionary<PlayerState, float>(16);
        private readonly List<PlayerState> pruneBuffer = new List<PlayerState>(32);

        private GameManager subscribedManager;
        private bool outcomeWasOver;
        private bool warnedNoIdentityHook;

        private Text proximityText;
        private string lastPrompt = string.Empty;

        private GameObject debugDummy;

        public bool HasTarget => currentCandidate != null;
        public PlayerState CurrentTarget => currentCandidate;
        public float HoldProgress => holdProgress;
        public string Prompt { get; private set; } = string.Empty;
        public float ActorCooldownRemaining => actorCooldownRemaining;

        private void Awake()
        {
            playerState = GetComponent<PlayerState>();
            interactor = GetComponent<PlayerInteractor>();
            controlLock = GetComponent<PlayerControlLock>();
            ventController = GetComponent<PlayerVentController>();
            firstPerson = GetComponent<FirstPersonController>();
            maxPlayersChecked = Mathf.Max(1, maxPlayersChecked);
        }

        private void OnEnable()
        {
            TrySubscribe(GameManager.Instance);
        }

        private void OnDisable()
        {
            ClearHoldAndPrompt();
            if (proximityText != null) proximityText.text = string.Empty;
            lastPrompt = string.Empty;
            Unsubscribe();
        }

        private void OnDestroy()
        {
            Unsubscribe();
            if (debugDummy != null) Destroy(debugDummy);
            debugDummy = null;
        }

        private void TrySubscribe(GameManager gm)
        {
            if (gm == null || ReferenceEquals(subscribedManager, gm)) return;
            Unsubscribe();
            subscribedManager = gm;
            subscribedManager.PlayerUnregistered += HandlePlayerUnregistered;
            subscribedManager.OutcomeChanged += HandleOutcomeChanged;
            subscribedManager.RoundRestarted += HandleRoundRestarted;
            outcomeWasOver = subscribedManager.IsRoundOver;
        }

        private void Unsubscribe()
        {
            if (subscribedManager != null)
            {
                subscribedManager.PlayerUnregistered -= HandlePlayerUnregistered;
                subscribedManager.OutcomeChanged -= HandleOutcomeChanged;
                subscribedManager.RoundRestarted -= HandleRoundRestarted;
                subscribedManager = null;
            }
        }

        // RoundRestarted is the authoritative reset signal (covers mid-round F5 too); the outcome edge
        // stays as a belt-and-braces fallback and the handler is idempotent.
        private void HandleOutcomeChanged(GameOutcome outcome)
        {
            bool isOver = outcome != GameOutcome.None;
            if (outcomeWasOver && !isOver) HandleRoundReset();
            outcomeWasOver = isOver;
        }

        private void HandleRoundRestarted()
        {
            outcomeWasOver = subscribedManager != null && subscribedManager.IsRoundOver;
            HandleRoundReset();
        }

        private void HandleRoundReset()
        {
            ClearHoldAndPrompt();
            actorCooldownRemaining = 0f;
            targetImmunityUntil.Clear();
            auraTickTimer = 0f;
        }

        private void HandlePlayerUnregistered(PlayerState p)
        {
            if (p == null) return;
            targetImmunityUntil.Remove(p);
            if (holdTarget == p)
            {
                holdTarget = null;
                holdProgress = 0f;
            }
            if (currentCandidate == p) currentCandidate = null;
        }

        private bool IsSourceRole(PlayerState s)
        {
            if (s == null) return false;
            if (!RoundFlowDirector.AbilitiesUnlocked) return false;
            return s.Role == PlayerRole.CursedImposter
                || (infectedCanInfect && s.Role == PlayerRole.Infected);
        }

        private bool IsControlBlocked()
        {
            if (Cursor.lockState != CursorLockMode.Locked) return true;
            if (controlLock != null && (controlLock.InteractionLocked || controlLock.MovementLocked)) return true;
            if (ventController != null && ventController.IsInVent) return true;
            return false;
        }

        private Vector3 EyePosition()
        {
            if (firstPerson != null && firstPerson.CameraPivot != null) return firstPerson.CameraPivot.position;
            return transform.position;
        }

        private static Vector3 ChestOf(PlayerState target)
        {
            return target.transform.position + Vector3.up * TargetChestOffset;
        }

        private bool IsImmune(PlayerState target)
        {
            if (target == null || targetImmunityUntil.Count == 0) return false;
            return targetImmunityUntil.TryGetValue(target, out float until) && Time.time < until;
        }

        private void PruneImmunity()
        {
            if (targetImmunityUntil.Count == 0) return;
            if (targetImmunityUntil.Count > maxPlayersChecked * 2)
            {
                targetImmunityUntil.Clear();
                return;
            }

            pruneBuffer.Clear();
            float now = Time.time;
            foreach (KeyValuePair<PlayerState, float> pair in targetImmunityUntil)
            {
                if (pair.Key == null || now >= pair.Value) pruneBuffer.Add(pair.Key);
            }
            for (int i = 0; i < pruneBuffer.Count; i++) targetImmunityUntil.Remove(pruneBuffer[i]);
            pruneBuffer.Clear();
        }

        /// <summary>
        /// (actor, target) — raised when an infection attempt converts a Healthy target into Infected.
        /// Additive observation seam for AI witnesses and future networked listeners; unsubscribe in OnDestroy.
        /// </summary>
        public static event System.Action<PlayerState, PlayerState> InfectionApplied;

        /// <summary>
        /// Single gate + apply for one infection tick. Both modes and any future server RPC go through here.
        /// Returns false if rejected (wrong role, dead, out of range, no LOS, immune or cooling down).
        /// </summary>
        public bool TryInfect(PlayerState actor, PlayerState target, float riskAmount)
        {
            if (actor == null || target == null || actor == target) return false;
            if (!IsSourceRole(actor)) return false;
            if (!actor.IsAlive || !target.IsAlive) return false;
            if (target.Role != PlayerRole.Healthy) return false;

            Vector3 eye = actor == playerState ? EyePosition() : actor.transform.position;
            Vector3 chest = ChestOf(target);
            if (Mathf.Abs(eye.y - chest.y) > maxVerticalDelta) return false;
            if ((chest - eye).sqrMagnitude > interactRange * interactRange) return false;
            if (!HasLineOfSight(eye, chest, target)) return false;
            if (IsImmune(target)) return false;
            if (actor == playerState && actorCooldownRemaining > 0f) return false;
            if (float.IsNaN(riskAmount) || float.IsInfinity(riskAmount) || riskAmount <= 0f) return false;

            target.AddInfectionRisk(riskAmount);
            if (target.Role != PlayerRole.Healthy)
            {
                if (actor == playerState) actorCooldownRemaining = Mathf.Max(0f, actorCooldown);
                if (targetImmunity > 0f) targetImmunityUntil[target] = Time.time + targetImmunity;
                InfectionApplied?.Invoke(actor, target);
            }
            return true;
        }

        /// <summary>
        /// World-space infection gate for non-local actors (Cursed bots). Mirrors TryInfect's role,
        /// range, vertical and line-of-sight checks; per-actor cooldown and target immunity are the
        /// caller's responsibility. Raises InfectionApplied only when the target actually converts.
        /// </summary>
        public static bool TrySabotageInfect(PlayerState actor, PlayerState target, float riskAmount)
        {
            if (actor == null || target == null || actor == target) return false;
            if (actor.Role != PlayerRole.CursedImposter || !actor.IsAlive || !target.IsAlive) return false;
            if (target.Role != PlayerRole.Healthy) return false;
            if (float.IsNaN(riskAmount) || float.IsInfinity(riskAmount) || riskAmount <= 0f) return false;

            Vector3 eye = actor.transform.position + Vector3.up * 1.5f;
            Vector3 chest = target.transform.position + Vector3.up * TargetChestOffset;
            if (Mathf.Abs(eye.y - chest.y) > 1.6f) return false;
            if ((chest - eye).sqrMagnitude > 2.5f * 2.5f) return false;
            if (Physics.Linecast(eye, chest, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == null || !hit.collider.transform.IsChildOf(target.transform)) return false;
            }

            target.AddInfectionRisk(riskAmount);
            if (target.Role != PlayerRole.Healthy) InfectionApplied?.Invoke(actor, target);
            return true;
        }

        private bool HasLineOfSight(Vector3 eye, Vector3 chest, PlayerState target)
        {
            if (Physics.Linecast(eye, chest, out RaycastHit hit, losMask, QueryTriggerInteraction.Ignore))
            {
                return hit.collider != null && hit.collider.transform.IsChildOf(target.transform);
            }
            return true;
        }

        private PlayerState FindCandidate(IReadOnlyList<PlayerState> players)
        {
            PlayerState best = null;
            float bestSqr = interactRange * interactRange;
            Vector3 eye = EyePosition();
            int limit = Mathf.Min(players.Count, maxPlayersChecked);

            for (int i = 0; i < limit; i++)
            {
                PlayerState t = players[i];
                if (t == null || t == playerState || !t.IsAlive || t.Role != PlayerRole.Healthy) continue;
                if (IsImmune(t)) continue;

                Vector3 chest = ChestOf(t);
                if (Mathf.Abs(eye.y - chest.y) > maxVerticalDelta) continue;
                float sqr = (chest - eye).sqrMagnitude;
                if (sqr > bestSqr) continue;
                if (!HasLineOfSight(eye, chest, t)) continue;

                best = t;
                bestSqr = sqr;
            }
            return best;
        }

        private void Update()
        {
            if (enableDebugDummyHotkey && Input.GetKeyDown(debugDummyKey)) ToggleDebugDummy();

            TrySubscribe(GameManager.Instance);

            if (interactor == null || playerState == null || !playerState.IsLocalPlayer)
            {
                ClearHoldAndPrompt();
                return;
            }

            GameManager gm = GameManager.Instance;
            if (gm == null || gm.IsRoundOver || !playerState.IsAlive || !IsSourceRole(playerState) || IsControlBlocked())
            {
                ClearHoldAndPrompt();
                return;
            }

            IReadOnlyList<PlayerState> players = gm.Players;
            if (players == null || players.Count <= 1)
            {
                ClearHoldAndPrompt();
                return;
            }

            PruneImmunity();
            actorCooldownRemaining = Mathf.Max(0f, actorCooldownRemaining - Time.deltaTime);

            // PlayerInteractor.IsHolding now means an E hold is actually in progress, not "idle".
            // Q is owned by the interactor only for Cursed Imposter contamination on a contaminatable target.
            bool interactorOwnsInfectKey = IsInteractorUsingInfectKey();
            if (mode == ProximityInfectMode.HoldToInfect) TickHold(players, interactorOwnsInfectKey);
            else TickAura(players);

            RefreshPrompt();
            ApplyPrompt();
        }

        private bool IsInteractorUsingInfectKey()
        {
            if (interactor == null) return false;
            if (interactor.IsHolding) return true;
            if (playerState == null || !playerState.IsImposter) return false;
            return interactor.CurrentTarget is IContaminatable contaminatable
                && contaminatable.CanContaminate(playerState);
        }

        private void TickHold(IReadOnlyList<PlayerState> players, bool interactorOwnsInfectKey)
        {
            PlayerState candidate = interactorOwnsInfectKey ? null : FindCandidate(players);
            currentCandidate = candidate;

            if (holdTarget != null && (candidate != holdTarget || !Input.GetKey(infectKey) || actorCooldownRemaining > 0f))
            {
                holdTarget = null;
                holdProgress = 0f;
            }

            if (holdTarget == null && candidate != null && actorCooldownRemaining <= 0f && Input.GetKey(infectKey))
            {
                holdTarget = candidate;
                holdProgress = 0f;
            }

            if (holdTarget != null)
            {
                holdProgress = Mathf.Clamp01(holdProgress + Time.deltaTime / Mathf.Max(0.01f, holdDuration));
                if (holdProgress >= 1f)
                {
                    PlayerState t = holdTarget;
                    holdTarget = null;
                    holdProgress = 0f;
                    TryInfect(playerState, t, infectRiskPerAction);
                }
            }
        }

        private void TickAura(IReadOnlyList<PlayerState> players)
        {
            auraTickTimer -= Time.deltaTime;
            if (auraTickTimer > 0f) return;

            float interval = Mathf.Max(0.01f, auraTickInterval);
            float dt = Mathf.Max(interval, interval - auraTickTimer);
            auraTickTimer = interval;

            Vector3 eye = EyePosition();
            float radiusSqr = auraRadius * auraRadius;
            int limit = Mathf.Min(players.Count, maxPlayersChecked);

            for (int i = 0; i < limit; i++)
            {
                PlayerState t = players[i];
                if (t == null || t == playerState || !t.IsAlive || t.Role != PlayerRole.Healthy) continue;
                Vector3 chest = ChestOf(t);
                if ((chest - eye).sqrMagnitude > radiusSqr) continue;
                TryInfect(playerState, t, auraRiskPerSecond * dt);
            }
            currentCandidate = null;
            holdTarget = null;
            holdProgress = 0f;
        }

        private void ClearHoldAndPrompt()
        {
            holdTarget = null;
            holdProgress = 0f;
            currentCandidate = null;
            Prompt = string.Empty;
            ApplyPrompt();
        }

        private void RefreshPrompt()
        {
            if (mode == ProximityInfectMode.PassiveAura) Prompt = BuildAuraPrompt();
            else Prompt = BuildHoldPrompt();
        }

        private string BuildHoldPrompt()
        {
            if (actorCooldownRemaining > 0f && currentCandidate == null && holdTarget == null)
            {
                // Show the cooldown line only if something is in range so idle players see nothing.
                return string.Empty;
            }

            if (holdTarget != null)
            {
                int pct = Mathf.RoundToInt(holdProgress * 100f);
                return $"[{infectKey}] Infect {holdTarget.DisplayName}  {pct}%";
            }

            if (actorCooldownRemaining > 0f)
            {
                return $"[{infectKey}] Infect \u2014 cooling down {actorCooldownRemaining:0.0}s";
            }

            if (currentCandidate != null)
            {
                return $"[{infectKey}] Hold to infect {currentCandidate.DisplayName}";
            }

            return string.Empty;
        }

        private string BuildAuraPrompt()
        {
            if (currentCandidate != null) return string.Empty;

            GameManager gm = GameManager.Instance;
            if (gm == null) return string.Empty;

            IReadOnlyList<PlayerState> players = gm.Players;
            if (players == null || players.Count <= 1) return string.Empty;

            Vector3 eye = EyePosition();
            float radiusSqr = auraRadius * auraRadius;
            int limit = Mathf.Min(players.Count, maxPlayersChecked);
            for (int i = 0; i < limit; i++)
            {
                PlayerState t = players[i];
                if (t == null || t == playerState || !t.IsAlive || t.Role != PlayerRole.Healthy) continue;
                if ((ChestOf(t) - eye).sqrMagnitude <= radiusSqr)
                {
                    return $"Cursed aura: {auraRiskPerSecond:0.#} risk/s inside {auraRadius:0.#} m";
                }
            }
            return string.Empty;
        }

        private void ApplyPrompt()
        {
            if (string.IsNullOrEmpty(Prompt))
            {
                if (proximityText != null && lastPrompt.Length != 0) proximityText.text = string.Empty;
                lastPrompt = string.Empty;
                return;
            }

            if (proximityText == null) BuildPromptLabel();
            if (proximityText == null) return;

            if (!string.Equals(lastPrompt, Prompt))
            {
                lastPrompt = Prompt;
                proximityText.text = Prompt;
            }
        }

        private void BuildPromptLabel()
        {
            Transform root = RuntimeUi.GetOrCreateUiRoot(this, "HUDCanvas", 0);
            if (root == null) return;
            proximityText = RuntimeUi.CreateText(
                root, "ProximityInfectPrompt", string.Empty, 18,
                new Color(0.86f, 0.62f, 1f, 1f), TextAnchor.UpperCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f),
                new Vector2(0f, PromptVerticalOffset), new Vector2(760f, 30f));
            lastPrompt = string.Empty;
        }

        // --- Debug dummy (opt-in, off by default) ------------------------------------------------

        /// <summary>
        /// Spec expects PlayerState.ConfigureIdentity(bool isLocal, int id, string name). It does not exist yet,
        /// so this reflects over the private serialized fields while the dummy is inactive; if the layout ever
        /// changes the dummy refuses to spawn rather than hijacking PlayerState.LocalPlayer.
        /// </summary>
        private static bool TryConfigureDummyIdentity(PlayerState ps, int id, string name)
        {
            const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo localField = typeof(PlayerState).GetField("isLocalPlayer", Flags);
            FieldInfo idField = typeof(PlayerState).GetField("playerId", Flags);
            FieldInfo nameField = typeof(PlayerState).GetField("displayName", Flags);
            if (localField == null || idField == null || nameField == null) return false;

            localField.SetValue(ps, false);
            idField.SetValue(ps, id);
            nameField.SetValue(ps, string.IsNullOrEmpty(name) ? "Debug Target" : name);
            return true;
        }

        private void ToggleDebugDummy()
        {
            if (debugDummy != null)
            {
                Destroy(debugDummy);
                debugDummy = null;
                Debug.Log("[ProximityInfection] Debug dummy removed.");
                return;
            }

            GameObject go = new GameObject("DebugInfectionTarget");
            go.layer = 2; // Player layer: PlayerInteractor ray and losMask both ignore it.
            go.transform.position = transform.position + transform.forward * 1.6f;
            go.SetActive(false);

            PlayerState ps = go.AddComponent<PlayerState>();
            if (!TryConfigureDummyIdentity(ps, 99, "Debug Target"))
            {
                if (!warnedNoIdentityHook)
                {
                    warnedNoIdentityHook = true;
                    Debug.LogWarning("[ProximityInfection] PlayerState.ConfigureIdentity hook missing; debug dummy not spawned. Add ConfigureIdentity per design-D07 2.2.");
                }
                Destroy(go);
                return;
            }

            go.SetActive(true);
            debugDummy = go;
            Debug.Log($"[ProximityInfection] Debug dummy spawned at {go.transform.position}.");
        }
    }
}
