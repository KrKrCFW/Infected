using UnityEngine;

namespace Infected
{
    /// <summary>
    /// First-person CharacterController motor with Celeste-style feel: crisp ground accel/decel,
    /// reduced air steering, coyote time, jump buffering and early-release jump cut.
    /// Movement and look blocking is driven externally by <see cref="PlayerControlLock"/> through
    /// <see cref="SetBlocked"/>, never by individual tasks.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FirstPersonController : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Transform cameraPivot;
        [SerializeField] private Camera playerCamera;

        [Header("Movement")]
        [SerializeField] private float walkSpeed = 4.2f;
        [SerializeField] private float sprintSpeed = 6.0f;
        [Tooltip("How fast planar velocity reaches the wish velocity on the ground (m/s²). Higher = snappier.")]
        [SerializeField] private float groundAcceleration = 60f;
        [Tooltip("How fast planar velocity bleeds to zero on the ground with no input (m/s²).")]
        [SerializeField] private float groundDeceleration = 75f;
        [Tooltip("Ground acceleration while airborne (m/s²). Lower than groundAcceleration = less air steering.")]
        [SerializeField] private float airAcceleration = 30f;
        [Tooltip("How fast planar velocity bleeds to zero mid-air with no input (m/s²).")]
        [SerializeField] private float airDeceleration = 12f;
        [SerializeField] private float gravity = -19.6f;
        [SerializeField] private float jumpHeight = 0.85f;
        [Tooltip("Terminal downward speed (m/s).")]
        [SerializeField] private float maxFallSpeed = 25f;
        [Tooltip("Grace window after leaving the ground during which a jump still fires (seconds).")]
        [SerializeField] private float coyoteTime = 0.10f;
        [Tooltip("Window before landing during which a jump press is remembered and fires on touch-down (seconds).")]
        [SerializeField] private float jumpBufferTime = 0.12f;
        [Tooltip("Upward velocity multiplier applied when Jump is released early while rising. 1 = no cut.")]
        [Range(0f, 1f)] [SerializeField] private float jumpCutMultiplier = 0.45f;
        [SerializeField] private float mouseSensitivity = 2.1f;
        [SerializeField] private float pitchLimit = 85f;
        [Header("Crouch")]
        [SerializeField] private float crouchSpeed = 2.0f;
        [Tooltip("How far the camera drops when crouched (m). Negative = down.")]
        [SerializeField] private float crouchEyeOffset = -0.55f;
        [SerializeField] private float crouchLerpSpeed = 10f;

        [Header("Footsteps")]
        [Tooltip("Distance (m) between footsteps at walk speed.")]
        [SerializeField] private float walkStepDistance = 1.90f;
        [Tooltip("Distance (m) between footsteps when sprinting (faster cadence at the higher speed).")]
        [SerializeField] private float sprintStepDistance = 2.25f;
        [Tooltip("Distance (m) between footsteps when crouch-walking (slower cadence).")]
        [SerializeField] private float crouchStepDistance = 1.15f;
        [Tooltip("Minimum planar speed (m/s) before footsteps can trigger.")]
        [SerializeField] private float footstepMinSpeed = 0.6f;
        [SerializeField] private float walkStepVolume = 0.50f;
        [SerializeField] private float sprintStepVolume = 0.68f;
        [SerializeField] private float crouchStepVolume = 0.22f;

        private CharacterController controller;
        private ClassmateMechanicsPrototype mechanics;
        private float standingEyeY;
        private float crouchEyeOffsetCurrent;
        private bool crouching;
        private PlayerState playerState;
        private GameManager gameManager;
        private float yaw;
        private float pitch;
        private float verticalVelocity;
        private Vector3 planarVelocity;
        private float coyoteTimer;
        private float jumpBufferTimer;
        private bool jumpCutArmed;
        private bool movementBlocked;
        private bool lookBlocked;
        private bool invertY;
        private bool settingsHooked;
        private bool suspendedByController;
        private AudioSource footstepSource;
        private AudioClip footstepClip;
        private float stepDistanceAccumulator;

