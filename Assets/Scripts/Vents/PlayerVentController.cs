using System;
using System.Collections.Generic;
using System.Text;
using Infected.Networking;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Per-player vent traversal for the Cursed Imposter.
    /// State machine: Normal -> Entering -> Inside <-> Traveling -> Exiting -> Normal.
    /// While inside, the camera is detached from the player rig and eased between vent anchors; movement,
    /// look and interaction are held by PlayerControlLock so nothing else can fight for the cursor.
    /// Controls inside a vent: A / Left = previous connected vent, D / Right = next connected vent, E = exit.
    /// </summary>
    public class PlayerVentController : MonoBehaviour
    {
        private enum State
        {
            Normal,
            Entering,
            Inside,
            Traveling,
            Exiting
        }

        [Header("Timing")]
        [SerializeField] private float enterDuration = 0.45f;
        [SerializeField] private float travelDuration = 0.55f;
        [SerializeField] private float exitDuration = 0.35f;

        [Header("Keys")]
        [SerializeField] private KeyCode exitKey = KeyCode.E;
        [SerializeField] private KeyCode nextVentKey = KeyCode.D;
        [SerializeField] private KeyCode previousVentKey = KeyCode.A;

        private PlayerState playerState;
        private PlayerControlLock controlLock;
        private FirstPersonController fps;
        private CharacterController controller;
        private Transform cameraTransform;

        [Header("Exit blocking")]
        [Tooltip("Layers that block the exit teleport. Defaults to Everything; trigger colliders are ignored.")]
        [SerializeField] private LayerMask exitBlockMask = ~0;

        private State state = State.Normal;
        private VentNode currentNode;
        private VentNode targetNode;
        private int travelCursor;
        // Direction of the trip in flight: +1 = D / Right (next), -1 = A / Left (previous). Decides where the arrival cursor lands.
        private int travelStep = 1;
        // Ring traversal: armed once a trip has arrived at the current node (fresh entry keeps both keys on the ring).
        // While armed, the key that brought the player here keeps walking the ring; the opposite key at a chord node crosses the chord.
        private bool ringChordArmed;
        private VentNetwork ventNetwork;
        private bool exitBlocked;
        private bool controllerWasEnabled;

        private float timer;
        private Vector3 lerpFromPos;
        private Quaternion lerpFromRot;
        private Vector3 lerpToPos;
        private Quaternion lerpToRot;

        private readonly List<VentNode> liveNeighborsBuffer = new List<VentNode>();
        private readonly StringBuilder promptBuilder = new StringBuilder(128);
        private string cachedPrompt = string.Empty;
        private State cachedPromptState = (State)(-1);
        private int cachedPromptNodeId = -1;
        private int cachedPromptLinkCount = -1;
        private int cachedPromptCursor = -1;
        private int cachedPromptRevision = -1;
        private bool cachedPromptExitBlocked;
        private bool cachedPromptRingMode;
        private int cachedPromptAltNodeId = -1;
        private bool promptCacheValid;

        /// <summary>Raised when the camera settles Inside a vent node: after the enter ease and on every travel arrival.</summary>
        public event Action<VentNode> VentNodeEntered;

        public bool IsInVent => state != State.Normal;
        /// <summary>True when the controller is settled Inside a vent and can run its eased exit.</summary>
        public bool IsInsideVent => state == State.Inside;
        public VentNode CurrentNode => currentNode;
        /// <summary>Node the HUD should name while in the vent network: the travel target while moving, otherwise the node occupied.</summary>
        public VentNode VentFocusNode => state == State.Traveling && targetNode != null ? targetNode : currentNode;

        private void Awake()
        {
            playerState = GetComponent<PlayerState>();
            controlLock = GetComponent<PlayerControlLock>();
            fps = GetComponent<FirstPersonController>();
            controller = GetComponent<CharacterController>();

            if (fps != null && fps.PlayerCamera != null)
            {
                cameraTransform = fps.PlayerCamera.transform;
            }
            ventNetwork = VentNetwork.Instance;
            if (exitBlockMask.value == 0) exitBlockMask = ~0;
        }

        private void OnEnable()
        {
            if (playerState != null) playerState.RoleChanged += HandleRoleChanged;
        }

        private void OnDisable()
        {
            if (playerState != null) playerState.RoleChanged -= HandleRoleChanged;
            if (state != State.Normal) ForceExitImmediate();
        }

        private void HandleRoleChanged(PlayerState player, PlayerRole previous, PlayerRole next)
        {
            if (next != PlayerRole.CursedImposter && state != State.Normal)
            {
                ForceExitImmediate();
            }
        }

        /// <summary>True when this controller may enter the given vent right now.</summary>
        public bool CanEnterVent(VentNode node)
        {
            if (node == null) return false;
            if (!node.IsRegistered || !node.HasVentAnchor || !node.HasExitPoint) return false;
            if (state != State.Normal) return false;
            if (IsMeetingActive) return false;
            if (!RoundFlowDirector.AbilitiesUnlocked) return false;
            if (playerState == null || !playerState.IsLocalPlayer || !playerState.IsImposter) return false;
            // Late-wired camera: retry the same resolution Awake performs so the vent is not permanently unenterable.
            if (cameraTransform == null && fps != null && fps.PlayerCamera != null)
            {
                cameraTransform = fps.PlayerCamera.transform;
            }
            if (controlLock == null || controller == null || cameraTransform == null) return false;
            if (fps == null || fps.CameraPivot == null) return false;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return false;
            return true;
        }

        /// <summary>Called by VentNode. Only the local Cursed Imposter can enter.</summary>
        public void TryEnterVent(VentNode node)
        {
            if (!CanEnterVent(node)) return;

            currentNode = node;
            travelCursor = 0;
            travelStep = 1;
            ringChordArmed = false;
            exitBlocked = false;
            timer = 0f;
            promptCacheValid = false;

            // Freeze the player and detach the camera so it can ease into the vent.
            controllerWasEnabled = controller.enabled;
            controller.enabled = false;
            controlLock.Acquire(this, ControlLockFlags.Movement | ControlLockFlags.Look | ControlLockFlags.Interaction);

            cameraTransform.SetParent(null, true);
            lerpFromPos = cameraTransform.position;
            lerpFromRot = cameraTransform.rotation;
            lerpToPos = node.VentAnchor.position;
            lerpToRot = node.VentAnchor.rotation;

            state = State.Entering;
            node.PlayEnterCue();
        }

        private void Update()
        {
            if (state == State.Normal) return;

            // Missing rig references would NRE every tick and lock the player in the vent state.
            if (cameraTransform == null || fps == null || fps.CameraPivot == null)
            {
                ForceExitImmediate();
                return;
            }

            // Role change, round end, or exiling always wins over an in-progress vent trip.
            if (playerState == null || !playerState.IsImposter ||
                (GameManager.Instance != null && GameManager.Instance.IsRoundOver))
            {
                ForceExitImmediate();
                return;
            }

            switch (state)
            {
                case State.Entering:
                    TickEntering(Time.deltaTime);
                    break;
                case State.Inside:
                    TickInside();
                    break;
                case State.Traveling:
                    TickTraveling(Time.deltaTime);
                    break;
                case State.Exiting:
                    TickExiting(Time.deltaTime);
                    break;
            }
        }

        private void TickEntering(float deltaTime)
        {
            timer += deltaTime;
            float t = Smooth01(timer / Mathf.Max(0.01f, enterDuration));
            cameraTransform.position = Vector3.Lerp(lerpFromPos, lerpToPos, t);
            cameraTransform.rotation = Quaternion.Slerp(lerpFromRot, lerpToRot, t);

            if (timer >= enterDuration)
            {
                cameraTransform.SetPositionAndRotation(lerpToPos, lerpToRot);
                travelCursor = 0;
                travelStep = 1;
                ringChordArmed = false;
                exitBlocked = false;
                state = State.Inside;
                VentNodeEntered?.Invoke(currentNode);
            }
        }

        private void TickInside()
        {
            if (currentNode == null)
            {
                ForceExitImmediate();
                return;
            }

            // The meeting modal owns Return / Enter / A / D / E while a vote card is up.
            if (IsMeetingActive) return;

            if (Input.GetKeyDown(exitKey) || Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                // Route the exit through the authority so the same path a server will run is used; the
                // authority delegates back to the eased controller exit to keep the single-player feel.
                if (playerState != null) GameAuthority.Current.VentExit(playerState.PlayerId);
                return;
            }

            CollectLiveNeighbors(currentNode, liveNeighborsBuffer);
            int count = liveNeighborsBuffer.Count;
            if (count == 0)
            {
                travelCursor = 0;
                return;
            }
            if (travelCursor < 0 || travelCursor >= count)
            {
                travelCursor = ((travelCursor % count) + count) % count;
            }

            if (Input.GetKeyDown(nextVentKey) || Input.GetKeyDown(KeyCode.RightArrow))
            {
                // TryGetRingDestination reads the arrival travelStep for the chord decision (V12 1.3):
                // the new step may only be written once the destination has been chosen.
                VentNode ringDestination;
                if (TryGetRingDestination(true, out ringDestination))
                {
                    travelStep = 1;
                    StartTravel(ringDestination);
                    return;
                }
                travelStep = 1;
                int index = travelCursor % count;
                travelCursor = (index + 1) % count;
                StartTravel(liveNeighborsBuffer[index]);
            }
            else if (Input.GetKeyDown(previousVentKey) || Input.GetKeyDown(KeyCode.LeftArrow))
            {
                VentNode ringDestination;
                if (TryGetRingDestination(false, out ringDestination))
                {
                    travelStep = -1;
                    StartTravel(ringDestination);
                    return;
                }
                travelStep = -1;
                travelCursor = (travelCursor - 1 + count) % count;
                StartTravel(liveNeighborsBuffer[travelCursor]);
            }
        }

        private VentNetwork ResolveNetwork()
        {
            VentNetwork current = VentNetwork.Instance;
            if (current != null) ventNetwork = current;
            return ventNetwork;
        }

        private static bool IsDirectNeighbor(VentNode from, VentNode to)
        {
            if (from == null || to == null || ReferenceEquals(from, to)) return false;
            IReadOnlyList<VentNode> links = from.Connections;
            if (links == null) return false;
            for (int i = 0; i < links.Count; i++)
            {
                if (ReferenceEquals(links[i], to)) return true;
            }
            return false;
        }

        /// <summary>
        /// Destination of a D/Right (forward) or A/Left (backward) press when VentNetwork has an explicit ring.
        /// Fresh entry and non-chord nodes: D = ring successor, A = ring predecessor. At a chord node the key that
        /// matches the arrival direction keeps walking the ring; the opposite key crosses the chord.
        /// Returns false when no ring is available so the caller falls back to adjacency order.
        /// </summary>
        private bool TryGetRingDestination(bool forward, out VentNode destination)
        {
            destination = null;
            VentNode current = currentNode;
            VentNetwork network = ResolveNetwork();
            if (current == null || network == null || !network.HasRing) return false;
            if (network.GetRingIndex(current) < 0) return false;

            VentNode next = network.GetRingNext(current);
            VentNode prev = network.GetRingPrev(current);
            if (!IsDirectNeighbor(current, next) || !IsDirectNeighbor(current, prev)) return false;

            VentNode chord = network.GetChordNeighbor(current);
            if (chord != null && !IsDirectNeighbor(current, chord)) chord = null;

            if (forward)
            {
                destination = ringChordArmed && travelStep < 0 && chord != null ? chord : next;
            }
            else
            {
                destination = ringChordArmed && travelStep > 0 && chord != null ? chord : prev;
            }
            return destination != null;
        }

        private void StartTravel(VentNode destination)
        {
            if (destination == null || !destination.IsRegistered || !destination.HasVentAnchor) return;

            targetNode = destination;
            exitBlocked = false;
            timer = 0f;
            lerpFromPos = cameraTransform.position;
            lerpFromRot = cameraTransform.rotation;
            lerpToPos = destination.VentAnchor.position;
            lerpToRot = destination.VentAnchor.rotation;
            state = State.Traveling;

            destination.PlayTravelCue();
        }

        private void TickTraveling(float deltaTime)
        {
            if (targetNode == null)
            {
                ForceExitImmediate();
                return;
            }

            timer += deltaTime;
            float t = Smooth01(timer / Mathf.Max(0.01f, travelDuration));
            cameraTransform.position = Vector3.Lerp(lerpFromPos, lerpToPos, t);
            cameraTransform.rotation = Quaternion.Slerp(lerpFromRot, lerpToRot, t);

            if (timer >= travelDuration)
            {
                VentNode previous = currentNode;
                VentNode destination = targetNode;

                cameraTransform.SetPositionAndRotation(lerpToPos, lerpToRot);
                currentNode = destination;
                targetNode = null;
                travelCursor = 0;
                exitBlocked = false;

                VentNetwork network = ResolveNetwork();
                if (network != null && network.HasRing && network.GetRingIndex(destination) >= 0)
                {
                    // Ring arrival: the key that brought the player here keeps walking the ring (travelStep);
                    // at a chord node the opposite key crosses the chord. travelCursor is unused on the ring path.
                    ringChordArmed = true;
                }
                else
                {
                    ringChordArmed = false;
                    // Legacy adjacency fallback for non-ring graphs: arrival cursor is direction-aware (D leaves
                    // the cursor after the edge arrived through; A leaves it on that edge).
                    CollectLiveNeighbors(destination, liveNeighborsBuffer);
                    int count = liveNeighborsBuffer.Count;
                    if (count > 0 && previous != null)
                    {
                        int back = -1;
                        for (int i = 0; i < count; i++)
                        {
                            if (ReferenceEquals(liveNeighborsBuffer[i], previous))
                            {
                                back = i;
                                break;
                            }
                        }
                        if (back >= 0)
                        {
                            travelCursor = travelStep > 0 ? (back + 1) % count : back;
                        }
                    }
                }

                promptCacheValid = false;
                state = State.Inside;
                VentNodeEntered?.Invoke(currentNode);
            }
        }

        private static bool IsMeetingActive =>
            VotingManager.Instance != null && VotingManager.Instance.IsMeetingActive;

        /// <summary>Orderly exit request (pause-menu Esc, modal arbitration). Ignored while a meeting card owns input.</summary>
        public void RequestExit()
        {
            if (state != State.Inside) return;
            if (IsMeetingActive) return;
            BeginExit();
        }

        private void BeginExit()
        {
            if (currentNode == null || cameraTransform == null || fps == null || fps.CameraPivot == null)
            {
                ForceExitImmediate();
                return;
            }

            // Fail closed: a node without an authored exit pose or a blocked exit capsule cannot teleport the root.
            Vector3 exitPosition;
            Quaternion exitRotation;
            if (!currentNode.HasExitPoint || !TryResolveExitPose(currentNode.ExitPoint, out exitPosition, out exitRotation))
            {
                exitBlocked = true;
                promptCacheValid = false;
                return;
            }
            exitBlocked = false;

            // Put the player root on the ground at the exit point while the camera is still detached,
            // then ease the camera from the vent to the player's new eye position.
            transform.SetPositionAndRotation(exitPosition, exitRotation);
            fps.SyncLookFromTransform();

            lerpFromPos = cameraTransform.position;
            lerpFromRot = cameraTransform.rotation;
            lerpToPos = fps.CameraPivot.position;
            lerpToRot = fps.CameraPivot.rotation;
            timer = 0f;
            state = State.Exiting;
        }

        private void TickExiting(float deltaTime)
        {
            timer += deltaTime;
            float t = Smooth01(timer / Mathf.Max(0.01f, exitDuration));
            cameraTransform.position = Vector3.Lerp(lerpFromPos, lerpToPos, t);
            cameraTransform.rotation = Quaternion.Slerp(lerpFromRot, lerpToRot, t);

            if (timer >= exitDuration)
            {
                FinishExit();
            }
        }

        private void FinishExit()
        {
            VentNode exited = currentNode;
            // Only a completed exit ease plays the exit cue; aborts and teardowns stay silent.
            ForceExitImmediate(true);
            if (exited != null) Debug.Log($"[Vent] Exited at {exited.DisplayName}.", this);
        }

        /// <summary>
        /// Aborts any vent state cleanly (role change, exile, round end, restart, disable, authority exit).
        /// Player stays where they entered. Defaults to silent so aborts do not play the exit cue.
        /// </summary>
        public void ForceExitImmediate(bool playCue = false)
        {
            if (state == State.Normal) return;
            VentNode exited = currentNode;
            RestoreCameraAndPlayer();
            if (playCue && exited != null) exited.PlayExitCue();
        }

        /// <summary>
        /// Finds an unblocked standing pose at the exit point: the authored ExitPoint first, then a short
        /// forward fallback. Returns false when every candidate overlaps a solid collider (exit refused).
        /// </summary>
        private bool TryResolveExitPose(Transform exit, out Vector3 position, out Quaternion rotation)
        {
            position = exit.position;
            rotation = exit.rotation;

            Vector3 forward = exit.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            else forward.Normalize();

            int mask = exitBlockMask.value != 0 ? exitBlockMask.value : ~0;
            const float capsuleRadius = 0.28f;
            const float capsuleBottom = 0.35f;
            const float capsuleTop = 1.5f;
            float[] forwardOffsets = { 0f, 0.4f, 0.8f, 1.2f };

            for (int i = 0; i < forwardOffsets.Length; i++)
            {
                Vector3 candidate = exit.position + forward * forwardOffsets[i];
                Vector3 p0 = candidate + Vector3.up * capsuleBottom;
                Vector3 p1 = candidate + Vector3.up * capsuleTop;
                if (!Physics.CheckCapsule(p0, p1, capsuleRadius, mask, QueryTriggerInteraction.Ignore))
                {
                    position = candidate;
                    return true;
                }
            }
            return false;
        }

        private void RestoreCameraAndPlayer()
        {
            if (cameraTransform != null && fps != null && fps.CameraPivot != null)
            {
                cameraTransform.SetParent(fps.CameraPivot, false);
                cameraTransform.localPosition = Vector3.zero;
                cameraTransform.localRotation = Quaternion.identity;
            }

            if (controller != null) controller.enabled = controllerWasEnabled;
            if (controlLock != null) controlLock.Release(this);

            state = State.Normal;
            currentNode = null;
            targetNode = null;
            travelCursor = 0;
            travelStep = 1;
            ringChordArmed = false;
            exitBlocked = false;
            timer = 0f;
            controllerWasEnabled = false;
            promptCacheValid = false;
        }

        /// <summary>Live, distinct, non-destroyed neighbours for a node. Reuses the supplied buffer.</summary>
        private static void CollectLiveNeighbors(VentNode source, List<VentNode> buffer)
        {
            buffer.Clear();
            if (source == null) return;

            IReadOnlyList<VentNode> links = source.Connections;
            if (links == null) return;

            for (int i = 0; i < links.Count; i++)
            {
                VentNode other = links[i];
                if (other == null || ReferenceEquals(other, source)) continue;
                if (buffer.Contains(other)) continue;
                buffer.Add(other);
            }
        }

        /// <summary>Prompt text read by CrosshairHud while inside the vent network. Cached per state/node/links/cursor/graph revision.</summary>
        public string GetVentPrompt()
        {
            int nodeId = 0;
            int linkCount = 0;
            int cursor = 0;
            int revision = VentNode.Revision;
            bool blocked = exitBlocked;
            bool ringMode = false;
            int altNodeId = -1;
            VentNode ringNextDest = null;
            VentNode ringPrevDest = null;

            if (state == State.Inside && currentNode != null)
            {
                CollectLiveNeighbors(currentNode, liveNeighborsBuffer);
                linkCount = liveNeighborsBuffer.Count;
                if (TryGetRingDestination(true, out VentNode nextDest) && TryGetRingDestination(false, out VentNode prevDest))
                {
                    ringMode = true;
                    ringNextDest = nextDest;
                    ringPrevDest = prevDest;
                    cursor = 0;
                    altNodeId = prevDest.GetInstanceID();
                }
                else if (linkCount > 0)
                {
                    cursor = ((travelCursor % linkCount) + linkCount) % linkCount;
                }
                nodeId = currentNode.GetInstanceID();
            }

            if (promptCacheValid &&
                cachedPromptState == state &&
                cachedPromptNodeId == nodeId &&
                cachedPromptLinkCount == linkCount &&
                cachedPromptCursor == cursor &&
                cachedPromptRevision == revision &&
                cachedPromptExitBlocked == blocked &&
                cachedPromptRingMode == ringMode &&
                cachedPromptAltNodeId == altNodeId)
            {
                return cachedPrompt;
            }

            promptCacheValid = true;
            cachedPromptState = state;
            cachedPromptNodeId = nodeId;
            cachedPromptLinkCount = linkCount;
            cachedPromptCursor = cursor;
            cachedPromptRevision = revision;
            cachedPromptExitBlocked = blocked;
            cachedPromptRingMode = ringMode;
            cachedPromptAltNodeId = altNodeId;

            switch (state)
            {
                case State.Entering:
                    cachedPrompt = "Entering vent...";
                    break;
                case State.Traveling:
                    cachedPrompt = "Crawling through the vents...";
                    break;
                case State.Exiting:
                    cachedPrompt = "Exiting vent...";
                    break;
                case State.Inside:
                    if (currentNode == null)
                    {
                        cachedPrompt = string.Empty;
                        break;
                    }
                    promptBuilder.Clear();
                    if (blocked)
                    {
                        promptBuilder.Append("Exit blocked - something is in the way.   ");
                    }
                    if (linkCount == 0)
                    {
                        promptBuilder.Append(currentNode.DisplayName)
                            .Append(" (dead end)   [");
                        AppendExitKey(promptBuilder);
                        promptBuilder.Append("] Exit");
                    }
                    else
                    {
                        promptBuilder.Append(currentNode.DisplayName).Append("   [");
                        AppendDirectionKey(promptBuilder, previousVentKey, KeyCode.LeftArrow, "Left");
                        promptBuilder.Append("] prev / [");
                        AppendDirectionKey(promptBuilder, nextVentKey, KeyCode.RightArrow, "Right");
                        promptBuilder.Append("] next   [");
                        AppendExitKey(promptBuilder);
                        promptBuilder.Append("] Exit   Destinations: ");
                        if (ringMode)
                        {
                            // Show exactly where each key goes; the chord is only offered when the opposite key would cross it.
                            promptBuilder.Append('[').Append(nextVentKey).Append("] > ").Append(ringNextDest.DisplayName)
                                .Append(" | [").Append(previousVentKey).Append("] ").Append(ringPrevDest.DisplayName);
                        }
                        else
                        {
                            for (int i = 0; i < linkCount; i++)
                            {
                                if (i > 0) promptBuilder.Append(" | ");
                                promptBuilder.Append(i == cursor ? "> " : "  ");
                                promptBuilder.Append(liveNeighborsBuffer[i].DisplayName);
                            }
                        }
                    }
                    cachedPrompt = promptBuilder.ToString();
                    break;
                default:
                    cachedPrompt = string.Empty;
                    break;
            }
            return cachedPrompt;
        }

        private static void AppendDirectionKey(StringBuilder builder, KeyCode key, KeyCode arrowAlias, string arrowLabel)
        {
            builder.Append(key);
            if (key != arrowAlias) builder.Append('/').Append(arrowLabel);
        }

        private void AppendExitKey(StringBuilder builder)
        {
            builder.Append(exitKey);
            if (exitKey == KeyCode.Return) builder.Append("/NumEnter");
            else if (exitKey == KeyCode.KeypadEnter) builder.Append("/Return");
            else builder.Append("/Return/NumEnter");
        }

        private static float Smooth01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
