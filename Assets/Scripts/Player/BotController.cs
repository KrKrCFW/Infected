using UnityEngine;
using UnityEngine.Rendering;

namespace Infected
{
    /// <summary>
    /// Body + presentation for one bot player. Each bot owns a normal PlayerState (non-local) so it is a
    /// first-class member of the roster: meetings include it as a voter, ProximityInfection can infect it,
    /// and GameManager win conditions count it. Movement, task work, perception and voting live in
    /// BotNavigator / BotTaskAgent / BotMind, attached at runtime so the serialized scene stays valid.
    /// </summary>
    [RequireComponent(typeof(PlayerState))]
    public class BotController : MonoBehaviour
    {
        private const float MaxFrameDelta = 0.333f;
        private const float WalkSpeedThreshold = 0.08f;

        private static readonly int BaseColorId = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static Font sharedLabelFont;

        [Header("Patrol (world-space loop, seeded by InfectedSceneBuilder)")]
        [SerializeField] private Vector3[] waypoints;
        [SerializeField] private float moveSpeed = 1.7f;
        [SerializeField] private float turnSpeedDegrees = 420f;
        [SerializeField] private float minPause = 1.2f;
        [SerializeField] private float maxPause = 3.4f;
        [SerializeField] private float arriveRadius = 0.08f;

        [Header("Voting")]
        [SerializeField] private float voteDelayMin = 0.8f;
        [SerializeField] private float voteDelayMax = 2.2f;
        [SerializeField, Range(0f, 1f)] private float healthyAbstainChance = 0.2f;

        [Header("Visuals (Dex prefab in InfectedSceneBuilder.BuildBots, stick-figure fallback otherwise)")]
        [SerializeField] private Transform visualRoot;
        [SerializeField] private Renderer[] bodyRenderers;
        [SerializeField] private Transform leftLegPivot;
        [SerializeField] private Transform rightLegPivot;
        [SerializeField] private Transform leftArmPivot;
        [SerializeField] private Transform rightArmPivot;
        [SerializeField] private float legSwingDegrees = 32f;
        [SerializeField] private float armSwingDegrees = 24f;
        [SerializeField] private DexCharacterDriver dexDriver;
        [SerializeField] private Font labelFont;

        [Header("Nameplate fade (camera distance in metres)")]
        [SerializeField] private float nameFadeStartDistance = 8f;
        [SerializeField] private float nameFadeEndDistance = 20f;

        [Header("Role colors")]
        [SerializeField] private Color healthyBodyColor = new Color(0.72f, 0.79f, 0.9f, 1f);
        [SerializeField] private Color infectedBodyColor = new Color(0.36f, 0.72f, 0.32f, 1f);
        [SerializeField] private Color cursedBodyColor = new Color(0.62f, 0.32f, 0.82f, 1f);
        [SerializeField] private Color infectedLabelColor = new Color(0.72f, 1f, 0.68f, 1f);
        [SerializeField] private Color cursedLabelColor = new Color(0.92f, 0.72f, 1f, 1f);

        private PlayerState state;
        private GameManager gameManager;
        private BotNavigator navigator;
        private BotMind mind;
        private float bobPhase;
        private float workingPhase;
        private float strideScale = 1f;
        private int poseMode; // 0 idle, 1 walk, 2 work
        private bool workingPose;
        private bool venting;

        private TextMesh nameLabel;
        private static Material sharedNameLabelMaterial;
        private static Shader sharedNameLabelShader;
        private Color nameLabelBaseColor = Color.white;
        private float lastNameAlpha = -1f;
        private MaterialPropertyBlock propertyBlock;
        private MaterialPropertyBlock accentBlock;
        private Renderer accentRenderer;
        private Camera cachedCamera;
        private float idlePhase;

        // ------------------------------------------------------------------ body API for BotMind / BotTaskAgent

        public PlayerState State => state;
        public Vector3 Position => transform.position;
        public Vector3[] Waypoints => waypoints;
        public float MinPause => Mathf.Max(0.1f, minPause);
        public float MaxPause => Mathf.Max(minPause, maxPause);
        public float VoteDelayMin => voteDelayMin;
        public float VoteDelayMax => voteDelayMax;
        public float HealthyAbstainChance => healthyAbstainChance;
        public bool HasGoal => navigator != null && navigator.HasGoal;
        public bool Arrived => navigator != null && navigator.HasGoal && navigator.Arrived;

