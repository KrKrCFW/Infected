using System;
using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Raycast interaction for one player:
    ///  - E: press or hold (IHoldInteractable fills the crosshair ring)
    ///  - Q: contaminate a task station (Cursed Imposter only, IContaminatable)
    /// HUD reads the public prompt / hold properties; no UI dependency lives here.
    /// Target detection is probe-throttled and prompt text is only re-queried when the target changes,
    /// player/plan state changes, or a slow heartbeat elapses; hold progress still ticks every frame.
    /// </summary>
    public class PlayerInteractor : MonoBehaviour
    {
        private const float DefaultProbeRateHz = 20f;
        private const float DefaultPromptRefreshSeconds = 0.25f;
        private const float CameraResolveInterval = 0.5f;

        [Header("Raycast")]
        [SerializeField] private Transform cameraTransform;
        [SerializeField] private float interactionRange = 3.0f;
        [Tooltip("Default excludes the Ignore Raycast layer (2), where the player object sits.")]
        [SerializeField] private LayerMask interactionMask = Physics.DefaultRaycastLayers;

        [Header("Keys")]
        [SerializeField] private KeyCode primaryKey = KeyCode.E;
        [SerializeField] private KeyCode secondaryKey = KeyCode.Q;
        [SerializeField] private KeyCode dropKey = KeyCode.G;

        [Header("Probe throttling")]
        [Tooltip("Target detection (raycast) rate in Hz. Hold progress and the ring still update every frame.")]
        [SerializeField] private float targetProbeRateHz = DefaultProbeRateHz;
        [Tooltip("Fallback refresh interval for prompts whose inputs have no change event (e.g. vent availability).")]
        [SerializeField] private float promptRefreshSeconds = DefaultPromptRefreshSeconds;

        private FirstPersonController fps;
        private PlayerState playerState;
        private PlayerControlLock controlLock;
        private PlayerVentController ventController;
        private bool blockedByLock;

        private IInteractable currentTarget;
        private IHoldInteractable holdingTarget;
        private float holdProgress;
        private int holdTickIndex;
        private const int HoldTickSteps = 4;
        private string primaryPrompt = string.Empty;
        private string secondaryPrompt = string.Empty;
        private string contaminatePrompt = "[Q] Contaminate";
        private bool primaryAvailable;
        private bool secondaryAvailable;

        private float probeInterval;
        private float promptHeartbeat;
        private float probeTimer;
        private float promptTimer;
        private float nextCameraResolveTime;
        private bool promptDirty = true;

        // Collider instance id -> resolved interactable. A null value is a cached "no interactable above this collider".
        private readonly Dictionary<int, IInteractable> interactableByCollider = new Dictionary<int, IInteractable>();

        private PlayerInventory inventory;
        private PlayerTaskProgress tasks;
        private PlayerDataTaskProgress dataProgress;
        private PlayerFruitProgress fruitProgress;
        private DataTaskManager dataManager;
        private FruitTaskManager fruitManager;
        private bool playerEventsSubscribed;
        private bool dataManagerSubscribed;
        private bool fruitManagerSubscribed;

        public PlayerState PlayerState => playerState;
        public PlayerControlLock ControlLock => controlLock;
        public PlayerVentController VentController => ventController;
        public IInteractable CurrentTarget => currentTarget;
        public KeyCode PrimaryKey => primaryKey;
        public KeyCode SecondaryKey => secondaryKey;
        public string PrimaryPrompt => primaryPrompt;
        public string SecondaryPrompt => secondaryPrompt;
        /// <summary>True only while an E hold is actually in progress on the current target (not when idle or doing instant actions).</summary>
        public bool IsHolding => holdingTarget != null && !IsDestroyedReference(holdingTarget);
        public float HoldProgress => holdProgress;

        /// <summary>Raised when the looked-at interactable changes (null when nothing is targeted).</summary>
        public event Action<IInteractable> TargetChanged;

        private void Awake()
        {
            fps = GetComponent<FirstPersonController>();
            playerState = GetComponent<PlayerState>();
            controlLock = GetComponent<PlayerControlLock>();
            ventController = GetComponent<PlayerVentController>();

            probeInterval = 1f / Mathf.Clamp(
                targetProbeRateHz > 0f ? targetProbeRateHz : DefaultProbeRateHz, 5f, 60f);
            promptHeartbeat = Mathf.Max(0.05f,
                promptRefreshSeconds > 0f ? promptRefreshSeconds : DefaultPromptRefreshSeconds);
            contaminatePrompt = "[" + secondaryKey + "] Contaminate";

            if (cameraTransform == null)
            {
                if (fps != null && fps.PlayerCamera != null) cameraTransform = fps.PlayerCamera.transform;
            }
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
            if (cameraTransform == null) TryResolveCamera();
        }

        private void OnEnable()
        {
            EnsureEventSubscriptions();
            MarkPromptDirty();
        }

        private void OnDisable()
        {
            CancelHold();
            SetTarget(null);
            ClearPrompts();
            interactableByCollider.Clear();
            UnsubscribeEvents();
            MarkPromptDirty();
        }

        private void OnDestroy()
        {
            UnsubscribeEvents();
        }

        /// <summary>Resolves the ray origin late when the camera was not present at Awake (e.g. spawned rig).</summary>
        private void TryResolveCamera()
        {
            if (fps != null)
            {
                if (fps.PlayerCamera != null)
                {
                    cameraTransform = fps.PlayerCamera.transform;
                    return;
                }
                if (fps.CameraPivot != null)
                {
                    cameraTransform = fps.CameraPivot;
                    return;
                }
            }

            Camera childCamera = GetComponentInChildren<Camera>(true);
            if (childCamera != null)
            {
                cameraTransform = childCamera.transform;
                return;
            }

            Camera mainCamera = Camera.main;
            if (mainCamera != null) cameraTransform = mainCamera.transform;
        }

        /// <summary>True for a plain null or a destroyed Unity object that still exists as a managed reference.</summary>
        private static bool IsDestroyedReference(object reference)
        {
            if (reference == null) return true;
            return reference is UnityEngine.Object unityObject && unityObject == null;
        }

        private void SanitizeDestroyedReferences()
        {
            if (currentTarget != null && IsDestroyedReference(currentTarget))
            {
                SetTarget(null);
                MarkPromptDirty();
            }
            if (holdingTarget != null && IsDestroyedReference(holdingTarget))
            {
                holdingTarget = null;
                holdProgress = 0f;
            }
        }

        /// <summary>Called by PlayerControlLock. Do not call directly from tasks.</summary>
        public void SetBlockedByLock(bool blocked)
        {
            if (blockedByLock == blocked) return;
            blockedByLock = blocked;

            if (blocked)
            {
                CancelHold();
                SetTarget(null);
                ClearPrompts();
                MarkPromptDirty();
            }
        }

        /// <summary>
        /// Aborts any in-progress hold (through IHoldInteractable.OnHoldCancelled), drops the current
        /// target and clears prompt / ring state. Called by GameManager.RestartRound so a hold that spans
        /// F5 cannot complete into the next round's progress. Safe to call at any time.
        /// </summary>
        public void ResetForRound()
        {
            CancelHold();
            SanitizeDestroyedReferences();
            SetTarget(null);
            ClearPrompts();
            interactableByCollider.Clear();
            promptTimer = 0f;
            MarkPromptDirty();
        }

        private void Update()
        {
            SanitizeDestroyedReferences();

            if (cameraTransform == null && Time.unscaledTime >= nextCameraResolveTime)
            {
                nextCameraResolveTime = Time.unscaledTime + CameraResolveInterval;
                TryResolveCamera();
                if (cameraTransform != null) probeTimer = probeInterval;
            }

            bool globallyBlocked = blockedByLock
                || (GameManager.Instance != null && GameManager.Instance.IsRoundOver)
                || (playerState != null && !playerState.IsAlive)
                || Cursor.lockState != CursorLockMode.Locked;

            if (globallyBlocked || playerState == null || cameraTransform == null)
            {
                if (holdingTarget != null) CancelHold();
                if (currentTarget != null) SetTarget(null);
                ClearPrompts();
                promptDirty = true;
                probeTimer = probeInterval;
                return;
            }

            EnsureEventSubscriptions();

            float deltaTime = Time.deltaTime;
            probeTimer += deltaTime;
            promptTimer += deltaTime;

            // E/Q presses re-probe immediately so the action and its prompt are never stale.
            bool actionKeyDown = Input.GetKeyDown(primaryKey) || Input.GetKeyDown(secondaryKey);
            if (probeTimer >= probeInterval || actionKeyDown)
            {
                ProbeTarget(actionKeyDown);
            }

            HandlePrimaryInput();
            HandleDropInput();

            // Reflect hold completion, instant actions and Q contamination in the prompt on the same frame.
            if (promptDirty)
            {
                promptDirty = false;
                promptTimer = 0f;
                RefreshPrompt();
            }
        }

        private void ProbeTarget(bool forcePromptRefresh)
        {
            probeTimer = 0f;

            IInteractable lookedAt = RaycastInteractable();
            if (!ReferenceEquals(lookedAt, currentTarget))
            {
                CancelHold();
                SetTarget(lookedAt);
                promptDirty = true;
            }

            if (promptDirty || forcePromptRefresh || (currentTarget != null && promptTimer >= promptHeartbeat))
            {
                promptTimer = 0f;
                promptDirty = false;
                RefreshPrompt();
            }
        }

        private void RefreshPrompt()
        {
            bool hasTarget = currentTarget != null && !IsDestroyedReference(currentTarget);
            InteractionPrompt prompt = hasTarget ? currentTarget.GetPrompt(this) : InteractionPrompt.None;
            string text = prompt.Text ?? string.Empty;

            // Keep the old reference when the text is unchanged so the HUD sees a stable string.
            if (!string.Equals(text, primaryPrompt, StringComparison.Ordinal))
            {
                primaryPrompt = text;
            }
            primaryAvailable = prompt.Available;

            bool nextSecondaryAvailable = playerState != null
                && playerState.IsImposter
                && hasTarget
                && currentTarget is IContaminatable contaminatable
                && contaminatable.CanContaminate(playerState);
            if (secondaryAvailable != nextSecondaryAvailable)
            {
                secondaryAvailable = nextSecondaryAvailable;
                secondaryPrompt = nextSecondaryAvailable ? contaminatePrompt : string.Empty;
            }
        }

        private void HandlePrimaryInput()
        {
            // Continue an active hold first.
            if (holdingTarget != null)
            {
                if (!primaryAvailable || !(currentTarget is IHoldInteractable) || !Input.GetKey(primaryKey))
                {
                    CancelHold();
                }
                else
                {
                    AdvanceHold(Time.deltaTime);
                    if (holdingTarget == null) return;
                }
            }

            // Q contamination (only when not holding a carrot-on-a-stick E action). The prompt gate already
            // verified CanContaminate; the authority re-validates role/range/round and performs the mutation.
            if (holdingTarget == null && secondaryAvailable && Input.GetKeyDown(secondaryKey)
                && currentTarget is IContaminatable targetContaminatable
                && targetContaminatable.CanContaminate(playerState))
            {
                if (currentTarget is TaskStation station)
                {
                    GameAuthority.Current.Contaminate(playerState.PlayerId, station.StationId);
                }
                else
                {
                    targetContaminatable.Contaminate(playerState);
                }
                CancelHold();
                MarkPromptDirty();
                return;
            }

            if (Input.GetKeyDown(primaryKey) && primaryAvailable && currentTarget != null)
            {
                if (currentTarget is IHoldInteractable hold)
                {
                    float duration = hold.HoldDuration;
                    if (!(duration > 0f) || float.IsInfinity(duration))
                    {
                        // IHoldInteractable contract: a non-positive duration is an instant action on the press frame.
                        holdingTarget = null;
                        holdProgress = 0f;
                        hold.OnHoldProgress(this, 1f);
                        hold.OnHoldCompleted(this);
                        MarkPromptDirty();
                        return;
                    }

                    holdingTarget = hold;
                    holdProgress = 0f;
                    holdTickIndex = 0;
                    // Advance on the press frame too so the ring appears immediately and total hold time is not duration + 1 frame.
                    AdvanceHold(Time.deltaTime);
                    return;
                }

                currentTarget.Interact(this);
                MarkPromptDirty();
            }
        }

        /// <summary>G key: drops a carried non-USB item back into the world, restoring its matching pickup.</summary>
        private void HandleDropInput()
        {
            if (!Input.GetKeyDown(dropKey)) return;
            if (playerState == null || !playerState.IsLocalPlayer) return;

            PlayerInventory carried = playerState.Inventory;
            if (carried == null) return;
            CarryItemType held = carried.CarriedItem;
            if (held == CarryItemType.None || held == CarryItemType.UsbDrive) return;

            CancelHold();
            if (!carried.TryDrop(out CarryItemType dropped)) return;

            ItemPickup pickup = ItemPickup.FindFor(dropped);
            if (pickup != null) pickup.Restore();

            Sfx.Play(SfxId.ItemPickup, 0.8f, 0.9f);
            Debug.Log($"[ItemPickup] {playerState.DisplayName} dropped {CarryItemInfo.GetDisplayName(dropped)}.");
            MarkPromptDirty();
        }

        private void AdvanceHold(float deltaTime)
        {
            IHoldInteractable active = holdingTarget;
            if (active == null)
            {
                holdProgress = 0f;
                return;
            }

            float duration = active.HoldDuration;
            if (!(duration > 0f) || float.IsInfinity(duration))
            {
                // Contract says non-positive durations are instant, including a duration changed mid-hold.
                holdingTarget = null;
                holdProgress = 0f;
                if (!IsDestroyedReference(active))
                {
                    active.OnHoldProgress(this, 1f);
                    active.OnHoldCompleted(this);
                }
                MarkPromptDirty();
                return;
            }

            holdProgress = Mathf.Clamp01(holdProgress + deltaTime / duration);
            active.OnHoldProgress(this, holdProgress);

            if (holdProgress < 1f)
            {
                int tick = Mathf.FloorToInt(holdProgress * HoldTickSteps);
                if (tick > holdTickIndex)
                {
                    holdTickIndex = tick;
                    Sfx.Play(SfxId.HoldTick, 0.85f, 0.96f + 0.04f * tick);
                }
            }

            if (holdProgress >= 1f)
            {
                holdingTarget = null;
                holdProgress = 0f;
                holdTickIndex = 0;
                active.OnHoldCompleted(this);
                MarkPromptDirty();
            }
        }

        private IInteractable RaycastInteractable()
        {
            // Walls and interactables share the Default layer; the player sits on Ignore Raycast (2).
            RaycastHit hit;
            if (!Physics.Raycast(cameraTransform.position, cameraTransform.forward, out hit,
                    interactionRange, interactionMask, QueryTriggerInteraction.Collide))
            {
                return null;
            }

            Collider hitCollider = hit.collider;
            if (hitCollider == null) return null;

            // Parent GetComponent walks happen once per collider instead of once per probe.
            int colliderId = hitCollider.GetInstanceID();
            if (interactableByCollider.TryGetValue(colliderId, out IInteractable cached))
            {
                if (cached == null || !IsDestroyedReference(cached)) return GateByOpening(cached);
                interactableByCollider.Remove(colliderId);
            }

            IInteractable resolved = FindInParents<IInteractable>(hitCollider);
            if (resolved == null || !IsDestroyedReference(resolved))
            {
                interactableByCollider.Add(colliderId, resolved);
            }
            return GateByOpening(resolved);
        }

        /// <summary>
        /// During the opening flow the regular task stations (the 5-credit system) stay dark until the
        /// player's own first task is done; the first-task stations are not TaskStations and pass through.
        /// </summary>
        private IInteractable GateByOpening(IInteractable interactable)
        {
            if (interactable == null || playerState == null) return interactable;
            RoundFlowDirector director = RoundFlowDirector.Instance;
            if (director == null) return interactable;
            if (interactable is TaskStation && !director.CanUseRegularTasks(playerState)) return null;
            return interactable;
        }

        private static T FindInParents<T>(Component component) where T : class
        {
            Transform t = component != null ? component.transform : null;
            while (t != null)
            {
                T found = t.GetComponent<T>();
                if (found != null) return found;
                t = t.parent;
            }
            return null;
        }

        private void SetTarget(IInteractable target)
        {
            if (ReferenceEquals(target, currentTarget)) return;
            currentTarget = target;
            TargetChanged?.Invoke(currentTarget);
        }

        private void CancelHold()
        {
            if (holdingTarget == null) return;
            IHoldInteractable cancelled = holdingTarget;
            holdingTarget = null;
            holdProgress = 0f;
            holdTickIndex = 0;
            if (IsDestroyedReference(cancelled)) return;
            cancelled.OnHoldCancelled(this);
        }

        private void ClearPrompts()
        {
            primaryPrompt = string.Empty;
            secondaryPrompt = string.Empty;
            primaryAvailable = false;
            secondaryAvailable = false;
            holdProgress = 0f;
            holdTickIndex = 0;
        }

        private void MarkPromptDirty()
        {
            promptDirty = true;
            probeTimer = probeInterval;
        }

        private void HandleRoleChanged(PlayerState player, PlayerRole previous, PlayerRole next)
        {
            MarkPromptDirty();
        }

        private void HandleInfectionRiskChanged(PlayerState player, float risk, float threshold)
        {
            MarkPromptDirty();
        }

        private void HandleInventoryChanged(PlayerInventory changedInventory, CarryItemType item)
        {
            MarkPromptDirty();
        }

        private void HandleTasksChanged(PlayerTaskProgress progress)
        {
            MarkPromptDirty();
        }

        private void HandleDataProgressChanged(PlayerDataTaskProgress progress)
        {
            MarkPromptDirty();
        }

        private void HandleFruitProgressChanged(PlayerFruitProgress progress)
        {
            MarkPromptDirty();
        }

        private void HandleManagerPlanChanged()
        {
            MarkPromptDirty();
        }

        /// <summary>Subscribes to player progress and task-plan change events so prompts refresh on state change, not per frame.</summary>
        private void EnsureEventSubscriptions()
        {
            if (playerState != null && !playerEventsSubscribed)
            {
                inventory = playerState.Inventory;
                tasks = playerState.Tasks;
                dataProgress = playerState.DataProgress;
                fruitProgress = playerState.FruitProgress;
                if (inventory != null && tasks != null && dataProgress != null && fruitProgress != null)
                {
                    playerEventsSubscribed = true;
                    playerState.RoleChanged += HandleRoleChanged;
                    playerState.InfectionRiskChanged += HandleInfectionRiskChanged;
                    inventory.Changed += HandleInventoryChanged;
                    tasks.Changed += HandleTasksChanged;
                    dataProgress.Changed += HandleDataProgressChanged;
                    fruitProgress.Changed += HandleFruitProgressChanged;
                }
            }

            if (dataManager == null)
            {
                dataManagerSubscribed = false;
                dataManager = DataTaskManager.Instance;
            }
            if (dataManager != null && !dataManagerSubscribed)
            {
                dataManagerSubscribed = true;
                dataManager.PlanChanged += HandleManagerPlanChanged;
            }

            if (fruitManager == null)
            {
                fruitManagerSubscribed = false;
                fruitManager = FruitTaskManager.Instance;
            }
            if (fruitManager != null && !fruitManagerSubscribed)
            {
                fruitManagerSubscribed = true;
                fruitManager.OrderChanged += HandleManagerPlanChanged;
            }
        }

        private void UnsubscribeEvents()
        {
            if (playerEventsSubscribed)
            {
                playerEventsSubscribed = false;
                if (playerState != null)
                {
                    playerState.RoleChanged -= HandleRoleChanged;
                    playerState.InfectionRiskChanged -= HandleInfectionRiskChanged;
                }
                if (inventory != null) inventory.Changed -= HandleInventoryChanged;
                if (tasks != null) tasks.Changed -= HandleTasksChanged;
                if (dataProgress != null) dataProgress.Changed -= HandleDataProgressChanged;
                if (fruitProgress != null) fruitProgress.Changed -= HandleFruitProgressChanged;
            }

            if (dataManagerSubscribed)
            {
                dataManagerSubscribed = false;
                if (dataManager != null) dataManager.PlanChanged -= HandleManagerPlanChanged;
            }

            if (fruitManagerSubscribed)
            {
                fruitManagerSubscribed = false;
                if (fruitManager != null) fruitManager.OrderChanged -= HandleManagerPlanChanged;
            }
        }
    }
}
