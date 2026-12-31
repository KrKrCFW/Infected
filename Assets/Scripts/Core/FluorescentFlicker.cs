using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Procedural fluorescent fixture behaviour for the horror mood. Each fixture is steady-dim, periodically
    /// fluttering, or fully dead. Drives the diffuser renderer's emission through a per-instance property block
    /// (so the shared fixture material is never mutated) and fades an optional point light to match. Purely
    /// visual — it never touches colliders, navigation or gameplay state.
    /// </summary>
    public class FluorescentFlicker : MonoBehaviour
    {
        public enum TubeState
        {
            Steady = 0,
            Flicker = 1,
            Dead = 2
        }

        [SerializeField] private Renderer diffuser;
        [SerializeField] private Light lamp;

        [Header("State")]
        [SerializeField] private TubeState state = TubeState.Steady;

        [Header("Glow")]
        [SerializeField] private Color glowColor = new Color(1f, 0.92f, 0.78f);
        [SerializeField, Range(0f, 3f)] private float hdrScale = 1.25f;
        [SerializeField, Range(0f, 1f)] private float baseBrightness = 1f;
        // A dead tube keeps a faint residual so it reads as burnt-out rather than missing geometry.
        [SerializeField, Range(0f, 1f)] private float deadResidual = 0.045f;

        [Header("Flicker")]
        [SerializeField, Range(0.02f, 0.4f)] private float flickerInterval = 0.085f;
        [SerializeField, Range(0f, 1f)] private float blackoutChance = 0.32f;
        [SerializeField, Range(0f, 1f)] private float blackoutDepth = 0.82f;

        private MaterialPropertyBlock block;
        private int emissionColorId;
        private float currentBrightness;
        private float targetBrightness;
        private float flickerTimer;
        private float lampBaseIntensity;

        private void Awake()
        {
            emissionColorId = Shader.PropertyToID("_EmissionColor");
            block = new MaterialPropertyBlock();
            if (lamp != null) lampBaseIntensity = lamp.intensity;

            if (state != TubeState.Flicker)
            {
                targetBrightness = state == TubeState.Dead ? deadResidual : baseBrightness;
            }
            else
            {
                targetBrightness = baseBrightness;
            }
            currentBrightness = targetBrightness;
            ApplyBrightness();
        }

        private void Update()
        {
            if (state != TubeState.Flicker) return;
            FlickerTick();
        }

        private void FlickerTick()
        {
            flickerTimer -= Time.deltaTime;
            if (flickerTimer > 0f) return;

            flickerTimer = flickerInterval * (0.7f + 0.6f * Random.value);
            // Occasional blackout dips; otherwise a jittery re-strike around the dimmed level.
            if (Random.value < blackoutChance)
            {
                targetBrightness = baseBrightness * (1f - blackoutDepth);
            }
            else
            {
                targetBrightness = baseBrightness * (0.5f + 0.5f * Random.value);
            }
            currentBrightness = targetBrightness;
            ApplyBrightness();
        }

        private void ApplyBrightness()
        {
            if (diffuser != null)
            {
                Color emission = glowColor * (hdrScale * currentBrightness);
                diffuser.GetPropertyBlock(block);
                block.SetColor(emissionColorId, emission);
                diffuser.SetPropertyBlock(block);
            }
            if (lamp != null)
            {
                lamp.intensity = lampBaseIntensity * Mathf.Max(currentBrightness, deadResidual);
            }
        }
    }
}