        /// <summary>Set once after the navigator abandons a blocked final leg; cleared by GoTo / CancelGoal.</summary>
        public bool GoalFailed => navigator != null && navigator.GoalFailed;

        public bool GoTo(Vector3 point)
        {
            if (navigator == null) return false;
            if (!navigator.SetGoal(point)) return false;
            workingPose = false;
            return true;
        }

        public void CancelGoal()
        {
            if (navigator != null && navigator.HasGoal) navigator.ClearGoal();
        }

        public void Face(Vector3 worldPoint)
        {
            if (navigator != null) navigator.FacePoint(worldPoint);
        }

        public void ClearFace()
        {
            if (navigator != null) navigator.ClearFacing();
        }

        public void SetWorking(bool value)
        {
            workingPose = value;
            if (dexDriver != null) dexDriver.SetWorking(value);
        }

        /// <summary>Moves the body to a world position immediately (used when a vent trip emerges at the destination).</summary>
        public void TeleportTo(Vector3 position)
        {
            if (navigator != null) navigator.SnapTo(position);
            else transform.position = position;
        }

        /// <summary>
        /// Hides the rig and name tag while the bot travels through the vent graph. Entering cancels any
        /// walk goal and pose so the bot does not stride or work inside the ducts.
        /// </summary>
        public void SetVenting(bool value)
        {
            if (venting == value) return;
            venting = value;
            if (venting)
            {
                CancelGoal();
                workingPose = false;
                poseMode = 0;
                ResetPose();
            }
            ApplyVisualState();
        }

        // ------------------------------------------------------------------ lifecycle

        private void Awake()
        {
            state = GetComponent<PlayerState>();
            if (state == null)
            {
                enabled = false;
                return;
            }

            state.RoleChanged += HandleRoleChanged;
            bobPhase = state.PlayerId * 1.37f;
            workingPhase = state.PlayerId * 0.9f;
            idlePhase = 1.37f + Mathf.Abs(state.PlayerId) * 1.93f;
            strideScale = 0.92f + 0.04f * (Mathf.Abs(state.PlayerId) % 4);

            navigator = GetComponent<BotNavigator>();
            if (navigator == null) navigator = gameObject.AddComponent<BotNavigator>();
            navigator.Bind(state, Mathf.Max(0.4f, moveSpeed), Mathf.Max(60f, turnSpeedDegrees), arriveRadius);

            mind = GetComponent<BotMind>();
            if (mind == null) mind = gameObject.AddComponent<BotMind>();
            mind.Bind(state, this);
        }

        private void Start()
        {
            gameManager = GameManager.Instance;
            if (gameManager != null) gameManager.RoundRestarted += HandleRoundRestarted;

            if (waypoints != null && waypoints.Length > 0 && navigator != null) navigator.SnapTo(waypoints[0]);

            EnsureNameLabel();
            SetupAccent();
            ApplyVisualState();
        }

        private void OnDestroy()
        {
            if (state != null) state.RoleChanged -= HandleRoleChanged;
            if (gameManager != null) gameManager.RoundRestarted -= HandleRoundRestarted;
        }

        private void Update()
        {
            if (state == null) return;

            if (gameManager == null)
            {
                gameManager = GameManager.Instance;
                if (gameManager != null) gameManager.RoundRestarted += HandleRoundRestarted;
            }

            float dt = Mathf.Min(Time.deltaTime, MaxFrameDelta);
            if (mind != null) mind.Tick(dt);
            if (navigator != null) navigator.Tick(dt);
            UpdatePresentation(dt);
        }

