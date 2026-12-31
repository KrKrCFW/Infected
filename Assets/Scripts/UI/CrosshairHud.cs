using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Crosshair + interaction prompt + Hold [E] progress ring.
    /// Pulls state from the local player's PlayerInteractor and PlayerVentController, so any system
    /// only has to expose state — there are no competing UI writers.
    /// </summary>
    public class CrosshairHud : MonoBehaviour
    {
        [Header("Optional references (auto-built at runtime if left empty)")]
        [SerializeField] private PlayerInteractor interactor;
        [SerializeField] private PlayerVentController ventController;
        [SerializeField] private Image crosshairDot;
        [SerializeField] private ProgressRingGraphic progressRing;
        [SerializeField] private Text primaryText;
        [SerializeField] private Text secondaryText;

        private const float HoldProgressVisibleEpsilon = 0.0001f;

        private static readonly Color IdleDotColor = new Color(1f, 1f, 1f, 0.85f);
        private static readonly Color VentDotColor = new Color(0.78f, 0.55f, 1f, 0.9f);
        private static readonly Color SecondaryPromptColor = new Color(0.86f, 0.62f, 1f, 1f);

        private bool built;

        // Cached local player binding; refs resolved by lookup are dropped when the local player changes.
        private PlayerState boundPlayer;
        private bool interactorBoundByLookup;
        private bool ventBoundByLookup;

        private string lastPrimary;
        private string lastSecondary;
        private float lastRingProgress;
        private bool lastRingVisible;
        private bool hasRingState;
        private const float RebindRetrySeconds = 0.5f;
        private float rebindTimer;

        private void Awake()
        {
            EnsureBuilt();
        }

        private void OnEnable()
        {
            EnsureBuilt();
            BindLocalPlayer(PlayerState.LocalPlayer);
        }

        private void Start()
        {
            BindLocalPlayer(PlayerState.LocalPlayer);
        }

        /// <summary>
        /// Resolves each missing reference independently against the given local player. A swapped or
        /// destroyed local player only clears the references this component resolved itself.
        /// </summary>
        private void BindLocalPlayer(PlayerState player)
        {
            if (!ReferenceEquals(boundPlayer, player))
            {
                if (interactorBoundByLookup) { interactor = null; interactorBoundByLookup = false; }
                if (ventBoundByLookup) { ventController = null; ventBoundByLookup = false; }
                boundPlayer = player;
            }

            if (player == null) return;

            if (interactor == null)
            {
                interactor = player.GetComponent<PlayerInteractor>();
                interactorBoundByLookup = interactor != null;
            }

            if (ventController == null)
            {
                ventController = player.GetComponent<PlayerVentController>();
                ventBoundByLookup = ventController != null;
            }
        }

        private void EnsureBuilt()
        {
            if (built) return;
            built = true;

            if (crosshairDot == null || progressRing == null || primaryText == null || secondaryText == null)
            {
                Transform root = RuntimeUi.GetOrCreateUiRoot(this, "HUDCanvas", 0);

                if (crosshairDot == null)
                {
                    crosshairDot = RuntimeUi.CreateCircleImage(root, "CrosshairDot", IdleDotColor, 6f);
                    RuntimeUi.Place(crosshairDot.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(6f, 6f));
                }

                if (progressRing == null)
                {
                    GameObject ringGo = new GameObject("HoldProgressRing", typeof(RectTransform));
                    ringGo.layer = 5;
                    RectTransform ringRt = (RectTransform)ringGo.transform;
                    ringRt.SetParent(root, false);
                    RuntimeUi.Place(ringRt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(96f, 96f));
                    progressRing = ringGo.AddComponent<ProgressRingGraphic>();
                }

                if (primaryText == null)
                {
                    primaryText = RuntimeUi.CreateText(
                        root, "PromptPrimary", string.Empty, 22, RuntimeUi.TextPrimary, TextAnchor.UpperCenter,
                        new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(760f, 36f), FontStyle.Bold);
                }

                if (secondaryText == null)
                {
                    secondaryText = RuntimeUi.CreateText(
                        root, "PromptSecondary", string.Empty, 18, RuntimeUi.TextMuted, TextAnchor.UpperCenter,
                        new Vector2(0.5f, 0.5f), new Vector2(0.5f, 1f), new Vector2(0f, -104f), new Vector2(760f, 30f));
                }
            }

            // Wired references skip the runtime factory, so raycast hygiene is enforced on both paths.
            if (crosshairDot != null) crosshairDot.raycastTarget = false;
            if (progressRing != null) progressRing.raycastTarget = false;
            if (primaryText != null) primaryText.raycastTarget = false;
            if (secondaryText != null)
            {
                secondaryText.raycastTarget = false;
                secondaryText.color = SecondaryPromptColor;
            }
        }

        private void LateUpdate()
        {
            EnsureBuilt();

            PlayerState local = PlayerState.LocalPlayer;
            // Missing refs are retried on a throttle: a destroyed component stays resolved-as-null,
            // so probing GetComponent every frame would be a permanent per-frame lookup.
            rebindTimer -= Time.unscaledDeltaTime;
            if (!ReferenceEquals(local, boundPlayer) || ((interactor == null || ventController == null) && rebindTimer <= 0f))
            {
                BindLocalPlayer(local);
                rebindTimer = RebindRetrySeconds;
            }

            // Vents take over the crosshair while the player is inside the network.
            if (ventController != null && ventController.IsInVent)
            {
                ApplyText(primaryText, ventController.GetVentPrompt(), ref lastPrimary);
                ApplyText(secondaryText, string.Empty, ref lastSecondary);
                ApplyRing(0f, false);
                ApplyDot(VentDotColor);
                return;
            }

            ApplyDot(IdleDotColor);

            if (interactor == null)
            {
                ApplyText(primaryText, string.Empty, ref lastPrimary);
                ApplyText(secondaryText, string.Empty, ref lastSecondary);
                ApplyRing(0f, false);
                return;
            }

            ApplyText(primaryText, interactor.PrimaryPrompt, ref lastPrimary);
            ApplyText(secondaryText, interactor.SecondaryPrompt, ref lastSecondary);

            // PlayerInteractor.IsHolding is true even with no hold target, so the ring also requires real
            // progress (audit A13 HIGH-1). Idle, blocked, round-over and vent states leave progress at zero.
            bool holding = interactor.IsHolding && interactor.HoldProgress > HoldProgressVisibleEpsilon;
            ApplyRing(holding ? interactor.HoldProgress : 0f, holding);
        }

        private static void ApplyText(Text label, string value, ref string cached)
        {
            if (label == null) return;
            string next = value ?? string.Empty;
            if (string.Equals(cached, next)) return;
            cached = next;
            label.text = next;
        }

        private void ApplyRing(float progress, bool visible)
        {
            if (progressRing == null) return;
            float clamped = visible ? Mathf.Clamp01(progress) : 0f;
            if (hasRingState && visible == lastRingVisible && Mathf.Approximately(clamped, lastRingProgress)) return;
            hasRingState = true;
            lastRingVisible = visible;
            lastRingProgress = clamped;
            progressRing.SetState(clamped, visible);
        }

        private void ApplyDot(Color color)
        {
            if (crosshairDot == null) return;
            if (crosshairDot.color == color) return;
            crosshairDot.color = color;
        }
    }
}
