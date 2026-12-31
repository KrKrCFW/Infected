using Infected.Networking;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Modal keypad UI for <see cref="CodeTask"/>.
    /// Opened by a Survivor pressing E on a CodeTask station. Uses the player's PlayerControlLock
    /// (ModalTask flags) so movement/look/interaction and the cursor are restored on any close path.
    /// </summary>
    public class CodeTaskPanel : MonoBehaviour
    {
        private Canvas canvas;
        private Text hintText;
        private Text displayText;
        private Text statusText;

        private CodeTask activeTask;
        private PlayerState activePlayer;
        private PlayerControlLock activeLock;
        private bool isOpen;
        private bool built;

        private string currentCode = string.Empty;
        private string entered = string.Empty;
        private int codeLength = 4;

        // Success hold: keep "ACCESS GRANTED" visible briefly, ignoring keypad input until close.
        private float closeAt = -1f;

        // Navigation events are disabled on the shared EventSystem while this modal is open so
        // Return/KeypadEnter can never Submit a previously clicked button (single-submit path).
        private EventSystem navEventsEventSystem;
        private bool previousSendNavigationEvents;
        private bool navEventsCaptured;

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

            canvas = RuntimeUi.CreateOverlayCanvas("CodeTaskCanvas", 30);
            canvas.gameObject.SetActive(false);

            // Dimmed full-screen blocker so clicks never fall through to the world / other panels.
            Image dim = RuntimeUi.CreateImage(canvas.transform, "Dim", new Color(0f, 0f, 0f, 0.72f), true);
            RuntimeUi.Stretch(dim.rectTransform);

            Image panel = RuntimeUi.CreateImage(canvas.transform, "KeypadPanel", RuntimeUi.PanelBackground, true);
            RuntimeUi.Place(panel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(460f, 560f));
            Transform p = panel.transform;

            Image header = RuntimeUi.CreateImage(p, "HeaderStrip", new Color(0.12f, 0.16f, 0.22f, 1f), false);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.pivot = new Vector2(0.5f, 1f);
            header.rectTransform.offsetMin = new Vector2(0f, -64f);
            header.rectTransform.offsetMax = new Vector2(0f, 0f);

            RuntimeUi.CreateText(p, "Title", "SECURITY KEYPAD", 26, RuntimeUi.TextPrimary, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(380f, 36f), FontStyle.Bold);

            Button closeButton = RuntimeUi.CreateButton(p, "CloseButton", "X", new Color(0.45f, 0.16f, 0.18f, 1f), RuntimeUi.TextPrimary, 20,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -12f), new Vector2(40f, 40f), null, out _);
            WireButton(closeButton, Close);

            hintText = RuntimeUi.CreateText(p, "CodeHint", "Note taped to panel: ----", 20,
                new Color(1f, 0.85f, 0.5f, 1f), TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -74f), new Vector2(420f, 30f));

            Image displayBg = RuntimeUi.CreateImage(p, "DisplayBackground", new Color(0.02f, 0.03f, 0.045f, 1f), false);
            RuntimeUi.Place(displayBg.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -112f), new Vector2(310f, 66f));

            displayText = RuntimeUi.CreateText(displayBg.transform, "DisplayText", "____", 40, RuntimeUi.Accent,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(300f, 60f), FontStyle.Bold);

            statusText = RuntimeUi.CreateText(p, "StatusText", "Enter the code", 18, RuntimeUi.TextMuted,
                TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -186f), new Vector2(420f, 28f));

            // 3 x 4 keypad grid, centered horizontally.
            string[] keys = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "CLR", "0", "OK" };
            float[] columnX = { -108f, 0f, 108f };
            float[] rowY = { 50f, -22f, -94f, -166f };

            for (int i = 0; i < keys.Length; i++)
            {
                string key = keys[i];
                int column = i % 3;
                int row = i / 3;

                Color bg;
                Color labelColor = RuntimeUi.TextPrimary;
                if (key == "OK")
                {
                    bg = new Color(0.16f, 0.45f, 0.34f, 1f);
                }
                else if (key == "CLR")
                {
                    bg = new Color(0.48f, 0.32f, 0.12f, 1f);
                }
                else
                {
                    bg = new Color(0.15f, 0.18f, 0.24f, 1f);
                }

                Text label;
                Button button = RuntimeUi.CreateButton(
                    p, "Key_" + key, key, bg, labelColor, key.Length > 1 ? 20 : 28,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    new Vector2(columnX[column], rowY[row]), new Vector2(94f, 62f), null, out label);

                if (key == "CLR")
                {
                    WireButton(button, Clear);
                }
                else if (key == "OK")
                {
                    WireButton(button, Submit);
                }
                else
                {
                    string digit = key;
                    WireButton(button, () => PressDigit(digit));
                }
            }
        }

        /// <summary>
        /// Routes every keypad/close click through one listener that clears EventSystem selection
        /// afterwards, so a click never leaves a selectable focused for a later Return press.
        /// </summary>
        private static void WireButton(Button button, UnityAction action)
        {
            if (button == null) return;
            button.onClick.AddListener(() =>
            {
                action?.Invoke();
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            });
        }

        /// <summary>
        /// Resolves the shared EventSystem, reactivating an existing inactive one instead of spawning a duplicate.
        /// </summary>
        private static EventSystem EnsureEventSystemSafe()
        {
            EventSystem current = EventSystem.current;
            if (current != null) return current;

            EventSystem existing = FindObjectOfType<EventSystem>(true);
            if (existing != null)
            {
                if (!existing.gameObject.activeInHierarchy) existing.gameObject.SetActive(true);
                return existing;
            }

            RuntimeUi.EnsureEventSystem();
            return EventSystem.current;
        }

        /// <summary>Opens the keypad for a station and locks the player's controls + cursor.</summary>
        public void Open(CodeTask task, PlayerInteractor interactor)
        {
            EnsureBuilt();

            if (task == null || interactor == null || interactor.PlayerState == null || interactor.ControlLock == null)
            {
                if (interactor != null && interactor.ControlLock == null)
                {
                    Debug.LogError("CodeTaskPanel.Open: interactor has no ControlLock; refusing to open.", this);
                }
                Close();
                return;
            }

            if (isOpen) Close();

            activeTask = task;
            activePlayer = interactor.PlayerState;
            activeLock = interactor.ControlLock;
            codeLength = Mathf.Max(1, task.CodeLength);

            EventSystem eventSystem = EnsureEventSystemSafe();
            if (eventSystem != null)
            {
                navEventsEventSystem = eventSystem;
                previousSendNavigationEvents = eventSystem.sendNavigationEvents;
                navEventsCaptured = true;
                eventSystem.sendNavigationEvents = false;
                eventSystem.SetSelectedGameObject(null);
            }
            activeLock.Acquire(this, ControlLockFlags.ModalTask);

            activePlayer.RoleChanged -= HandleActivePlayerRoleChanged;
            activePlayer.RoleChanged += HandleActivePlayerRoleChanged;

            currentCode = task.GenerateCode();
            entered = string.Empty;
            closeAt = -1f;
            hintText.text = $"Note taped to panel:  {currentCode}";
            SetStatus("Enter the code", RuntimeUi.TextMuted);
            RefreshDisplay();

            isOpen = true;
            canvas.gameObject.SetActive(true);
            Sfx.Play(SfxId.UiOpen);
        }

        /// <summary>True while the keypad owns input (used by PauseMenu modal arbitration).</summary>
        public bool IsOpen => isOpen;

        /// <summary>Station currently shown by the open keypad (null when closed).</summary>
        public CodeTask ActiveTask => isOpen ? activeTask : null;

        private void Update()
        {
            if (!isOpen) return;
            if (PauseMenu.IsPaused) return;
            // A meeting card covers this panel (sorting order 32 over 30): ignore every key until it ends (V03 F1).
            if (VotingManager.Instance != null && VotingManager.Instance.IsMeetingActive) return;

            // Re-assert the modal lease: PlayerControlLock.OnDisable clears every entry without
            // notifying owners, and a re-enabled player must not interact behind an open keypad.
            if (activeLock == null)
            {
                ForceClose();
                return;
            }
            if (!activeLock.HasLock(this))
            {
                activeLock.Acquire(this, ControlLockFlags.ModalTask);
            }

            if (closeAt >= 0f)
            {
                if (Time.unscaledTime >= closeAt) Close();
                return;
            }

            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver)
            {
                ForceClose();
                return;
            }

            if (activeTask == null || activePlayer == null || !activePlayer.CanCompleteTasks)
            {
                ForceClose();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                PauseMenu.NotifyModalClosedByEscape();
                Close();
                return;
            }

            string typed = Input.inputString;
            bool autoSubmitted = false;
            for (int i = 0; i < typed.Length; i++)
            {
                char c = typed[i];
                if (c >= '0' && c <= '9' && PressDigit(c.ToString()))
                {
                    // Stop consuming characters once a full entry auto-submitted; leftover digits
                    // in this frame's inputString must not type against a freshly rerolled code.
                    autoSubmitted = true;
                    break;
                }
            }
            if (autoSubmitted || !isOpen || closeAt >= 0f) return;

            if (Input.GetKeyDown(KeyCode.Return) || Input.GetKeyDown(KeyCode.KeypadEnter))
            {
                Submit();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Backspace))
            {
                Backspace();
            }
        }

        /// <summary>Appends one digit. Returns true when the entry reached full length and submitted.</summary>
        private bool PressDigit(string digit)
        {
            if (!isOpen || closeAt >= 0f || entered.Length >= codeLength) return false;
            entered += digit;
            RefreshDisplay();

            if (entered.Length >= codeLength)
            {
                Submit();
                return true;
            }
            return false;
        }

        private void Backspace()
        {
            if (!isOpen || closeAt >= 0f || entered.Length == 0) return;
            entered = entered.Substring(0, entered.Length - 1);
            RefreshDisplay();
        }

        private void Clear()
        {
            if (!isOpen || closeAt >= 0f || entered.Length == 0) return;
            entered = string.Empty;
            RefreshDisplay();
        }

        private void Submit()
        {
            if (!isOpen || closeAt >= 0f) return;

            // Empty or partial entries are not guesses: give feedback without clearing or rerolling.
            if (entered.Length < codeLength)
            {
                SetStatus($"Enter {codeLength} digits", RuntimeUi.TextMuted);
                Sfx.Play(SfxId.ErrorBuzz, 0.7f);
                return;
            }

            if (entered == currentCode)
            {
                CodeTask task = activeTask;
                PlayerState player = activePlayer;
                string code = entered;
                if (task == null || player == null)
                {
                    Close();
                    return;
                }

                // Route the completion through the authority so the same credit/risk path a server
                // will run is exercised. The panel already matched the local code; the authority
                // re-validates against the server-held code and credits the task + contamination risk.
                AuthorityResult result = GameAuthority.Current.SubmitCode(player.PlayerId, task.StationId, code);
                if (!result.IsOk)
                {
                    SetStatus("Cannot complete now", RuntimeUi.Danger);
                    ForceClose();
                    return;
                }

                SetStatus("ACCESS GRANTED", RuntimeUi.Accent);
                closeAt = Time.unscaledTime + 0.45f;
                return;
            }

            SetStatus("ACCESS DENIED — code changed", RuntimeUi.Danger);
            Sfx.Play(SfxId.ErrorBuzz);
            entered = string.Empty;
            RefreshDisplay();

            if (activeTask != null)
            {
                currentCode = activeTask.GenerateCode();
                hintText.text = $"Note taped to panel:  {currentCode}";
            }
        }

        private void HandleActivePlayerRoleChanged(PlayerState player, PlayerRole previous, PlayerRole next)
        {
            if (!isOpen || !ReferenceEquals(player, activePlayer)) return;
            if (!player.CanCompleteTasks) ForceClose();
        }

        private void RefreshDisplay()
        {
            if (displayText == null) return;

            int pad = Mathf.Max(0, codeLength - entered.Length);
            string shown = entered + new string('_', pad);
            if (shown.Length > codeLength) shown = shown.Substring(0, codeLength);
            displayText.text = shown;
        }

        private void SetStatus(string text, Color color)
        {
            if (statusText == null) return;
            statusText.text = text;
            statusText.color = color;
        }

        /// <summary>Closes the keypad (solve, cancel or disable) and always releases the player's lock.</summary>
        public void Close()
        {
            if (isOpen) Sfx.Play(SfxId.UiClose);
            ForceClose();
        }

        /// <summary>Unconditional teardown for round-over / forced shutdown. Safe even if isOpen drifted out of sync.</summary>
        public void ForceClose()
        {
            isOpen = false;
            entered = string.Empty;
            closeAt = -1f;

            if (activePlayer != null)
            {
                activePlayer.RoleChanged -= HandleActivePlayerRoleChanged;
            }

            if (activeLock != null)
            {
                activeLock.Release(this);
                activeLock = null;
            }

            if (navEventsCaptured)
            {
                if (navEventsEventSystem != null)
                {
                    navEventsEventSystem.SetSelectedGameObject(null);
                    navEventsEventSystem.sendNavigationEvents = previousSendNavigationEvents;
                }
                navEventsEventSystem = null;
                navEventsCaptured = false;
            }

            if (canvas != null) canvas.gameObject.SetActive(false);
            activeTask = null;
            activePlayer = null;
        }
    }
}