        private void LateUpdate()
        {
            if (nameLabel == null || !nameLabel.gameObject.activeSelf) return;
            if (cachedCamera == null)
            {
                cachedCamera = Camera.main;
                if (cachedCamera == null) return;
            }
            nameLabel.transform.rotation = cachedCamera.transform.rotation;

            // Keep the depth-tested text material bound to the dynamic font atlas after glyph builds.
            if (sharedNameLabelMaterial != null && labelFont != null && labelFont.material != null)
            {
                Texture atlas = labelFont.material.mainTexture;
                if (atlas != null && sharedNameLabelMaterial.mainTexture != atlas) sharedNameLabelMaterial.mainTexture = atlas;
            }

            // Distance fade: full opacity inside the near band, gone by the far band so hallways stay clean.
            float start = Mathf.Max(0.5f, nameFadeStartDistance);
            float end = Mathf.Max(start + 0.5f, nameFadeEndDistance);
            float distance = Vector3.Distance(cachedCamera.transform.position, nameLabel.transform.position);
            float fade = Mathf.Clamp01((end - distance) / (end - start));
            float alpha = Mathf.Round(nameLabelBaseColor.a * fade * 24f) / 24f;
            if (Mathf.Abs(alpha - lastNameAlpha) > 0.001f)
            {
                lastNameAlpha = alpha;
                ApplyNameLabelColor(alpha);
            }
        }

        // ------------------------------------------------------------------ presentation

        private void UpdatePresentation(float dt)
        {
            if (state.Role == PlayerRole.Exiled) return;

            float speed = navigator != null ? navigator.CurrentSpeed : 0f;
            UpdateIdleLook(dt, speed);
            if (dexDriver != null)
            {
                // Authored Dex clips: drive by planar speed, latch Work only while standing at a station.
                if (speed > WalkSpeedThreshold)
                {
                    poseMode = 1;
                    dexDriver.DriveManual(speed, false);
                }
                else if (workingPose)
                {
                    poseMode = 2;
                    dexDriver.DriveManual(0f, true);
                }
                else
                {
                    poseMode = 0;
                    dexDriver.DriveManual(0f, false);
                }
                return;
            }

            if (speed > WalkSpeedThreshold)
            {
                poseMode = 1;
                bobPhase += dt * Mathf.Max(4.5f, speed * 5.2f * strideScale);
                float amp = Mathf.Clamp(speed / 1.6f, 0.45f, 1.15f);
                float swing = Mathf.Sin(bobPhase);
                if (visualRoot != null) visualRoot.localPosition = new Vector3(0f, Mathf.Abs(swing) * 0.04f * amp, 0f);
                if (leftLegPivot != null) leftLegPivot.localRotation = Quaternion.Euler(swing * amp * legSwingDegrees, 0f, 0f);
                if (rightLegPivot != null) rightLegPivot.localRotation = Quaternion.Euler(-swing * amp * legSwingDegrees, 0f, 0f);
                if (leftArmPivot != null) leftArmPivot.localRotation = Quaternion.Euler(-swing * amp * armSwingDegrees, 0f, 0f);
                if (rightArmPivot != null) rightArmPivot.localRotation = Quaternion.Euler(swing * amp * armSwingDegrees, 0f, 0f);
                return;
            }

            if (workingPose)
            {
                bool entering = poseMode != 2;
                poseMode = 2;
                workingPhase += dt * Mathf.PI * 2f * 1.25f;
                if (entering)
                {
                    if (leftLegPivot != null) leftLegPivot.localRotation = Quaternion.identity;
                    if (rightLegPivot != null) rightLegPivot.localRotation = Quaternion.identity;
                }
                if (visualRoot != null) visualRoot.localPosition = new Vector3(0f, Mathf.Sin(workingPhase) * 0.006f, 0f);
                float osc = Mathf.Sin(workingPhase) * 7f;
                if (rightArmPivot != null) rightArmPivot.localRotation = Quaternion.Euler(-62f + osc, 0f, 0f);
                if (leftArmPivot != null) leftArmPivot.localRotation = Quaternion.Euler(-16f - osc * 0.35f, 0f, 0f);
                return;
            }

            if (poseMode != 0)
            {
                poseMode = 0;
                ResetPose();
            }
        }

