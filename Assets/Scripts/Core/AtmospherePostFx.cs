using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Built-in render pipeline post effect for the horror atmosphere: subtle bloom on bright surfaces
    /// plus a soft highlight lift so terminals, exit signs, fluorescent tubes and the flashlight hotspot
    /// pop cleanly without washing the frame. A desaturated cool grade, a gentle film grain and chromatic
    /// aberration, and a vignette that tightens as the local player's infection risk climbs or the cycle
    /// hits Night/Meeting. The project ships without URP/PostProcessing, so this rides OnRenderImage on the
    /// gameplay camera in a single blit.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public class AtmospherePostFx : MonoBehaviour
    {
        public const string ShaderResourcePath = "Shaders/AtmospherePostFx";
        public const string ShaderName = "Hidden/Infected/AtmospherePostFx";

        [SerializeField] private Shader shader;

        [Header("Color grade")]
        [SerializeField, Range(0f, 1.5f)] private float saturation = 0.80f;
        [SerializeField, Range(0.5f, 1.5f)] private float contrast = 1.10f;
        [SerializeField] private Color tint = new Color(1.0f, 0.98f, 0.96f, 1f);

        [Header("Shadow / midtone tint (Phase 2 cool horror grade)")]
        // Cool shadows, slightly muted midtones; shadows pull blue, highlights stay barely warm.
        [SerializeField] private Color shadowTint = new Color(0.86f, 0.92f, 1.02f, 1f);
        [SerializeField] private Color midtoneTint = new Color(0.97f, 0.99f, 1.00f, 1f);
        [SerializeField] private Color highlightTint = new Color(1.00f, 0.985f, 0.96f, 1f);

        [Header("Bloom / glow (lights and emissive screens)")]
        [SerializeField, Range(0f, 2f)] private float bloomThreshold = 0.62f;
        [SerializeField, Range(0f, 2f)] private float bloomIntensity = 0.42f;
        [SerializeField, Range(0f, 16f)] private float bloomRadius = 5f;
        // Broad soft glow added around the same brights so light pools into the dark corridors.
        [SerializeField, Range(0f, 2f)] private float highlightLift = 0.30f;
        [SerializeField, Range(0f, 1f)] private float liftRadius = 0.16f;

        [Header("Vignette")]
        [SerializeField, Range(0f, 1f)] private float vignetteIntensity = 0.46f;
        [SerializeField, Range(0f, 1.4f)] private float vignetteInner = 0.52f;
        // How much the vignette drags inward (scaled by the Intensity slider) when risk is maxed / Night.
        [SerializeField, Range(0f, 1f)] private float riskVignetteDrag = 0.55f;
        [SerializeField, Range(0f, 1f)] private float nightVignetteDrag = 0.35f;

        [Header("Lens (Phase 2)")]
        [SerializeField, Range(0f, 0.02f)] private float chromaticAberration = 0.0028f;
        [SerializeField, Range(0f, 0.2f)] private float filmGrain = 0.045f;

        private Material material;
        private PlayerState cachedPlayer;
        private float vignetteBoost;

        private void OnEnable()
        {
            EnsureMaterial();
        }

        private void OnDisable()
        {
            ReleaseMaterial();
        }

        private void OnDestroy()
        {
            ReleaseMaterial();
        }

        private bool EnsureMaterial()
        {
            if (material != null) return true;
            if (shader == null) shader = Resources.Load<Shader>(ShaderResourcePath);
            if (shader == null) shader = Shader.Find(ShaderName);
            if (shader == null || !shader.isSupported) return false;

            material = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            return true;
        }

        private void ReleaseMaterial()
        {
            if (material == null) return;
            if (Application.isPlaying) Destroy(material);
            else DestroyImmediate(material);
            material = null;
        }

        /// <summary>
        /// Resolves the local player once (GameManager is a singleton, so the reference is stable). The
        /// vignette tightens with infection risk and during Night/Meeting — the same clamp that flips when
        /// the flashlight and glowing screens should carry the scene.
        /// </summary>
        private void UpdateDynamicVignette()
        {
            PlayerState player = cachedPlayer != null ? cachedPlayer : PlayerState.LocalPlayer;
            cachedPlayer = player;

            float risk = 0f;
            if (player != null) risk = player.InfectionNormalized;
            if (float.IsNaN(risk) || float.IsInfinity(risk)) risk = 0f;
            risk = Mathf.Clamp01(risk);

            float night = 0f;
            DayCycleManager cycle = DayCycleManager.Instance;
            if (cycle != null)
            {
                GamePhase phase = cycle.CurrentPhase;
                if (phase == GamePhase.Night) night = 1f;
                else if (phase == GamePhase.Meeting) night = 0.55f;
            }

            vignetteBoost = risk * riskVignetteDrag + night * nightVignetteDrag;
            vignetteBoost = Mathf.Clamp01(vignetteBoost);
        }

        private void PushParameters()
        {
            UpdateDynamicVignette();

            material.SetFloat("_Saturation", saturation);
            material.SetFloat("_Contrast", contrast);
            material.SetColor("_Tint", tint);
            material.SetColor("_ShadowTint", shadowTint);
            material.SetColor("_MidtoneTint", midtoneTint);
            material.SetColor("_HighlightTint", highlightTint);
            material.SetFloat("_BloomThreshold", bloomThreshold);
            material.SetFloat("_BloomIntensity", bloomIntensity);
            material.SetFloat("_BloomRadius", bloomRadius);
            material.SetFloat("_HighlightLift", highlightLift);
            material.SetFloat("_LiftRadius", liftRadius);
            material.SetFloat("_VignetteIntensity", vignetteIntensity);
            material.SetFloat("_VignetteInner", vignetteInner);
            material.SetFloat("_VignetteBoost", vignetteBoost);
            material.SetFloat("_Aberration", chromaticAberration);
            material.SetFloat("_GrainIntensity", filmGrain);
        }

        private void OnRenderImage(RenderTexture source, RenderTexture destination)
        {
            if (!EnsureMaterial())
            {
                Graphics.Blit(source, destination);
                return;
            }

            PushParameters();
            Graphics.Blit(source, destination, material);
        }
    }
}