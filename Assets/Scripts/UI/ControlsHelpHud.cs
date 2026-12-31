using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Non-modal onboarding card: controls quick reference shown briefly at round start, toggled with H.
    /// Never touches PlayerControlLock or Cursor; it only reads lock / vent / round state and stays hidden
    /// whenever anything else owns the player.
    /// </summary>
    public class ControlsHelpHud : MonoBehaviour
    {
        // --- Tunables (serialized so the inspector can retune without code) ---------------
        [SerializeField] private KeyCode toggleKey = KeyCode.H;
        [SerializeField] private float autoShowSeconds = 8f;

        // --- Optional scene refs (auto-resolved when empty) --------------------------------
        [SerializeField] private GameManager gameManager;
        [SerializeField] private PlayerState player;
        [SerializeField] private PlayerControlLock controlLock;
        [SerializeField] private PlayerVentController ventController;

        // --- Layout constants (reference units on the 1920x1080 HUDCanvas) ----------------
        private const string CanvasName = "HUDCanvas";
        private const string CardName = "ControlsHelpCard";
        private const float CardWidth = 448f;
        private const float CardHeight = 708f;
        private const float CardLeft = 26f;
        private const float CardCenterY = 0f;
        private const float RowStartY = -84f;
        private const float RowPitch = 28f;
        private const float MaxFrameDelta = 0.25f;

        private const int RowCount = 21;

        private static readonly string[] RowKeys =
        {
            "WASD",
            "Left Shift",
            "Space",
            "C",
            "1-4",
            "LMB",
            "Mouse",
            "F",
            "E",
            "Q",
            "G",
            "A / D",
            "E / Enter",
            "Mouse drag",
            "0\u20139",
            "Backspace",
            "Enter",
            "Esc",
            "H",
            "F3",
            "F1 / F2 / F5"
        };

        private static readonly string[] RowLabels =
        {
            "Move",
            "Sprint (hold)",
            "Jump",
            "Crouch (hold)",
            "Item: cycle funny props (wheel too)",
            "Bonk (harmless, zero damage)",
            "Look",
            "Flashlight on / off",
            "Interact / hold to finish task",
            "Contaminate station (Cursed only)",
            "Drop carried item",
            "Prev / next vent (in vent, or arrows)",
            "Exit vent (in vent)",
            "Connect wire (wiring panel)",
            "Type code (keypad)",
            "Delete last digit",
            "Submit code",
            "Close open panel",
            "Show / hide this card",
            "Debug: toggle state overlay",
            "Debug: phase / role / round reset"
        };

        // --- Runtime state ------------------------------------------------------------------
        private GameObject cardRoot;
        private bool built;
        private bool visible;
        private bool manualOpen;
        private float autoShowRemaining;
        private bool autoShowArmedOnce;
        private bool wasRoundOver;

        private void Awake()
        {
            EnsureBuilt();
        }

        private void OnEnable()
        {
            ResolveReferences();
            wasRoundOver = gameManager != null && gameManager.IsRoundOver;
            if (!autoShowArmedOnce)
            {
                autoShowArmedOnce = true;
                ArmAutoShow();
            }
        }

        private void Start()
        {
            if (!autoShowArmedOnce)
            {
                autoShowArmedOnce = true;
                ArmAutoShow();
            }
        }

        private void OnDisable()
        {
            manualOpen = false;
            autoShowRemaining = 0f;
            visible = false;
            if (cardRoot != null) cardRoot.SetActive(false);
        }

        /// <summary>
        /// Additive integration hook: call from GameManager.RestartRound() after everything is restored
        /// (or from any custom round-start path) to cancel an open card and start a fresh auto-show window.
        /// Safe to call at any time, including while a panel or vent lock is still held.
        /// </summary>
        public void NotifyRoundStarted()
        {
            ResolveReferences();
            wasRoundOver = gameManager != null && gameManager.IsRoundOver;
            ArmAutoShow();
        }

        /// <summary>True while the card is actually on screen (not merely enabled).</summary>
        public bool IsVisible => visible;

        private void ArmAutoShow()
        {
            manualOpen = false;
            autoShowRemaining = Mathf.Max(0f, autoShowSeconds);
        }

        private void EnsureBuilt()
        {
            if (built) return;

            Transform root = RuntimeUi.GetOrCreateUiRoot(this, CanvasName, 0);
            if (root == null) return;

            // Duplicate component (e.g. HUD_Root plus a stray bootstrap object): adopt the existing card.
            Transform existing = root.Find(CardName);
            if (existing != null)
            {
                cardRoot = existing.gameObject;
                built = true;
                visible = cardRoot.activeSelf;
                return;
            }

            Color badgeColor = new Color(0.13f, 0.17f, 0.23f, 1f);
            Color dividerColor = new Color(0.35f, 0.42f, 0.52f, 0.45f);
            Color mutedRow = new Color(0.62f, 0.68f, 0.76f, 0.9f);
            Color footerColor = new Color(0.62f, 0.68f, 0.76f, 0.72f);
            string keyName = toggleKey.ToString();
            int seconds = Mathf.Max(1, Mathf.RoundToInt(autoShowSeconds));

            // --- Root -------------------------------------------------------------------------
            Image card = RuntimeUi.CreateImage(root, CardName, RuntimeUi.PanelBackground, false);
            RuntimeUi.Place(card.rectTransform, new Vector2(0f, 0.5f), new Vector2(0f, 0.5f),
                new Vector2(CardLeft, CardCenterY), new Vector2(CardWidth, CardHeight));
            cardRoot = card.gameObject;
            Transform cardT = card.transform;

            // --- Accent strip (stretches vertically along the left edge) -----------------------
            Image accent = RuntimeUi.CreateImage(cardT, "AccentStrip", RuntimeUi.Accent, false);
            RectTransform accentRt = accent.rectTransform;
            accentRt.anchorMin = new Vector2(0f, 0f);
            accentRt.anchorMax = new Vector2(0f, 1f);
            accentRt.pivot = new Vector2(0f, 0.5f);
            accentRt.anchoredPosition = Vector2.zero;
            accentRt.sizeDelta = new Vector2(4f, 0f);

            // --- Header ------------------------------------------------------------------------
            RuntimeUi.CreateText(cardT, "Title", "CONTROLS", 24, RuntimeUi.TextPrimary, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f, -16f), new Vector2(280f, 30f), FontStyle.Bold);

            RuntimeUi.CreateText(cardT, "ToggleHint", keyName + "  SHOW / HIDE", 13, RuntimeUi.TextMuted, TextAnchor.MiddleRight,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-18f, -20f), new Vector2(170f, 22f));

            RuntimeUi.CreateText(cardT, "Subtitle", "Quick reference. This card closes itself after " + seconds + " seconds.",
                14, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(22f, -46f), new Vector2(404f, 20f));

            Image divider = RuntimeUi.CreateImage(cardT, "Divider", dividerColor, false);
            RuntimeUi.Place(divider.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(18f, -72f), new Vector2(412f, 2f));

            // --- Rows --------------------------------------------------------------------------
            int rows = Mathf.Min(RowCount, Mathf.Min(RowKeys.Length, RowLabels.Length));
            for (int i = 0; i < rows; i++)
            {
                float y = RowStartY - i * RowPitch;

                Image badge = RuntimeUi.CreateImage(cardT, "KeyBadge_" + i, badgeColor, false);
                RuntimeUi.Place(badge.rectTransform, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(18f, y), new Vector2(124f, 24f));

                RuntimeUi.CreateText(badge.transform, "Key", RowKeys[i], 14, RuntimeUi.Accent, TextAnchor.MiddleCenter,
                    new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(122f, 24f), FontStyle.Bold);

                bool isDebugRow = i == rows - 1;
                RuntimeUi.CreateText(cardT, "Action_" + i, RowLabels[i], 16, isDebugRow ? mutedRow : RuntimeUi.TextPrimary,
                    TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(154f, y), new Vector2(276f, 24f));
            }

            // --- Footer ------------------------------------------------------------------------
            RuntimeUi.CreateText(cardT, "Footer",
                "Shown for " + seconds + " s at round start. Press " + keyName + " to toggle.",
                13, footerColor, TextAnchor.MiddleLeft,
                new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(22f, 12f), new Vector2(404f, 20f));

            cardT.SetAsLastSibling();
            cardRoot.SetActive(false);
            visible = false;
            built = true;
        }

        private void ResolveReferences()
        {
            if (player == null)
            {
                player = PlayerState.LocalPlayer;
                if (player == null) player = FindObjectOfType<PlayerState>();
                if (player != null && !player.IsLocalPlayer) player = PlayerState.LocalPlayer;
            }

            if (player != null)
            {
                if (controlLock == null) controlLock = player.GetComponent<PlayerControlLock>();
                if (ventController == null) ventController = player.GetComponent<PlayerVentController>();
            }
            else
            {
                controlLock = null;
                ventController = null;
            }

            if (gameManager == null)
            {
                gameManager = GameManager.Instance;
                if (gameManager == null) gameManager = FindObjectOfType<GameManager>();
            }
        }

        private bool IsSuppressed()
        {
            if (gameManager == null || player == null) return true;
            if (gameManager.IsRoundOver) return true;
            if (controlLock != null && controlLock.AnyLocked) return true;       // modal task panels AND vent lock
            if (ventController != null && ventController.IsInVent) return true;  // Entering/Exiting in-flight states
            return false;
        }

        private void ApplyVisibility(bool show)
        {
            if (visible == show) return;
            visible = show;
            if (cardRoot == null) return;
            if (show)
            {
                cardRoot.transform.SetAsLastSibling();
                cardRoot.SetActive(true);
            }
            else
            {
                cardRoot.SetActive(false);
            }
        }

        private void LateUpdate()
        {
            EnsureBuilt();
            ResolveReferences();

            // Round-over -> not-over transition is the existing-API signal for RestartRound().
            bool roundOver = gameManager != null && gameManager.IsRoundOver;
            if (wasRoundOver && !roundOver)
            {
                wasRoundOver = false;
                ArmAutoShow();
            }
            else
            {
                wasRoundOver = roundOver;
            }

            bool suppressed = IsSuppressed();

            if (suppressed)
            {
                // Any modal panel, vent, round-over or missing player cancels both auto-show and a manually opened card.
                // Nothing resumes on its own when the blocker clears; only a new round or H shows it again.
                manualOpen = false;
                autoShowRemaining = 0f;
            }
            else
            {
                if (autoShowRemaining > 0f)
                {
                    // Clamp so a load hitch on the first frame cannot eat the whole window; unscaled so timeScale 0 still expires.
                    autoShowRemaining -= Mathf.Min(Time.unscaledDeltaTime, MaxFrameDelta);
                    if (autoShowRemaining <= 0f) autoShowRemaining = 0f;
                }

                if (Input.GetKeyDown(toggleKey))
                {
                    if (manualOpen || autoShowRemaining > 0f)
                    {
                        manualOpen = false;      // dismiss (auto or manual)
                        autoShowRemaining = 0f;
                    }
                    else
                    {
                        manualOpen = true;       // open and keep open until H, suppression or round end
                    }
                }
            }

            bool show = !suppressed && (manualOpen || autoShowRemaining > 0f);
            ApplyVisibility(show);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void EnsureInstance()
        {
            if (Object.FindObjectOfType<ControlsHelpHud>(true) != null) return;  // HUD_Root already has one
            if (Object.FindObjectOfType<GameManager>(true) == null) return;      // not the game scene
            GameObject go = new GameObject("ControlsHelpHud");
            go.AddComponent<ControlsHelpHud>();
        }
    }
}