        /// <summary>
        /// Idle life: while standing still (not walking, not working) the body slowly glances around
        /// on a per-bot phase offset. Moving or working snaps the rig back to neutral orientation.
        /// </summary>
        private void UpdateIdleLook(float dt, float speed)
        {
            if (visualRoot == null || venting) return;

            bool idle = speed <= WalkSpeedThreshold && !workingPose;
            float blend;
            Quaternion target;
            if (idle)
            {
                float t = Time.time;
                float yaw = Mathf.Sin(t * 0.55f + idlePhase) * 20f + Mathf.Sin(t * 0.27f + idlePhase * 1.7f) * 9f;
                float pitch = Mathf.Sin(t * 0.43f + idlePhase * 2.3f) * 5f;
                target = Quaternion.Euler(pitch, yaw, 0f);
                blend = 1f - Mathf.Exp(-3.2f * Mathf.Max(0f, dt));
            }
            else
            {
                target = Quaternion.identity;
                blend = 1f - Mathf.Exp(-9f * Mathf.Max(0f, dt));
            }
            visualRoot.localRotation = Quaternion.Slerp(visualRoot.localRotation, target, blend);
        }

        private void ResetPose()
        {
            if (dexDriver != null) dexDriver.DriveManual(0f, false);
            if (visualRoot != null)
            {
                visualRoot.localPosition = Vector3.zero;
                visualRoot.localRotation = Quaternion.identity;
            }
            if (leftLegPivot != null) leftLegPivot.localRotation = Quaternion.identity;
            if (rightLegPivot != null) rightLegPivot.localRotation = Quaternion.identity;
            if (leftArmPivot != null) leftArmPivot.localRotation = Quaternion.identity;
            if (rightArmPivot != null) rightArmPivot.localRotation = Quaternion.identity;
        }

        private void HandleRoundRestarted()
        {
            if (waypoints != null && waypoints.Length > 0 && navigator != null) navigator.SnapTo(waypoints[0]);
            venting = false;
            workingPose = false;
            poseMode = 0;
            ResetPose();
            ApplyVisualState();
        }

        private void HandleRoleChanged(PlayerState player, PlayerRole previous, PlayerRole next)
        {
            if (previous == PlayerRole.Exiled && next != PlayerRole.Exiled)
            {
                if (waypoints != null && waypoints.Length > 0 && navigator != null) navigator.SnapTo(waypoints[0]);
                workingPose = false;
                poseMode = 0;
                ResetPose();
                if (mind != null) mind.NotifyRevived();
            }
            if (previous == PlayerRole.CursedImposter && next != PlayerRole.CursedImposter)
            {
                if (mind != null) mind.CancelSabotageVent();
            }
            if (next == PlayerRole.Exiled)
            {
                CancelGoal();
                venting = false;
                workingPose = false;
                poseMode = 0;
                ResetPose();
            }
            ApplyVisualState();
            if (next != previous)
            {
                Debug.Log($"[Bot] {state.DisplayName} role {previous} -> {next}.");
            }
        }

        private void ApplyVisualState()
        {
            if (state == null) return;
            bool exiled = state.Role == PlayerRole.Exiled;
            bool hidden = exiled || venting;
            if (visualRoot != null && visualRoot.gameObject.activeSelf == hidden)
            {
                visualRoot.gameObject.SetActive(!hidden);
            }
            if (nameLabel != null && nameLabel.gameObject.activeSelf == hidden)
            {
                nameLabel.gameObject.SetActive(!hidden);
            }
            if (exiled)
            {
                poseMode = 0;
                ResetPose();
                return;
            }
            if (venting) return;

            Color bodyColor = state.Role == PlayerRole.CursedImposter ? cursedBodyColor
                : state.Role == PlayerRole.Infected ? infectedBodyColor
                : healthyBodyColor;

            if (bodyRenderers != null && bodyRenderers.Length > 0)
            {
                if (propertyBlock == null) propertyBlock = new MaterialPropertyBlock();
                for (int i = 0; i < bodyRenderers.Length; i++)
                {
                    Renderer part = bodyRenderers[i];
                    if (part == null) continue;
                    part.GetPropertyBlock(propertyBlock);
                    propertyBlock.SetColor(BaseColorId, bodyColor);
                    propertyBlock.SetColor(EmissionColorId, bodyColor * 0.22f);
                    part.SetPropertyBlock(propertyBlock);
                }
            }

            if (nameLabel != null)
            {
                nameLabelBaseColor = state.Role == PlayerRole.CursedImposter ? cursedLabelColor
                    : state.Role == PlayerRole.Infected ? infectedLabelColor
                    : Color.white;
                lastNameAlpha = -1f;
                ApplyNameLabelColor(nameLabelBaseColor.a);
            }
        }

