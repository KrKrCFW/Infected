using System.Collections.Generic;
using UnityEngine;

namespace Infected
{
    /// <summary>
    /// Classmate mechanics: harmless fun props (bonk with zero damage), gradual infection weakness
    /// (cough + heavy sway) and the eliminated Zombie-Ghost state (ghost tint, float, hum, glide).
    /// Runs two ways:
    ///  - Standalone: drop on a capsule in an empty scene; it builds its own camera, motor and look.
    ///  - Attached (auto-added by <see cref="FirstPersonController"/> on the real player): it reuses the
    ///    main camera and CharacterController, follows <see cref="PlayerState"/> role/infection changes
    ///    for weakness and the ghost state, and only drives the camera feel (bob/sway/shake/FOV), the
    ///    held prop, audio and role visuals.
    /// LMB swing, 1-4 / wheel cycle prop. Standalone debug keys: F7 infect, F8 eliminate/restore.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class ClassmateMechanicsPrototype : MonoBehaviour
    {
        // ------------------------------------------------------------------ Tunables
        [Header("Movement")]
        [Tooltip("Flat walk speed (m/s).")] public float WALK_SPEED = 4.2f;
        [Tooltip("Sprint speed (m/s).")] public float SPRINT_SPEED = 6.0f;
        [Tooltip("Crouch speed (m/s).")] public float CROUCH_SPEED = 2.0f;
        [Tooltip("Gravity (m/s², negative).")] public float GRAVITY = -19.6f;
        [Tooltip("Jump height (m).")] public float JUMP_HEIGHT = 0.85f;
        [Tooltip("Grace window after leaving the ground a jump still fires (s).")] public float COYOTE_TIME = 0.10f;
        [Tooltip("How fast planar velocity reaches wish velocity on the ground (m/s²).")] public float GROUND_ACCEL = 60f;
        [Tooltip("How fast planar velocity bleeds to zero on the ground with no input (m/s²).")] public float GROUND_DECEL = 75f;
        [Tooltip("Ground acceleration while airborne (m/s²).")] public float AIR_ACCEL = 30f;
        [Tooltip("Planar deceleration while airborne with no input (m/s²).")] public float AIR_DECEL = 12f;
        [Tooltip("Mouse look sensitivity (deg per raw axis unit).")] public float MOUSE_SENSITIVITY = 2.1f;
        [Tooltip("Look pitch clamp (deg).")] public float PITCH_LIMIT = 85f;
        [Tooltip("Vertical eye offset when standing (m).")] public float EYE_STAND_HEIGHT = 1.6f;
        [Tooltip("Vertical eye offset when crouched (m).")] public float EYE_CROUCH_HEIGHT = 0.9f;
        [Tooltip("Crouch smooth lerp speed. 0 disables smoothing.")] public float CROUCH_LERP_SPEED = 10f;
        [Tooltip("Base camera field of view (degrees, standalone mode).")] public float CAMERA_FOV = 75f;
        [Tooltip("Ghost planar glide rate scale applied to FirstPersonController accel/decel (1 = normal).")] public float GHOST_GLIDE_RATE_SCALE = 0.15f;

        [Header("Held Prop")]
        [Tooltip("Prop names shown in the OnGUI readout.")] public string[] PROP_NAMES = { "BaseballBat", "RubberChicken", "FoamHammer", "Textbook" };
        [Tooltip("Local forward distance of the prop in front of the camera (m).")] public float PROP_FORWARD = 0.45f;
        [Tooltip("Local distance of the prop below the camera centre (m).")] public float PROP_DOWN = -0.22f;
        [Tooltip("Max world distance a swing hits within (m).")] public float BONK_RANGE = 1.6f;
        [Tooltip("Min seconds between swings.")] public float BONK_COOLDOWN = 0.42f;
        [Tooltip("Knockback impulse applied to the bonked target (m/s).")] public float BONK_KNOCKBACK = 6.5f;
        [Tooltip("Bonked target rotational spin (deg/s) applied for the spin duration.")] public float BONK_SPIN = 1150f;
        [Tooltip("Seconds of spin decay after a bonk.")] public float BONK_SPIN_TIME = 0.85f;
        [Tooltip("Volume of procedural bonk sounds.")] public float BONK_VOLUME = 1f;
        [Tooltip("Random pitch jitter applied to each bonk one-shot.")] public float BONK_PITCH_JITTER = 0.14f;

        [Header("Bonk Feedback")]
        [Tooltip("Freeze-frame duration on a successful bonk hit (seconds, unscaled). 0 = off.")] public float HITSTOP_TIME = 0.085f;
        [Tooltip("Camera shake rotation amplitude on a hit (degrees).")] public float SCREEN_SHAKE_STRENGTH = 3.6f;
        [Tooltip("Camera shake positional amplitude on a hit (m).")] public float SCREEN_SHAKE_POS = 0.075f;
        [Tooltip("Seconds the hit screen-shake lasts.")] public float SCREEN_SHAKE_DURATION = 0.26f;
        [Tooltip("Field-of-view kick on a hit (degrees added briefly).")] public float FOV_KICK = 10f;
        [Tooltip("How fast the FOV kick settles back (unscaled).")] public float FOV_KICK_DECAY = 7f;
        [Tooltip("World-space pop text per prop kind (Bat, Chicken, Hammer, Textbook).")] public string[] BONK_POP_TEXTS = { "BONK!", "SQUEAK!", "BOING!", "WHACK!" };
        [Tooltip("World-space pop text colours per prop kind.")] public Color[] BONK_POP_COLORS = { new Color(1f, 0.62f, 0.15f), new Color(1f, 0.95f, 0.3f), new Color(0.4f, 0.9f, 1f), new Color(1f, 1f, 1f) };
        [Tooltip("World-space pop rise height (m).")] public float BONK_POP_RISE = 0.9f;
        [Tooltip("World-space pop lifetime (seconds).")] public float BONK_POP_DURATION = 0.82f;
        [Tooltip("World-space pop base scale.")] public float BONK_POP_SCALE = 0.62f;
        [Tooltip("Target scale punch amplitude on hit (0 = none).")] public float TARGET_POP_SCALE = 0.28f;
        [Tooltip("Target scale punch duration (seconds).")] public float TARGET_POP_TIME = 0.34f;

        [Header("Infection Weakness")]
        [Tooltip("Weakness grows 0..1 at this rate while infected (per second).")] public float WEAKNESS_RATE_PER_SECOND = 0.042f;
        [Tooltip("Multiplier applied to movement speeds at full weakness (1 = none).")] public float MIN_SPEED_MULTIPLIER = 0.45f;
        [Tooltip("Multiplier applied to jump height at full weakness (1 = none).")] public float MIN_JUMP_MULTIPLIER = 0.55f;
        [Tooltip("Seconds between an idle/cough event while infected and weak.")] public float COUGH_INTERVAL = 7.5f;
        [Tooltip("Weakness level (0..1) above which coughing starts.")] public float WEAK_COUGH_THRESHOLD = 0.35f;
        [Tooltip("Volume of the procedural cough sound.")] public float COUGH_VOLUME = 0.85f;
        [Tooltip("Head-bob amplitude at full weakness (m).")] public float WEAK_BOB_AMOUNT = 0.06f;
        [Tooltip("Weary bob speed at full weakness (rad/s).")] public float WEAK_BOB_SPEED = 2.2f;
        [Tooltip("Camera roll sway amplitude at full weakness (degrees).")] public float WEAK_SWAY_ROLL = 2.6f;
        [Tooltip("Camera lateral sway amplitude at full weakness (m).")] public float WEAK_SWAY_POS = 0.028f;
        [Tooltip("Weakness per second gained from pre-infection InfectionRisk (0..1 normalized). Set 0 to only weaken once Infected.")] public float RISK_WEAKNESS_RATE = 0.42f;

        [Header("Zombie-Ghost")]
        [Tooltip("Gravity multiplier applied while a ghost (lower = floatier).")] public float GHOST_GRAVITY_MULTIPLIER = 0.25f;
        [Tooltip("Opacity of the ghost material (0..1).")] public float GHOST_ALPHA = 0.55f;
        [Tooltip("Ghost sideways drift sway rate (m/s of camera drift).")] public float GHOST_DRIFT_SPEED = 0.35f;
        [Tooltip("Ghost drift bob amplitude (m).")] public float GHOST_BOB_AMOUNT = 0.18f;
        [Tooltip("Ghost drift bob frequency (Hz).")] public float GHOST_BOB_FREQUENCY = 1.6f;
        [Tooltip("Ghost planar glide acceleration (m/s², standalone mode). Low = floaty, smooth drift.")] public float GHOST_GLIDE_ACCEL = 6f;
        [Tooltip("Ghost planar glide deceleration (m/s², standalone mode). Low = keeps drifting.")] public float GHOST_GLIDE_DECEL = 3f;
        [Tooltip("Volume of the looping eerie ghost hum.")] public float GHOST_HUM_VOLUME = 0.35f;
        [Tooltip("How fast the ghost hum fades in/out.")] public float GHOST_HUM_FADE = 1.2f;

        [Header("Debug Keys (standalone)")]
        [Tooltip("Toggle infected state.")] public KeyCode INFECT_KEY = KeyCode.F7;
        [Tooltip("Toggle eliminated (zombie-ghost) state.")] public KeyCode ELIMINATE_KEY = KeyCode.F8;

        // ------------------------------------------------------------------ State
        public enum MechaRole { Healthy, Infected, EliminatedGhost }
        private MechaRole role = MechaRole.Healthy;

        private bool attachedMode;
        private FirstPersonController firstPerson;
        private PlayerState playerState;

        private CharacterController controller;
        private Transform camTransform;
        private GameObject camHolder;
        private Camera cam;
        private float baseFov = 75f;

        private AudioSource sfxSource;
        private AudioSource ghostSource;
        private AudioClip[] bonkClips = new AudioClip[0];
        // Imported comedic variants per prop kind (bat, chicken, hammer); shared Resources assets, never destroyed.
        private AudioClip[][] bonkVariants = new AudioClip[0][];
        // Tracks which bonk slots/cough are procedural fallbacks we own and must destroy (imported WAVs are shared).
        private bool[] bonkClipsOwned = new bool[0];
        private AudioClip coughClip;
        private bool coughClipOwned;
        private AudioClip ghostHumClip;

        private float yaw;
        private float pitch;
        private float verticalVelocity;
        private Vector3 planarVelocity = Vector3.zero;
        private float coyoteTimer;
        private float jumpBufferTimer;

        private bool crouching;
        private float eyeHeight = 1.6f;

        private int propIndex;
        private GameObject prop;
        private readonly List<Material> propMaterials = new List<Material>();
        private float bonkCooldownTimer;
        private Quaternion propRestRotation;
        private Vector3 propRestPosition;

        // Swing timeline + feel state.
        private const float SwingWindup = 0.075f;
        private const float SwingStrike = 0.085f;
        private const float SwingTotal = 0.30f;
        private bool swinging;
        private bool swingHitDone;
        private float swingElapsed;
        private float idlePhase;
        private float hitKick;
        private bool emptyHanded;

        private float weakness;
        private float coughTimer;

        private Material ghostMaterial;
        private Color ghostBase;
        private bool ghostApplied;
        private float ghostBobPhase;

        // Feedback state.
        private float hitstopTimer;
        private float timeScaleBeforeHitstop = 1f;
        private float shakeTimer;
        private float shakeStrength;
        private float shakeDuration;
        private float fovKick;
        private float bobTimer;
        private float bobStrength;

        // Speed/jump multipliers by state (read by FirstPersonController when attached).
        private float MoveSpeedMul => crouching ? 1f : (1f - MIN_SPEED_MULTIPLIER * weakness);
        private float SprintSpeedMul => 1f - MIN_SPEED_MULTIPLIER * weakness;
        private float JumpMul => 1f - MIN_JUMP_MULTIPLIER * weakness;

        public MechaRole Role => role;
        /// <summary>0 (healthy) .. 1 (fully weak). Drives movement, jump, cough and camera sway.</summary>
        public float Weakness => weakness;
        public string HeldPropName => prop != null ? prop.name : "None";
        public bool IsGhost => role == MechaRole.EliminatedGhost;
        /// <summary>Multiplier for walk/sprint speed from weakness (1 = none). Used by FirstPersonController.</summary>
        public float SpeedMultiplier => SprintSpeedMul;
        /// <summary>Multiplier for jump height from weakness (1 = none). Used by FirstPersonController.</summary>
        public float JumpMultiplier => JumpMul;
        /// <summary>Gravity multiplier for the ghost float (1 = normal). Used by FirstPersonController.</summary>
        public float GravityMultiplier => role == MechaRole.EliminatedGhost ? GHOST_GRAVITY_MULTIPLIER : 1f;
        /// <summary>Accel/decel scale while ghosting (1 = normal). Used by FirstPersonController.</summary>
        public float GlideRateScale => role == MechaRole.EliminatedGhost ? GHOST_GLIDE_RATE_SCALE : 1f;

        /// <summary>
        /// Switches this classmate to the Infected role: Weakness climbs from 0 to 1 over time at
        /// <see cref="WEAKNESS_RATE_PER_SECOND"/>, reducing walk/sprint/jump, and starts the cough +
        /// heavy-sway feedback once above <see cref="WEAK_COUGH_THRESHOLD"/>.
        /// Integration: in attached mode this is driven automatically from
        /// <c>PlayerState.RoleChanged</c> (Role == Infected) and InfectionRisk; call it manually from
        /// any other infection path (e.g. <c>ProximityInfection</c> or an authority callback).
        /// </summary>
        public void ApplyInfection() => SetRole(MechaRole.Infected);

        /// <summary>
        /// Switches this classmate to the eliminated Zombie-Ghost state: semi-transparent greenish
        /// material override, triggers instead of blocking colliders, low-gravity float + hum, and smooth
        /// glide movement. Does NOT deactivate the GameObject — the ghost stays visible and roaming.
        /// Integration: in attached mode this is driven automatically from <c>PlayerState.RoleChanged</c>
        /// when Role == Exiled (see PlayerState.SetRole). Call <c>Heal()</c> to restore on round reset.
        /// </summary>
        public void Eliminate() => SetRole(MechaRole.EliminatedGhost);

        /// <summary>Returns to the Healthy role: clears weakness, restores visuals and collisions. Call on round reset/respawn.</summary>
        public void Heal() => SetRole(MechaRole.Healthy);

        /// <summary>
        /// Equips the harmless prop at <paramref name="index"/> (index into <see cref="PROP_NAMES"/>;
        /// negative and out-of-range values wrap, so <c>-1</c> goes to the last prop). Recreates the
        /// first-person prop viewmodel and its per-prop bonk sound/pop. Zero damage in every case.
        /// Integration: attached mode wires keys 1-4 and the scroll wheel to this automatically; call
        /// <c>EquipItem(index)</c> directly from an inventory/slot system if you replace that input.
        /// </summary>
        public void EquipItem(int index)
        {
            if (PROP_NAMES.Length == 0) return;
            int next = ((index % PROP_NAMES.Length) + PROP_NAMES.Length) % PROP_NAMES.Length;
            if (next == propIndex && prop != null) return;
            propIndex = next;
            CreateProp(propIndex);
        }

        private void Awake()
        {
            firstPerson = GetComponent<FirstPersonController>();
            attachedMode = firstPerson != null;
            controller = GetComponent<CharacterController>();

            if (attachedMode)
            {
                // Reuse the real player's camera rig; the FirstPersonController keeps look/movement.
                playerState = GetComponent<PlayerState>();
                camHolder = firstPerson.CameraPivot != null ? firstPerson.CameraPivot.gameObject : null;
                cam = firstPerson.PlayerCamera;
                camTransform = cam != null ? cam.transform : null;
                baseFov = Mathf.Clamp(GameSettings.FieldOfView, GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView);
            }
            else
            {
                camHolder = new GameObject("FirstPersonCameraRig");
                camHolder.transform.SetParent(transform, false);
                camHolder.transform.localPosition = Vector3.zero;
                camHolder.transform.localRotation = Quaternion.identity;

                cam = camHolder.AddComponent<Camera>();
                cam.nearClipPlane = 0.05f;
                cam.farClipPlane = 500f;
                cam.fieldOfView = CAMERA_FOV;
                camHolder.AddComponent<AudioListener>();
                camTransform = cam.transform;
                baseFov = CAMERA_FOV;
            }

            sfxSource = gameObject.AddComponent<AudioSource>();
            sfxSource.playOnAwake = false;
            sfxSource.spatialBlend = 0f;
            sfxSource.loop = false;

            ghostSource = gameObject.AddComponent<AudioSource>();
            ghostSource.playOnAwake = false;
            ghostSource.spatialBlend = 0f;
            ghostSource.loop = true;
            ghostSource.volume = 0f;

            BuildAudioClips();

            eyeHeight = EYE_STAND_HEIGHT;
            CreateProp(propIndex);
            BuildGhostMaterial();
        }

        private void OnEnable()
        {
            if (attachedMode && playerState != null)
            {
                playerState.RoleChanged += HandlePlayerRoleChanged;
                SyncRoleFromPlayerState();
            }
        }

        private void OnDisable()
        {
            if (playerState != null) playerState.RoleChanged -= HandlePlayerRoleChanged;
            RestoreHitstop();
        }

        private void OnDestroy()
        {
            RestoreHitstop();
            if (ghostMaterial != null) Destroy(ghostMaterial);
            if (prop != null) Destroy(prop);
            for (int i = 0; i < propMaterials.Count; i++) if (propMaterials[i] != null) Destroy(propMaterials[i]);
            propMaterials.Clear();
            if (bonkClips != null)
            {
                for (int i = 0; i < bonkClips.Length; i++)
                {
                    if (bonkClips[i] != null && bonkClipsOwned != null && i < bonkClipsOwned.Length && bonkClipsOwned[i]) Destroy(bonkClips[i]);
                }
            }
            if (coughClip != null && coughClipOwned) Destroy(coughClip);
            if (ghostHumClip != null) Destroy(ghostHumClip);
        }

        private void Start()
        {
            if (attachedMode) return; // FirstPersonController owns cursor lock
            Cursor.lockState = CursorLockMode.Locked;
            Cursor.visible = false;
        }

        private void HandlePlayerRoleChanged(PlayerState state, PlayerRole previous, PlayerRole next)
        {
            SyncRoleFromPlayerState();
        }

        private void SyncRoleFromPlayerState()
        {
            if (playerState == null) return;
            switch (playerState.Role)
            {
                case PlayerRole.Exiled:
                    Eliminate();
                    break;
                case PlayerRole.Infected:
                    ApplyInfection();
                    break;
                default:
                    Heal();
                    break;
            }
        }

        // ------------------------------------------------------------------ Prop viewmodel
        private void CreateProp(int index)
        {
            if (prop != null) Destroy(prop);
            for (int i = 0; i < propMaterials.Count; i++) if (propMaterials[i] != null) Destroy(propMaterials[i]);
            propMaterials.Clear();
            if (camTransform == null) return;

            int kind = PROP_NAMES.Length > 0 ? index % 4 : -1;
            emptyHanded = false;
            string propName = PROP_NAMES.Length > 0 ? PROP_NAMES[Mathf.Clamp(index, 0, PROP_NAMES.Length - 1)] : "Hands";
            bool isNone = string.IsNullOrEmpty(propName) || string.Equals(propName, "None", System.StringComparison.OrdinalIgnoreCase) || string.Equals(propName, "Hands", System.StringComparison.OrdinalIgnoreCase);
            prop = new GameObject(isNone ? "Hands" : propName);
            prop.transform.SetParent(camTransform, false);

            // Per-item viewmodel rest pose (camera-local). Tuned so each prop reads clearly in the lower-right
            // without touching the near plane; the textbook is centred for a two-handed read.
            switch (kind)
            {
                case 1: propRestPosition = new Vector3(0.235f, -0.205f, 0.41f); propRestRotation = Quaternion.Euler(-4f, 18f, 8f); break;
                case 2: propRestPosition = new Vector3(0.250f, -0.215f, 0.42f); propRestRotation = Quaternion.Euler(-8f, -16f, -14f); break;
                case 3: propRestPosition = new Vector3(0.120f, -0.205f, 0.44f); propRestRotation = Quaternion.Euler(-12f, 14f, -8f); break;
                default: propRestPosition = new Vector3(0.255f, -0.235f, 0.43f); propRestRotation = Quaternion.Euler(-6f, -14f, -24f); break;
            }
            if (isNone)
            {
                emptyHanded = true;
                kind = -1;
                propRestPosition = new Vector3(0f, -0.19f, 0.42f);
                propRestRotation = Quaternion.Euler(-4f, 0f, 0f);
            }
            prop.transform.localPosition = propRestPosition;
            prop.transform.localRotation = propRestRotation;

            switch (kind)
            {
                case 0: BuildBaseballBat(); break;
                case 1: BuildRubberChicken(); break;
                case 2: BuildFoamHammer(); break;
                case 3: BuildTextbook(); break;
                default: kind = -1; break;
            }

            BuildHands(kind);
            swinging = false;
            swingElapsed = 0f;
            swingHitDone = false;
            idlePhase = 0f;
        }

        private Material CreateViewMaterial(Color color, float metallic = 0f, float smoothness = 0.3f)
        {
            Material mat = new Material(Shader.Find("Standard"));
            mat.color = color;
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Glossiness", smoothness);
            propMaterials.Add(mat);
            return mat;
        }

        private Transform AddHandPrimitive(Transform parent, PrimitiveType type, Vector3 localPos, Quaternion localRot, Vector3 localScale, Material mat)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            Collider col = part.GetComponent<Collider>();
            if (col != null) col.enabled = false; // viewmodel only; the raycast does the bonk
            part.transform.SetParent(parent, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = localRot;
            part.transform.localScale = localScale;
            MeshRenderer mr = part.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return part.transform;
        }

        /// <summary>
        /// Builds stylized low-poly first-person hands as children of the prop root: a holding right hand and
        /// a supporting left hand placed at each item's grip points, both with school-blazer sleeves. Empty
        /// hands (kind &lt; 0) get a lower-left / lower-right idle pair that breathes through UpdateProp sway.
        /// </summary>
        private void BuildHands(int kind)
        {
            if (prop == null) return;
            GameObject hands = new GameObject("FP_Hands");
            hands.transform.SetParent(prop.transform, false);

            Material skin = CreateViewMaterial(new Color(0.87f, 0.66f, 0.52f), 0f, 0.32f);
            Material sleeve = CreateViewMaterial(new Color(0.11f, 0.16f, 0.29f), 0f, 0.25f);
            Material cuff = CreateViewMaterial(new Color(0.86f, 0.86f, 0.82f), 0f, 0.3f);
            Material nail = CreateViewMaterial(new Color(0.93f, 0.80f, 0.70f), 0f, 0.45f);

            Vector3 rightGrip;
            Vector3 leftGrip;
            Vector3 rightDir;
            Vector3 leftDir;
            bool rightWrap;
            bool leftWrap;
            switch (kind)
            {
                case 0: // BaseballBat: two-handed grip at the knob / lower handle (+Y length).
                    rightGrip = new Vector3(0.005f, -0.135f, 0.015f);
                    leftGrip = new Vector3(0f, -0.245f, 0.015f);
                    rightDir = new Vector3(0.20f, -0.30f, -0.55f);
                    leftDir = new Vector3(-0.20f, -0.34f, -0.50f);
                    rightWrap = true; leftWrap = true;
                    break;
                case 1: // RubberChicken: right on the body, left cradling the belly, beak forward (+Z).
                    rightGrip = new Vector3(0.045f, -0.030f, -0.005f);
                    leftGrip = new Vector3(-0.050f, -0.075f, 0.005f);
                    rightDir = new Vector3(0.20f, -0.32f, -0.52f);
                    leftDir = new Vector3(-0.18f, -0.34f, -0.50f);
                    rightWrap = true; leftWrap = true;
                    break;
                case 2: // FoamHammer: two hands stacked on the handle, head along local X.
                    rightGrip = new Vector3(0f, -0.085f, 0f);
                    leftGrip = new Vector3(0f, -0.165f, 0.005f);
                    rightDir = new Vector3(0.20f, -0.30f, -0.55f);
                    leftDir = new Vector3(-0.18f, -0.34f, -0.50f);
                    rightWrap = true; leftWrap = true;
                    break;
                case 3: // Textbook: both hands on the lower side edges, fingers over the cover.
                    rightGrip = new Vector3(0.125f, -0.105f, 0.015f);
                    leftGrip = new Vector3(-0.125f, -0.105f, 0.015f);
                    rightDir = new Vector3(0.16f, -0.30f, -0.52f);
                    leftDir = new Vector3(-0.16f, -0.30f, -0.52f);
                    rightWrap = false; leftWrap = false;
                    break;
                default: // Empty-handed idle pair.
                    rightGrip = new Vector3(0.165f, -0.105f, 0f);
                    leftGrip = new Vector3(-0.165f, -0.105f, 0f);
                    rightDir = new Vector3(0.18f, -0.34f, -0.52f);
                    leftDir = new Vector3(-0.18f, -0.34f, -0.52f);
                    rightWrap = false; leftWrap = false;
                    break;
            }

            BuildHand(hands.transform, true, rightGrip, rightDir, rightWrap, skin, sleeve, cuff, nail);
            BuildHand(hands.transform, false, leftGrip, leftDir, leftWrap, skin, sleeve, cuff, nail);
        }

        private void BuildHand(Transform parent, bool right, Vector3 grip, Vector3 forearmDir, bool wrap,
            Material skin, Material sleeve, Material cuff, Material nail)
        {
            Transform hand = new GameObject(right ? "RightHand" : "LeftHand").transform;
            hand.SetParent(parent, false);
            hand.localPosition = grip;
            float side = right ? 1f : -1f;

            // Palm.
            AddHandPrimitive(hand, PrimitiveType.Sphere, Vector3.zero, Quaternion.Euler(0f, 0f, side * -12f), new Vector3(0.082f, 0.098f, 0.078f), skin);

            // Four fingers wrapping (grip) or pressing flat (support / textbook / empty).
            for (int i = 0; i < 4; i++)
            {
                float fy = 0.034f - i * 0.023f;
                Vector3 fpos = wrap
                    ? new Vector3(side * -0.012f, fy, 0.038f)
                    : new Vector3(side * 0.018f, fy, 0.034f);
                Quaternion frot = wrap
                    ? Quaternion.Euler(18f, side * -18f, side * 8f)
                    : Quaternion.Euler(-10f, 0f, side * -6f);
                AddHandPrimitive(hand, PrimitiveType.Cube, fpos, frot, new Vector3(0.020f, 0.020f, 0.060f), skin);
                AddHandPrimitive(hand, PrimitiveType.Sphere, fpos + new Vector3(0f, 0f, 0.028f), Quaternion.identity, new Vector3(0.020f, 0.020f, 0.022f), nail);
            }

            // Thumb along the top/side of the grip.
            AddHandPrimitive(hand, PrimitiveType.Cube, new Vector3(side * 0.038f, 0.022f, 0.012f), Quaternion.Euler(20f, side * 32f, side * 20f), new Vector3(0.022f, 0.056f, 0.024f), skin);

            // Forearm skin -> cuff -> blazer sleeve, running away from the camera toward the elbow.
            Vector3 dir = forearmDir.sqrMagnitude > 0.001f ? forearmDir.normalized : new Vector3(side * 0.3f, -0.6f, -0.7f).normalized;
            Quaternion armRot = Quaternion.FromToRotation(Vector3.up, dir);
            AddHandPrimitive(hand, PrimitiveType.Cylinder, dir * 0.065f, armRot, new Vector3(0.058f, 0.075f, 0.058f), skin);
            AddHandPrimitive(hand, PrimitiveType.Cylinder, dir * 0.105f, armRot, new Vector3(0.070f, 0.022f, 0.070f), cuff);
            AddHandPrimitive(hand, PrimitiveType.Cylinder, dir * 0.225f, armRot, new Vector3(0.094f, 0.155f, 0.094f), sleeve);
        }

        private Transform AddPart(PrimitiveType type, Vector3 localPos, Vector3 localEuler, Vector3 localScale, Color color)
        {
            GameObject part = GameObject.CreatePrimitive(type);
            Collider col = part.GetComponent<Collider>();
            if (col != null) col.enabled = false; // viewmodel only; the raycast does the bonk
            part.transform.SetParent(prop.transform, false);
            part.transform.localPosition = localPos;
            part.transform.localRotation = Quaternion.Euler(localEuler);
            part.transform.localScale = localScale;

            MeshRenderer mr = part.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                Material mat = new Material(Shader.Find("Standard"));
                mat.color = color;
                propMaterials.Add(mat);
                mr.sharedMaterial = mat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
            return part.transform;
        }

        /// <summary>
        /// Instantiates an imported Y-up SM_ viewmodel from Resources/Art/Models under the prop root.
        /// Pivot contract: models are authored base-centre; localPosition/locEuler/uniformScale place the grip
        /// in the hand. Returns false when the model is missing so the primitive builder stays as fallback.
        /// </summary>
        private bool TryBuildImportedProp(string modelName, Vector3 localPosition, Vector3 localEuler, float uniformScale)
        {
            GameObject prefab = AudioAssetLibrary.LoadModel(modelName);
            if (prefab == null) return false;

            GameObject model = Instantiate(prefab, prop.transform);
            model.name = modelName;
            model.transform.localPosition = localPosition;
            model.transform.localRotation = Quaternion.Euler(localEuler);
            model.transform.localScale = Vector3.one * Mathf.Max(0.01f, uniformScale);

            Collider[] colliders = model.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < colliders.Length; i++) if (colliders[i] != null) colliders[i].enabled = false;
            Renderer[] renderers = model.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderers[i].receiveShadows = false;
            }
            return true;
        }

        private void BuildBaseballBat()
        {
            // Imported SM_BaseballBat: 0.87 m along +Y from the grip-base pivot; scale 0.58 -> 0.50 m held prop.
            if (TryBuildImportedProp("SM_BaseballBat", new Vector3(0f, -0.27f, 0f), new Vector3(0f, 0f, -4f), 0.58f)) return;

            Color wood = new Color(0.82f, 0.62f, 0.34f);
            Color grip = new Color(0.28f, 0.16f, 0.09f);
            AddPart(PrimitiveType.Cylinder, new Vector3(0f, 0.16f, 0f), Vector3.zero, new Vector3(0.085f, 0.26f, 0.085f), wood);
            AddPart(PrimitiveType.Cylinder, new Vector3(0f, -0.14f, 0f), Vector3.zero, new Vector3(0.05f, 0.12f, 0.05f), grip);
            AddPart(PrimitiveType.Sphere, new Vector3(0f, -0.27f, 0f), Vector3.zero, new Vector3(0.085f, 0.06f, 0.085f), grip);
        }

        private void BuildRubberChicken()
        {
            // Imported SM_RubberChicken: 0.50 m tall, beak facing +Z forward, feet at the pivot; scale 0.52.
            if (TryBuildImportedProp("SM_RubberChicken", new Vector3(0f, -0.10f, 0f), Vector3.zero, 0.52f)) return;

            Color yellow = new Color(0.98f, 0.86f, 0.12f);
            Color beak = new Color(1f, 0.48f, 0.08f);
            Color red = new Color(0.82f, 0.12f, 0.12f);
            AddPart(PrimitiveType.Sphere, new Vector3(0f, 0.02f, 0f), new Vector3(0f, 0f, 0f), new Vector3(0.26f, 0.32f, 0.22f), yellow);
            AddPart(PrimitiveType.Cylinder, new Vector3(0f, -0.05f, -0.02f), new Vector3(0f, 0f, 8f), new Vector3(0.11f, 0.10f, 0.11f), yellow);
            AddPart(PrimitiveType.Sphere, new Vector3(0f, 0.20f, 0.03f), Vector3.zero, new Vector3(0.14f, 0.15f, 0.14f), yellow);
            AddPart(PrimitiveType.Cube, new Vector3(0f, 0.19f, 0.11f), new Vector3(12f, 0f, 0f), new Vector3(0.05f, 0.035f, 0.09f), beak);
            AddPart(PrimitiveType.Sphere, new Vector3(0f, 0.155f, 0.085f), Vector3.zero, new Vector3(0.035f, 0.05f, 0.035f), red);
            AddPart(PrimitiveType.Sphere, new Vector3(0.055f, 0.235f, 0.07f), Vector3.zero, new Vector3(0.025f, 0.025f, 0.02f), Color.black);
            AddPart(PrimitiveType.Sphere, new Vector3(-0.055f, 0.235f, 0.07f), Vector3.zero, new Vector3(0.025f, 0.025f, 0.02f), Color.black);
        }

        private void BuildFoamHammer()
        {
            // Imported SM_FoamHammer: 0.42 m tall, head spanned along local X, handle along +Y; scale 0.62.
            if (TryBuildImportedProp("SM_FoamHammer", new Vector3(0f, -0.14f, 0f), new Vector3(0f, 0f, 4f), 0.62f)) return;

            Color handle = new Color(0.45f, 0.28f, 0.14f);
            Color foam = new Color(0.25f, 0.78f, 0.95f);
            AddPart(PrimitiveType.Cylinder, new Vector3(0f, -0.08f, 0f), Vector3.zero, new Vector3(0.06f, 0.22f, 0.06f), handle);
            AddPart(PrimitiveType.Cube, new Vector3(0f, 0.17f, 0f), new Vector3(0f, 0f, 6f), new Vector3(0.34f, 0.17f, 0.19f), foam);
            AddPart(PrimitiveType.Cube, new Vector3(-0.155f, 0.17f, 0f), new Vector3(0f, 0f, 6f), new Vector3(0.05f, 0.2f, 0.22f), new Color(0.95f, 0.55f, 0.85f));
            AddPart(PrimitiveType.Cube, new Vector3(0.155f, 0.17f, 0f), new Vector3(0f, 0f, 6f), new Vector3(0.05f, 0.2f, 0.22f), new Color(0.95f, 0.55f, 0.85f));
        }

        private void BuildTextbook()
        {
            // Retuned for the two-handed hold at camera-local (0.12, -0.205, 0.44): compact 0.245 x 0.305 m book.
            Color cover = new Color(0.16f, 0.36f, 0.68f);
            Color pages = new Color(0.93f, 0.90f, 0.80f);
            AddPart(PrimitiveType.Cube, new Vector3(0f, 0f, 0f), Vector3.zero, new Vector3(0.230f, 0.290f, 0.045f), pages);
            AddPart(PrimitiveType.Cube, new Vector3(0f, 0f, 0.018f), Vector3.zero, new Vector3(0.245f, 0.305f, 0.016f), cover);
            AddPart(PrimitiveType.Cube, new Vector3(0f, 0f, -0.018f), Vector3.zero, new Vector3(0.245f, 0.305f, 0.016f), cover);
            AddPart(PrimitiveType.Cube, new Vector3(-0.122f, 0f, 0f), Vector3.zero, new Vector3(0.022f, 0.310f, 0.070f), cover);
            AddPart(PrimitiveType.Cube, new Vector3(0f, 0.075f, -0.028f), Vector3.zero, new Vector3(0.245f, 0.115f, 0.010f), new Color(0.85f, 0.3f, 0.2f));
        }

        private void BuildGhostMaterial()
        {
            Shader std = Shader.Find("Standard");
            if (std == null) return;
            ghostMaterial = new Material(std);
            ghostMaterial.SetOverrideTag("RenderType", "Transparent");
            ghostMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            ghostMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            ghostMaterial.SetInt("_ZWrite", 0);
            ghostMaterial.DisableKeyword("_ALPHATEST_ON");
            ghostMaterial.EnableKeyword("_ALPHABLEND_ON");
            ghostMaterial.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            ghostMaterial.renderQueue = 3000;
            // Greenish ghostly tint.
            ghostBase = new Color(0.35f, 1f, 0.5f, GHOST_ALPHA);
            ghostMaterial.color = ghostBase;
        }

        private void SetRole(MechaRole next)
        {
            if (role == next) return;
            role = next;

            if (next == MechaRole.Infected && weakness == 0f)
            {
                weakness = 0f; // rises over time from zero
                coughTimer = COUGH_INTERVAL;
            }

            if (next == MechaRole.EliminatedGhost)
            {
                ApplyGhostVisual(true);
            }
            else if (next != MechaRole.EliminatedGhost)
            {
                ApplyGhostVisual(false);
            }

            if (next == MechaRole.Healthy)
            {
                weakness = 0f;
                coughTimer = 0f;
            }
        }

        private void ApplyGhostVisual(bool ghost)
        {
            // First appearance captures the original materials so a later heal restores them.
            if (ghost && !ghostApplied)
            {
                if (ghostMaterial != null) ghostMaterial.color = ghostBase;
                CaptureRendererMaterials();
                ghostApplied = true;
            }

            bool rendererHadGhost = false;
            MeshRenderer[] renderers = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i].gameObject == prop) continue; // never tint the held viewmodel
                if (ghost && ghostMaterial != null)
                {
                    renderers[i].sharedMaterial = ghostMaterial;
                    rendererHadGhost = true;
                }
                else if (!ghost && i < originalMaterials.Length)
                {
                    renderers[i].sharedMaterial = originalMaterials[i];
                }
            }
            if (ghost && ghostApplied && !rendererHadGhost && ghostMaterial != null && renderers.Length > 0)
                renderers[0].sharedMaterial = ghostMaterial;

            // Ghosts pass through living classmates: become a lightweight trigger so they
            // can't block doorways or bodies. Triggers are re-enabled when restored.
            Collider[] cols = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i].isTrigger) continue;
                cols[i].isTrigger = ghost;
            }
        }

        private Material[] originalMaterials = new Material[0];
        private MeshRenderer[] originalRenderers = new MeshRenderer[0];

        private void CaptureRendererMaterials()
        {
            originalRenderers = GetComponentsInChildren<MeshRenderer>(true);
            originalMaterials = new Material[originalRenderers.Length];
            for (int i = 0; i < originalRenderers.Length; i++)
                originalMaterials[i] = originalRenderers[i].sharedMaterial;
        }

        private void Update()
        {
            if (attachedMode)
            {
                HandleItemKeys();
                UpdateWeakness();
                UpdateHitstop();
                UpdateProp();
                UpdateCameraFeel();
                UpdateGhostHum();
                return;
            }

            HandleDebugKeys();
            HandleLook();
            HandleCrouch();
            UpdateWeakness();
            UpdateHitstop();
            UpdateMovement();
            UpdateProp();
            UpdateCameraFeel();
            UpdateGhostHum();
        }

        private bool CanUseItems()
        {
            if (!attachedMode) return true;
            if (Cursor.lockState != CursorLockMode.Locked) return false;
            if (PlayerControlLock.IsAnyLockHeld()) return false;
            if (playerState != null && !playerState.IsAlive) return false;
            return true;
        }

        private void HandleItemKeys()
        {
            if (!CanUseItems()) return;

            // Prop cycling: 1-4 or scroll wheel.
            int next = propIndex;
            if (Input.GetKeyDown(KeyCode.Alpha1)) next = 0;
            else if (Input.GetKeyDown(KeyCode.Alpha2)) next = 1;
            else if (Input.GetKeyDown(KeyCode.Alpha3)) next = 2;
            else if (Input.GetKeyDown(KeyCode.Alpha4)) next = 3;

            float wheel = Input.mouseScrollDelta.y;
            if (wheel > 0.5f) next = (propIndex + 1) % Mathf.Max(1, PROP_NAMES.Length);
            else if (wheel < -0.5f) next = ((propIndex - 1) + PROP_NAMES.Length) % Mathf.Max(1, PROP_NAMES.Length);

            if (next != propIndex && PROP_NAMES.Length > 0) EquipItem(next);
        }

        private void HandleDebugKeys()
        {
            if (Input.GetKeyDown(INFECT_KEY))
            {
                if (role == MechaRole.Infected) Heal();
                else ApplyInfection();
            }
            if (Input.GetKeyDown(ELIMINATE_KEY))
            {
                if (role == MechaRole.EliminatedGhost) Heal();
                else Eliminate();
            }

            HandleItemKeys();
        }

        private void HandleLook()
        {
            if (Cursor.lockState != CursorLockMode.Locked) return;

            float mouseX = Input.GetAxisRaw("Mouse X") * MOUSE_SENSITIVITY;
            float mouseY = Input.GetAxisRaw("Mouse Y") * MOUSE_SENSITIVITY;
            yaw += mouseX;
            pitch = Mathf.Clamp(pitch - mouseY, -PITCH_LIMIT, PITCH_LIMIT);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        }

        private void HandleCrouch()
        {
            bool press = Input.GetKeyDown(KeyCode.C) || Input.GetKeyDown(KeyCode.LeftControl);
            bool release = Input.GetKeyUp(KeyCode.C) || Input.GetKeyUp(KeyCode.LeftControl);
            if (press) crouching = true;
            else if (release) crouching = false;

            float target = crouching ? EYE_CROUCH_HEIGHT : EYE_STAND_HEIGHT;
            if (CROUCH_LERP_SPEED > 0f) eyeHeight = Mathf.Lerp(eyeHeight, target, 1f - Mathf.Exp(-CROUCH_LERP_SPEED * Time.deltaTime));
            else eyeHeight = target;
        }

        private void UpdateWeakness()
        {
            float dt = Time.deltaTime;
            if (attachedMode)
            {
                // Real game: Infected role -> full weakness; pre-infection InfectionRisk -> creeping weakness.
                float target = 0f;
                if (playerState != null)
                {
                    if (playerState.Role == PlayerRole.Infected) target = 1f;
                    else if (playerState.Role == PlayerRole.Healthy) target = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(playerState.InfectionNormalized)) * Mathf.Clamp01(RISK_WEAKNESS_RATE);
                }
                float rate = (target > weakness ? WEAKNESS_RATE_PER_SECOND : WEAKNESS_RATE_PER_SECOND * 4f) * dt;
                weakness = Mathf.MoveTowards(weakness, target, rate);
                if (role != MechaRole.EliminatedGhost)
                {
                    coughTimer -= dt;
                    if (coughTimer <= 0f && weakness > WEAK_COUGH_THRESHOLD)
                    {
                        coughTimer = COUGH_INTERVAL;
                        CoughHook();
                    }
                }
                return;
            }

            if (role == MechaRole.Infected)
            {
                weakness = Mathf.MoveTowards(weakness, 1f, WEAKNESS_RATE_PER_SECOND * dt);
                coughTimer -= dt;
                if (coughTimer <= 0f && weakness > WEAK_COUGH_THRESHOLD)
                {
                    coughTimer = COUGH_INTERVAL;
                    CoughHook();
                }
            }
            else if (role == MechaRole.Healthy)
            {
                weakness = Mathf.MoveTowards(weakness, 0f, WEAKNESS_RATE_PER_SECOND * 4f * dt);
            }
        }

        /// <summary>Weary cough: camera jolt + procedural cough sound + debug toast.</summary>
        private void CoughHook()
        {
            TriggerHeadBob(0.55f, 0.32f);
            if (sfxSource != null && coughClip != null)
            {
                sfxSource.pitch = UnityEngine.Random.Range(0.92f, 1.05f);
                sfxSource.PlayOneShot(coughClip, COUGH_VOLUME);
            }
            DebugToast("Cough... (classmate weakening)");
        }

        private void TriggerHeadBob(float strength, float duration)
        {
            bobTimer = duration;
            bobStrength = strength;
        }

        // ------------------------------------------------------------------ Camera feel
        /// <summary>
        /// One place that owns the camera feel: weak sway + movement bob + cough jolt + ghost float + hit
        /// shake, and the FOV kick. Standalone it also poses the rig (pitch); attached mode only offsets the
        /// real camera child of the FirstPersonController's pivot, so look and vent camera motion stay theirs.
        /// </summary>
        private void UpdateCameraFeel()
        {
            if (camTransform == null || camHolder == null) return;
            if (attachedMode && camTransform.parent != camHolder.transform) return; // vent owns the camera right now

            float dt = Time.deltaTime;
            float udt = Time.unscaledDeltaTime;
            float weak = role == MechaRole.Infected ? weakness : 0f;
            bool ghost = role == MechaRole.EliminatedGhost;

            // Hit shake (unscaled so it stays visible through hitstop).
            Vector3 shakePos = Vector3.zero;
            Vector3 shakeRot = Vector3.zero;
            if (hitKick > 0f)
            {
                hitKick = Mathf.Lerp(hitKick, 0f, 1f - Mathf.Exp(-14f * udt));
                if (hitKick < 0.005f) hitKick = 0f;
            }
            if (shakeTimer > 0f)
            {
                shakeTimer -= udt;
                float k = Mathf.Clamp01(shakeTimer / Mathf.Max(0.001f, shakeDuration));
                float t = Time.unscaledTime * 34f;
                float sx = Mathf.PerlinNoise(t, 13.7f) * 2f - 1f;
                float sy = Mathf.PerlinNoise(t, 71.3f) * 2f - 1f;
                shakeRot = new Vector3(sy * shakeStrength * k, sx * shakeStrength * k, sx * shakeStrength * 0.6f * k);
                shakePos = new Vector3(sx * SCREEN_SHAKE_POS * k, sy * SCREEN_SHAKE_POS * k, 0f);
            }
            // Directional punch-back kick on top of the noise shake (brief upward jolt + recoil).
            if (hitKick > 0f)
            {
                float kk = hitKick * hitKick;
                shakeRot.x -= 5.5f * kk;
                shakeRot.z += 2.4f * kk * Mathf.Sin(Time.unscaledTime * 42f);
                shakePos.z -= 0.035f * kk;
                shakePos.y += 0.02f * kk;
            }

            // FOV kick settles back to base.
            if (fovKick > 0f)
            {
                fovKick = Mathf.Lerp(fovKick, 0f, 1f - Mathf.Exp(-FOV_KICK_DECAY * udt));
                if (fovKick < 0.01f) fovKick = 0f;
            }
            if (cam != null)
            {
                float fovBase = attachedMode ? Mathf.Clamp(GameSettings.FieldOfView, GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView) : CAMERA_FOV;
                cam.fieldOfView = fovBase - fovKick;
            }

            Vector3 pos = Vector3.zero;
            float swayRoll = 0f;

            // Movement bob, heavier when weak.
            Vector3 planar = attachedMode ? (controller != null ? controller.velocity : Vector3.zero) : planarVelocity;
            bool moving = planar.sqrMagnitude > 0.16f && (attachedMode || eyeHeight > EYE_CROUCH_HEIGHT + 0.01f);
            float bobScale = (crouching ? 0.5f : 1f) * (1f + weak * 0.9f);
            if (moving)
            {
                float movePhase = Time.time * (crouching ? 8f : 11f);
                pos.y += Mathf.Sin(movePhase * 2f) * 0.025f * bobScale;
                pos.x += Mathf.Cos(movePhase) * 0.02f * bobScale;
            }

            // Weary sway: slow vertical sag bob, lateral sway and roll that grow with weakness.
            if (weak > 0.001f)
            {
                float wp = Time.time * WEAK_BOB_SPEED;
                pos.y += Mathf.Sin(wp) * WEAK_BOB_AMOUNT * weak - weak * 0.03f;
                pos.x += Mathf.Sin(wp * 0.5f) * WEAK_SWAY_POS * weak;
                swayRoll += Mathf.Sin(wp * 0.5f + 0.7f) * WEAK_SWAY_ROLL * weak;
            }

            // Cough jolt.
            if (bobTimer > 0f)
            {
                bobTimer -= dt;
                float imp = Mathf.Sin(bobTimer * 30f) * bobStrength * Mathf.Clamp01(bobTimer);
                pos.y += imp;
                pos.x += imp * 0.5f;
                swayRoll += imp * 6f;
            }

            // Ghost float bob + eerie sideways drift.
            if (ghost)
            {
                ghostBobPhase += udt * GHOST_BOB_FREQUENCY;
                pos.y += Mathf.Sin(ghostBobPhase) * GHOST_BOB_AMOUNT;
                pos.x += Mathf.Sin(ghostBobPhase * 0.5f) * GHOST_DRIFT_SPEED * 0.15f;
                swayRoll += Mathf.Sin(ghostBobPhase * 0.5f) * 2.5f;
            }

            if (attachedMode)
            {
                camTransform.localPosition = pos + shakePos;
                camTransform.localRotation = Quaternion.Euler(shakeRot.x, shakeRot.y, swayRoll + shakeRot.z);
            }
            else
            {
                camHolder.transform.localPosition = new Vector3(0f, eyeHeight, 0f);
                camHolder.transform.localRotation = Quaternion.Euler(pitch + shakeRot.x, shakeRot.y, swayRoll + shakeRot.z);
                camTransform.localPosition = pos + shakePos;
                camTransform.localRotation = Quaternion.identity;
            }
        }

        private void UpdateMovement()
        {
            float dt = Time.deltaTime;
            bool grounded = controller.isGrounded;

            if (grounded) coyoteTimer = COYOTE_TIME;
            else coyoteTimer = Mathf.Max(0f, coyoteTimer - dt);

            if (Input.GetButtonDown("Jump")) jumpBufferTimer = 0.12f;
            else jumpBufferTimer = Mathf.Max(0f, jumpBufferTimer - dt);

            float h = Input.GetAxisRaw("Horizontal");
            float v = Input.GetAxisRaw("Vertical");
            Vector3 input = Vector3.ClampMagnitude(new Vector3(h, 0f, v), 1f);

            bool sprint = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            bool ghost = role == MechaRole.EliminatedGhost;
            float baseSpeed = crouching ? CROUCH_SPEED : (sprint ? SPRINT_SPEED : WALK_SPEED);
            float speedMul = crouching ? 1f : (sprint ? SprintSpeedMul : MoveSpeedMul);
            float speed = baseSpeed * speedMul;
            Vector3 wish = transform.TransformDirection(input) * speed;

            // Smoothed planar velocity. Ghosts use a low-accel glide so movement floats instead of snapping.
            bool hasInput = wish.sqrMagnitude > 0.0001f;
            float rate;
            if (ghost) rate = hasInput ? GHOST_GLIDE_ACCEL : GHOST_GLIDE_DECEL;
            else if (grounded) rate = hasInput ? GROUND_ACCEL : GROUND_DECEL;
            else rate = hasInput ? AIR_ACCEL : AIR_DECEL;
            planarVelocity = Vector3.MoveTowards(planarVelocity, wish, Mathf.Max(0f, rate) * dt);
            if (!hasInput && planarVelocity.sqrMagnitude < 0.0001f) planarVelocity = Vector3.zero;

            // Vertical.
            bool canJump = grounded && jumpBufferTimer > 0f && JUMP_HEIGHT > 0f;
            if (canJump)
            {
                verticalVelocity = Mathf.Sqrt(JUMP_HEIGHT * JumpMul * -2f * GRAVITY);
                jumpBufferTimer = 0f;
            }

            float gravity = GRAVITY * (ghost ? GHOST_GRAVITY_MULTIPLIER : 1f);
            verticalVelocity += gravity * dt;
            if (verticalVelocity < -25f) verticalVelocity = -25f;

            Vector3 move = planarVelocity + Vector3.up * verticalVelocity;
            if (controller.enabled) controller.Move(move * dt);

            if ((controller.collisionFlags & CollisionFlags.Above) != 0 && verticalVelocity > 0f) verticalVelocity = 0f;
            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        }

        private void UpdateProp()
        {
            if (prop == null || camTransform == null) return;
            float dt = Time.deltaTime;

            // Swing input: starts the wind-up; the hit fires on the follow-through (snappy, readable arc).
            if (!swinging && bonkCooldownTimer <= 0f && CanUseItems()
                && (Input.GetMouseButtonDown(0) || (!attachedMode && Input.GetKeyDown(KeyCode.F))))
            {
                swinging = true;
                swingElapsed = 0f;
                swingHitDone = false;
                bonkCooldownTimer = BONK_COOLDOWN;
            }
            if (bonkCooldownTimer > 0f) bonkCooldownTimer -= dt;

            // Idle breathing + movement/look sway (also the empty-handed idle animation).
            idlePhase += dt;
            Vector3 localVel = Vector3.zero;
            if (attachedMode)
            {
                Vector3 worldVel = controller != null ? controller.velocity : Vector3.zero;
                localVel = camTransform.InverseTransformDirection(worldVel);
            }
            else
            {
                localVel = camTransform.InverseTransformDirection(planarVelocity);
            }
            float speedK = Mathf.Clamp01(new Vector2(localVel.x, localVel.z).magnitude / 5f);
            Vector3 idlePos = new Vector3(
                Mathf.Sin(idlePhase * 1.25f) * 0.005f - localVel.x * 0.0035f,
                Mathf.Sin(idlePhase * 2.05f) * 0.0045f - Mathf.Abs(Mathf.Sin(idlePhase * 5.2f)) * 0.006f * speedK - localVel.y * 0.0015f,
                0f);
            Quaternion idleRot = Quaternion.Euler(
                Mathf.Sin(idlePhase * 1.7f) * 0.9f + Mathf.Sin(idlePhase * 5.2f) * 1.4f * speedK,
                Mathf.Sin(idlePhase * 1.1f) * 1.2f,
                -localVel.x * 0.85f + Mathf.Sin(idlePhase * 1.3f) * 0.9f);

            Vector3 swingPos = Vector3.zero;
            Quaternion swingRot = Quaternion.identity;
            if (swinging)
            {
                swingElapsed += dt;
                if (!swingHitDone && swingElapsed >= SwingWindup)
                {
                    swingHitDone = true;
                    TryBonk();
                }

                float wind = Mathf.Clamp01(swingElapsed / SwingWindup);
                float strikeT = Mathf.Clamp01((swingElapsed - SwingWindup) / SwingStrike);
                float recoverT = Mathf.Clamp01((swingElapsed - SwingWindup - SwingStrike) / Mathf.Max(0.01f, SwingTotal - SwingWindup - SwingStrike));

                // Pose A (wind-up): pulled back and up-right.
                Vector3 windPos = new Vector3(0.01f, 0.030f, -0.075f);
                Quaternion windRot = Quaternion.Euler(34f, -18f, 12f);
                // Pose B (follow-through peak): snapped down-left across the screen with a forward lunge.
                Vector3 hitPos = new Vector3(-0.045f, -0.050f, 0.175f);
                Quaternion hitRot = Quaternion.Euler(-96f, 26f, -30f);

                if (swingElapsed < SwingWindup)
                {
                    float e = 1f - (1f - wind) * (1f - wind);
                    swingPos = Vector3.Lerp(Vector3.zero, windPos, e);
                    swingRot = Quaternion.Slerp(Quaternion.identity, windRot, e);
                }
                else if (strikeT < 1f)
                {
                    float e = 1f - Mathf.Pow(1f - strikeT, 3f);
                    swingPos = Vector3.Lerp(windPos, hitPos, e);
                    swingRot = Quaternion.Slerp(windRot, hitRot, e);
                }
                else
                {
                    float e = Mathf.SmoothStep(0f, 1f, recoverT);
                    swingPos = Vector3.Lerp(hitPos, Vector3.zero, e);
                    swingRot = Quaternion.Slerp(hitRot, Quaternion.identity, e);
                }

                if (swingElapsed >= SwingTotal)
                {
                    swinging = false;
                    swingElapsed = 0f;
                    swingHitDone = false;
                }
            }

            prop.transform.localPosition = propRestPosition + idlePos + swingPos;
            prop.transform.localRotation = propRestRotation * idleRot * swingRot;
        }

        // ------------------------------------------------------------------ Bonk
        private int PropKind => PROP_NAMES.Length > 0 ? propIndex % 4 : 0;

        private void TryBonk()
        {
            if (camTransform == null || emptyHanded) return;

            Ray ray = new Ray(camTransform.position, camTransform.forward);
            RaycastHit hit;
            if (Physics.Raycast(ray, out hit, BONK_RANGE))
            {
                int kind = PropKind;
                PlayBonkSound(kind);
                ApplyKnockback(hit.collider, hit.point);
                OnBonkImpact(hit, kind);
                DebugToast("BONK! (" + FriendlyName(hit.collider) + ")");
            }
        }

        /// <summary>Hit confirmation: hitstop, directional camera kick + shake, FOV kick, comic burst/text pop and target squash punch. Zero damage.</summary>
        private void OnBonkImpact(RaycastHit hit, int kind)
        {
            StartHitstop();
            StartShake(SCREEN_SHAKE_STRENGTH, SCREEN_SHAKE_DURATION);
            hitKick = 1f;
            fovKick = Mathf.Max(fovKick, FOV_KICK);

            string popText = BONK_POP_TEXTS.Length > 0 ? BONK_POP_TEXTS[kind % BONK_POP_TEXTS.Length] : "BONK!";
            Color popColor = BONK_POP_COLORS.Length > 0 ? BONK_POP_COLORS[kind % BONK_POP_COLORS.Length] : Color.white;
            Vector3 popPos = hit.point + Vector3.up * 0.12f;
            if (camTransform != null) popPos += (camTransform.position - hit.point).normalized * 0.05f;
            SpawnPopup(popPos, popText, popColor);
            SpawnBurst(popPos, popColor, kind);

            Collider col = hit.collider;
            if (col != null && col.transform.root != transform.root && TARGET_POP_SCALE > 0f)
            {
                TargetPop pop = col.GetComponent<TargetPop>();
                if (pop == null) pop = col.gameObject.AddComponent<TargetPop>();
                pop.Punch(TARGET_POP_SCALE, TARGET_POP_TIME);
            }
        }

        /// <summary>Comic radial burst of little colored spikes at the impact point (world space, unscaled time).</summary>
        private void SpawnBurst(Vector3 position, Color color, int kind)
        {
            GameObject go = new GameObject("BonkBurst");
            go.transform.position = position;
            BonkBurst burst = go.AddComponent<BonkBurst>();
            burst.Init(camTransform, color, kind == 1 ? 0.22f : (kind == 2 ? 0.34f : 0.28f), kind == 1 ? 9 : 7);
        }

        private void StartHitstop()
        {
            if (HITSTOP_TIME <= 0f || hitstopTimer > 0f) return;
            if (Time.timeScale <= 0f) return; // paused: never stomp an external freeze
            timeScaleBeforeHitstop = Time.timeScale;
            hitstopTimer = HITSTOP_TIME;
            Time.timeScale = 0f;
        }

        private void UpdateHitstop()
        {
            if (hitstopTimer <= 0f) return;
            hitstopTimer -= Time.unscaledDeltaTime;
            if (hitstopTimer <= 0f)
            {
                hitstopTimer = 0f;
                Time.timeScale = timeScaleBeforeHitstop;
            }
        }

        private void RestoreHitstop()
        {
            if (hitstopTimer > 0f)
            {
                hitstopTimer = 0f;
                Time.timeScale = timeScaleBeforeHitstop;
            }
        }

        private void StartShake(float strength, float duration)
        {
            if (strength <= 0f || duration <= 0f) return;
            shakeStrength = strength;
            shakeDuration = duration;
            shakeTimer = duration;
        }

        private void SpawnPopup(Vector3 position, string text, Color color)
        {
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font == null) return;

            GameObject go = new GameObject("BonkPopup");
            go.transform.position = position;
            TextMesh tm = go.AddComponent<TextMesh>();
            tm.font = font;
            tm.text = text;
            tm.fontSize = 48;
            tm.characterSize = 0.1f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = color;

            MeshRenderer mr = go.GetComponent<MeshRenderer>();
            if (mr != null)
            {
                mr.sharedMaterial = font.material;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            BonkPopup popup = go.AddComponent<BonkPopup>();
            popup.Init(camTransform, color, BONK_POP_RISE, BONK_POP_DURATION, BONK_POP_SCALE);
        }

        private static string FriendlyName(Collider c)
        {
            return c != null && c.attachedRigidbody != null
                ? c.attachedRigidbody.gameObject.name
                : c != null ? c.gameObject.name : "?";
        }

        private void ApplyKnockback(Collider target, Vector3 point)
        {
            Vector3 dir = Vector3.zero;
            if (camTransform != null) dir = Vector3.ProjectOnPlane(camTransform.forward, Vector3.up).normalized;
            if (dir.sqrMagnitude < 0.01f) dir = Vector3.forward;

            Rigidbody rb = target != null ? target.attachedRigidbody : null;
            if (rb != null)
            {
                rb.AddForceAtPosition(dir * BONK_KNOCKBACK + Vector3.up * (BONK_KNOCKBACK * 0.72f), point, ForceMode.Impulse);
                // Silly tumble: torque spin so the rigidbody ragdolls cartoonishly.
                rb.AddTorque(Random.insideUnitSphere * (BONK_SPIN * 0.35f), ForceMode.Impulse);
                if (rb.GetComponent<BonkSpin>() == null)
                {
                    var spin = rb.gameObject.AddComponent<BonkSpin>();
                    spin.angularVelocity = Random.insideUnitSphere * BONK_SPIN;
                    spin.spinDuration = BONK_SPIN_TIME;
                }
            }
            else if (target != null)
            {
                // No rigidbody (e.g. CharacterController bots): bouncy slide + squash + wobble spin.
                var spin = target.GetComponent<BonkSpin>();
                if (spin == null)
                {
                    spin = target.gameObject.AddComponent<BonkSpin>();
                    float spinDir = Random.value < 0.5f ? -1f : 1f;
                    spin.angularVelocity = new Vector3(Random.Range(-130f, 130f), BONK_SPIN * spinDir, Random.Range(-90f, 90f));
                    spin.spinDuration = BONK_SPIN_TIME;
                }
                BonkNudge nudge = target.GetComponent<BonkNudge>();
                if (nudge == null) nudge = target.gameObject.AddComponent<BonkNudge>();
                nudge.Bounce(dir, BONK_KNOCKBACK);
            }

            // Comedic nudge for the camera owner if the ray hit our own collider.
            if (target != null && target.transform.root == transform.root)
            {
                TriggerHeadBob(0.6f, 0.35f);
            }
        }

        // ------------------------------------------------------------------ Procedural audio
        private void BuildAudioClips()
        {
            // Per-prop bonk voices: 0 bat = SFX_Bonk, 1 rubber chicken = SFX_Squeak, 2 foam hammer = SFX_Boing,
            // 3 textbook = procedural whack. Imported WAVs come from Resources/Audio/SFX; the procedural synth
            // stays as a safe fallback if a clip fails to load.
            bonkClips = new AudioClip[4];
            bonkClipsOwned = new bool[4];
            bonkClips[0] = LoadImportedOrSynthesize("SFX_Bonk", "Classmate_BonkBat", 0.24f, 0, out bonkClipsOwned[0]);
            bonkClips[1] = LoadImportedOrSynthesize("SFX_Squeak", "Classmate_SqueakChicken", 0.26f, 1, out bonkClipsOwned[1]);
            bonkClips[2] = LoadImportedOrSynthesize("SFX_Boing", "Classmate_BoingHammer", 0.40f, 2, out bonkClipsOwned[2]);
            bonkClips[3] = MakeBonkClip("Classmate_WhackBook", 0.16f, 3);
            bonkClipsOwned[3] = true;

            // Extra comedy: each prop rolls between its base clip and 3 imported variant clips on a hit.
            string[][] variantNames =
            {
                new[] { "SFX_BonkWoody", "SFX_BonkHollow", "SFX_BonkDeep" },
                new[] { "SFX_SqueakShort", "SFX_SqueakHigh", "SFX_SqueakPanic" },
                new[] { "SFX_BoingLong", "SFX_BoingThump", "SFX_BoingWobble" },
                new string[0]
            };
            bonkVariants = new AudioClip[4][];
            for (int i = 0; i < bonkVariants.Length; i++)
            {
                string[] names = variantNames[i];
                List<AudioClip> loaded = new List<AudioClip>(names.Length);
                for (int j = 0; j < names.Length; j++)
                {
                    AudioClip variant = AudioAssetLibrary.LoadClip(names[j]);
                    if (variant != null) loaded.Add(variant);
                }
                bonkVariants[i] = loaded.ToArray();
            }

            AudioClip importedCough = AudioAssetLibrary.LoadClip("SFX_Cough");
            if (importedCough != null)
            {
                coughClip = importedCough;
                coughClipOwned = false;
            }
            else
            {
                coughClip = MakeAudioClip("Classmate_Cough", 0.44f, MakeCoughSamples);
                coughClipOwned = true;
            }
            ghostHumClip = MakeAudioClip("Classmate_GhostHum", 3.0f, MakeGhostHumSamples);
            if (ghostSource != null && ghostHumClip != null)
            {
                ghostSource.clip = ghostHumClip;
                ghostSource.Play();
            }
        }

        private static AudioClip LoadImportedOrSynthesize(string resourceName, string fallbackName, float duration, int kind, out bool owned)
        {
            AudioClip imported = AudioAssetLibrary.LoadClip(resourceName);
            if (imported != null)
            {
                owned = false;
                return imported;
            }
            owned = true;
            return MakeBonkClip(fallbackName, duration, kind);
        }

        private delegate void SampleWriter(float[] samples, int rate, float duration);

        private static AudioClip MakeAudioClip(string name, float duration, SampleWriter writer)
        {
            int rate = Mathf.Max(8000, AudioSettings.outputSampleRate);
            int count = Mathf.Max(1, Mathf.RoundToInt(duration * rate));
            float[] samples = new float[count];
            writer(samples, rate, duration);
            NormalizePeak(samples, 0.95f);
            AudioClip clip = AudioClip.Create(name, count, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }

        private static void NormalizePeak(float[] samples, float peak)
        {
            float max = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float a = samples[i] < 0f ? -samples[i] : samples[i];
                if (a > max) max = a;
            }
            if (max <= 0.0001f) return;
            float g = peak / max;
            for (int i = 0; i < samples.Length; i++) samples[i] *= g;
        }

        private static float Noise(float t, float seed) => Mathf.PerlinNoise(t, seed) * 2f - 1f;

        private static AudioClip MakeBonkClip(string name, float duration, int kind)
        {
            return MakeAudioClip(name, duration, (samples, rate, dur) =>
            {
                float phase = 0f; // integral of the modulated frequency, radians
                for (int i = 0; i < samples.Length; i++)
                {
                    float t = (float)i / rate;
                    float u = Mathf.Clamp01(t / dur);
                    float freq;
                    float env;
                    float wave;
                    switch (kind)
                    {
                        case 1: // rubber chicken squeak: rising then falling chirp with a fast warble
                            freq = 780f + 420f * Mathf.Sin(u * Mathf.PI) + 55f * Mathf.Sin(2f * Mathf.PI * 38f * t);
                            env = Mathf.Exp(-t * 7.5f) * Mathf.Clamp01(t * 60f);
                            phase += 2f * Mathf.PI * freq / rate;
                            wave = Mathf.Sin(phase) + 0.35f * Mathf.Sin(phase * 2f) + 0.15f * Mathf.Sin(phase * 3f);
                            samples[i] = wave * env;
                            break;
                        case 2: // foam hammer boing: springy pitch wobble with a long tail
                            freq = 175f + 95f * Mathf.Sin(2f * Mathf.PI * 11f * t) * Mathf.Exp(-t * 4f);
                            env = Mathf.Exp(-t * 5f) * Mathf.Clamp01(t * 80f);
                            phase += 2f * Mathf.PI * freq / rate;
                            wave = Mathf.Sin(phase) + 0.45f * Mathf.Sin(phase * 2f) + 0.2f * Mathf.Sin(phase * 3f);
                            samples[i] = wave * env;
                            break;
                        case 3: // textbook whack: papery noise slap over a short thump
                            freq = Mathf.Lerp(190f, 90f, u);
                            phase += 2f * Mathf.PI * freq / rate;
                            wave = Mathf.Sin(phase) * Mathf.Exp(-t * 26f) + Noise(t * 900f, 3.1f) * Mathf.Exp(-t * 55f) * 0.9f;
                            samples[i] = wave;
                            break;
                        default: // baseball bat BONK: deep descending hit with a woody crack
                            freq = Mathf.Lerp(270f, 70f, u * u);
                            phase += 2f * Mathf.PI * freq / rate;
                            env = Mathf.Exp(-t * 11f) * Mathf.Clamp01(t * 90f);
                            wave = Mathf.Sin(phase) + 0.4f * Mathf.Sin(phase * 2f) + 0.22f * Mathf.Sin(phase * 0.5f);
                            wave += Noise(t * 1400f, 8.6f) * Mathf.Exp(-t * 70f) * 1.1f;
                            samples[i] = wave * env;
                            break;
                    }
                }
            });
        }

        private static void MakeCoughSamples(float[] samples, int rate, float duration)
        {
            // Two short throaty bursts: low saw-ish tone, amplitude-croaked and noise-roughened.
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate;
                float u = t / duration;
                float burstA = Mathf.Exp(-Mathf.Pow((u - 0.18f) / 0.11f, 2f));
                float burstB = 0.8f * Mathf.Exp(-Mathf.Pow((u - 0.55f) / 0.16f, 2f));
                float gate = burstA + burstB;
                float croak = 0.55f + 0.45f * Mathf.Sin(2f * Mathf.PI * 27f * t);
                float body = Mathf.Sin(2f * Mathf.PI * 96f * t) + 0.55f * Mathf.Sin(2f * Mathf.PI * 142f * t) + 0.3f * Mathf.Sin(2f * Mathf.PI * 51f * t);
                float breath = Noise(t * 700f, 5.2f) * 0.7f;
                samples[i] = (body * 0.6f + breath) * croak * gate;
            }
        }

        private static void MakeGhostHumSamples(float[] samples, int rate, float duration)
        {
            // Seamless loop: every partial is an integer number of cycles over the clip duration.
            float n = Mathf.Max(1f, duration);
            float f0 = Mathf.Round(55f * n) / n;
            float f1 = Mathf.Round(82.7f * n) / n;
            float f2 = Mathf.Round(111f * n) / n;
            float f3 = Mathf.Round(56.4f * n) / n;
            float trem = Mathf.Round(0.333f * n) / n;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate;
                float a = 2f * Mathf.PI * t;
                float hum = 0.50f * Mathf.Sin(a * f0)
                          + 0.28f * Mathf.Sin(a * f1)
                          + 0.14f * Mathf.Sin(a * f2)
                          + 0.22f * Mathf.Sin(a * f3);
                float breath = 0.06f * Mathf.Sin(a * trem * 2f);
                samples[i] = (hum + breath) * (0.75f + 0.25f * Mathf.Sin(a * trem));
            }
        }

        private void UpdateGhostHum()
        {
            if (ghostSource == null) return;
            float target = role == MechaRole.EliminatedGhost ? GHOST_HUM_VOLUME : 0f;
            ghostSource.volume = Mathf.MoveTowards(ghostSource.volume, target, GHOST_HUM_FADE * Time.unscaledDeltaTime);
        }

        /// <summary>Comedic bonk one-shot with per-prop base pitch + wider randomized jitter so rapid swings stay funny.</summary>
        private void PlayBonkSound(int kind)
        {
            if (sfxSource == null || bonkClips.Length == 0) return;
            int slot = Mathf.Clamp(kind, 0, bonkClips.Length - 1);
            AudioClip clip = bonkClips[slot];
            AudioClip[] variants = slot < bonkVariants.Length ? bonkVariants[slot] : null;
            int variantCount = variants != null ? variants.Length : 0;
            if (variantCount > 0)
            {
                // Uniform roll across the base clip plus all loaded variants so the base still gets airtime.
                int pick = UnityEngine.Random.Range(0, variantCount + 1);
                if (pick > 0)
                {
                    AudioClip variant = variants[pick - 1];
                    if (variant != null) clip = variant;
                }
            }
            if (clip == null) return;

            // Bat: slightly deep; chicken: higher squeak; hammer: low springy; textbook: neutral whack.
            float basePitch;
            switch (slot)
            {
                case 0: basePitch = 0.94f; break;
                case 1: basePitch = 1.12f; break;
                case 2: basePitch = 0.90f; break;
                default: basePitch = 1.02f; break;
            }
            float jitter = Mathf.Max(0f, BONK_PITCH_JITTER);
            sfxSource.pitch = Mathf.Clamp(basePitch + UnityEngine.Random.Range(-jitter, jitter), 0.55f, 1.85f);
            float volume = Mathf.Clamp01(BONK_VOLUME) * UnityEngine.Random.Range(0.94f, 1.0f);
            sfxSource.PlayOneShot(clip, volume);
        }

        private void OnGUI()
        {
            // Tiny corner readout only — quick test aid, no UI system.
            if (attachedMode && !Application.isEditor) return; // keep the shipped HUD clean outside the editor
            GUILayout.BeginArea(new Rect(8f, 8f, 360f, 120f));
            string roleLabel = attachedMode && playerState != null ? playerState.Role + " / " + role : role.ToString();
            GUILayout.Label("Role: " + roleLabel + "   Weakness: " + (weakness * 100f).ToString("0") + "%");
            GUILayout.Label("Held: " + (prop != null ? prop.name : "None"));
            GUILayout.Label(attachedMode
                ? "1-4 / wheel prop   LMB bonk   C crouch   Shift sprint"
                : "F7 infect  F8 ghost  1-4 prop  LMB bonk  Shift sprint  C crouch");
            GUILayout.EndArea();
        }

        // ------------------------------------------------------------------ Helpers
        private void DebugToast(string msg)
        {
            Debug.Log("[Classmate] " + msg);
        }

        private void OnValidate()
        {
            WALK_SPEED = Mathf.Max(0f, WALK_SPEED);
            SPRINT_SPEED = Mathf.Max(0f, SPRINT_SPEED);
            CROUCH_SPEED = Mathf.Max(0f, CROUCH_SPEED);
            GRAVITY = Mathf.Min(0f, GRAVITY);
            JUMP_HEIGHT = Mathf.Max(0f, JUMP_HEIGHT);
            COYOTE_TIME = Mathf.Max(0f, COYOTE_TIME);
            GROUND_ACCEL = Mathf.Max(0f, GROUND_ACCEL);
            GROUND_DECEL = Mathf.Max(0f, GROUND_DECEL);
            AIR_ACCEL = Mathf.Max(0f, AIR_ACCEL);
            AIR_DECEL = Mathf.Max(0f, AIR_DECEL);
            MOUSE_SENSITIVITY = Mathf.Max(0f, MOUSE_SENSITIVITY);
            CAMERA_FOV = Mathf.Clamp(CAMERA_FOV, 30f, 120f);
            GHOST_GLIDE_RATE_SCALE = Mathf.Clamp01(GHOST_GLIDE_RATE_SCALE);
            BONK_RANGE = Mathf.Max(0.01f, BONK_RANGE);
            BONK_COOLDOWN = Mathf.Max(0f, BONK_COOLDOWN);
            BONK_KNOCKBACK = Mathf.Max(0f, BONK_KNOCKBACK);
            BONK_VOLUME = Mathf.Clamp01(BONK_VOLUME);
            HITSTOP_TIME = Mathf.Clamp(HITSTOP_TIME, 0f, 0.25f);
            SCREEN_SHAKE_STRENGTH = Mathf.Max(0f, SCREEN_SHAKE_STRENGTH);
            SCREEN_SHAKE_POS = Mathf.Max(0f, SCREEN_SHAKE_POS);
            SCREEN_SHAKE_DURATION = Mathf.Max(0f, SCREEN_SHAKE_DURATION);
            FOV_KICK = Mathf.Max(0f, FOV_KICK);
            FOV_KICK_DECAY = Mathf.Max(0f, FOV_KICK_DECAY);
            BONK_POP_RISE = Mathf.Max(0f, BONK_POP_RISE);
            BONK_POP_DURATION = Mathf.Max(0.05f, BONK_POP_DURATION);
            BONK_POP_SCALE = Mathf.Max(0f, BONK_POP_SCALE);
            TARGET_POP_SCALE = Mathf.Clamp01(TARGET_POP_SCALE);
            TARGET_POP_TIME = Mathf.Max(0.01f, TARGET_POP_TIME);
            WEAKNESS_RATE_PER_SECOND = Mathf.Max(0f, WEAKNESS_RATE_PER_SECOND);
            MIN_SPEED_MULTIPLIER = Mathf.Clamp01(MIN_SPEED_MULTIPLIER);
            MIN_JUMP_MULTIPLIER = Mathf.Clamp01(MIN_JUMP_MULTIPLIER);
            WEAK_COUGH_THRESHOLD = Mathf.Clamp01(WEAK_COUGH_THRESHOLD);
            COUGH_VOLUME = Mathf.Clamp01(COUGH_VOLUME);
            WEAK_BOB_SPEED = Mathf.Max(0f, WEAK_BOB_SPEED);
            RISK_WEAKNESS_RATE = Mathf.Clamp01(RISK_WEAKNESS_RATE);
            GHOST_GRAVITY_MULTIPLIER = Mathf.Max(0f, GHOST_GRAVITY_MULTIPLIER);
            GHOST_ALPHA = Mathf.Clamp01(GHOST_ALPHA);
            GHOST_GLIDE_ACCEL = Mathf.Max(0f, GHOST_GLIDE_ACCEL);
            GHOST_GLIDE_DECEL = Mathf.Max(0f, GHOST_GLIDE_DECEL);
            GHOST_HUM_VOLUME = Mathf.Clamp01(GHOST_HUM_VOLUME);
            GHOST_HUM_FADE = Mathf.Max(0f, GHOST_HUM_FADE);
        }
    }

    /// <summary>
    /// Tiny helper applied to a bonked collider: applies a short decaying rotational spin so the
    /// target "stumbles" comedically without any damage. Zero gameplay coupling — pure juice.
    /// </summary>
    public class BonkSpin : MonoBehaviour
    {
        public Vector3 angularVelocity = Vector3.zero;
        public float spinDuration = 0.6f;
        private float timer;
        private Rigidbody rb;

        private void OnEnable() { timer = spinDuration; rb = GetComponent<Rigidbody>(); }

        private void Update()
        {
            if (timer <= 0f) return;
            timer -= Time.deltaTime;
            float strength = Mathf.Clamp01(timer / Mathf.Max(0.001f, spinDuration));
            Vector3 vel = angularVelocity * strength;
            if (rb != null) rb.angularVelocity = vel;
            else transform.Rotate(vel * Time.deltaTime, Space.World);
            if (timer <= 0f) Destroy(this);
        }
    }

    /// <summary>
    /// Cartoon nudge for targets without a Rigidbody (e.g. CharacterController bots): knockback slide with
    /// two damped hops plus a springy wobble tilt, purely visual, zero damage. Restores pose when done.
    /// </summary>
    public class BonkNudge : MonoBehaviour
    {
        private Vector3 dir = Vector3.forward;
        private float impulse = 5f;
        private float elapsed;
        private float duration = 0.42f;
        private Vector3 basePosition;
        private Quaternion baseRotation = Quaternion.identity;
        private bool active;
        private bool rotationCaptured;

        /// <summary>Starts a bouncy knockback slide away from <paramref name="pushDir"/> scaled by impulse.</summary>
        public void Bounce(Vector3 pushDir, float strength)
        {
            if (!active)
            {
                basePosition = transform.position;
                baseRotation = transform.rotation;
                rotationCaptured = true;
            }
            dir = pushDir.sqrMagnitude > 0.01f ? pushDir.normalized : Vector3.forward;
            impulse = Mathf.Max(0f, strength);
            elapsed = 0f;
            active = true;
        }

        private void Update()
        {
            if (!active) return;
            elapsed += Time.deltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            // Fast knockback slide with ease-out.
            float ease = 1f - Mathf.Pow(1f - t, 3f);
            // Two decaying hops: big first bounce, smaller second bounce.
            float hop = Mathf.Abs(Mathf.Sin(t * Mathf.PI * 2f)) * (1f - t * 0.55f);
            Vector3 delta = dir * (impulse * 0.105f * ease) + Vector3.up * (impulse * 0.075f * hop);
            transform.position = basePosition + delta;

            // Comical springy wobble: pitch/roll around the knockback direction, damping to zero.
            if (rotationCaptured)
            {
                float wobble = Mathf.Sin(t * Mathf.PI * 3f) * (1f - t) * (1f - t) * 16f;
                Vector3 axis = Vector3.Cross(Vector3.up, dir);
                if (axis.sqrMagnitude < 0.001f) axis = Vector3.right;
                transform.rotation = baseRotation * Quaternion.AngleAxis(wobble, axis.normalized);
            }

            if (t >= 1f)
            {
                transform.position = basePosition;
                if (rotationCaptured) transform.rotation = baseRotation;
                active = false;
                Destroy(this);
            }
        }

        private void OnDisable()
        {
            if (active)
            {
                transform.position = basePosition;
                if (rotationCaptured) transform.rotation = baseRotation;
            }
            active = false;
        }
    }

    /// <summary>
    /// Short scale pop on a bonked target so the hit reads in world space (squash-and-stretch punch).
    /// Restores the original local scale when it finishes. Zero damage.
    /// </summary>
    public class TargetPop : MonoBehaviour
    {
        private Vector3 baseScale = Vector3.one;
        private float amplitude;
        private float duration = 0.22f;
        private float elapsed;
        private bool active;

        /// <summary>Starts (or restarts) a pop of the given amplitude and duration.</summary>
        public void Punch(float amp, float dur)
        {
            if (!active) baseScale = transform.localScale;
            amplitude = amp;
            duration = Mathf.Max(0.01f, dur);
            elapsed = 0f;
            active = true;
        }

        private void Update()
        {
            if (!active) return;
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            // Squash-and-stretch: vertical stretch with horizontal pinch, then a smaller rebound.
            float wave = Mathf.Sin(t * Mathf.PI) * Mathf.Cos(t * Mathf.PI * 2f) * (1f - t * 0.35f);
            float stretchY = 1f + amplitude * 1.15f * wave;
            float squashXZ = 1f - amplitude * 0.42f * wave;
            transform.localScale = new Vector3(baseScale.x * squashXZ, baseScale.y * stretchY, baseScale.z * squashXZ);
            if (t >= 1f)
            {
                transform.localScale = baseScale;
                active = false;
                Destroy(this);
            }
        }

        private void OnDisable()
        {
            if (active) transform.localScale = baseScale;
            active = false;
        }
    }

    /// <summary>
    /// World-space floating popup for a bonk ("BONK!", "SQUEAK!", ...): rises, pops in scale, fades
    /// and always faces the camera. Uses unscaled time so it animates through hitstop.
    /// </summary>
    public class BonkPopup : MonoBehaviour
    {
        private Transform cam;
        private TextMesh textMesh;
        private Color color;
        private Vector3 basePosition;
        private float rise = 0.9f;
        private float duration = 0.7f;
        private float baseScale = 0.5f;
        private float elapsed;

        public void Init(Transform camTransform, Color popColor, float popRise, float popDuration, float popScale)
        {
            cam = camTransform;
            color = popColor;
            rise = popRise;
            duration = Mathf.Max(0.05f, popDuration);
            baseScale = popScale;
            basePosition = transform.position;
            textMesh = GetComponent<TextMesh>();
        }

        private void Update()
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);

            // Rise with ease-out, pop in over the first fifth, shrink away at the end.
            float riseCurve = 1f - (1f - t) * (1f - t);
            transform.position = basePosition + Vector3.up * (rise * riseCurve);

            float popIn = Mathf.Clamp01(t / 0.2f);
            float popBack = 1f + 0.55f * Mathf.Sin(popIn * Mathf.PI);
            float wobble = 1f + 0.08f * Mathf.Sin(t * Mathf.PI * 3f) * (1f - t);
            float outScale = 1f - Mathf.Clamp01((t - 0.6f) / 0.4f);
            transform.localScale = new Vector3(baseScale * popBack * wobble * outScale, baseScale * popBack * outScale, baseScale * popBack * outScale);

            if (cam != null) transform.rotation = cam.rotation * Quaternion.Euler(0f, 0f, Mathf.Sin(t * Mathf.PI * 2f) * 7f * (1f - t));
            if (textMesh != null)
            {
                Color c = color;
                c.a = 1f - Mathf.Clamp01((t - 0.55f) / 0.45f);
                textMesh.color = c;
            }

            if (t >= 1f) Destroy(gameObject);
        }
    }

    /// <summary>
    /// Comic radial burst at a bonk impact: a ring of small emissive spikes that shoots outward,
    /// thins, and vanishes in ~0.25 s (unscaled time so it pops through hitstop). Billboarded to camera.
    /// </summary>
    public class BonkBurst : MonoBehaviour
    {
        private Transform cam;
        private Transform[] spikes;
        private Vector3[] dirs;
        private float duration = 0.26f;
        private float elapsed;
        private Material mat;

        public void Init(Transform camTransform, Color color, float dur, int count)
        {
            cam = camTransform;
            duration = Mathf.Max(0.05f, dur);
            count = Mathf.Clamp(count, 5, 12);

            Shader shader = Shader.Find("Standard");
            mat = new Material(shader != null ? shader : Shader.Find("Sprites/Default"));
            mat.color = color;
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", color * 1.6f);

            spikes = new Transform[count];
            dirs = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                float ang = (i / (float)count) * Mathf.PI * 2f + Random.Range(-0.18f, 0.18f);
                Vector3 dir = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f);
                dirs[i] = dir;

                GameObject spike = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Collider col = spike.GetComponent<Collider>();
                if (col != null) Destroy(col);
                spike.transform.SetParent(transform, false);
                spike.transform.localPosition = dir * 0.10f;
                spike.transform.localScale = new Vector3(0.03f, 0.14f, 0.03f);
                Renderer r = spike.GetComponent<Renderer>();
                if (r != null)
                {
                    r.sharedMaterial = mat;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    r.receiveShadows = false;
                }
                spikes[i] = spike.transform;
            }
        }

        private void Update()
        {
            elapsed += Time.unscaledDeltaTime;
            float t = Mathf.Clamp01(elapsed / duration);
            float outEase = 1f - Mathf.Pow(1f - t, 2.5f);
            float thickness = Mathf.Max(0.001f, 1f - t);
            for (int i = 0; i < spikes.Length; i++)
            {
                if (spikes[i] == null) continue;
                spikes[i].localPosition = dirs[i] * (0.10f + outEase * (0.30f + 0.04f * i));
                spikes[i].localScale = new Vector3(0.032f * thickness, 0.15f * (1f - t * 0.45f), 0.032f * thickness);
            }
            if (cam != null) transform.rotation = cam.rotation;
            if (t >= 1f) Destroy(gameObject);
        }

        private void OnDestroy()
        {
            if (mat != null) Destroy(mat);
        }
    }
}
