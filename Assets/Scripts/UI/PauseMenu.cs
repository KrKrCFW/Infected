using System;
using Infected.Networking;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Runtime-built pause / settings overlay. Lives on HUD_Root, builds its own overlay canvas (sorting order 40)
    /// and controls pause through the existing arbiters only: PlayerControlLock (ModalTask), Time.timeScale = 0,
    /// AudioListener.pause = true. Refuses to open while round-over, a modal task panel is open, the player is in a
    /// vent, another lock holder exists, or timeScale is already non-positive.
    ///
    /// Esc precedence: pause open -> resume; modal panel open -> panel owns Esc (frame stamp);
    /// inside a vent -> request orderly vent exit (when PlayerVentController.RequestExit exists);
    /// otherwise -> open pause. P opens pause only in free roam / closes it when open.
    /// </summary>
    public class PauseMenu : MonoBehaviour
    {
        public enum PauseResumeReason
        {
            ToggleKey,
            ResumeButton,
            CloseButton,
            RoundReset,
            PlayerLost,
            Disable,
            Destroy,
            Quit,
            Forced
        }

        private const float PanelWidth = 720f;
        private const float PanelHeight = 640f;

        private static readonly Color HeaderColor = new Color(0.12f, 0.16f, 0.22f, 1f);
        private static readonly Color CloseColor = new Color(0.45f, 0.16f, 0.18f, 1f);
        private static readonly Color ButtonIdleColor = new Color(0.15f, 0.18f, 0.24f, 1f);
        private static readonly Color ButtonOnColor = new Color(0.16f, 0.45f, 0.34f, 1f);
        private static readonly Color ResumeColor = new Color(0.16f, 0.45f, 0.34f, 1f);
        private static readonly Color ResetColor = new Color(0.48f, 0.32f, 0.12f, 1f);

        // Modal arbitration is done against the panels' public IsOpen properties and the vent controller's
        // public RequestExit method; no reflection is needed against the current tree.
        private static PauseMenu Instance;

        /// <summary>True while any PauseMenu instance owns the pause state.</summary>
        public static bool IsPaused { get; private set; }

        /// <summary>Frame on which a modal panel consumed Esc; PauseMenu ignores Esc on that frame.</summary>
        public static int LastModalEscapeFrame { get; private set; } = -1;

        /// <summary>Called by modal panels (CodeTaskPanel/WirePanel) when they close on Esc.</summary>
        public static void NotifyModalClosedByEscape()
        {
            LastModalEscapeFrame = Time.frameCount;
        }

        /// <summary>Hard resume used before round resets and by any external force-close path.</summary>
        public static void ForceResumeIfOpen()
        {
            if (Instance != null && IsPaused) Instance.Resume(PauseResumeReason.Forced);
        }

        public bool IsOpen => IsPaused && ReferenceEquals(Instance, this);

        [Header("Scene references (auto-resolved from PlayerState.LocalPlayer if empty)")]
        [SerializeField] private PlayerInteractor interactor;
        [SerializeField] private PlayerVentController ventController;
        [SerializeField] private KeyCode toggleKey = KeyCode.P;
        [SerializeField] private KeyCode altToggleKey = KeyCode.Escape;

        private Canvas canvas;
        private bool built;
        private bool isPausedLocally;
        private PlayerControlLock controlLock;
        private GameManager subscribedGameManager;
        private float timeScaleBeforePause = 1f;

        private CodeTaskPanel[] codePanels;
        private WirePanel[] wirePanels;
        private MeetingPanel[] meetingPanels;

        private Slider sensSlider;
        private Slider fovSlider;
        private Slider sfxSlider;
        private Text sensValue;
        private Text fovValue;
        private Text sfxValue;
        private Button invertButton;
        private Text invertLabel;
        private Image invertImage;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsPaused = false;
            LastModalEscapeFrame = -1;
            Instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ResetGlobalsBeforeSceneLoad()
        {
            // Domain-reload-disabled safety: a previous Play session must never leak pause state into the next.
            if (Time.timeScale <= 0f) Time.timeScale = 1f;
            AudioListener.pause = false;
        }

        private void Awake()
        {
            Instance = this;
            EnsureBuilt();
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        private void OnEnable()
        {
            GameSettings.Changed -= HandleSettingsChanged;
            GameSettings.Changed += HandleSettingsChanged;
        }

        private void Start()
        {
            ResolvePlayer();
            HandleSettingsChanged();

            subscribedGameManager = GameManager.Instance;
            if (subscribedGameManager != null)
            {
                subscribedGameManager.OutcomeChanged -= HandleOutcomeChanged;
                subscribedGameManager.OutcomeChanged += HandleOutcomeChanged;
                subscribedGameManager.RoundRestarted -= HandleRoundRestarted;
                subscribedGameManager.RoundRestarted += HandleRoundRestarted;
            }
        }

        private void OnDisable()
        {
            if (isPausedLocally)
            {
                Resume(PauseResumeReason.Disable);
            }
        }

        private void OnDestroy()
        {
            if (isPausedLocally)
            {
                Resume(PauseResumeReason.Destroy);
            }

            GameSettings.Changed -= HandleSettingsChanged;

            if (subscribedGameManager != null)
            {
                subscribedGameManager.OutcomeChanged -= HandleOutcomeChanged;
                subscribedGameManager.RoundRestarted -= HandleRoundRestarted;
                subscribedGameManager = null;
            }

            if (ReferenceEquals(Instance, this)) Instance = null;
        }

        private void OnApplicationQuit()
        {
            GameSettings.Save();
            if (isPausedLocally)
            {
                Resume(PauseResumeReason.Quit);
            }
        }

        private void HandleOutcomeChanged(GameOutcome outcome)
        {
            if (outcome != GameOutcome.None && IsPaused && ReferenceEquals(Instance, this))
            {
                Resume(PauseResumeReason.PlayerLost);
            }
        }

        private void HandleRoundRestarted()
        {
            // F5 can fire while paused (GameManager.Update is not pause-gated); never strand timeScale = 0.
            if (isPausedLocally && ReferenceEquals(Instance, this))
            {
                Resume(PauseResumeReason.RoundReset);
            }
        }

        // ------------------------------------------------------------------ public API

        /// <summary>Attempts to open the pause menu. Returns true only if this call paused the game.</summary>
        public bool TryOpen()
        {
            if (IsPaused) return false;
            if (Time.timeScale <= 0f) return false;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return false;
            if (AnyModalOpen()) return false;

            ResolvePlayer();
            if (controlLock == null) return false;
            if (ventController != null && ventController.IsInVent) return false;
            if (controlLock.AnyLocked) return false;
            if (canvas == null) return false;

            controlLock.Acquire(this, ControlLockFlags.ModalTask);

            timeScaleBeforePause = Time.timeScale > 0f ? Time.timeScale : 1f;
            Time.timeScale = 0f;
            AudioListener.pause = true;

            RuntimeUi.EnsureEventSystem();
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);

            SyncControlsFromSettings();
            ApplyFieldOfViewToCamera();
            canvas.gameObject.SetActive(true);
            isPausedLocally = true;
            IsPaused = true;
            Debug.Log("[PauseMenu] Paused.");
            return true;
        }

        /// <summary>Releases the lock, restores timescale/audio and hides the canvas. Safe to call when not paused.</summary>
        public void Resume(PauseResumeReason reason)
        {
            if (!isPausedLocally)
            {
                if (IsPaused && ReferenceEquals(Instance, this)) IsPaused = false;
                if (canvas != null && canvas.gameObject.activeSelf) canvas.gameObject.SetActive(false);
                return;
            }

            isPausedLocally = false;
            if (ReferenceEquals(Instance, this)) IsPaused = false;

            if (controlLock != null) controlLock.Release(this);

            Time.timeScale = timeScaleBeforePause > 0f ? timeScaleBeforePause : 1f;
            timeScaleBeforePause = 1f;
            AudioListener.pause = false;
            Debug.Log($"[PauseMenu] Resumed ({reason}).");

            if (canvas != null && canvas.gameObject.activeSelf) canvas.gameObject.SetActive(false);
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);

            if (reason == PauseResumeReason.ToggleKey ||
                reason == PauseResumeReason.ResumeButton ||
                reason == PauseResumeReason.CloseButton ||
                reason == PauseResumeReason.RoundReset)
            {
                GameSettings.Save();
            }
        }

        // ------------------------------------------------------------------ input arbitration

        private void Update()
        {
            if (IsPaused && !ReferenceEquals(Instance, this)) return;

            bool esc = Input.GetKeyDown(altToggleKey);
            bool p = Input.GetKeyDown(toggleKey);

            if (isPausedLocally)
            {
                // Self-heal: player rig destroyed/disabled or lock stolen means the pause must let go.
                if (controlLock == null || !controlLock.HasLock(this))
                {
                    Resume(PauseResumeReason.PlayerLost);
                    return;
                }

                if (esc || p) Resume(PauseResumeReason.ToggleKey);
                return;
            }

            if (IsPaused) return;
            if (!esc && !p) return;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return;

            // A modal panel closed on this very Esc press (order between Update calls is undefined).
            if (esc && Time.frameCount == LastModalEscapeFrame) return;

            // Modal panels own their keys. P is ignored; Esc is handled by the panel itself.
            if (AnyModalOpen()) return;

            ResolvePlayer();
            if (ventController != null && ventController.IsInVent)
            {
                if (esc) RequestVentExit();
                return;
            }

            TryOpen();
        }

        private void RequestVentExit()
        {
            if (ventController == null) return;
            PlayerState local = PlayerState.LocalPlayer;
            if (local != null)
            {
                // Route through the authority so the Esc-exit clears the vent session just like the E-exit;
                // a direct RequestExit leaves a stale session that blocks re-entry.
                Infected.Networking.GameAuthority.Current.VentExit(local.PlayerId);
                return;
            }
            ventController.RequestExit();
        }

        private void ResolvePlayer()
        {
            if (interactor == null)
            {
                PlayerState local = PlayerState.LocalPlayer;
                if (local != null)
                {
                    interactor = local.GetComponent<PlayerInteractor>();
                    if (ventController == null) ventController = local.GetComponent<PlayerVentController>();
                }
            }

            if (interactor != null)
            {
                if (controlLock == null) controlLock = interactor.ControlLock;
                if (controlLock == null) controlLock = interactor.GetComponent<PlayerControlLock>();
                if (ventController == null) ventController = interactor.GetComponent<PlayerVentController>();
            }
        }

        private bool AnyModalOpen()
        {
            if (codePanels == null || codePanels.Length == 0) codePanels = FindObjectsOfType<CodeTaskPanel>(true);
            if (wirePanels == null || wirePanels.Length == 0) wirePanels = FindObjectsOfType<WirePanel>(true);
            if (meetingPanels == null || meetingPanels.Length == 0) meetingPanels = FindObjectsOfType<MeetingPanel>(true);

            if (codePanels != null)
            {
                for (int i = 0; i < codePanels.Length; i++)
                {
                    CodeTaskPanel panel = codePanels[i];
                    if (panel != null && panel.IsOpen) return true;
                }
            }

            if (wirePanels != null)
            {
                for (int i = 0; i < wirePanels.Length; i++)
                {
                    WirePanel panel = wirePanels[i];
                    if (panel != null && panel.IsOpen) return true;
                }
            }

            if (meetingPanels != null)
            {
                for (int i = 0; i < meetingPanels.Length; i++)
                {
                    MeetingPanel panel = meetingPanels[i];
                    if (panel != null && panel.IsOpen) return true;
                }
            }

            return false;
        }

        // ------------------------------------------------------------------ settings wiring

        private void HandleSettingsChanged()
        {
            SyncControlsFromSettings();
            ApplyFieldOfViewToCamera();
        }

        private void SyncControlsFromSettings()
        {
            if (!built) return;

            if (sensSlider != null) sensSlider.SetValueWithoutNotify(GameSettings.MouseSensitivity);
            if (fovSlider != null) fovSlider.SetValueWithoutNotify(GameSettings.FieldOfView);
            if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(GameSettings.SfxVolume);

            RefreshSensLabel();
            RefreshFovLabel();
            RefreshSfxLabel();
            RefreshInvertButton();
        }

        private void ApplyFieldOfViewToCamera()
        {
            PlayerState local = PlayerState.LocalPlayer;
            if (local == null) return;

            FirstPersonController fps = local.GetComponent<FirstPersonController>();
            if (fps == null || fps.PlayerCamera == null) return;

            fps.PlayerCamera.fieldOfView = GameSettings.FieldOfView;
        }

        private void OnSensitivitySlider(float raw)
        {
            float v = Mathf.Round(raw / GameSettings.MouseSensitivityStep) * GameSettings.MouseSensitivityStep;
            GameSettings.SetMouseSensitivity(v);
            if (sensSlider != null) sensSlider.SetValueWithoutNotify(GameSettings.MouseSensitivity);
            RefreshSensLabel();
        }

        private void OnFieldOfViewSlider(float raw)
        {
            float v = Mathf.Round(raw / GameSettings.FieldOfViewStep) * GameSettings.FieldOfViewStep;
            GameSettings.SetFieldOfView(v);
            if (fovSlider != null) fovSlider.SetValueWithoutNotify(GameSettings.FieldOfView);
            RefreshFovLabel();
        }

        private void OnSfxSlider(float raw)
        {
            float v = Mathf.Round(raw / GameSettings.SfxVolumeStep) * GameSettings.SfxVolumeStep;
            GameSettings.SetSfxVolume(v);
            if (sfxSlider != null) sfxSlider.SetValueWithoutNotify(GameSettings.SfxVolume);
            RefreshSfxLabel();
        }

        private void OnInvertClicked()
        {
            GameSettings.SetInvertY(!GameSettings.InvertY);
            RefreshInvertButton();
        }

        private void OnResetClicked()
        {
            GameSettings.ResetToDefaults();
            GameSettings.Save();
            SyncControlsFromSettings();
        }

        private void OnLobbyClicked()
        {
            GameSettings.Save();
            // Networked session: the host owns the return-to-lobby decision and broadcasts a resync handshake.
            // A client asks the host instead of loading its own lobby; the host returns everyone together.
            if (NetcodeStateSync.IsHostAuthority)
            {
                NetcodeStateSync.Instance.RequestSessionReset("pause_menu");
                return;
            }
            if (NetcodeStateSync.IsClientReplica)
            {
                NetcodeStateSync.Instance.SendLobbyAction("return_to_lobby");
                return;
            }
            // ReturnToLobby force-resumes (releasing the lock and restoring timeScale/audio) before loading.
            LobbySession.ReturnToLobby();
        }

        private void RefreshSensLabel()
        {
            if (sensValue != null) sensValue.text = GameSettings.MouseSensitivity.ToString("0.00");
        }

        private void RefreshFovLabel()
        {
            if (fovValue != null) fovValue.text = Mathf.RoundToInt(GameSettings.FieldOfView) + "\u00B0";
        }

        private void RefreshSfxLabel()
        {
            if (sfxValue != null) sfxValue.text = Mathf.RoundToInt(GameSettings.SfxVolume * 100f) + "%";
        }

        private void RefreshInvertButton()
        {
            bool on = GameSettings.InvertY;
            if (invertLabel != null) invertLabel.text = on ? "ON" : "OFF";
            if (invertImage != null) invertImage.color = on ? ButtonOnColor : ButtonIdleColor;
        }

        // ------------------------------------------------------------------ runtime UI construction

        private void EnsureBuilt()
        {
            if (built) return;
            built = true;

            canvas = RuntimeUi.CreateOverlayCanvas("PauseCanvas", 40);
            canvas.gameObject.SetActive(false);

            Image dim = RuntimeUi.CreateImage(canvas.transform, "Dim", new Color(0f, 0f, 0f, 0.78f), true);
            RuntimeUi.Stretch(dim.rectTransform);

            Image panel = RuntimeUi.CreateImage(canvas.transform, "PausePanel", RuntimeUi.PanelBackground, true);
            RuntimeUi.Place(panel.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(PanelWidth, PanelHeight));
            Transform p = panel.transform;

            Image header = RuntimeUi.CreateImage(p, "HeaderStrip", HeaderColor, false);
            header.rectTransform.anchorMin = new Vector2(0f, 1f);
            header.rectTransform.anchorMax = new Vector2(1f, 1f);
            header.rectTransform.pivot = new Vector2(0.5f, 1f);
            header.rectTransform.offsetMin = new Vector2(0f, -64f);
            header.rectTransform.offsetMax = new Vector2(0f, 0f);

            RuntimeUi.CreateText(p, "Title", "PAUSED", 26, RuntimeUi.TextPrimary, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(380f, 36f), FontStyle.Bold);

            RuntimeUi.CreateButton(p, "CloseButton", "X", CloseColor, RuntimeUi.TextPrimary, 20,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-12f, -12f), new Vector2(40f, 40f),
                () => Resume(PauseResumeReason.CloseButton), out _);

            // Row 1 — Mouse Sensitivity
            const float row1 = -92f;
            CreateRowLabel(p, "MOUSE SENSITIVITY", row1);
            sensSlider = CreateSlider(p, "SensitivitySlider", GameSettings.MinMouseSensitivity, GameSettings.MaxMouseSensitivity,
                GameSettings.MouseSensitivity, new Vector2(320f, row1 - 8f), new Vector2(260f, 28f), OnSensitivitySlider);
            sensValue = CreateValueText(p, "SensitivityValue", row1, "2.10");

            // Row 2 — Invert Y
            const float row2 = -158f;
            CreateRowLabel(p, "INVERT Y AXIS", row2);
            invertButton = RuntimeUi.CreateButton(p, "InvertButton", "OFF", ButtonIdleColor, RuntimeUi.TextPrimary, 20,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-44f, row2 - 2f), new Vector2(130f, 40f),
                OnInvertClicked, out invertLabel);
            invertImage = invertButton.GetComponent<Image>();

            // Row 3 — Field of View
            const float row3 = -224f;
            CreateRowLabel(p, "FIELD OF VIEW", row3);
            fovSlider = CreateSlider(p, "FovSlider", GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView,
                GameSettings.FieldOfView, new Vector2(320f, row3 - 8f), new Vector2(260f, 28f), OnFieldOfViewSlider);
            fovValue = CreateValueText(p, "FovValue", row3, "70\u00B0");

            // Row 4 — SFX Volume
            const float row4 = -290f;
            CreateRowLabel(p, "SFX VOLUME", row4);
            sfxSlider = CreateSlider(p, "SfxSlider", GameSettings.MinSfxVolume, GameSettings.MaxSfxVolume,
                GameSettings.SfxVolume, new Vector2(320f, row4 - 8f), new Vector2(260f, 28f), OnSfxSlider);
            sfxValue = CreateValueText(p, "SfxValue", row4, "70%");

            // Divider
            Image divider = RuntimeUi.CreateImage(p, "Divider", new Color(1f, 1f, 1f, 0.10f), false);
            RuntimeUi.Place(divider.rectTransform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -364f), new Vector2(632f, 1f));

            // Action row
            RuntimeUi.CreateButton(p, "ResumeButton", "RESUME", ResumeColor, RuntimeUi.TextPrimary, 22,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(-162f, -400f), new Vector2(300f, 54f),
                () => Resume(PauseResumeReason.ResumeButton), out _);

            RuntimeUi.CreateButton(p, "ResetButton", "RESET TO DEFAULTS", ResetColor, RuntimeUi.TextPrimary, 22,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(162f, -400f), new Vector2(300f, 54f),
                OnResetClicked, out _);

            RuntimeUi.CreateButton(p, "LobbyButton", "LEAVE TO WAITING LOBBY", new Color(0.18f, 0.26f, 0.42f, 1f), RuntimeUi.TextPrimary, 20,
                new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -466f), new Vector2(624f, 46f),
                OnLobbyClicked, out _);

            // Footer
            RuntimeUi.CreateText(p, "FooterText", "ESC / P  resume     \u00B7     changes apply immediately and save on close", 15,
                RuntimeUi.TextMuted, TextAnchor.MiddleCenter, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                new Vector2(0f, 22f), new Vector2(680f, 24f));

            RefreshSensLabel();
            RefreshFovLabel();
            RefreshSfxLabel();
            RefreshInvertButton();
        }

        private static void CreateRowLabel(Transform parent, string text, float rowTopY)
        {
            RuntimeUi.CreateText(parent, "Label_" + text.Replace(' ', '_'), text, 18, RuntimeUi.TextMuted, TextAnchor.MiddleLeft,
                new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(44f, rowTopY), new Vector2(260f, 44f), FontStyle.Bold);
        }

        private static Text CreateValueText(Transform parent, string name, float rowTopY, string initial)
        {
            return RuntimeUi.CreateText(parent, name, initial, 18, RuntimeUi.TextPrimary, TextAnchor.MiddleRight,
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-44f, rowTopY), new Vector2(90f, 44f), FontStyle.Bold);
        }

        /// <summary>Minimal UGUI slider built in the house RuntimeUi style (track, fill, circular handle).</summary>
        private static Slider CreateSlider(
            Transform parent, string name,
            float min, float max, float value,
            Vector2 anchoredPosition, Vector2 sizeDelta,
            UnityAction<float> onChanged)
        {
            RectTransform root = RuntimeUi.CreateUiObject(name, parent);
            RuntimeUi.Place(root, new Vector2(0f, 1f), new Vector2(0f, 1f), anchoredPosition, sizeDelta);

            float trackPad = sizeDelta.y * 0.5f - 3f;

            Image track = RuntimeUi.CreateImage(root, "Track", new Color(1f, 1f, 1f, 0.14f), true);
            RuntimeUi.Stretch(track.rectTransform, 0f, 0f, trackPad, trackPad);

            RectTransform fillArea = RuntimeUi.CreateUiObject("FillArea", root);
            RuntimeUi.Stretch(fillArea, 0f, 0f, trackPad, trackPad);

            Image fill = RuntimeUi.CreateImage(fillArea, "Fill", RuntimeUi.Accent, false);
            RectTransform fillRt = fill.rectTransform;
            fillRt.anchorMin = new Vector2(0f, 0f);
            fillRt.anchorMax = new Vector2(1f, 1f);
            fillRt.pivot = new Vector2(0f, 0.5f);
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;

            RectTransform handleArea = RuntimeUi.CreateUiObject("HandleSlideArea", root);
            RuntimeUi.Stretch(handleArea, 12f, 12f, 0f, 0f);

            Image handle = RuntimeUi.CreateCircleImage(handleArea, "Handle", RuntimeUi.TextPrimary, 24f, true);
            RectTransform handleRt = handle.rectTransform;
            handleRt.anchorMin = new Vector2(0f, 0f);
            handleRt.anchorMax = new Vector2(0f, 1f);
            handleRt.pivot = new Vector2(0.5f, 0.5f);
            handleRt.sizeDelta = new Vector2(24f, 0f);
            handleRt.anchoredPosition = Vector2.zero;

            Slider slider = root.gameObject.AddComponent<Slider>();
            slider.fillRect = fillRt;
            slider.handleRect = handleRt;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.wholeNumbers = false;
            slider.navigation = new Navigation { mode = Navigation.Mode.None };

            ColorBlock colors = slider.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
            colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.05f;
            slider.colors = colors;

            slider.SetValueWithoutNotify(Mathf.Clamp(value, min, max));
            if (onChanged != null) slider.onValueChanged.AddListener(onChanged);
            return slider;
        }
    }
}