        private void ApplyNameLabelColor(float alpha)
        {
            if (nameLabel == null) return;
            nameLabel.color = new Color(nameLabelBaseColor.r, nameLabelBaseColor.g, nameLabelBaseColor.b, Mathf.Clamp01(alpha));
        }

        /// <summary>Per-bot accessory tint so the five stick figures read as different people, not clones.</summary>
        private void SetupAccent()
        {
            if (visualRoot == null || state == null) return;
            Transform tie = visualRoot.Find("Tie");
            if (tie == null) tie = visualRoot.Find("Backpack");
            if (tie == null) return;
            accentRenderer = tie.GetComponent<Renderer>();
            if (accentRenderer == null) return;

            float hue = Mathf.Repeat(0.06f + 0.19f * Mathf.Abs(state.PlayerId % 5), 1f);
            Color accent = Color.HSVToRGB(hue, 0.62f, 0.86f);
            if (accentBlock == null) accentBlock = new MaterialPropertyBlock();
            accentRenderer.GetPropertyBlock(accentBlock);
            accentBlock.SetColor(BaseColorId, accent);
            accentRenderer.SetPropertyBlock(accentBlock);
        }

        private void EnsureNameLabel()
        {
            if (nameLabel != null || state == null) return;
            GameObject go = new GameObject("NameLabel");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 2.14f, 0f);
            go.layer = gameObject.layer;

            TextMesh mesh = go.AddComponent<TextMesh>();
            // Unity 2022 no longer ships Arial as a builtin extra resource; fall back to an OS font at runtime
            // (Segoe UI / Arial first, then any installed font) so the name tag renders in the built player.
            // One shared Font for all bots: a per-bot dynamic font duplicates the atlas texture.
            if (labelFont == null)
            {
                if (sharedLabelFont == null)
                {
                    sharedLabelFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "Tahoma" }, 48);
                    if (sharedLabelFont == null) sharedLabelFont = Font.CreateDynamicFontFromOSFont(Font.GetOSInstalledFontNames(), 48);
                }
                labelFont = sharedLabelFont;
            }
            if (labelFont != null)
            {
                mesh.font = labelFont;
                MeshRenderer fontRenderer = go.GetComponent<MeshRenderer>();
                if (fontRenderer != null && labelFont.material != null) fontRenderer.sharedMaterial = labelFont.material;
            }
            mesh.text = state.DisplayName;
            mesh.fontSize = 64;
            mesh.characterSize = 0.036f;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = Color.white;

            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                // Unity's default font material (GUI/Text Shader) is ZTest Always, so nameplates bled through walls.
                // A shared depth-tested material keeps labels readable only when the bot is in line of sight.
                Material depthMat = ResolveNameLabelMaterial(labelFont);
                if (depthMat != null) renderer.sharedMaterial = depthMat;
            }
            nameLabel = mesh;
        }

        private static Material ResolveNameLabelMaterial(Font font)
        {
            if (sharedNameLabelMaterial != null) return sharedNameLabelMaterial;
            if (sharedNameLabelShader == null)
            {
                sharedNameLabelShader = Resources.Load<Shader>("Shaders/WorldText");
                if (sharedNameLabelShader == null) sharedNameLabelShader = Shader.Find("Infected/WorldText");
            }
            if (sharedNameLabelShader == null) return null;
            sharedNameLabelMaterial = new Material(sharedNameLabelShader);
            sharedNameLabelMaterial.name = "WorldText (Runtime)";
            sharedNameLabelMaterial.SetColor("_Color", Color.white);
            if (font != null && font.material != null) sharedNameLabelMaterial.mainTexture = font.material.mainTexture;
            return sharedNameLabelMaterial;
        }
    }
}