        public Transform CameraPivot => cameraPivot;
        public Camera PlayerCamera => playerCamera;
        public bool MovementBlocked => movementBlocked;
        public bool LookBlocked => lookBlocked;
        /// <summary>True while crouched (C / LeftControl toggle-hold).</summary>
        public bool IsCrouching => crouching;
        /// <summary>Current horizontal velocity in world space (read-only view for debugging/tests).</summary>
        public Vector3 PlanarVelocity => planarVelocity;

        private void Awake()
        {
            controller = GetComponent<CharacterController>();
            playerState = GetComponent<PlayerState>();
            if (playerState == null) playerState = GetComponentInParent<PlayerState>();
            gameManager = GameManager.Instance;
            if (cameraPivot == null)
            {
                Transform found = transform.Find("CameraPivot");
                if (found != null) cameraPivot = found;
            }
            if (playerCamera == null && cameraPivot != null)
            {
                playerCamera = cameraPivot.GetComponentInChildren<Camera>(true);
            }
            yaw = transform.eulerAngles.y;
            pitch = 0f;
            standingEyeY = cameraPivot != null ? cameraPivot.localPosition.y : 1.62f;
            // Classmate mechanics ride on the real player: harmless props, weakness (cough/sway) and
            // the exile zombie-ghost. Added here so existing scenes pick it up without a rebuild.
            mechanics = GetComponent<ClassmateMechanicsPrototype>();
            if (mechanics == null) mechanics = gameObject.AddComponent<ClassmateMechanicsPrototype>();

            // Footstep one-shots from the imported SFX_Footstep clip (Resources mirror), skipped if missing.
            footstepClip = AudioAssetLibrary.LoadClip("SFX_Footstep");
            if (footstepClip != null)
            {
                footstepSource = gameObject.AddComponent<AudioSource>();
                footstepSource.playOnAwake = false;
                footstepSource.loop = false;
                footstepSource.spatialBlend = 0f;
                footstepSource.volume = 1f;
                footstepSource.pitch = 1f;
                footstepSource.dopplerLevel = 0f;
                footstepSource.reverbZoneMix = 0f;
            }
        }

        private void OnEnable()
        {
            if (!settingsHooked)
            {
                GameSettings.Changed += ApplySettings;
                settingsHooked = true;
            }
            ApplySettings();
        }

        private void OnDisable()
        {
            if (settingsHooked)
            {
                GameSettings.Changed -= ApplySettings;
                settingsHooked = false;
            }
        }

        /// <summary>Applies persisted mouse sensitivity / invert-Y (and camera FOV) from GameSettings (I13/D11).</summary>
        private void ApplySettings()
        {
            mouseSensitivity = Mathf.Clamp(GameSettings.MouseSensitivity, GameSettings.MinMouseSensitivity, GameSettings.MaxMouseSensitivity);
            invertY = GameSettings.InvertY;
            if (playerCamera != null) playerCamera.fieldOfView = Mathf.Clamp(GameSettings.FieldOfView, GameSettings.MinFieldOfView, GameSettings.MaxFieldOfView);
        }

