using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Clean one-screen HUD: DAY X / 7, phase + timer, per-player task counter (X/5),
    /// role / infection bar / carried item, debug key hints and the round outcome banner.
    /// Auto-builds its UGUI hierarchy at runtime when references are empty.
    /// </summary>
    public class DayCycleHud : MonoBehaviour
    {
        [Header("Scene references (auto-resolved if empty)")]
        [SerializeField] private DayCycleManager dayCycle;
        [SerializeField] private GameManager gameManager;
        [SerializeField] private PlayerState player;

        [Header("Optional UI references (auto-built if empty)")]
        [SerializeField] private Text dayText;
        [SerializeField] private Text phaseText;
        [SerializeField] private Text timerText;
        [SerializeField] private Text taskText;
        [SerializeField] private RectTransform taskBarFill;
        [SerializeField] private Text roleText;
        [SerializeField] private Text statusText;
        [SerializeField] private RectTransform infectionBarFill;
        [SerializeField] private Text inventoryText;
        [SerializeField] private GameObject outcomePanel;
        [SerializeField] private Text outcomeText;

        // --- Polish constants (runtime-only; no serialized fields added) ---
        private const float TaskPulseDuration = 0.5f;
        private const float TaskPulseScale = 0.16f;
        private const float PhaseBannerFadeIn = 0.2f;
        private const float PhaseBannerHold = 1.6f;
        private const float PhaseBannerFadeOut = 0.5f;
        // Banner sits below the D03 toast band (top-centre, 28..228) so the two never overlap.
        private const float PhaseBannerStartY = -226f;
        private const float PhaseBannerSettledY = -236f;
        private const float HintVisibleSeconds = 15f;
        private const float HintFadeSeconds = 1.25f;
        private const float HintReshowSeconds = 3.5f;
        private const float ResolveRetrySeconds = 0.5f;
        // Polish pass: Day/Task corner panels recede so more of the 3D world shows through.
        private const float DayPanelAlphaScale = 0.72f;
        private const float DayPanelScale = 0.90f;
        private const float TaskPanelAlphaScale = 0.72f;
        private const float TaskPanelScale = 0.88f;

        private const string PlaceholderDayText = "DAY \u2014 / 7";
        private const string PlaceholderPhaseText = "\u2014";
        private const string PlaceholderTimerText = "--:--";
        private const string NoPlayerTaskText = "TASKS \u2014";
        private const string OutcomeCrewText =
            "CREW WINS\n<size=20><color=#9FB3C8>A survivor completed their task list.</color></size>";
        private const string OutcomeCursedText =
            "CURSED WINS\n<size=20><color=#C8A8E8>The Cursed Imposter converted the crew.</color></size>";

        private const string HintDefaultLine =
            "[WASD] Move  [E] Interact  [F] Light  [H] Help  [Esc] Pause  |  [F1] Phase  [F2] Role  [F5] Reset";
        private const string HintCursedLine =
            "[WASD] Move  [E] Interact / Vents  [Q] Contaminate  [F] Light  [H] Help  [Esc] Pause  |  [F1] Phase [F2] Role [F5] Reset";
        private const string HintExiledLine =
            "[WASD] Move  [F] Light  [H] Help  [Esc] Pause  |  [F1] Phase  [F2] Role  [F5] Reset";

        private static readonly Color HealthyColor = new Color(0.47f, 0.90f, 0.68f, 1f);
        private static readonly Color InfectedColor = new Color(1.00f, 0.72f, 0.30f, 1f);
        private static readonly Color CursedColor = new Color(0.89f, 0.40f, 1.00f, 1f);
        private static readonly Color ExiledColor = new Color(0.58f, 0.62f, 0.69f, 1f);
        private static readonly Color RiskHighColor = new Color(1.00f, 0.38f, 0.42f, 1f);
        private static readonly Color HintBaseColor = new Color(0.78f, 0.82f, 0.90f, 0.86f);
        private static readonly Color HintBgColor = new Color(0.04f, 0.05f, 0.07f, 0.55f);
        private static readonly Color CrewWinColor = new Color(0.55f, 0.95f, 0.78f, 1f);
        private static readonly Color CursedWinColor = new Color(0.88f, 0.62f, 1f, 1f);

        private bool built;
        private Image infectionBarFillImage;

        // Runtime-resolved visual refs (null-safe: a scene may wire texts without panels, or wire everything).
        private Image dayAccentImage;
        private Image taskAccentImage;
        private Image statusAccentImage;
        private Image dayBarBgImage;
        private Image dayBarFillImage;
        private Image taskBarFillImage;
        private RectTransform phaseBarFill;
        private Text controlsHintText;
        private Image controlsHintBg;
        private float hintRemaining = HintVisibleSeconds;
        private float nextResolveTime;

        // Phase-change banner (built once, starts inactive).
        private Image phaseBannerAccent;
        private Text phaseBannerTitle;
        private Text phaseBannerDay;
        private CanvasGroup phaseBannerGroup;
        private RectTransform phaseBannerRect;
        private float bannerElapsed;
        private bool bannerActive;

        // Task-complete pulse state.
        private bool taskPulseActive;
        private float taskPulseElapsed;
        private Color taskTextBaseColor = new Color(0.93f, 0.95f, 0.98f, 1f);
        private Color taskBarBaseColor = new Color(0.35f, 0.85f, 0.72f, 1f);

        // Last rendered day-cycle snapshot.
        private DayCycleManager cachedDayCycle;
        private bool hasDayCache;
        private int cachedDay;
        private bool hasPhaseCache;
        private GamePhase cachedPhase;
        private int cachedTimerSeconds = -1;
        private bool cachedNoDayCycle;

        // Last rendered per-player snapshot.
        private PlayerState cachedPlayerRef;
        private bool cachedNoPlayer;
        private bool hasRoleCache;
        private PlayerRole cachedRole;
        private int cachedRiskPercent = -1;
        private bool hasInfectionCache;
        private PlayerRole cachedInfectionRole;
        private float cachedInfectionFill = -1f;
        private bool hasCarriedCache;
        private bool cachedHasInventory;
        private CarryItemType cachedCarriedItem;
        private bool hasTaskCache;
        private PlayerRole cachedTaskRole;
        private int cachedTasksCompleted = -1;
        private int cachedTasksRequired = -1;
        private bool hasTaskFillCache;
        private float cachedTaskFill = -1f;

        // Last rendered outcome banner state.
        private bool hasOutcomeCache;
        private GameOutcome cachedOutcome;

        private struct PhasePalette
        {
            public Color primary;
            public Color barTrack;
            public PhasePalette(Color primaryColor, Color trackColor)
            {
                primary = primaryColor;
                barTrack = trackColor;
            }
        }

        private void Awake()
        {
            EnsureBuilt();
        }

        private void Start()
        {
            ResolveSceneReferences();
        }

        private void Update()
        {
            if (PauseMenu.IsPaused) return;
            if (controlsHintText == null) return;
            // Debug keys double as the "show me the hints again" gesture; no allocation.
            if (Input.GetKeyDown(KeyCode.F1) || Input.GetKeyDown(KeyCode.F2) || Input.GetKeyDown(KeyCode.F5))
            {
                ShowControlsHint(HintReshowSeconds);
            }
        }

        private void EnsureBuilt()
        {
            if (built) return;

            bool needsBuild =
                dayText == null || phaseText == null || timerText == null ||
                taskText == null || taskBarFill == null ||
                roleText == null || statusText == null || inventoryText == null ||
                infectionBarFill == null || outcomePanel == null || outcomeText == null ||
                controlsHintText == null || phaseBannerGroup == null;

            if (needsBuild) BuildMissing();

            if (infectionBarFillImage == null && infectionBarFill != null)
            {
                infectionBarFillImage = infectionBarFill.GetComponent<Image>();
                if (infectionBarFillImage == null)
                    infectionBarFillImage = infectionBarFill.gameObject.AddComponent<Image>();
            }

            if (taskBarFillImage == null && taskBarFill != null)
            {
                taskBarFillImage = taskBarFill.GetComponent<Image>();
                if (taskBarFillImage == null)
                    taskBarFillImage = taskBarFill.gameObject.AddComponent<Image>();
            }

            if (dayText != null && phaseText != null && timerText != null &&
                taskText != null && taskBarFill != null &&
                roleText != null && statusText != null && inventoryText != null &&
                infectionBarFill != null && infectionBarFillImage != null &&
                outcomePanel != null && outcomeText != null)
            {
                built = true;
            }
        }

        private void BuildMissing()
        {
            Transform root = RuntimeUi.GetOrCreateUiRoot(this, "HUDCanvas", RuntimeUi.HudSortingOrder);
            if (root == null) return;
            FontStyle bold = FontStyle.Bold;
            float margin = RuntimeUi.HudEdgeMargin;
            float pad = RuntimeUi.HudPadX;

            // --- Top-left: day / phase / timer -------------------------------------------------
            if (dayText == null || phaseText == null || timerText == null)
            {
                Image dayPanel = GetOrCreatePanel(root, "DayPanel", RuntimeUi.HudPanelFill,
                    new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(margin, -margin), new Vector2(360f, 120f));

                if (dayText == null)
                {
                    dayText = FindText(dayPanel.transform, "DayText");
                    if (dayText == null)
                    {
                        dayText = RuntimeUi.CreateText(dayPanel.transform, "DayText", "DAY 1 / 7", 30, RuntimeUi.TextPrimary,
                            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(pad, -10f), new Vector2(328f, 40f), bold);
                    }
                }
                if (phaseText == null)
                {
                    phaseText = FindText(dayPanel.transform, "PhaseText");
                    if (phaseText == null)
                    {
                        phaseText = RuntimeUi.CreateText(dayPanel.transform, "PhaseText", "MORNING", 19, GetPhasePalette(GamePhase.Morning).primary,
                            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(pad, -52f), new Vector2(200f, 28f), bold);
                    }
                }
                if (timerText == null)
                {
                    timerText = FindText(dayPanel.transform, "TimerText");
                    if (timerText == null)
                    {
                        timerText = RuntimeUi.CreateText(dayPanel.transform, "TimerText", "00:30", 20, RuntimeUi.TextPrimary,
                            TextAnchor.MiddleRight, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-pad, -52f), new Vector2(140f, 28f));
                    }
                }

                EnsurePhaseBar(dayPanel.transform);
            }

            // --- Top-right: per-player task counter --------------------------------------------
            if (taskText == null || taskBarFill == null)
            {
                Image taskPanel = GetOrCreatePanel(root, "TaskPanel", RuntimeUi.HudPanelFill,
                    new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-margin, -margin), new Vector2(300f, 96f));

                if (taskText == null)
                {
                    taskText = FindText(taskPanel.transform, "TaskText");
                    if (taskText == null)
                    {
                        taskText = RuntimeUi.CreateText(taskPanel.transform, "TaskText", "TASKS 0 / 5", 26, RuntimeUi.TextPrimary,
                            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(pad, -10f), new Vector2(268f, 36f), bold);
                    }
                }
                if (taskBarFill == null)
                {
                    Transform barBg = taskPanel.transform.Find("TaskBarBg");
                    Transform fill = barBg != null ? barBg.Find("Fill") : null;
                    taskBarFill = fill as RectTransform;
                    if (taskBarFill == null)
                    {
                        taskBarFill = RuntimeUi.CreateBar(taskPanel.transform, "TaskBarBg", RuntimeUi.HudBarTrack,
                            RuntimeUi.Accent, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(pad, 14f), new Vector2(268f, RuntimeUi.HudBarHeight));
                    }
                }
            }

            // --- Bottom-left: role / infection / inventory --------------------------------------
            if (roleText == null || statusText == null || inventoryText == null || infectionBarFill == null)
            {
                Image statusPanel = GetOrCreatePanel(root, "StatusPanel", RuntimeUi.HudPanelFill,
                    new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(margin, margin), new Vector2(380f, 132f));

                if (roleText == null)
                {
                    roleText = FindText(statusPanel.transform, "RoleText");
                    if (roleText == null)
                    {
                        roleText = RuntimeUi.CreateText(statusPanel.transform, "RoleText", "HEALTHY SURVIVOR", 22, HealthyColor,
                            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(pad, -10f), new Vector2(348f, 30f), bold);
                    }
                }
                if (statusText == null)
                {
                    statusText = FindText(statusPanel.transform, "StatusText");
                    if (statusText == null)
                    {
                        statusText = RuntimeUi.CreateText(statusPanel.transform, "StatusText", "Infection risk: 0%", 17, RuntimeUi.TextMuted,
                            TextAnchor.MiddleLeft, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(pad, -42f), new Vector2(348f, 24f));
                    }
                }
                if (inventoryText == null)
                {
                    inventoryText = FindText(statusPanel.transform, "InventoryText");
                    if (inventoryText == null)
                    {
                        inventoryText = RuntimeUi.CreateText(statusPanel.transform, "InventoryText", "[F] Light   Carrying: Empty hands", 17, RuntimeUi.TextMuted,
                            TextAnchor.MiddleLeft, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(pad, 12f), new Vector2(348f, 24f));
                    }
                }
                if (infectionBarFill == null)
                {
                    Transform barBg = statusPanel.transform.Find("InfectionBarBg");
                    Transform fill = barBg != null ? barBg.Find("Fill") : null;
                    infectionBarFill = fill as RectTransform;
                    if (infectionBarFill == null)
                    {
                        infectionBarFill = RuntimeUi.CreateBar(statusPanel.transform, "InfectionBarBg", RuntimeUi.HudBarTrack,
                            HealthyColor, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(pad, -72f), new Vector2(348f, RuntimeUi.HudBarHeight));
                    }
                }
            }

            // --- Bottom-center: control hints (built once, auto-hides, F1/F2/F5 reshows) --------
            if (root.Find("ControlsHint") == null)
            {
                controlsHintText = RuntimeUi.CreateText(root, "ControlsHint", HintDefaultLine, 16,
                    HintBaseColor, TextAnchor.LowerCenter,
                    new Vector2(0.5f, 0f), new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(900f, 24f));
                RuntimeUi.AddTextShadow(controlsHintText, 1f, 0.7f);
            }

            // --- Center: round outcome banner ----------------------------------------------------
            if (outcomePanel == null || outcomeText == null)
            {
                bool createdBanner = false;
                if (outcomePanel == null)
                {
                    Transform existingBanner = root.Find("OutcomePanel");
                    if (existingBanner != null)
                    {
                        outcomePanel = existingBanner.gameObject;
                    }
                    else
                    {
                        Image banner = RuntimeUi.CreateImage(root, "OutcomePanel", new Color(0.03f, 0.02f, 0.05f, 0.9f));
                        RuntimeUi.Place(banner.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                            new Vector2(0f, 120f), new Vector2(760f, 124f));
                        outcomePanel = banner.gameObject;
                        createdBanner = true;
                    }
                }

                if (outcomeText == null)
                {
                    Transform existingText = outcomePanel.transform.Find("OutcomeText");
                    if (existingText != null) outcomeText = existingText.GetComponent<Text>();
                    if (outcomeText == null)
                    {
                        outcomeText = RuntimeUi.CreateText(outcomePanel.transform, "OutcomeText", string.Empty, 34, RuntimeUi.TextPrimary,
                            TextAnchor.MiddleCenter, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(730f, 110f), bold);
                    }
                }

                if (createdBanner) outcomePanel.SetActive(false);
            }

            EnsurePanelChrome(root);
        }

        private void EnsurePhaseBar(Transform dayPanelTransform)
        {
            if (dayPanelTransform == null) return;
            Transform barBgTransform = dayPanelTransform.Find("PhaseTimerBarBg");
            Image phaseBarBg;
            if (barBgTransform != null)
            {
                phaseBarBg = barBgTransform.GetComponent<Image>();
                if (phaseBarBg == null) phaseBarBg = barBgTransform.gameObject.AddComponent<Image>();
            }
            else
            {
                phaseBarBg = RuntimeUi.CreateImage(dayPanelTransform, "PhaseTimerBarBg", RuntimeUi.HudBarTrack);
            }

            phaseBarBg.color = RuntimeUi.HudBarTrack;
            phaseBarBg.raycastTarget = false;
            RectTransform phaseBarBgRt = phaseBarBg.rectTransform;
            phaseBarBgRt.anchorMin = new Vector2(0f, 0f);
            phaseBarBgRt.anchorMax = new Vector2(1f, 0f);
            phaseBarBgRt.pivot = new Vector2(0.5f, 0f);
            phaseBarBgRt.offsetMin = new Vector2(RuntimeUi.HudPadX, 14f);
            phaseBarBgRt.offsetMax = new Vector2(-RuntimeUi.HudPadX, 20f);

            Transform fillTransform = phaseBarBg.transform.Find("Fill");
            RectTransform phaseFill = fillTransform as RectTransform;
            Image phaseFillImg = phaseFill != null ? phaseFill.GetComponent<Image>() : null;
            if (phaseFill == null)
            {
                phaseFill = RuntimeUi.CreateUiObject("Fill", phaseBarBg.transform);
                phaseFill.anchorMin = Vector2.zero;
                phaseFill.anchorMax = new Vector2(0f, 1f);
                phaseFill.pivot = new Vector2(0f, 0.5f);
                phaseFill.offsetMin = Vector2.zero;
                phaseFill.offsetMax = Vector2.zero;
            }
            if (phaseFillImg == null) phaseFillImg = phaseFill.gameObject.AddComponent<Image>();
            phaseFillImg.color = GetPhasePalette(GamePhase.Morning).primary;
            phaseFillImg.raycastTarget = false;

            if (phaseBarBg != null) dayBarBgImage = phaseBarBg;
            phaseBarFill = phaseFill;
            dayBarFillImage = phaseFillImg;

            if (phaseFill.GetComponent<PhaseBarDriver>() == null)
            {
                phaseFill.gameObject.AddComponent<PhaseBarDriver>().Initialize(() => dayCycle);
            }
        }

        /// <summary>Adds borders, accent strips and resolves optional visual refs. Idempotent; never duplicates children.</summary>
        private void EnsurePanelChrome(Transform root)
        {
            if (root == null) return;

            Image dayPanel = FindImage(root, "DayPanel");
            if (dayPanel != null)
            {
                dayPanel.raycastTarget = false;
                ApplyMutedPanelStyle(dayPanel, DayPanelAlphaScale, DayPanelScale);
                RuntimeUi.EnsureBorder(dayPanel, RuntimeUi.HudPanelBorder);
                if (dayAccentImage == null) dayAccentImage = EnsureAccent(dayPanel, "Accent", GetPhasePalette(GamePhase.Morning).primary);
                EnsurePhaseBar(dayPanel.transform);
                if (dayCycle != null) ApplyPhaseVisuals(dayCycle.CurrentPhase);
                else ApplyPhaseVisuals(GamePhase.Morning);
            }

            Image taskPanel = FindImage(root, "TaskPanel");
            if (taskPanel != null)
            {
                taskPanel.raycastTarget = false;
                ApplyMutedPanelStyle(taskPanel, TaskPanelAlphaScale, TaskPanelScale);
                RuntimeUi.EnsureBorder(taskPanel, RuntimeUi.HudPanelBorder);
                if (taskAccentImage == null) taskAccentImage = EnsureAccent(taskPanel, "Accent", RuntimeUi.Accent);
                if (taskBarFillImage == null)
                {
                    Transform barBg = taskPanel.transform.Find("TaskBarBg");
                    Transform fill = barBg != null ? barBg.Find("Fill") : null;
                    if (fill != null) taskBarFillImage = fill.GetComponent<Image>();
                }
            }

            Image statusPanel = FindImage(root, "StatusPanel");
            if (statusPanel != null)
            {
                statusPanel.raycastTarget = false;
                RuntimeUi.EnsureBorder(statusPanel, RuntimeUi.HudPanelBorder);
                if (statusAccentImage == null) statusAccentImage = EnsureAccent(statusPanel, "Accent", HealthyColor);
            }

            controlsHintText = FindText(root, "ControlsHint");
            if (controlsHintText != null)
            {
                controlsHintText.color = HintBaseColor;
                controlsHintText.fontSize = 16;
                controlsHintText.raycastTarget = false;
                RuntimeUi.AddTextShadow(controlsHintText, 1f, 0.7f);
                hintRemaining = HintVisibleSeconds;
                EnsureControlsHintBackdrop(root);
            }

            EnsurePhaseBanner(root);

            if (outcomePanel != null && outcomePanel.transform.parent == root)
                outcomePanel.transform.SetAsLastSibling();
        }

        private void EnsureControlsHintBackdrop(Transform root)
        {
            if (root == null || controlsHintText == null) return;

            Transform existing = root.Find("ControlsHintBg");
            if (existing != null)
            {
                controlsHintBg = existing.GetComponent<Image>();
            }
            if (controlsHintBg == null)
            {
                controlsHintBg = RuntimeUi.CreateImage(root, "ControlsHintBg", HintBgColor);
                RuntimeUi.Place(controlsHintBg.rectTransform, new Vector2(0.5f, 0f), new Vector2(0.5f, 0f),
                    new Vector2(0f, 10f), new Vector2(920f, 28f));
            }
            controlsHintBg.raycastTarget = false;
            controlsHintBg.color = HintBgColor;

            // Keep the strip painted under the text.
            int hintIndex = controlsHintText.transform.GetSiblingIndex();
            if (controlsHintBg.transform.GetSiblingIndex() > hintIndex)
                controlsHintBg.transform.SetSiblingIndex(hintIndex);

            if (controlsHintBg.gameObject.activeSelf != controlsHintText.gameObject.activeSelf)
                controlsHintBg.gameObject.SetActive(controlsHintText.gameObject.activeSelf);
        }

        private static Image FindImage(Transform parent, string name)
        {
            if (parent == null) return null;
            Transform child = parent.Find(name);
            return child != null ? child.GetComponent<Image>() : null;
        }

        /// <summary>Lowers a corner panel's background opacity and scales it around its anchored pivot.</summary>
        private static void ApplyMutedPanelStyle(Image panel, float alphaScale, float scale)
        {
            if (panel == null) return;
            Color fill = RuntimeUi.HudPanelFill;
            fill.a = Mathf.Clamp01(fill.a * alphaScale);
            panel.color = fill;
            if (panel.rectTransform != null) panel.rectTransform.localScale = new Vector3(scale, scale, 1f);
        }

        private static Image EnsureAccent(Image panel, string name, Color fallbackColor)
        {
            Transform existing = panel.transform.Find(name);
            if (existing != null)
            {
                Image existingImage = existing.GetComponent<Image>();
                if (existingImage != null)
                {
                    existingImage.raycastTarget = false;
                    return existingImage;
                }
            }
            return RuntimeUi.AddAccentStrip(panel, name, fallbackColor);
        }

        private void EnsurePhaseBanner(Transform root)
        {
            if (root == null) return;

            if (phaseBannerGroup == null)
            {
                Transform existing = root.Find("PhaseBanner");
                if (existing != null)
                {
                    phaseBannerRect = existing as RectTransform;
                    phaseBannerGroup = existing.GetComponent<CanvasGroup>();
                    if (phaseBannerGroup == null) phaseBannerGroup = existing.gameObject.AddComponent<CanvasGroup>();
                    Transform title = existing.Find("Title");
                    Transform day = existing.Find("Day");
                    phaseBannerTitle = title != null ? title.GetComponent<Text>() : null;
                    phaseBannerDay = day != null ? day.GetComponent<Text>() : null;
                    Image existingBg = existing.GetComponent<Image>();
                    if (existingBg != null) existingBg.raycastTarget = false;
                    Transform accent = existing.Find("Accent");
                    phaseBannerAccent = accent != null ? accent.GetComponent<Image>() : null;
                    phaseBannerGroup.blocksRaycasts = false;
                    phaseBannerGroup.interactable = false;
                }
            }

            if (phaseBannerGroup == null)
            {
                Image bg = RuntimeUi.CreateImage(root, "PhaseBanner", RuntimeUi.HudPanelFill);
                phaseBannerRect = bg.rectTransform;
                RuntimeUi.Place(phaseBannerRect, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                    new Vector2(0f, PhaseBannerSettledY), new Vector2(420f, 88f));

                phaseBannerAccent = RuntimeUi.CreateImage(phaseBannerRect, "Accent", RuntimeUi.Accent);
                RectTransform accentRt = phaseBannerAccent.rectTransform;
                accentRt.anchorMin = new Vector2(0f, 0f);
                accentRt.anchorMax = new Vector2(1f, 0f);
                accentRt.pivot = new Vector2(0.5f, 0f);
                accentRt.anchoredPosition = Vector2.zero;
                accentRt.sizeDelta = new Vector2(0f, 3f);

                phaseBannerTitle = RuntimeUi.CreateText(phaseBannerRect, "Title", string.Empty, 26, RuntimeUi.Accent,
                    TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -10f), new Vector2(396f, 34f), FontStyle.Bold);
                phaseBannerDay = RuntimeUi.CreateText(phaseBannerRect, "Day", string.Empty, 15, RuntimeUi.TextMuted,
                    TextAnchor.MiddleCenter, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0f, -46f), new Vector2(396f, 22f));

                RuntimeUi.EnsureBorder(bg, RuntimeUi.HudPanelBorder);

                phaseBannerGroup = bg.gameObject.AddComponent<CanvasGroup>();
                phaseBannerGroup.alpha = 0f;
                phaseBannerGroup.blocksRaycasts = false;
                phaseBannerGroup.interactable = false;

                // Above the HUD widgets, below the centre outcome banner.
                phaseBannerRect.SetAsLastSibling();
                if (outcomePanel != null) outcomePanel.transform.SetAsLastSibling();
                bg.gameObject.SetActive(false);
            }
        }

        private static Image GetOrCreatePanel(Transform parent, string name, Color color, Vector2 anchor, Vector2 pivot,
            Vector2 anchoredPosition, Vector2 sizeDelta)
        {
            Transform existing = parent.Find(name);
            if (existing != null)
            {
                Image existingImage = existing.GetComponent<Image>();
                if (existingImage != null)
                {
                    existingImage.raycastTarget = false;
                    return existingImage;
                }
                Image added = existing.gameObject.AddComponent<Image>();
                added.color = color;
                added.raycastTarget = false;
                return added;
            }

            Image created = RuntimeUi.CreateImage(parent, name, color);
            RuntimeUi.Place(created.rectTransform, anchor, pivot, anchoredPosition, sizeDelta);
            return created;
        }

        private static Text FindText(Transform parent, string name)
        {
            if (parent == null) return null;
            Transform child = parent.Find(name);
            if (child == null) return null;
            Text label = child.GetComponent<Text>();
            if (label != null) label.raycastTarget = false;
            return label;
        }

        private void ResolveSceneReferences()
        {
            if (dayCycle == null) dayCycle = DayCycleManager.Instance;
            if (dayCycle == null) dayCycle = FindObjectOfType<DayCycleManager>();
            if (gameManager == null) gameManager = GameManager.Instance;
            if (gameManager == null) gameManager = FindObjectOfType<GameManager>();
            if (player == null) player = PlayerState.LocalPlayer;
        }

        /// <summary>Per-frame late binding: singleton/LocalPlayer reads are cheap; scene finds are throttled (A16-08).</summary>
        private void ResolveIfNeeded()
        {
            if (dayCycle == null) dayCycle = DayCycleManager.Instance;
            if (gameManager == null) gameManager = GameManager.Instance;
            if (player == null) player = PlayerState.LocalPlayer;

            if (dayCycle != null && gameManager != null) return;
            if (Time.unscaledTime < nextResolveTime) return;
            nextResolveTime = Time.unscaledTime + ResolveRetrySeconds;

            if (dayCycle == null) dayCycle = FindObjectOfType<DayCycleManager>();
            if (gameManager == null) gameManager = FindObjectOfType<GameManager>();
        }

        private void LateUpdate()
        {
            EnsureBuilt();
            ResolveIfNeeded();

            // --- Day cycle ------------------------------------------------------------------------
            if (dayCycle != cachedDayCycle)
            {
                cachedDayCycle = dayCycle;
                hasDayCache = false;
                hasPhaseCache = false;
                cachedTimerSeconds = -1;
                cachedNoDayCycle = false;
            }

            if (dayCycle != null)
            {
                cachedNoDayCycle = false;
                int day = dayCycle.CurrentDay;
                if (!hasDayCache || cachedDay != day)
                {
                    hasDayCache = true;
                    cachedDay = day;
                    if (dayText != null)
                    {
                        dayText.text = $"DAY {day} / {DayCycleManager.DaysInCycle}";
                        dayText.color = RuntimeUi.TextPrimary;
                    }
                }

                GamePhase phase = dayCycle.CurrentPhase;
                if (!hasPhaseCache || cachedPhase != phase)
                {
                    bool phaseChangedAfterFirst = hasPhaseCache && cachedPhase != phase;
                    hasPhaseCache = true;
                    cachedPhase = phase;
                    if (phaseText != null) phaseText.text = DayCycleManager.GetPhaseDisplayName(phase);
                    ApplyPhaseVisuals(phase);
                    if (phaseChangedAfterFirst) ShowPhaseBanner(phase);
                }

                if (timerText != null)
                {
                    int totalSeconds = Mathf.Max(0, Mathf.CeilToInt(dayCycle.PhaseTimeRemaining));
                    if (cachedTimerSeconds != totalSeconds)
                    {
                        cachedTimerSeconds = totalSeconds;
                        timerText.text = $"{totalSeconds / 60:00}:{totalSeconds % 60:00}";
                    }
                }
            }
            else if (!cachedNoDayCycle)
            {
                // Stale day-cycle data must not look live (audit A13 LOW-1).
                cachedNoDayCycle = true;
                cachedTimerSeconds = -1;
                if (dayText != null)
                {
                    dayText.text = PlaceholderDayText;
                    dayText.color = RuntimeUi.TextMuted;
                }
                if (phaseText != null)
                {
                    phaseText.text = PlaceholderPhaseText;
                    phaseText.color = RuntimeUi.TextMuted;
                }
                if (timerText != null) timerText.text = PlaceholderTimerText;
                if (phaseBarFill != null) phaseBarFill.anchorMax = new Vector2(0f, 1f);
                if (dayAccentImage != null) dayAccentImage.color = RuntimeUi.TextMuted;
            }

            // --- Per-player task counter & status -----------------------------------------------
            if (player != null)
            {
                if (cachedPlayerRef != player || cachedNoPlayer)
                {
                    cachedPlayerRef = player;
                    cachedNoPlayer = false;
                    ResetPlayerCaches();
                }

                PlayerTaskProgress tasks = player.Tasks;
                if (tasks != null)
                {
                    int completed = tasks.TasksCompleted;
                    int required = tasks.TasksRequired;
                    PlayerRole role = player.Role;

                    if (!hasTaskCache || cachedTaskRole != role || cachedTasksCompleted != completed || cachedTasksRequired != required)
                    {
                        bool completedIncreased =
                            hasTaskCache && cachedTaskRole == role && cachedTasksRequired == required && completed > cachedTasksCompleted;

                        hasTaskCache = true;
                        cachedTaskRole = role;
                        cachedTasksCompleted = completed;
                        cachedTasksRequired = required;

                        taskTextBaseColor = GetTaskTextBaseColor(role, completed, required);
                        taskBarBaseColor = GetTaskBarBaseColor(role);
                        if (taskAccentImage != null) taskAccentImage.color = taskBarBaseColor;

                        if (taskText != null)
                        {
                            taskText.text = BuildTaskLabel(role, completed, required);
                            taskText.fontSize = (role == PlayerRole.CursedImposter || role == PlayerRole.Exiled) ? 20 : 26;
                            if (!taskPulseActive)
                            {
                                taskText.color = taskTextBaseColor;
                                taskText.rectTransform.localScale = Vector3.one;
                            }
                        }
                        if (taskBarFillImage != null && !taskPulseActive)
                            taskBarFillImage.color = taskBarBaseColor;

                        if (completedIncreased && (role == PlayerRole.Healthy || role == PlayerRole.Infected))
                        {
                            taskPulseElapsed = 0f;
                            taskPulseActive = true;
                        }
                    }

                    float fill = (role == PlayerRole.CursedImposter || role == PlayerRole.Exiled || required <= 0)
                        ? 0f
                        : Mathf.Clamp01((float)completed / required);
                    if (taskBarFill != null && (!hasTaskFillCache || cachedTaskFill != fill))
                    {
                        hasTaskFillCache = true;
                        cachedTaskFill = fill;
                        RuntimeUi.SetBarFill(taskBarFill, fill);
                        if (taskBarFillImage != null && !taskPulseActive) taskBarFillImage.color = taskBarBaseColor;
                    }
                }

                UpdateRolePanel(player);
            }
            else
            {
                if (!cachedNoPlayer)
                {
                    cachedNoPlayer = true;
                    taskPulseActive = false;
                    taskPulseElapsed = 0f;
                    taskTextBaseColor = RuntimeUi.TextPrimary;
                    taskBarBaseColor = RuntimeUi.Accent;

                    if (roleText != null)
                    {
                        roleText.text = "NO LOCAL PLAYER";
                        roleText.color = RuntimeUi.TextMuted;
                    }
                    if (statusText != null)
                    {
                        statusText.text = string.Empty;
                        statusText.color = RuntimeUi.TextMuted;
                    }
                    if (inventoryText != null) inventoryText.text = string.Empty;
                    if (taskText != null)
                    {
                        taskText.text = NoPlayerTaskText;
                        taskText.fontSize = 26;
                        taskText.color = RuntimeUi.TextPrimary;
                        taskText.rectTransform.localScale = Vector3.one;
                    }
                    if (taskBarFill != null) RuntimeUi.SetBarFill(taskBarFill, 0f);
                    if (infectionBarFill != null) RuntimeUi.SetBarFill(infectionBarFill, 0f);
                    if (taskBarFillImage != null) taskBarFillImage.color = RuntimeUi.Accent;
                    if (infectionBarFillImage != null)
                    {
                        Color neutralBar = HealthyColor;
                        neutralBar.a = 0.95f;
                        infectionBarFillImage.color = neutralBar;
                    }
                    if (statusAccentImage != null) statusAccentImage.color = RuntimeUi.TextMuted;
                    if (taskAccentImage != null) taskAccentImage.color = RuntimeUi.Accent;
                    if (controlsHintText != null) controlsHintText.text = HintDefaultLine;
                }
                if (cachedPlayerRef != null)
                {
                    cachedPlayerRef = null;
                    ResetPlayerCaches();
                }
            }

            // --- Outcome banner -------------------------------------------------------------------
            if (outcomePanel != null)
            {
                GameOutcome outcome = gameManager != null ? gameManager.Outcome : GameOutcome.None;
                if (!hasOutcomeCache || cachedOutcome != outcome)
                {
                    hasOutcomeCache = true;
                    cachedOutcome = outcome;
                    bool show = outcome != GameOutcome.None;
                    if (outcomePanel.activeSelf != show) outcomePanel.SetActive(show);

                    if (show && outcomeText != null)
                    {
                        if (outcome == GameOutcome.CrewWon)
                        {
                            outcomeText.text = OutcomeCrewText;
                            outcomeText.color = CrewWinColor;
                        }
                        else
                        {
                            outcomeText.text = OutcomeCursedText;
                            outcomeText.color = CursedWinColor;
                        }
                    }
                }
            }

            // Pause freezes the animations only; state updates above still run (F5-while-paused resets state).
            if (!PauseMenu.IsPaused)
            {
                TickTaskPulse();
                TickPhaseBanner();
                TickControlsHint();
            }
        }

        private static string BuildTaskLabel(PlayerRole role, int completed, int required)
        {
            switch (role)
            {
                case PlayerRole.CursedImposter:
                    return "TASKS \u2014 SABOTAGE";
                case PlayerRole.Exiled:
                    return "TASKS \u2014 EXILED";
                default:
                    return $"TASKS {Mathf.Min(completed, required)} / {required}";
            }
        }

        private void ResetPlayerCaches()
        {
            hasRoleCache = false;
            cachedRiskPercent = -1;
            hasInfectionCache = false;
            cachedInfectionRole = PlayerRole.Healthy;
            cachedInfectionFill = -1f;
            hasCarriedCache = false;
            cachedHasInventory = false;
            cachedCarriedItem = CarryItemType.None;
            hasTaskCache = false;
            cachedTaskRole = PlayerRole.Healthy;
            cachedTasksCompleted = -1;
            cachedTasksRequired = -1;
            hasTaskFillCache = false;
            cachedTaskFill = -1f;

            taskPulseActive = false;
            taskPulseElapsed = 0f;
            taskTextBaseColor = RuntimeUi.TextPrimary;
            taskBarBaseColor = RuntimeUi.Accent;
            if (taskText != null)
            {
                taskText.rectTransform.localScale = Vector3.one;
                taskText.color = taskTextBaseColor;
            }
            if (taskBarFillImage != null) taskBarFillImage.color = taskBarBaseColor;
        }

        private void UpdateRolePanel(PlayerState state)
        {
            PlayerRole role = state.Role;
            float normalized = state.InfectionNormalized;
            int riskPercent = Mathf.RoundToInt(normalized * 100f);
            bool roleChanged = !hasRoleCache || cachedRole != role;

            if (roleChanged)
            {
                hasRoleCache = true;
                cachedRole = role;
                if (roleText != null)
                {
                    switch (role)
                    {
                        case PlayerRole.Healthy:
                            roleText.text = "HEALTHY SURVIVOR";
                            roleText.color = HealthyColor;
                            break;
                        case PlayerRole.Infected:
                            roleText.text = "INFECTED SURVIVOR";
                            roleText.color = InfectedColor;
                            break;
                        case PlayerRole.CursedImposter:
                            roleText.text = "CURSED IMPOSTER";
                            roleText.color = CursedColor;
                            break;
                        case PlayerRole.Exiled:
                            roleText.text = "EXILED";
                            roleText.color = ExiledColor;
                            break;
                    }
                }
                if (statusAccentImage != null) statusAccentImage.color = GetRoleColor(role);
                ApplyControlsHintForRole(role);
            }

            bool riskChanged = cachedRiskPercent != riskPercent;
            if (roleChanged || riskChanged)
            {
                if (statusText != null)
                {
                    switch (role)
                    {
                        case PlayerRole.Healthy:
                            statusText.text = $"Infection risk: {riskPercent}%";
                            float riskT = riskPercent * 0.01f;
                            if (riskT <= 0f)
                                statusText.color = RuntimeUi.TextMuted;
                            else if (riskT < 0.5f)
                                statusText.color = Color.Lerp(RuntimeUi.TextMuted, InfectedColor, riskT * 2f);
                            else
                                statusText.color = Color.Lerp(InfectedColor, RiskHighColor, (riskT - 0.5f) * 2f);
                            break;
                        case PlayerRole.Infected:
                            statusText.text = riskPercent >= 100
                                ? $"Infection risk: {riskPercent}% \u2014 you are infected"
                                : $"Infection risk: {riskPercent}%";
                            statusText.color = InfectedColor;
                            break;
                        case PlayerRole.CursedImposter:
                            statusText.text = "Contaminate stations [Q]   |   Vents [E]";
                            statusText.color = CursedColor;
                            break;
                        case PlayerRole.Exiled:
                            statusText.text = "Voted out \u2014 no tasks, no vents, no vote";
                            statusText.color = ExiledColor;
                            break;
                    }
                }
                cachedRiskPercent = riskPercent;
            }

            if (infectionBarFill != null)
            {
                if (infectionBarFillImage == null)
                {
                    infectionBarFillImage = infectionBarFill.GetComponent<Image>();
                    if (infectionBarFillImage == null)
                        infectionBarFillImage = infectionBarFill.gameObject.AddComponent<Image>();
                }

                // Infected reads its real (threshold-clamped) risk instead of a hard-coded 100% (audit A13 LOW-4).
                float fill = (role == PlayerRole.Healthy || role == PlayerRole.Infected) ? normalized : 0f;
                if (!hasInfectionCache || cachedInfectionRole != role || cachedInfectionFill != fill)
                {
                    RuntimeUi.SetBarFill(infectionBarFill, fill);
                    if (infectionBarFillImage != null)
                    {
                        Color barColor = EvaluateInfectionColor(role, riskPercent);
                        barColor.a = role == PlayerRole.Exiled ? 0.55f : 0.95f;
                        infectionBarFillImage.color = barColor;
                    }
                    hasInfectionCache = true;
                    cachedInfectionRole = role;
                    cachedInfectionFill = fill;
                }
            }

            if (inventoryText != null)
            {
                bool hasInventory = state.Inventory != null;
                CarryItemType carried = hasInventory ? state.Inventory.CarriedItem : CarryItemType.None;
                if (!hasCarriedCache || cachedHasInventory != hasInventory || cachedCarriedItem != carried)
                {
                    hasCarriedCache = true;
                    cachedHasInventory = hasInventory;
                    cachedCarriedItem = carried;
                    string itemName = hasInventory ? CarryItemInfo.GetDisplayName(carried) : "Empty hands";
                    inventoryText.text = $"[F] Light   Carrying: {itemName}";
                }
            }
        }

        private void ApplyControlsHintForRole(PlayerRole role)
        {
            if (controlsHintText == null) return;
            string text;
            switch (role)
            {
                case PlayerRole.CursedImposter:
                    text = HintCursedLine;
                    break;
                case PlayerRole.Exiled:
                    text = HintExiledLine;
                    break;
                default:
                    text = HintDefaultLine;
                    break;
            }
            if (controlsHintText.text != text) controlsHintText.text = text;
        }

        private void ApplyPhaseVisuals(GamePhase phase)
        {
            PhasePalette palette = GetPhasePalette(phase);
            if (phaseText != null) phaseText.color = palette.primary;
            if (dayAccentImage != null) dayAccentImage.color = palette.primary;
            if (dayBarFillImage != null)
            {
                Color fill = palette.primary;
                fill.a = 0.95f;
                dayBarFillImage.color = fill;
            }
            if (dayBarBgImage != null) dayBarBgImage.color = palette.barTrack;
        }

        private void ShowPhaseBanner(GamePhase phase)
        {
            if (phaseBannerGroup == null || phaseBannerTitle == null) return;
            PhasePalette palette = GetPhasePalette(phase);
            phaseBannerTitle.text = DayCycleManager.GetPhaseDisplayName(phase);
            phaseBannerTitle.color = palette.primary;
            if (phaseBannerAccent != null) phaseBannerAccent.color = palette.primary;
            if (phaseBannerDay != null) phaseBannerDay.text = dayText != null ? dayText.text : string.Empty;

            bannerElapsed = 0f;
            bannerActive = true;
            if (!phaseBannerGroup.gameObject.activeSelf) phaseBannerGroup.gameObject.SetActive(true);
            phaseBannerGroup.alpha = 0f;
            if (phaseBannerRect != null) phaseBannerRect.anchoredPosition = new Vector2(0f, PhaseBannerStartY);
        }

        private void TickPhaseBanner()
        {
            if (!bannerActive || phaseBannerGroup == null) return;

            bannerElapsed += Time.unscaledDeltaTime;
            float total = PhaseBannerFadeIn + PhaseBannerHold + PhaseBannerFadeOut;
            if (bannerElapsed >= total)
            {
                bannerActive = false;
                phaseBannerGroup.alpha = 0f;
                if (phaseBannerGroup.gameObject.activeSelf) phaseBannerGroup.gameObject.SetActive(false);
                return;
            }

            float alpha;
            if (bannerElapsed < PhaseBannerFadeIn)
                alpha = bannerElapsed / PhaseBannerFadeIn;
            else if (bannerElapsed < PhaseBannerFadeIn + PhaseBannerHold)
                alpha = 1f;
            else
                alpha = 1f - Mathf.Clamp01((bannerElapsed - PhaseBannerFadeIn - PhaseBannerHold) / PhaseBannerFadeOut);

            phaseBannerGroup.alpha = alpha;
            if (phaseBannerRect != null)
            {
                float settle = Mathf.Clamp01(bannerElapsed / PhaseBannerFadeIn);
                phaseBannerRect.anchoredPosition = new Vector2(0f, Mathf.Lerp(PhaseBannerStartY, PhaseBannerSettledY, settle));
            }
        }

        private void TickTaskPulse()
        {
            if (!taskPulseActive) return;

            taskPulseElapsed += Time.unscaledDeltaTime;
            float u = taskPulseElapsed / TaskPulseDuration;
            if (u >= 1f)
            {
                taskPulseActive = false;
                if (taskText != null)
                {
                    taskText.rectTransform.localScale = Vector3.one;
                    taskText.color = taskTextBaseColor;
                }
                if (taskBarFillImage != null) taskBarFillImage.color = taskBarBaseColor;
                return;
            }

            float wave = Mathf.Sin(u * Mathf.PI); // 0 -> 1 -> 0
            if (taskText != null)
            {
                float scale = 1f + TaskPulseScale * wave;
                taskText.rectTransform.localScale = new Vector3(scale, scale, 1f);
                taskText.color = Color.Lerp(taskTextBaseColor, Color.white, 0.75f * wave);
            }
            if (taskBarFillImage != null)
                taskBarFillImage.color = Color.Lerp(taskBarBaseColor, Color.white, 0.65f * wave);
        }

        private void ShowControlsHint(float seconds)
        {
            if (controlsHintText == null) return;
            hintRemaining = seconds;
            controlsHintText.color = HintBaseColor;
            if (controlsHintBg != null) controlsHintBg.color = HintBgColor;
            if (!controlsHintText.gameObject.activeSelf) controlsHintText.gameObject.SetActive(true);
            if (controlsHintBg != null && !controlsHintBg.gameObject.activeSelf) controlsHintBg.gameObject.SetActive(true);
        }

        private void TickControlsHint()
        {
            if (controlsHintText == null || !controlsHintText.gameObject.activeSelf) return;

            hintRemaining -= Time.unscaledDeltaTime;
            if (hintRemaining <= 0f)
            {
                hintRemaining = 0f;
                Color textOff = HintBaseColor;
                textOff.a = 0f;
                controlsHintText.color = textOff;
                controlsHintText.gameObject.SetActive(false);
                if (controlsHintBg != null)
                {
                    Color bgOff = HintBgColor;
                    bgOff.a = 0f;
                    controlsHintBg.color = bgOff;
                    if (controlsHintBg.gameObject.activeSelf) controlsHintBg.gameObject.SetActive(false);
                }
                return;
            }
            if (hintRemaining < HintFadeSeconds)
            {
                float k = Mathf.Clamp01(hintRemaining / HintFadeSeconds);
                Color textColor = HintBaseColor;
                textColor.a = HintBaseColor.a * k;
                controlsHintText.color = textColor;
                if (controlsHintBg != null)
                {
                    Color bgColor = HintBgColor;
                    bgColor.a = HintBgColor.a * k;
                    controlsHintBg.color = bgColor;
                }
            }
        }

        private static Color GetRoleColor(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.Healthy: return HealthyColor;
                case PlayerRole.Infected: return InfectedColor;
                case PlayerRole.CursedImposter: return CursedColor;
                default: return ExiledColor;
            }
        }

        private static Color EvaluateInfectionColor(PlayerRole role, int riskPercent)
        {
            switch (role)
            {
                case PlayerRole.Healthy:
                    float t = Mathf.Clamp01(riskPercent * 0.01f);
                    return t < 0.5f
                        ? Color.Lerp(HealthyColor, InfectedColor, t * 2f)
                        : Color.Lerp(InfectedColor, RiskHighColor, (t - 0.5f) * 2f);
                case PlayerRole.Infected: return InfectedColor;
                case PlayerRole.CursedImposter: return CursedColor;
                default: return ExiledColor;
            }
        }

        private static Color GetTaskTextBaseColor(PlayerRole role, int completed, int required)
        {
            switch (role)
            {
                case PlayerRole.CursedImposter: return CursedColor;
                case PlayerRole.Exiled: return ExiledColor;
                default: return (required > 0 && completed >= required) ? RuntimeUi.Accent : RuntimeUi.TextPrimary;
            }
        }

        private static Color GetTaskBarBaseColor(PlayerRole role)
        {
            switch (role)
            {
                case PlayerRole.CursedImposter: return CursedColor;
                case PlayerRole.Exiled: return ExiledColor;
                default: return RuntimeUi.Accent;
            }
        }

        private static PhasePalette GetPhasePalette(GamePhase phase)
        {
            switch (phase)
            {
                case GamePhase.Morning: return new PhasePalette(new Color(1.00f, 0.80f, 0.62f, 1f), new Color(1.00f, 0.80f, 0.62f, 0.18f));
                case GamePhase.Day: return new PhasePalette(new Color(0.90f, 0.96f, 0.78f, 1f), new Color(0.90f, 0.96f, 0.78f, 0.18f));
                case GamePhase.Dusk: return new PhasePalette(new Color(1.00f, 0.62f, 0.38f, 1f), new Color(1.00f, 0.62f, 0.38f, 0.18f));
                case GamePhase.Night: return new PhasePalette(new Color(0.58f, 0.68f, 1.00f, 1f), new Color(0.58f, 0.68f, 1.00f, 0.18f));
                case GamePhase.Meeting: return new PhasePalette(new Color(0.82f, 0.85f, 0.92f, 1f), new Color(0.82f, 0.85f, 0.92f, 0.18f));
                default: return new PhasePalette(RuntimeUi.Accent, RuntimeUi.HudBarTrack);
            }
        }

        private static Color GetPhaseColor(GamePhase phase)
        {
            return GetPhasePalette(phase).primary;
        }

        /// <summary>Small helper that fills the phase timer bar without extra HUD wiring.</summary>
        private class PhaseBarDriver : MonoBehaviour
        {
            // One anchor step per ~0.5 px on a 256 px bar; cuts RectTransform dirtying from per-frame to a few per second (A16-06).
            private const float ProgressQuantum = 1f / 512f;

            private System.Func<DayCycleManager> provider;
            private RectTransform fill;
            private float lastProgress = -1f;

            public void Initialize(System.Func<DayCycleManager> dayCycleProvider)
            {
                provider = dayCycleProvider;
                fill = transform as RectTransform;
            }

            private void LateUpdate()
            {
                if (fill == null || provider == null) return;
                DayCycleManager manager = provider();
                if (manager == null) return;
                float progress = Mathf.Clamp01(manager.PhaseProgress);
                if (lastProgress >= 0f && progress != 0f && progress != 1f
                    && Mathf.Abs(progress - lastProgress) < ProgressQuantum)
                    return;
                if (lastProgress == progress) return;
                lastProgress = progress;
                fill.anchorMax = new Vector2(progress, 1f);
            }
        }
    }
}
