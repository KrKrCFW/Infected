using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Simple flashlight attached to the camera. Toggle with F.
    /// Lives on the "Flashlight" child under CameraPivot, so the lock and player state are resolved from the
    /// parent player root rather than this GameObject.
    /// </summary>
    public class PlayerFlashlight : MonoBehaviour
    {
        private const int CookieSize = 256;
        private static Texture2D sharedSoftCookie;

        [SerializeField] private Light flashlight;
        [SerializeField] private KeyCode toggleKey = KeyCode.F;
        [SerializeField] private bool startsOn = true;

        [Header("Beam boost (Night legibility)")]
        [Tooltip("Multiplier applied to the authored spotlight intensity on Awake.")]
        [SerializeField] private float brightnessMultiplier = 1.7f;
        [Tooltip("Multiplier applied to the authored spotlight range on Awake.")]
        [SerializeField] private float rangeMultiplier = 1.6f;
        [Tooltip("Minimum outer cone angle (degrees) after the boost.")]
        [SerializeField] private float minSpotAngle = 68f;
        [Tooltip("Minimum inner cone angle (degrees) after the boost.")]
        [SerializeField] private float minInnerSpotAngle = 40f;
        [Tooltip("Slightly cooler/paler tungsten so the beam separates cleanly from the blue moonlight.")]
        [SerializeField] private Color boostedColor = new Color(1f, 0.94f, 0.82f);

        private PlayerControlLock controlLock;
        private PlayerState playerState;
        private bool beamBoosted;

        private void Awake()
        {
            if (flashlight == null) flashlight = GetComponentInChildren<Light>(true);
            if (flashlight != null && flashlight.cookie == null) flashlight.cookie = GetOrCreateSoftCookie();
            ApplyBeamBoost();
            ResolveOwners();
        }

        /// <summary>
        /// Boosts the authored spot light once on Awake so the cone reaches across rooms and cuts
        /// through the Night moonlight/fog; serialized fields let the scene keep its base values.
        /// </summary>
        private void ApplyBeamBoost()
        {
            if (beamBoosted || flashlight == null) return;
            beamBoosted = true;
            if (brightnessMultiplier > 0f) flashlight.intensity *= brightnessMultiplier;
            if (rangeMultiplier > 0f) flashlight.range *= rangeMultiplier;
            flashlight.spotAngle = Mathf.Clamp(Mathf.Max(flashlight.spotAngle, minSpotAngle), 1f, 179f);
            if (flashlight.innerSpotAngle > 0f)
            {
                flashlight.innerSpotAngle = Mathf.Clamp(Mathf.Max(flashlight.innerSpotAngle, minInnerSpotAngle), 1f, flashlight.spotAngle - 1f);
            }
            flashlight.color = boostedColor;
        }

        /// <summary>
        /// Procedural radial cookie: bright hot centre falling off smoothly to zero at the rim, so the
        /// spot light loses its hard circular edge. Shared across instances; alpha drives the cookie.
        /// Phase 2: a softer penumbra, an inner hotspot ring that reads as the lamp filament/reflector,
        /// a warmer tungsten tint (red edge is slightly dimmer than the cool penumbra) and a faint
        /// close-range bounce feel via a subtle mid-radius lift.
        /// </summary>
        private static Texture2D GetOrCreateSoftCookie()
        {
            if (sharedSoftCookie != null) return sharedSoftCookie;

            Texture2D tex = new Texture2D(CookieSize, CookieSize, TextureFormat.RGBA32, false)
            {
                name = "FlashlightSoftCookie",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            Color[] pixels = new Color[CookieSize * CookieSize];
            for (int y = 0; y < CookieSize; y++)
            {
                float ny = ((y + 0.5f) / CookieSize) * 2f - 1f;
                for (int x = 0; x < CookieSize; x++)
                {
                    float nx = ((x + 0.5f) / CookieSize) * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);

                    // Softer penumbra: fade begins earlier and runs longer toward the rim.
                    float edge = Mathf.SmoothStep(1f, 0f, Mathf.InverseLerp(0.30f, 1.0f, r));
                    float penumbra = Mathf.Pow(Mathf.Clamp01(1f - r), 1.18f);

                    // Inner hotspot ring just outside the core: the reflector edge / filament glow.
                    float hotspot = Mathf.Exp(-Mathf.Pow((r - 0.22f) / 0.10f, 2f)) * 0.10f;

                    // Faint mid-radius lift for a close-range bounce feel (the beam floods the near floor).
                    float bounce = Mathf.Exp(-Mathf.Pow((r - 0.55f) / 0.28f, 2f)) * 0.05f;

                    // Warm tungsten core cooling toward the rim.
                    float warm = Mathf.Clamp01(1f - r * 0.9f);
                    float hot = Mathf.Clamp01(0.74f + 0.26f * penumbra + hotspot + bounce);

                    // RGB ratio leans warm at the core, neutral-cool at the penumbra.
                    float rCore = hot * (1f + 0.06f * warm);
                    float gCore = hot;
                    float bCore = hot * (0.90f + 0.10f * (1f - warm));
                    pixels[y * CookieSize + x] = new Color(rCore, gCore, bCore, edge);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, true);
            sharedSoftCookie = tex;
            return sharedSoftCookie;
        }

        private void Start()
        {
            if (flashlight != null) flashlight.enabled = startsOn;
        }

        /// <summary>Caches the owning player's lock/state from the hierarchy (player root), tolerating unwired scenes.</summary>
        private void ResolveOwners()
        {
            controlLock = GetComponentInParent<PlayerControlLock>(true);
            playerState = GetComponentInParent<PlayerState>(true);
        }

        private void Update()
        {
            if (flashlight == null) return;
            if (!Input.GetKeyDown(toggleKey)) return;

            // Late/spawned rig safety: only retry resolution on a key press, never every frame.
            if (controlLock == null || playerState == null) ResolveOwners();

            if (controlLock != null && controlLock.AnyLocked) return;
            if (GameManager.Instance != null && GameManager.Instance.IsRoundOver) return;
            if (playerState != null && !playerState.IsAlive) return;
            if (Cursor.lockState != CursorLockMode.Locked) return;

            flashlight.enabled = !flashlight.enabled;
            Sfx.Play(SfxId.FlashlightClick, 1f, flashlight.enabled ? 1.08f : 0.94f);
        }
    }
}
