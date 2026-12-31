using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Procedural life for a static Quaternius student mesh (no rig, no blend shapes, no Animator).
    /// Lives on the normalized FBX instance under a bot/LobbyActor "Visual" root so it never fights
    /// BotController, which writes the parent visualRoot's localPosition/localRotation every frame.
    /// Idle: slow breathing bob + gentle pitch/roll sway. Moving: planar speed of motionSource blends
    /// in a stride bob and forward lean. Allocation-free in Update, null-safe when wiring is missing.
    /// </summary>
    [DisallowMultipleComponent]
    public class StudentCharacterVisual : MonoBehaviour
    {
        private const float MaxFrameDelta = 0.333f;
        private const float WalkFullSpeed = 1.4f;

        private static readonly int BaseColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        [Header("Motion source")]
        [Tooltip("Bot/actor root whose planar movement drives the stride blend. Defaults to the parent of this transform.")]
        [SerializeField] private Transform motionSource;

        [Header("Phase")]
        [Tooltip("Per-character phase offset (radians) so a row of students never breathes in lockstep.")]
        [SerializeField] private float phaseOffset;

        [Header("Idle (metres / degrees)")]
        [SerializeField] private float idleBobAmplitude = 0.011f;
        [SerializeField] private float idleBobSpeed = 1.35f;
        [SerializeField] private float idleSwayDegrees = 1.5f;
        [SerializeField] private float idleSwaySpeed = 0.52f;

        [Header("Walk (metres / degrees)")]
        [SerializeField] private float walkBobAmplitude = 0.035f;
        [SerializeField] private float walkBobSpeed = 5.4f;
        [SerializeField] private float walkSwayDegrees = 2.4f;
        [SerializeField] private float walkLeanDegrees = 3.5f;
        [SerializeField] private float walkBlendDamping = 8f;
        [SerializeField] private float moveThreshold = 0.06f;

        private Transform cachedTransform;
        private Vector3 baseLocalPosition;
        private Quaternion baseLocalRotation = Quaternion.identity;
        private Vector3 lastSourcePosition;
        private bool hasLastSourcePosition;
        private float smoothSpeed;
        private float idlePhase;
        private float walkPhase;
        private bool baseCaptured;

        // Optional role tint overrides. Captured lazily on first ApplyTint; never written unless asked.
        private Renderer[] tintRenderers;
        private Color[] tintBaseColors;
        private MaterialPropertyBlock tintBlock;

        public float PlanarSpeed => smoothSpeed;

        private void Awake()
        {
            CacheBase();
        }

        private void OnEnable()
        {
            CacheBase();
            ResetMotionTracking();
            // Re-seed the walk cycle from the per-character offset so re-enabled rigs do not pop in sync.
            walkPhase = phaseOffset * 2.1f;
        }

        private void OnDisable()
        {
            if (!baseCaptured || cachedTransform == null) return;
            cachedTransform.localPosition = baseLocalPosition;
            cachedTransform.localRotation = baseLocalRotation;
            smoothSpeed = 0f;
            hasLastSourcePosition = false;
        }

        private void CacheBase()
        {
            if (cachedTransform == null) cachedTransform = transform;
            if (baseCaptured) return;
            baseLocalPosition = cachedTransform.localPosition;
            baseLocalRotation = cachedTransform.localRotation;
            baseCaptured = true;
        }

        private void ResetMotionTracking()
        {
            Transform source = ResolveSource();
            if (source != null)
            {
                lastSourcePosition = source.position;
                hasLastSourcePosition = true;
            }
            smoothSpeed = 0f;
        }

        private Transform ResolveSource()
        {
            if (motionSource != null) return motionSource;
            return cachedTransform != null ? cachedTransform.parent : null;
        }

        /// <summary>Re-target the transform whose planar movement drives the stride blend.</summary>
        public void SetMotionSource(Transform source)
        {
            motionSource = source;
            hasLastSourcePosition = false;
        }

        /// <summary>Per-character phase offset in radians; also used to stagger the stride cycle.</summary>
        public void SetPhaseOffset(float offset)
        {
            phaseOffset = offset;
            idlePhase = offset;
            walkPhase = offset * 2.1f;
        }

        private void Update()
        {
            if (!baseCaptured) return;

            float dt = Mathf.Min(Time.deltaTime, MaxFrameDelta);
            if (dt <= 0f) return;

            float targetSpeed = 0f;
            Transform source = ResolveSource();
            if (source != null)
            {
                if (!hasLastSourcePosition)
                {
                    lastSourcePosition = source.position;
                    hasLastSourcePosition = true;
                }
                Vector3 delta = source.position - lastSourcePosition;
                delta.y = 0f;
                targetSpeed = delta.magnitude / dt;
                lastSourcePosition = source.position;
                if (targetSpeed < moveThreshold) targetSpeed = 0f;
            }

            float blend = 1f - Mathf.Exp(-Mathf.Max(0.01f, walkBlendDamping) * dt);
            smoothSpeed = Mathf.Lerp(smoothSpeed, targetSpeed, blend);
            float walkWeight = Mathf.Clamp01(smoothSpeed / WalkFullSpeed);

            idlePhase += dt * Mathf.Max(0f, idleBobSpeed);
            if (idlePhase > 1000f) idlePhase -= 1000f;
            float strideSpeed = Mathf.Lerp(Mathf.Max(0.1f, walkBobSpeed * 0.8f), Mathf.Max(0.1f, walkBobSpeed) * 1.55f, walkWeight);
            walkPhase += dt * strideSpeed * walkWeight;
            if (walkPhase > 1000f) walkPhase -= 1000f;

            float breath = Mathf.Sin(idlePhase + phaseOffset);
            float idleY = breath * idleBobAmplitude;
            float idleSway = Mathf.Sin((idlePhase + phaseOffset) * idleSwaySpeed) * idleSwayDegrees;
            float idlePitch = Mathf.Sin((idlePhase + phaseOffset) * idleSwaySpeed * 0.73f + 1.1f) * idleSwayDegrees * 0.55f;

            float stride = Mathf.Sin(walkPhase);
            float walkY = Mathf.Abs(stride) * walkBobAmplitude;
            float walkRoll = stride * walkSwayDegrees;

            float y = Mathf.Lerp(idleY, walkY, walkWeight);
            float roll = Mathf.Lerp(idleSway, walkRoll, walkWeight);
            float pitch = Mathf.Lerp(idlePitch, walkLeanDegrees, walkWeight);

            cachedTransform.localPosition = baseLocalPosition + new Vector3(0f, y, 0f);
            cachedTransform.localRotation = baseLocalRotation * Quaternion.Euler(pitch, 0f, roll);
        }

        /// <summary>
        /// Optional role tint against every renderer under this mesh. Preserves each material's own
        /// albedo by multiplying the captured base colour with the tint, applied through a
        /// MaterialPropertyBlock so no material asset is ever instantiated or modified.
        /// </summary>
        public void ApplyTint(Color tint, float emissionStrength = 0.22f)
        {
            CaptureTintTargets();
            if (tintRenderers == null || tintRenderers.Length == 0) return;
            if (tintBlock == null) tintBlock = new MaterialPropertyBlock();

            Color emission = tint * Mathf.Max(0f, emissionStrength);
            for (int i = 0; i < tintRenderers.Length; i++)
            {
                Renderer part = tintRenderers[i];
                if (part == null) continue;
                Color baseColor = tintBaseColors != null && i < tintBaseColors.Length ? tintBaseColors[i] : Color.white;
                Color lit = new Color(baseColor.r * tint.r, baseColor.g * tint.g, baseColor.b * tint.b, baseColor.a);
                part.GetPropertyBlock(tintBlock);
                tintBlock.SetColor(BaseColorId, lit);
                tintBlock.SetColor(EmissionColorId, emission);
                part.SetPropertyBlock(tintBlock);
            }
        }

        /// <summary>Drop any tint written by ApplyTint so the mesh renders its authored materials again.</summary>
        public void ClearTint()
        {
            if (tintRenderers == null) return;
            for (int i = 0; i < tintRenderers.Length; i++)
            {
                Renderer part = tintRenderers[i];
                if (part == null) continue;
                part.SetPropertyBlock(null);
            }
        }

        private void CaptureTintTargets()
        {
            if (tintRenderers != null) return;
            Renderer[] found = GetComponentsInChildren<Renderer>(true);
            int count = 0;
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null) count++;
            }
            if (count == 0)
            {
                tintRenderers = new Renderer[0];
                return;
            }
            tintRenderers = new Renderer[count];
            tintBaseColors = new Color[count];
            int write = 0;
            for (int i = 0; i < found.Length; i++)
            {
                Renderer part = found[i];
                if (part == null) continue;
                Color baseColor = Color.white;
                Material shared = part.sharedMaterial;
                if (shared != null && shared.HasProperty(BaseColorId))
                {
                    baseColor = shared.GetColor(BaseColorId);
                }
                tintRenderers[write] = part;
                tintBaseColors[write] = baseColor;
                write++;
            }
        }
    }
}