        private void Start()
        {
            // If no PlayerControlLock exists, this controller still owns the cursor baseline.
            if (GetComponent<PlayerControlLock>() == null)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        /// <summary>Called by PlayerControlLock. Never call this from task scripts directly.</summary>
        public void SetBlocked(bool blockMovement, bool blockLook)
        {
            movementBlocked = blockMovement;
            lookBlocked = blockLook;
        }

        /// <summary>Re-reads yaw from the transform after an external teleport (e.g. vent exit).</summary>
        public void SyncLookFromTransform()
        {
            yaw = transform.eulerAngles.y;
            pitch = 0f;
            verticalVelocity = 0f;
            planarVelocity = Vector3.zero;
            coyoteTimer = 0f;
            jumpBufferTimer = 0f;
            jumpCutArmed = false;
            if (cameraPivot != null) cameraPivot.localRotation = Quaternion.identity;
        }

        private void Update()
        {
            // PlayerVentController disables the CharacterController while the camera rides the vent.
            // While disabled Update skipped the timers; clear stale velocity, timers and look on re-enable
            // so a forced vent abort (role change, round end, disable) cannot resume a mid-air or buffered state.
            if (controller == null) return;
            if (!controller.enabled)
            {
                suspendedByController = true;
                return;
            }
            if (suspendedByController)
            {
                suspendedByController = false;
                SyncLookFromTransform();
            }

            // Exiled/dead players and a finished round have no movement or look even without a modal lock.
            // Exception: the eliminated Zombie-Ghost (ClassmateMechanicsPrototype) keeps roaming.
            GameManager gm = GameManager.Instance != null ? GameManager.Instance : gameManager;
            bool ghost = mechanics != null && mechanics.IsGhost;
            bool noControl = (gm != null && gm.IsRoundOver) || (!ghost && playerState != null && !playerState.IsAlive);
            bool blockLook = lookBlocked || noControl;
            bool blockMove = movementBlocked || noControl;
            bool cursorLocked = Cursor.lockState == CursorLockMode.Locked;
            bool canMove = !blockMove && cursorLocked;

            if (!blockLook && cursorLocked && cameraPivot != null)
            {
                float mouseX = Input.GetAxisRaw("Mouse X") * mouseSensitivity;
                float mouseY = Input.GetAxisRaw("Mouse Y") * mouseSensitivity * (invertY ? -1f : 1f);

                yaw += mouseX;
                pitch = Mathf.Clamp(pitch - mouseY, -pitchLimit, pitchLimit);

                transform.rotation = Quaternion.Euler(0f, yaw, 0f);
                cameraPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
            }

            // Crouch (hold C or LeftControl): smooth camera drop, slower movement, no sprint.
            crouching = canMove && (Input.GetKey(KeyCode.C) || Input.GetKey(KeyCode.LeftControl));
            float crouchTarget = crouching ? crouchEyeOffset : 0f;
            crouchEyeOffsetCurrent = crouchLerpSpeed > 0f
                ? Mathf.Lerp(crouchEyeOffsetCurrent, crouchTarget, 1f - Mathf.Exp(-crouchLerpSpeed * Time.deltaTime))
                : crouchTarget;
            if (cameraPivot != null)
            {
                Vector3 pivotLocal = cameraPivot.localPosition;
                pivotLocal.y = standingEyeY + crouchEyeOffsetCurrent;
                cameraPivot.localPosition = pivotLocal;
            }

            float dt = Time.deltaTime;
            bool grounded = controller.isGrounded;

            // Coyote window starts the moment ground contact is lost.
            if (grounded) coyoteTimer = coyoteTime;
            else coyoteTimer = Mathf.Max(0f, coyoteTimer - dt);

            // Buffer a jump press even if it lands slightly before touch-down.
            if (canMove && Input.GetButtonDown("Jump")) jumpBufferTimer = Mathf.Max(0.01f, jumpBufferTime);
            else jumpBufferTimer = Mathf.Max(0f, jumpBufferTimer - dt);

            // --- Horizontal: accelerate toward the wish velocity at ground or air rate. ---
            Vector3 wish = Vector3.zero;
            bool sprintingNow = false;
            if (canMove)
            {
                float horizontal = Input.GetAxisRaw("Horizontal");
                float vertical = Input.GetAxisRaw("Vertical");
                Vector3 input = Vector3.ClampMagnitude(new Vector3(horizontal, 0f, vertical), 1f);
                sprintingNow = !crouching && (Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));
                float speed = crouching ? crouchSpeed : (sprintingNow ? sprintSpeed : walkSpeed);
                if (mechanics != null) speed *= mechanics.SpeedMultiplier; // infection weakness
                wish = transform.TransformDirection(input) * speed;
            }

            bool hasInput = wish.sqrMagnitude > 0.0001f;
            float rate = grounded
                ? (hasInput ? groundAcceleration : groundDeceleration)
                : (hasInput ? airAcceleration : airDeceleration);
            if (mechanics != null) rate *= mechanics.GlideRateScale; // ghost glides instead of snapping
            planarVelocity = Vector3.MoveTowards(planarVelocity, wish, Mathf.Max(0f, rate) * dt);
            if (!hasInput && planarVelocity.sqrMagnitude < 0.0001f) planarVelocity = Vector3.zero;

            // --- Vertical: gravity, jump with coyote/buffer, early-release jump cut. ---
            float jumpH = jumpHeight * (mechanics != null ? mechanics.JumpMultiplier : 1f);
            float effectiveGravity = gravity * (mechanics != null ? mechanics.GravityMultiplier : 1f);
            if (grounded)
            {
                if (verticalVelocity < 0f) verticalVelocity = -2f;
                jumpCutArmed = false;

                if (canMove && jumpBufferTimer > 0f && jumpH > 0f && gravity < 0f)
                {
                    // +0.5*|g|*dt compensates the gravity step applied before Move (semi-implicit Euler).
                    verticalVelocity = Mathf.Sqrt(jumpH * -2f * effectiveGravity) + 0.5f * -effectiveGravity * dt;
                    jumpBufferTimer = 0f;
                    coyoteTimer = 0f;
                    // Only a button held at launch arms the cut; a tapped buffer that landed unheld keeps full height.
                    jumpCutArmed = Input.GetButton("Jump");
                }
            }
            else if (canMove && coyoteTimer > 0f && jumpBufferTimer > 0f && jumpH > 0f && gravity < 0f)
            {
                // Walked off a ledge moments ago and pressed Jump: honour it.
                verticalVelocity = Mathf.Sqrt(jumpH * -2f * effectiveGravity) + 0.5f * -effectiveGravity * dt;
                jumpBufferTimer = 0f;
                coyoteTimer = 0f;
                jumpCutArmed = Input.GetButton("Jump");
            }

            if (jumpCutArmed && verticalVelocity > 0f && !Input.GetButton("Jump"))
            {
                verticalVelocity *= Mathf.Clamp01(jumpCutMultiplier);
                jumpCutArmed = false;
            }
            if (verticalVelocity <= 0f) jumpCutArmed = false;

            verticalVelocity += effectiveGravity * dt;
            if (maxFallSpeed > 0f) verticalVelocity = Mathf.Max(verticalVelocity, -maxFallSpeed);

            Vector3 velocity = planarVelocity + Vector3.up * verticalVelocity;
            controller.Move(velocity * dt);

            // A ceiling stopped the rise: kill upward velocity now so the fall starts immediately.
            if ((controller.collisionFlags & CollisionFlags.Above) != 0 && verticalVelocity > 0f)
            {
                verticalVelocity = 0f;
                jumpCutArmed = false;
            }
            // Grounded contact after Move: keep the stick force and jump state honest for the next frame.
            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;

            UpdateFootsteps(canMove, crouching, sprintingNow, dt);
        }

