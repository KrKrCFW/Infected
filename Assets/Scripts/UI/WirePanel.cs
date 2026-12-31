using System.Collections.Generic;
using Infected.Networking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Shared drag-and-drop wire-matching panel used by every <see cref="WireTask"/> station.
    /// Left column shows fixed wire colours; right column is a seeded per-attempt shuffle owned by the station.
    /// Drag a left port onto the matching right port. ESC closes and cancels. Locks the player via PlayerControlLock.
    /// </summary>
    public class WirePanel : MonoBehaviour
    {
        private const float LineThickness = 6f;
        private const float PortDiameter = 48f;
        private const float LeftColumnX = -250f;
        private const float RightColumnX = 250f;

        private Canvas canvas;
        private RectTransform wireLayer;
        private RectTransform linesLayer;
        private RectTransform portLayer;
        private Text statusText;
        private Image dragLine;

        private WireTask activeTask;
        private PlayerState activePlayer;
        private PlayerControlLock activeLock;
        private bool isOpen;
        private bool built;

        private int wireCount;
        private int draggingIndex = -1;
        private int matchedCount;
        private bool[] leftConnected;
        private bool[] rightConnected;
        private int[] rightAssignment;
        private Color[] wireColors;
        private readonly List<Image> committedLines = new List<Image>();
        private readonly List<WireEndpoint> leftEndpoints = new List<WireEndpoint>();
        private readonly List<WireEndpoint> rightEndpoints = new List<WireEndpoint>();
        private readonly List<RaycastResult> raycastResults = new List<RaycastResult>();

        private void Awake()
        {
            EnsureBuilt();
        }

        private void OnDisable()
        {
            if (isOpen) Close();
        }

        private void EnsureBuilt()
        {
            if (built) return;
            built = true;

            canvas = RuntimeUi.CreateOverlayCanvas("WireTaskCanvas", 30);
            canvas.gameObject.SetActive(false);

            Image dim = RuntimeUi.CreateImage(canvas.transform, "Dim", new Color(0f, 0f, 0f, 0.72f), true);
            RuntimeUi.Stretch(dim.rectTransform);

            Image panel = RuntimeUi.CreateImage(canvas.transform, "WirePanelBody", RuntimeUi.PanelBackground, true);
            RuntimeUi.Place(panel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(780f, 580f));
            Transform p = panel.transform;

            Image header = RuntimeUi.CreateImage(p, "HeaderStrip", new Color(0.12f, 0.16f, 0.22f, 1f), false);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.pivot = new Vector2(0.5f, 1f);
            header.rectTransform.offsetMin = new Vector2(0f, -64f);
            header.rectTransform.offsetMax = new Vector2(0f, 0f);

            RuntimeUi.CreateText(p, "Title", "ROUTER WIRING", 26, RuntimeUi.TextPrimary, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(420f, 36f), FontStyle.Bold);

            RuntimeUi.CreateButton(p, "CloseButton", "X", new Color(0.45f, 0.16f, 0.18f, 1f), RuntimeUi.TextPrimary, 20,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -12f), new Vector2(40f, 40f), Close, out _);

            RuntimeUi.CreateText(p, "Subtitle", "Drag each LEFT port onto the matching colour on the RIGHT.   ESC cancels.", 17,
                RuntimeUi.TextMuted, TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -76f), new Vector2(740f, 26f));

            wireLayer = RuntimeUi.CreateUiObject("WireLayer", p);
            RuntimeUi.Place(wireLayer, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0f, -24f), new Vector2(720f, 440f));

            linesLayer = RuntimeUi.CreateUiObject("LinesLayer", wireLayer);
            RuntimeUi.Stretch(linesLayer);
            portLayer = RuntimeUi.CreateUiObject("PortLayer", wireLayer);
            RuntimeUi.Stretch(portLayer);

            Image drag = RuntimeUi.CreateImage(linesLayer, "DragLine", new Color(1f, 1f, 1f, 0.9f), false);
            dragLine = drag;
            dragLine.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            dragLine.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            dragLine.rectTransform.pivot = new Vector2(0f, 0.5f);
            dragLine.enabled = false;

            statusText = RuntimeUi.CreateText(p, "StatusText", "Connect 0 / 0", 19, RuntimeUi.TextMuted, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 16f), new Vector2(720f, 28f));
        }

        /// <summary>
        /// Opens the shared panel for the given station. One session at a time: a request while a session is
        /// live is ignored (same session) or refused (another station/player) so no active attempt or lock is clobbered.
        /// The station owns the attempt mapping; opening never reshuffles it.
        /// </summary>
        public void Open(WireTask task, PlayerInteractor interactor)
        {
            EnsureBuilt();

            if (isOpen)
            {
                if (ReferenceEquals(task, activeTask) && interactor != null && ReferenceEquals(interactor.PlayerState, activePlayer))
                {
                    return;
                }
                Debug.LogWarning("[WirePanel] Already open for an active session; ignoring open request.", this);
                return;
            }

            if (task == null || interactor == null || interactor.PlayerState == null || interactor.ControlLock == null)
            {
                if (interactor != null && interactor.ControlLock == null)
                {
                    Debug.LogError("WirePanel.Open: interactor has no ControlLock; refusing to open.", this);
                }
                // isOpen is false here: this only clears a drifted lock/canvas and cannot drop a live session.
                ForceClose();
                return;
            }

            activeTask = task;
            activePlayer = interactor.PlayerState;
            activeLock = interactor.ControlLock;

            wireCount = Mathf.Clamp(task.WireCount, 2, 6);
            // The station already rolled this attempt (Awake, confirmed completion, round reset). Open reads
            // the current attempt as-is; a networked host replicates WireTask.BeginAttempt(seed) + AttemptId
            // before clients call Open, so the mapping never depends on a client-side reroll.

            leftConnected = new bool[wireCount];
            rightConnected = new bool[wireCount];
            rightAssignment = new int[wireCount];
            wireColors = new Color[wireCount];
            for (int i = 0; i < wireCount; i++)
            {
                wireColors[i] = task.GetWireColor(i);
                rightAssignment[i] = task.GetRightWireIndexAtSlot(i);
            }

            matchedCount = 0;
            draggingIndex = -1;

            RuntimeUi.EnsureEventSystem();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            activeLock.Acquire(this, ControlLockFlags.ModalTask);

            BuildPorts();
            SetStatus($"Connect 0 / {wireCount}", RuntimeUi.TextMuted);

            isOpen = true;
            canvas.gameObject.SetActive(true);
            Sfx.Play(SfxId.UiOpen);
        }

        /// <summary>True while the wiring board owns input (used by PauseMenu modal arbitration).</summary>
        public bool IsOpen => isOpen;

        /// <summary>Station currently shown by the open wiring board (null when closed).</summary>
        public WireTask ActiveTask => isOpen ? activeTask : null;

        private void BuildPorts()
        {
            // Clear the previous station's ports and wires.
            for (int i = linesLayer.childCount - 1; i >= 0; i--)
            {
                Transform child = linesLayer.GetChild(i);
                if (dragLine != null && child == dragLine.transform) continue;
                Destroy(child.gameObject);
            }
            for (int i = portLayer.childCount - 1; i >= 0; i--)
            {
                Destroy(portLayer.GetChild(i).gameObject);
            }

            committedLines.Clear();
            leftEndpoints.Clear();
            rightEndpoints.Clear();
            dragLine.enabled = false;

            Vector2 portSize = new Vector2(PortDiameter, PortDiameter);

            for (int i = 0; i < wireCount; i++)
            {
                Image leftImage = RuntimeUi.CreateCircleImage(portLayer, $"LeftPort_{i}", wireColors[i], PortDiameter, true);
                RuntimeUi.Place(leftImage.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), GetPortPosition(true, i), portSize);
                WireEndpoint leftEndpoint = leftImage.gameObject.AddComponent<WireEndpoint>();
                leftEndpoint.Configure(this, i, true);
                leftEndpoints.Add(leftEndpoint);
            }

            for (int slot = 0; slot < wireCount; slot++)
            {
                int colorIndex = rightAssignment[slot];
                Image rightImage = RuntimeUi.CreateCircleImage(portLayer, $"RightPort_{slot}", wireColors[colorIndex], PortDiameter, true);
                RuntimeUi.Place(rightImage.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), GetPortPosition(false, slot), portSize);
                WireEndpoint rightEndpoint = rightImage.gameObject.AddComponent<WireEndpoint>();
                rightEndpoint.Configure(this, slot, false);
                rightEndpoints.Add(rightEndpoint);
            }
        }

        // Single source of truth for port geometry: BuildPorts places the circles here and SetLine draws
        // drag/committed lines between the same points, so the two can never drift apart.
        private Vector2 GetPortPosition(bool left, int index)
        {
            float step = wireCount <= 4 ? 86f : 70f;
            float firstY = (wireCount - 1) * step * 0.5f;
            float y = firstY - index * step;
            return new Vector2(left ? LeftColumnX : RightColumnX, y);
        }

        private void Update()
        {
            if (!isOpen) return;
            if (PauseMenu.IsPaused) return;
            // A meeting card covers this panel (sorting order 32 over 30): ignore Esc until it ends (V03 F1).
            if (VotingManager.Instance != null && VotingManager.Instance.IsMeetingActive) return;

            // Re-assert the modal lease: PlayerControlLock.OnDisable clears every entry without
            // notifying owners, and a re-enabled player must not interact behind an open wire board.
            if (activeLock == null)
            {
                ForceClose();
                return;
            }
            if (!activeLock.HasLock(this))
            {
                activeLock.Acquire(this, ControlLockFlags.ModalTask);
            }

            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver)
            {
                ForceClose();
                return;
            }

            if (activePlayer == null || !activePlayer.CanCompleteTasks)
            {
                ForceClose();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                PauseMenu.NotifyModalClosedByEscape();
                Close();
            }
        }

        private void LateUpdate()
        {
            if (!isOpen || draggingIndex < 0) return;

            // StandaloneInputModule dispatches pointer-up from its Update, which always runs before any
            // LateUpdate, so a valid drop has already been completed (and draggingIndex cleared) here.
            // This watchdog only cancels a drag whose release never reached the panel at all
            // (focus loss, input module disabled, endpoint destroyed); it never attempts a drop.
            if (Input.GetMouseButton(0)) return;
            CancelDrag();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus) return;
            CancelDrag();
        }

        private void CancelDrag()
        {
            draggingIndex = -1;
            if (dragLine != null) dragLine.enabled = false;
        }

        public void BeginDrag(int leftIndex, PointerEventData eventData)
        {
            if (!isOpen || leftConnected == null || leftIndex < 0 || leftIndex >= wireCount) return;
            if (leftConnected[leftIndex]) return;

            draggingIndex = leftIndex;
            dragLine.enabled = true;
            Color c = wireColors[leftIndex];
            c.a = 0.85f;
            dragLine.color = c;
            UpdateDrag(eventData);
        }

        public void UpdateDrag(PointerEventData eventData)
        {
            if (!isOpen || draggingIndex < 0 || dragLine == null) return;

            Vector2 localPoint;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(wireLayer, eventData.position, eventData.pressEventCamera, out localPoint))
            {
                return;
            }

            SetLine(dragLine.rectTransform, GetPortPosition(true, draggingIndex), localPoint, LineThickness);
        }

        /// <summary>
        /// Normal completion path, driven by <see cref="WireEndpoint.OnPointerUp"/> on the left port that
        /// captured the press (UGUI sends pointer-up to the press target, not the drop target). Raycasts the
        /// release position to find the right slot. Never called by Update/LateUpdate.
        /// </summary>
        public void EndDrag(PointerEventData eventData)
        {
            if (!isOpen || draggingIndex < 0) return;

            int leftIndex = draggingIndex;
            draggingIndex = -1;
            if (dragLine != null) dragLine.enabled = false;

            if (eventData == null || EventSystem.current == null) return;

            raycastResults.Clear();
            EventSystem.current.RaycastAll(eventData, raycastResults);

            int rightSlot = -1;
            for (int i = 0; i < raycastResults.Count; i++)
            {
                GameObject hit = raycastResults[i].gameObject;
                if (hit == null) continue;

                WireEndpoint endpoint = hit.GetComponent<WireEndpoint>();
                if (endpoint != null && !endpoint.IsLeft)
                {
                    rightSlot = endpoint.Index;
                    break;
                }
            }

            if (rightSlot < 0 || rightConnected == null || rightSlot >= wireCount) return;

            if (rightConnected[rightSlot])
            {
                SetStatus("That port is already wired — drag onto a free port.", RuntimeUi.Danger);
                Sfx.Play(SfxId.ErrorBuzz);
                return;
            }

            if (rightAssignment[rightSlot] != leftIndex)
            {
                SetStatus("MISMATCH — colours don't match, try again.", RuntimeUi.Danger);
                Sfx.Play(SfxId.ErrorBuzz);
                return;
            }

            Connect(leftIndex, rightSlot);
        }

        /// <summary>
        /// Builds the slot-to-wire mapping the authority validates: rightAssignment[slot] is the left-side
        /// wire index currently sitting in right-side slot 'slot' (mirrors WireTask's right order).
        /// </summary>
        private int[] BuildSlotMapping(WireTask task)
        {
            if (task == null || rightAssignment == null) return new int[0];
            int[] mapping = new int[rightAssignment.Length];
            for (int i = 0; i < rightAssignment.Length; i++) mapping[i] = rightAssignment[i];
            return mapping;
        }

        private void Connect(int leftIndex, int rightSlot)
        {
            if (!isOpen || leftConnected == null || rightConnected == null) return;
            if (leftIndex < 0 || leftIndex >= wireCount || rightSlot < 0 || rightSlot >= wireCount) return;
            if (leftConnected[leftIndex] || rightConnected[rightSlot]) return;

            leftConnected[leftIndex] = true;
            rightConnected[rightSlot] = true;
            matchedCount++;
            Sfx.Play(SfxId.WireConnect, 1f, 0.98f + 0.04f * matchedCount);

            bool isFinalPair = matchedCount >= wireCount;

            // Only the station accepts completion. Attempt it before committing the final visuals so a
            // rejection rolls the state straight back: the board is never left full-but-stuck, and the
            // panel closes only on a confirmed solve.
            if (isFinalPair)
            {
                WireTask task = activeTask;
                PlayerState player = activePlayer;
                // Route the solve through the authority (mapping-validated) so the same credit/risk path a
                // server will run is exercised. The panel already validated the mapping visually; the
                // authority re-checks it against the server-held right order and credits the task + risk.
                bool completed = task != null && player != null
                    && GameAuthority.Current.SubmitWire(player.PlayerId, task.StationId, BuildSlotMapping(task)).IsOk;
                if (!completed)
                {
                    leftConnected[leftIndex] = false;
                    rightConnected[rightSlot] = false;
                    matchedCount--;
                    SetStatus("Cannot complete now", RuntimeUi.Danger);
                    return;
                }
            }

            Color color = wireColors[leftIndex];
            Image line = RuntimeUi.CreateImage(linesLayer, $"Wire_{leftIndex}", color, false);
            line.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            line.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            line.rectTransform.pivot = new Vector2(0f, 0.5f);
            // Keep committed wires underneath the active drag line.
            line.transform.SetSiblingIndex(0);
            SetLine(line.rectTransform, GetPortPosition(true, leftIndex), GetPortPosition(false, rightSlot), 7f);
            committedLines.Add(line);

            FadeEndpoint(leftEndpoints, leftIndex);
            FadeEndpoint(rightEndpoints, rightSlot);

            SetStatus($"Connect {matchedCount} / {wireCount}", isFinalPair ? RuntimeUi.Accent : RuntimeUi.TextMuted);

            if (isFinalPair) Close();
        }

        private void FadeEndpoint(List<WireEndpoint> list, int index)
        {
            if (index < 0 || index >= list.Count) return;
            Image image = list[index] != null ? list[index].Image : null;
            if (image == null) return;
            Color c = image.color;
            c.a = 0.4f;
            image.color = c;
        }

        private static void SetLine(RectTransform line, Vector2 from, Vector2 to, float thickness)
        {
            Vector2 delta = to - from;
            float length = delta.magnitude;
            line.anchoredPosition = from;
            line.sizeDelta = new Vector2(length, thickness);
            line.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg);
        }

        private void SetStatus(string text, Color color)
        {
            if (statusText == null) return;
            statusText.text = text;
            statusText.color = color;
        }

        /// <summary>Closes the panel (solve, ESC or disable) and always releases the player's lock.</summary>
        public void Close()
        {
            if (!isOpen)
            {
                if (activeLock != null) activeLock.Release(this);
                activeLock = null;
                activeTask = null;
                activePlayer = null;
                draggingIndex = -1;
                if (dragLine != null) dragLine.enabled = false;
                if (canvas != null) canvas.gameObject.SetActive(false);
                return;
            }

            Sfx.Play(SfxId.UiClose);
            ForceClose();
        }

        /// <summary>Unconditional teardown for round-over / forced shutdown; always releases the lock and hides the canvas.</summary>
        public void ForceClose()
        {
            isOpen = false;
            draggingIndex = -1;
            matchedCount = 0;
            leftConnected = null;
            rightConnected = null;
            if (dragLine != null) dragLine.enabled = false;

            if (activeLock != null)
            {
                activeLock.Release(this);
                activeLock = null;
            }

            if (canvas != null) canvas.gameObject.SetActive(false);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);

            WireTask closingTask = activeTask;
            activeTask = null;
            activePlayer = null;
            if (closingTask != null) closingTask.NotifyPanelClosed();
        }
    }
}