        /// <summary>
        /// Distance-based footstep cadence tied to actual planar speed: walk stride 1.9 m, sprint 2.25 m
        /// (quicker steps at the higher speed), crouch 1.15 m (slower and quieter). Ghosts float silently.
        /// </summary>
        private void UpdateFootsteps(bool canMove, bool isCrouching, bool isSprinting, float dt)
        {
            bool ghost = mechanics != null && mechanics.IsGhost;
            float planarSpeed = new Vector2(planarVelocity.x, planarVelocity.z).magnitude;
            bool stepping = controller.isGrounded && canMove && !ghost && planarSpeed > footstepMinSpeed;
            if (!stepping)
            {
                stepDistanceAccumulator = 0f;
                return;
            }

            stepDistanceAccumulator += planarSpeed * dt;
            float stride = isCrouching ? Mathf.Max(0.2f, crouchStepDistance) : (isSprinting ? Mathf.Max(0.2f, sprintStepDistance) : Mathf.Max(0.2f, walkStepDistance));
            if (stepDistanceAccumulator < stride) return;

            stepDistanceAccumulator = 0f;
            PlayFootstep(isCrouching, isSprinting);
        }

        private void PlayFootstep(bool isCrouching, bool isSprinting)
        {
            if (footstepSource == null || footstepClip == null) return;
            float volume = isCrouching ? crouchStepVolume : (isSprinting ? sprintStepVolume : walkStepVolume);
            float pitch = 1f + UnityEngine.Random.Range(-0.07f, 0.07f) + (isCrouching ? -0.09f : (isSprinting ? 0.08f : 0f));
            footstepSource.pitch = Mathf.Clamp(pitch, 0.7f, 1.35f);
            footstepSource.PlayOneShot(footstepClip, Mathf.Clamp01(volume));
        }
    }
}
