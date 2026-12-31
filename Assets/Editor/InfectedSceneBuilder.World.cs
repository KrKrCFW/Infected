using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEditor;

namespace Infected.EditorTools
{
    public partial class InfectedSceneBuilder
    {
        // Layout constants (metres on the XZ plane, y = 0 floor, y = 3.2 ceiling).
        private const float CorridorNorthZ = 2f;
        private const float CorridorSouthZ = -2f;
        private const float OuterNorthZ = 14.5f;
        private const float OuterSouthZ = -14.5f;
        private const float OuterWestX = -19.5f;
        private const float OuterEastX = 24.5f;

        private static readonly float[] RoomCenterXs = { -13.5f, -2f, 8.5f, 19f };
        private static readonly float[] PartitionXs = { -7.5f, 3.5f, 13.5f };
        private static readonly float[] RoomCenterZs = { 8.25f, -8.25f };

        private DayCycleManager dayCycle;
        private GameManager gameManager;
        private DataTaskManager dataTaskManager;
        private FruitTaskManager fruitTaskManager;
        private VentNetwork ventNetwork;
        private SfxDirector sfxDirector;
        private VotingManager votingManager;
        private MeetingPanel meetingPanel;

        private readonly List<DataTaskStation> downloadCandidates = new List<DataTaskStation>();
        private DataTaskStation uploadStation;

        private PlayerState playerState;
        private PlayerInteractor playerInteractor;
        private PlayerVentController playerVentController;
        private PlayerControlLock playerControlLock;
        private CodeTaskPanel codePanel;
        private WirePanel wirePanel;
        private DataTaskUI dataTaskUi;

        // ------------------------------------------------------------------ Lighting

        private void BuildLighting()
        {
            GameObject lighting = CreateEmpty("Lighting", managersRoot.transform, Vector3.zero, Vector3.zero);

            // Real day-sun / night-moon pass: both directionals are driven per phase by DayCycleManager
            // (CreateDefaultProfiles). Sun: warm golden-white from the east/courtyard side, readable soft
            // shadows. Moon: cool blue-silver from the south-east with soft shadows so window shafts read.
            sunLight = CreateDirectional(lighting.transform, "SunLight", new Color(1f, 0.95f, 0.84f), 1.25f,
                new Vector3(54f, -28f, 0f), LightShadows.Soft);
            sunLight.shadowStrength = 0.84f;
            sunLight.shadowBias = 0.03f;
            sunLight.shadowNormalBias = 0.35f;
            moonLight = CreateDirectional(lighting.transform, "MoonLight", new Color(0.50f, 0.62f, 1f), 0.30f,
                new Vector3(30f, -62f, 0f), LightShadows.Soft);
            moonLight.shadowStrength = 0.55f;
            moonLight.shadowBias = 0.03f;
            moonLight.shadowNormalBias = 0.35f;

            // One fluorescent fixture per room + corridor so night phases stay navigable. Visibility pass:
            // raised from 0.36 / 0.22 to 0.80 / 0.52 so pools of light read on floors, walls and ceilings.
            for (int z = 0; z < RoomCenterZs.Length; z++)
            {
                for (int x = 0; x < RoomCenterXs.Length; x++)
                {
                    CreateRoomLight(lighting.transform, $"RoomLight_{x}_{z}",
                        new Vector3(RoomCenterXs[x], 2.85f, RoomCenterZs[z]), 12.5f, 0.90f, new Color(1f, 0.9f, 0.78f));
                }
            }

            for (int x = 0; x < RoomCenterXs.Length; x++)
            {
                CreateRoomLight(lighting.transform, $"CorridorLight_{x}",
                    new Vector3(RoomCenterXs[x], 2.85f, 0f), 10.5f, 0.60f, new Color(0.92f, 0.94f, 1f));
            }

            // Visual polish pass: cool fills between door bays, coloured door washes tied to each
            // room accent, and red emergency lamps at both corridor ends for silhouette depth.
            for (int p = 0; p < PartitionXs.Length; p++)
            {
                CreateRoomLight(lighting.transform, $"CorridorFill_{p}",
                    new Vector3(PartitionXs[p], 2.85f, 0f), 9f, 0.42f, new Color(0.78f, 0.84f, 1f));
            }

            // Readable-horror bounce: low warm fill along each corridor bay at wainscot height so baseboards,
            // chair rails and doorway frames keep a readable silhouette. Cheap shadowless points.
            for (int b = 0; b < RoomCenterXs.Length; b++)
            {
                CreateRoomLight(lighting.transform, $"CorridorBounce_{b}",
                    new Vector3(RoomCenterXs[b], 0.55f, 0f), 5.5f, 0.30f, new Color(1f, 0.86f, 0.72f));
            }

            for (int d = 0; d < RoomCenterXs.Length; d++)
            {
                CreateRoomLight(lighting.transform, $"DoorWash_N{d}",
                    new Vector3(RoomCenterXs[d], 2.72f, CorridorNorthZ - 0.55f), 4f, 0.50f, RoomAccentColors[d]);
                CreateRoomLight(lighting.transform, $"DoorWash_S{d}",
                    new Vector3(RoomCenterXs[d], 2.72f, CorridorSouthZ + 0.55f), 4f, 0.50f, RoomAccentColors[d + 4]);
            }

            CreateRoomLight(lighting.transform, "EmergencyLight_West",
                new Vector3(OuterWestX + 0.7f, 2.75f, 0f), 0.24f, 5.5f, new Color(1f, 0.28f, 0.2f));
            CreateRoomLight(lighting.transform, "EmergencyLight_East",
                new Vector3(OuterEastX - 0.7f, 2.75f, 0f), 0.24f, 5.5f, new Color(1f, 0.28f, 0.2f));

            BuildStationPoolLights(lighting.transform);
            BuildWingLights(lighting.transform);
        }

        /// <summary>
        /// Visibility pass: soft warm/cool pool lights above the key task stations so desks, terminals and
        /// machinery sit in readable light instead of muddy darkness. Positioned off the fixture grid so
        /// FluorescentFlicker never binds to them. Shadows off for cost.
        /// </summary>
        private void BuildStationPoolLights(Transform parent)
        {
            // Maintenance — warm tungsten over the code terminal, cool white over the generator, warm low
            // fills on the supply side and east work area (room centre fixture stays steady).
            CreateRoomLight(parent, "StationPool_Maintenance_Code", new Vector3(19.0f, 2.5f, -10.15f), 8.2f, 2.35f, new Color(1f, 0.86f, 0.68f));
            CreateRoomLight(parent, "StationPool_Maintenance_Generator", new Vector3(22.2f, 2.5f, -6.2f), 7.6f, 1.90f, new Color(0.86f, 0.92f, 1.0f));
            CreateRoomLight(parent, "StationPool_Maintenance_Supply", new Vector3(15.9f, 2.6f, -4.8f), 6.8f, 1.55f, new Color(1f, 0.90f, 0.78f));
            CreateRoomLight(parent, "StationPool_Maintenance_WorkEast", new Vector3(22.6f, 2.6f, -4.2f), 6.5f, 1.55f, new Color(1f, 0.90f, 0.78f));
            CreateRoomLight(parent, "StationPool_Maintenance_Shelves", new Vector3(15.7f, 2.45f, -8.6f), 6.5f, 1.45f, new Color(1f, 0.88f, 0.74f));
            CreateRoomLight(parent, "StationPool_Maintenance_Workbench", new Vector3(22.9f, 2.45f, -10.4f), 6.5f, 1.55f, new Color(1f, 0.90f, 0.78f));

            // Other key stations: classroom code/wire row, computer-room station row, science lab download row.
            CreateRoomLight(parent, "StationPool_Classroom_Desks", new Vector3(-0.5f, 2.6f, 7.8f), 7f, 1.35f, new Color(1f, 0.88f, 0.74f));
            CreateRoomLight(parent, "StationPool_Computer_Stations", new Vector3(-2f, 2.6f, -10.3f), 7f, 1.35f, new Color(0.84f, 0.92f, 1.0f));
            CreateRoomLight(parent, "StationPool_Science_Downloads", new Vector3(8.6f, 2.6f, 11.3f), 7f, 1.25f, new Color(0.88f, 0.94f, 1.0f));
        }

        private static Light CreateDirectional(Transform parent, string name, Color color, float intensity,
            Vector3 euler, LightShadows shadows)
        {
            GameObject go = CreateEmpty(name, parent, Vector3.zero, euler);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = color;
            light.intensity = intensity;
            light.shadows = shadows;
            light.shadowStrength = 0.75f;
            return light;
        }

        private static void CreateRoomLight(Transform parent, string name, Vector3 localPosition, float range,
            float intensity, Color color)
        {
            GameObject go = CreateEmpty(name, parent, localPosition, Vector3.zero);
            Light light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = intensity;
            light.range = range;
            light.shadows = LightShadows.None;
            light.shadowStrength = 0.35f;
        }

        // ------------------------------------------------------------------ World geometry

        private void BuildWorldGeometry()
        {
            const float height = WallHeight;
            const float halfHeight = height * 0.5f;

            CreatePrimitive("Floor", PrimitiveType.Cube, worldRoot.transform, new Vector3(2.5f, -0.05f, 0f),
                new Vector3(45f, 0.1f, 30f), Vector3.zero, matFloor, true);
            GameObject ceiling = CreatePrimitive("Ceiling", PrimitiveType.Cube, worldRoot.transform, new Vector3(2.5f, height + 0.05f, 0f),
                new Vector3(45f, 0.1f, 30f), Vector3.zero, matCeiling, true);
            // D14 V3B: sun/moon reach the rooms; collider untouched.
            Renderer ceilingRenderer = ceiling.GetComponent<Renderer>();
            if (ceilingRenderer != null) ceilingRenderer.shadowCastingMode = ShadowCastingMode.Off;

            Transform walls = CreateEmpty("Walls", worldRoot.transform, Vector3.zero, Vector3.zero).transform;

            // Outer shell.
            CreatePrimitive("OuterNorth", PrimitiveType.Cube, walls, new Vector3(2.5f, halfHeight, OuterNorthZ),
                new Vector3(45.2f, height, WallThickness), Vector3.zero, matWall, true);
            CreatePrimitive("OuterSouth", PrimitiveType.Cube, walls, new Vector3(2.5f, halfHeight, OuterSouthZ),
                new Vector3(45.2f, height, WallThickness), Vector3.zero, matWall, true);
            CreatePrimitive("OuterWest", PrimitiveType.Cube, walls, new Vector3(OuterWestX, halfHeight, 0f),
                new Vector3(WallThickness, height, 29.2f), Vector3.zero, matWall, true);
            // East wall: split into two spans leaving a 2.8 m wide x 2.5 m high arch at the corridor end
            // (z -1.4..1.4) that opens into the new East Gallery / Courtyard / Library wing.
            float eastSpan = ((OuterNorthZ + 0.1f) - CorridorArchHalfWidth) * 0.5f;
            float eastCenterZ = (CorridorArchHalfWidth + OuterNorthZ + 0.1f) * 0.5f;
            CreatePrimitive("OuterEast_North", PrimitiveType.Cube, walls, new Vector3(OuterEastX, halfHeight, eastCenterZ),
                new Vector3(WallThickness, height, eastSpan * 2f), Vector3.zero, matWall, true);
            CreatePrimitive("OuterEast_South", PrimitiveType.Cube, walls, new Vector3(OuterEastX, halfHeight, -eastCenterZ),
                new Vector3(WallThickness, height, eastSpan * 2f), Vector3.zero, matWall, true);
            AddWallSegment(walls, "OuterEast_ArchHeader", new Vector3(OuterEastX, 2.85f, 0f),
                new Vector3(WallThickness, height - 2.5f, CorridorArchHalfWidth * 2f), matWallLintel);

            // Corridor walls with 1.8 m door gaps at each room centre x.
            List<Vector2> doors = new List<Vector2>();
            for (int i = 0; i < RoomCenterXs.Length; i++) doors.Add(new Vector2(RoomCenterXs[i], DoorWidth));
            BuildWallAlongX(walls, "CorridorWall_North", CorridorNorthZ, OuterWestX, OuterEastX, doors);
            BuildWallAlongX(walls, "CorridorWall_South", CorridorSouthZ, OuterWestX, OuterEastX, doors);

            // Partition walls between rooms on both sides of the corridor.
            for (int i = 0; i < PartitionXs.Length; i++)
            {
                BuildWallAlongZ(walls, $"Partition_North_{i}", PartitionXs[i], CorridorNorthZ, OuterNorthZ);
                BuildWallAlongZ(walls, $"Partition_South_{i}", PartitionXs[i], OuterSouthZ, CorridorSouthZ);
            }

            // Expansion: East Gallery (glazed corridor) + Library wing + open-air Courtyard.
            BuildEastWingGeometry();
        }

        private void BuildWallAlongX(Transform parent, string name, float z, float xStart, float xEnd, List<Vector2> gaps)
        {
            gaps.Sort((a, b) => a.x.CompareTo(b.x));
            float cursor = xStart;
            int index = 0;

            for (int i = 0; i < gaps.Count; i++)
            {
                float gapCenter = gaps[i].x;
                float gapWidth = gaps[i].y;
                float left = gapCenter - gapWidth * 0.5f;
                float right = gapCenter + gapWidth * 0.5f;

                if (left > cursor + 0.01f)
                {
                    AddWallSegment(parent, $"{name}_Seg{index++}", new Vector3((cursor + left) * 0.5f, WallHeight * 0.5f, z),
                        new Vector3(left - cursor, WallHeight, WallThickness));
                }

                // Lintel over the doorway: plain upper plaster (the full wall texture would squeeze the wainscot onto the lintel).
                float lintelHeight = WallHeight - 2.4f;
                AddWallSegment(parent, $"{name}_Lintel{i}", new Vector3(gapCenter, 2.4f + lintelHeight * 0.5f, z),
                    new Vector3(gapWidth, lintelHeight, WallThickness), matWallLintel);

                cursor = right;
            }

            if (xEnd > cursor + 0.01f)
            {
                AddWallSegment(parent, $"{name}_Seg{index}", new Vector3((cursor + xEnd) * 0.5f, WallHeight * 0.5f, z),
                    new Vector3(xEnd - cursor, WallHeight, WallThickness));
            }
        }

        private void BuildWallAlongZ(Transform parent, string name, float x, float zStart, float zEnd)
        {
            float center = (zStart + zEnd) * 0.5f;
            float length = Mathf.Abs(zEnd - zStart);
            AddWallSegment(parent, name, new Vector3(x, WallHeight * 0.5f, center),
                new Vector3(WallThickness, WallHeight, length));
        }

        private void AddWallSegment(Transform parent, string name, Vector3 position, Vector3 size, Material material = null)
        {
            CreatePrimitive(name, PrimitiveType.Cube, parent, position, size, Vector3.zero, material != null ? material : matWall, true);
        }

        // ------------------------------------------------------------------ Managers

        private void BuildManagers()
        {
            dayCycle = managersRoot.AddComponent<DayCycleManager>();
            gameManager = managersRoot.AddComponent<GameManager>();
            dataTaskManager = managersRoot.AddComponent<DataTaskManager>();
            fruitTaskManager = managersRoot.AddComponent<FruitTaskManager>();
            ventNetwork = managersRoot.AddComponent<VentNetwork>();
            sfxDirector = managersRoot.AddComponent<SfxDirector>();
            votingManager = managersRoot.AddComponent<VotingManager>();

            SetRef(gameManager, "dayCycle", dayCycle);
            SetRef(dayCycle, "sunLight", sunLight);
            SetRef(dayCycle, "moonLight", moonLight);
            SetFloat(dayCycle, "lightingBlendSpeed", 1.6f);
            SetBool(dayCycle, "driveRenderSettings", true);
            SetFloatArray(dayCycle, "phaseDurations", new[] { 30f, 90f, 30f, 60f, 20f });
            SetLightingProfiles(dayCycle);
            SetFloat(sfxDirector, "masterVolume", 0.7f);
            SetInt(sfxDirector, "maxVoices", 8);
            SetRef(votingManager, "dayCycle", dayCycle);
            SetRef(votingManager, "gameManager", gameManager);
        }

        // ------------------------------------------------------------------ Player rig

        private void BuildPlayer()
        {
            playerRoot = new GameObject("Player");
            playerRoot.transform.position = PlayerSpawn;
            playerRoot.transform.rotation = Quaternion.Euler(0f, PlayerSpawnYaw, 0f);

            CharacterController cc = playerRoot.AddComponent<CharacterController>();
            cc.height = 1.8f;
            cc.radius = 0.3f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.stepOffset = 0.3f;
            cc.slopeLimit = 45f;
            cc.skinWidth = 0.03f;
            cc.minMoveDistance = 0f;

            FirstPersonController fps = playerRoot.AddComponent<FirstPersonController>();
            playerRoot.AddComponent<PlayerInventory>();
            playerRoot.AddComponent<PlayerTaskProgress>();
            playerRoot.AddComponent<PlayerDataTaskProgress>();
            playerRoot.AddComponent<PlayerFruitProgress>();
            playerState = playerRoot.AddComponent<PlayerState>();
            playerControlLock = playerRoot.AddComponent<PlayerControlLock>();
            playerInteractor = playerRoot.AddComponent<PlayerInteractor>();
            playerVentController = playerRoot.AddComponent<PlayerVentController>();
            playerRoot.AddComponent<ProximityInfection>();

            Transform pivot = CreateEmpty("CameraPivot", playerRoot.transform, new Vector3(0f, 1.62f, 0f), Vector3.zero).transform;
            GameObject cameraGo = CreateEmpty("PlayerCamera", pivot, Vector3.zero, Vector3.zero);
            cameraGo.tag = "MainCamera";
            Camera cam = cameraGo.AddComponent<Camera>();
            cam.fieldOfView = 70f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 150f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.012f, 0.014f, 0.022f, 1f);
            cameraGo.AddComponent<AudioListener>();

            // Built-in pipeline horror grade (bloom, desaturated tint, vignette). Shader sits in Resources
            // so it is always linked into the player; the serialized ref keeps it explicit in the scene.
            AtmospherePostFx postFx = cameraGo.AddComponent<AtmospherePostFx>();
            Shader postShader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/Resources/Shaders/AtmospherePostFx.shader");
            if (postShader != null) SetRef(postFx, "shader", postShader);
            else Debug.LogWarning("[InfectedSceneBuilder] AtmospherePostFx shader asset not found at Assets/Resources/Shaders/AtmospherePostFx.shader; runtime will fall back to Resources.Load.");
            // Phase 2: cool horror grade, wider bloom pickup with a soft highlight lift, and a vignette that
            // tightens with infection risk and during Night/Meeting. Kept subtle so tasks stay readable.
            SetFloat(postFx, "saturation", 0.80f);
            SetFloat(postFx, "contrast", 1.10f);
            SetFloat(postFx, "bloomThreshold", 0.58f);
            SetFloat(postFx, "bloomIntensity", 0.48f);
            SetFloat(postFx, "bloomRadius", 5.0f);
            SetFloat(postFx, "highlightLift", 0.32f);
            SetFloat(postFx, "liftRadius", 0.16f);
            SetFloat(postFx, "vignetteIntensity", 0.46f);
            SetFloat(postFx, "vignetteInner", 0.52f);
            SetFloat(postFx, "riskVignetteDrag", 0.50f);
            SetFloat(postFx, "nightVignetteDrag", 0.30f);
            SetColor(postFx, "tint", new Color(1.0f, 0.98f, 0.96f, 1f));
            SetColor(postFx, "shadowTint", new Color(0.86f, 0.92f, 1.02f, 1f));
            SetColor(postFx, "midtoneTint", new Color(0.97f, 0.99f, 1.00f, 1f));
            SetColor(postFx, "highlightTint", new Color(1.00f, 0.985f, 0.96f, 1f));
            SetFloat(postFx, "chromaticAberration", 0.0026f);
            SetFloat(postFx, "filmGrain", 0.040f);

            GameObject flashlightGo = CreateEmpty("Flashlight", cameraGo.transform, new Vector3(0.12f, -0.12f, 0.1f), Vector3.zero);
            Light flashlight = flashlightGo.AddComponent<Light>();
            flashlight.type = LightType.Spot;
            flashlight.color = new Color(1f, 0.88f, 0.68f);
            flashlight.intensity = 2.1f;
            flashlight.range = 19f;
            flashlight.spotAngle = 58f;
            flashlight.innerSpotAngle = 30f;
            flashlight.shadows = LightShadows.Soft;
            flashlight.shadowStrength = 0.72f;
            // Soft radial cookie is generated at runtime by PlayerFlashlight (no imported texture needed).
            PlayerFlashlight playerFlashlight = flashlightGo.AddComponent<PlayerFlashlight>();

            GameObject visual = CreatePrimitive("PlayerVisual", PrimitiveType.Capsule, playerRoot.transform,
                new Vector3(0f, 0.9f, 0f), new Vector3(0.6f, 0.9f, 0.6f), Vector3.zero, null, false);
            visual.SetActive(false);

            SetRef(fps, "cameraPivot", pivot);
            SetRef(fps, "playerCamera", cam);
            SetRef(playerInteractor, "cameraTransform", cameraGo.transform);
            SetFloat(playerInteractor, "interactionRange", 3.0f);
            SetRef(playerControlLock, "motor", fps);
            SetRef(playerControlLock, "interactor", playerInteractor);
            SetBool(playerControlLock, "applyCursor", true);
            SetBool(playerState, "isLocalPlayer", true);
            SetInt(playerState, "playerId", 0);
            SetString(playerState, "displayName", "Player");
            SetInt(playerState, "startingRole", (int)PlayerRole.Healthy);
            SetRef(playerFlashlight, "flashlight", flashlight);

            SetLayerRecursive(playerRoot, PlayerLayer);
        }

        // ------------------------------------------------------------------ Bots

        private const int BotCount = 5;

        // Inside-room anchor per room in patrol order (same ring order as the vents). Stations sit at |z| >= 7,
        // so |z| = 5.2 keeps every anchor and the straight doorway line clear of station colliders.
        private static readonly float[] BotRoomXs = { -13.5f, -2f, 8.5f, 19f, 19f, 8.5f, -2f, -13.5f };
        private static readonly float[] BotRoomZs = { 5.2f, 5.2f, 5.2f, 5.2f, -5.2f, -5.2f, -5.2f, -5.2f };
        private const float BotFloorY = 0.05f;

        private void BuildBots()
        {
            GameObject botsRoot = new GameObject("Bots");

            int[] startRooms = { 0, 1, 2, 6, 7 };
            bool[] reverseLoop = { false, true, false, true, false };

            for (int i = 0; i < BotCount; i++)
            {
                string botName = $"bot_{i + 1}";
                Vector3[] route = BuildBotRoute(startRooms[i], reverseLoop[i]);
                GameObject root = CreateEmpty(botName, botsRoot.transform, route[0], Vector3.zero);

                root.AddComponent<PlayerInventory>();
                root.AddComponent<PlayerTaskProgress>();
                root.AddComponent<PlayerDataTaskProgress>();
                root.AddComponent<PlayerFruitProgress>();
                PlayerState botState = root.AddComponent<PlayerState>();
                BotController bot = root.AddComponent<BotController>();

                SetBool(botState, "isLocalPlayer", false);
                SetInt(botState, "playerId", i + 1);
                SetString(botState, "displayName", botName);
                SetInt(botState, "startingRole", (int)PlayerRole.Healthy);
                SetBool(botState, "enableDebugRoleHotkey", false);

                // Visual priority: Quaternius student FBX for this bot -> Dex prefab -> procedural stick figure.
                Transform visual = null;
                DexCharacterDriver dexDriver = null;
                Renderer[] bodyRenderers = new Renderer[0];
                Transform leftLegPivot = null, rightLegPivot = null, leftArmPivot = null, rightArmPivot = null;
                if (!BuildStudentVisual(root.transform, i + 1, out visual, out bodyRenderers, out StudentCharacterVisual studentVisual))
                {
                    if (studentVisual != null) Object.DestroyImmediate(studentVisual);
                    if (visual != null) Object.DestroyImmediate(visual.gameObject);
                    bool usingDex = BuildDexBotVisual(root.transform, out visual, out dexDriver);
                    if (!usingDex)
                    {
                        visual = BuildBotVisual(root.transform, out bodyRenderers,
                            out leftLegPivot, out rightLegPivot,
                            out leftArmPivot, out rightArmPivot);
                    }
                }

                SetRef(bot, "visualRoot", visual);
                SetObjectList(bot, "bodyRenderers", bodyRenderers);
                SetRef(bot, "leftLegPivot", leftLegPivot);
                SetRef(bot, "rightLegPivot", rightLegPivot);
                SetRef(bot, "leftArmPivot", leftArmPivot);
                SetRef(bot, "rightArmPivot", rightArmPivot);
                SetRef(bot, "dexDriver", dexDriver);
                // labelFont stays null; BotController resolves an OS font at runtime (no builtin Arial in 2022.3).
                SetVector3Array(bot, "waypoints", route);
                SetFloat(bot, "moveSpeed", 1.55f + i * 0.12f);
                SetFloat(bot, "turnSpeedDegrees", 420f);
                SetFloat(bot, "minPause", 1.0f + i * 0.2f);
                SetFloat(bot, "maxPause", 2.8f + i * 0.25f);
                SetFloat(bot, "voteDelayMin", 0.7f + i * 0.18f);
                SetFloat(bot, "voteDelayMax", 1.6f + i * 0.2f);
                SetFloat(bot, "healthyAbstainChance", 0.2f);

                SetLayerRecursive(root, PlayerLayer);
            }

            Debug.Log($"[InfectedSceneBuilder] Bots built: {BotCount} ({string.Join(", ", new[] { "bot_1", "bot_2", "bot_3", "bot_4", "bot_5" })}).");
        }

        private const string DexBotPrefabPath = "Assets/Characters/Dex/Dex.prefab";

        /// <summary>
        /// Instantiates the authored Dex character prefab under a bot root as its visible body.
        /// Returns false when the prefab is missing so BuildBots can fall back to the procedural stick figure.
        /// </summary>
        private static bool BuildDexBotVisual(Transform botRoot, out Transform visual, out DexCharacterDriver dexDriver)
        {
            visual = null;
            dexDriver = null;
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(DexBotPrefabPath);
            if (prefab == null)
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Dex prefab missing at {DexBotPrefabPath}; using stick-figure fallback.");
                return false;
            }
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            if (instance == null) return false;
            instance.name = "Visual";
            visual = instance.transform;
            visual.SetParent(botRoot, false);
            visual.localPosition = Vector3.zero;
            visual.localRotation = Quaternion.identity;
            visual.localScale = Vector3.one;
            dexDriver = instance.GetComponent<DexCharacterDriver>();
            if (dexDriver == null) dexDriver = instance.AddComponent<DexCharacterDriver>();
            return true;
        }

        /// <summary>
        /// Stick-figure rig (local Y up, facing +Z): thin cylinder legs/arms on hip/shoulder pivots for the walk
        /// swing, slab torso + shoulder bar + neck + sphere head, glowing visor, tie and small backpack.
        /// All primary body renderers are returned so BotController can tint them together by role.
        /// </summary>
        private Transform BuildBotVisual(Transform botRoot, out Renderer[] bodyRenderers,
            out Transform leftLegPivot, out Transform rightLegPivot,
            out Transform leftArmPivot, out Transform rightArmPivot)
        {
            Transform visual = CreateEmpty("Visual", botRoot, Vector3.zero, Vector3.zero).transform;
            List<Renderer> parts = new List<Renderer>(16);

            AddBotPart(parts, CreatePrimitive("Hips", PrimitiveType.Cube, visual, new Vector3(0f, 0.86f, 0f),
                new Vector3(0.36f, 0.10f, 0.14f), Vector3.zero, matBotBody, false));
            AddBotPart(parts, CreatePrimitive("Torso", PrimitiveType.Cube, visual, new Vector3(0f, 1.15f, 0f),
                new Vector3(0.34f, 0.52f, 0.15f), Vector3.zero, matBotBody, false));
            AddBotPart(parts, CreatePrimitive("Shoulders", PrimitiveType.Cube, visual, new Vector3(0f, 1.37f, 0f),
                new Vector3(0.60f, 0.09f, 0.14f), Vector3.zero, matBotBody, false));
            AddBotPart(parts, CreatePrimitive("Neck", PrimitiveType.Cylinder, visual, new Vector3(0f, 1.46f, 0f),
                new Vector3(0.08f, 0.055f, 0.08f), Vector3.zero, matBotBody, false));
            AddBotPart(parts, CreatePrimitive("Head", PrimitiveType.Sphere, visual, new Vector3(0f, 1.67f, 0f),
                new Vector3(0.38f, 0.40f, 0.36f), Vector3.zero, matBotBody, false));

            CreatePrimitive("Tie", PrimitiveType.Cube, visual, new Vector3(0f, 1.19f, 0.085f),
                new Vector3(0.075f, 0.34f, 0.035f), Vector3.zero, matContam, false);
            CreatePrimitive("Visor", PrimitiveType.Cube, visual, new Vector3(0f, 1.70f, 0.15f),
                new Vector3(0.26f, 0.085f, 0.06f), Vector3.zero, matScreen, false);
            CreatePrimitive("Backpack", PrimitiveType.Cube, visual, new Vector3(0f, 1.16f, -0.155f),
                new Vector3(0.26f, 0.36f, 0.13f), Vector3.zero, matMetal, false);

            // Legs: pivot at the hip joint, mesh hangs below so rotation around local X swings the stride.
            leftLegPivot = CreateEmpty("LeftLegPivot", visual, new Vector3(-0.11f, 0.84f, 0f), Vector3.zero).transform;
            AddBotPart(parts, CreatePrimitive("LeftLeg", PrimitiveType.Cylinder, leftLegPivot, new Vector3(0f, -0.41f, 0f),
                new Vector3(0.09f, 0.41f, 0.09f), Vector3.zero, matBotBody, false));
            AddBotPart(parts, CreatePrimitive("LeftFoot", PrimitiveType.Cube, leftLegPivot, new Vector3(0f, -0.80f, 0.05f),
                new Vector3(0.14f, 0.07f, 0.26f), Vector3.zero, matBotBody, false));

            rightLegPivot = CreateEmpty("RightLegPivot", visual, new Vector3(0.11f, 0.84f, 0f), Vector3.zero).transform;
            AddBotPart(parts, CreatePrimitive("RightLeg", PrimitiveType.Cylinder, rightLegPivot, new Vector3(0f, -0.41f, 0f),
                new Vector3(0.09f, 0.41f, 0.09f), Vector3.zero, matBotBody, false));
            AddBotPart(parts, CreatePrimitive("RightFoot", PrimitiveType.Cube, rightLegPivot, new Vector3(0f, -0.80f, 0.05f),
                new Vector3(0.14f, 0.07f, 0.26f), Vector3.zero, matBotBody, false));

            // Arms: pivot at the shoulder, slight outward lean of the mesh, sphere hand at the bottom end.
            leftArmPivot = CreateEmpty("LeftArmPivot", visual, new Vector3(-0.31f, 1.36f, 0f), Vector3.zero).transform;
            AddBotPart(parts, CreatePrimitive("LeftArm", PrimitiveType.Cylinder, leftArmPivot, new Vector3(0f, -0.31f, 0f),
                new Vector3(0.085f, 0.32f, 0.085f), new Vector3(0f, 0f, -9f), matBotBody, false));
            AddBotPart(parts, CreatePrimitive("LeftHand", PrimitiveType.Sphere, leftArmPivot, new Vector3(-0.05f, -0.65f, 0f),
                new Vector3(0.13f, 0.13f, 0.13f), Vector3.zero, matBotBody, false));

            rightArmPivot = CreateEmpty("RightArmPivot", visual, new Vector3(0.31f, 1.36f, 0f), Vector3.zero).transform;
            AddBotPart(parts, CreatePrimitive("RightArm", PrimitiveType.Cylinder, rightArmPivot, new Vector3(0f, -0.31f, 0f),
                new Vector3(0.085f, 0.32f, 0.085f), new Vector3(0f, 0f, 9f), matBotBody, false));
            AddBotPart(parts, CreatePrimitive("RightHand", PrimitiveType.Sphere, rightArmPivot, new Vector3(0.05f, -0.65f, 0f),
                new Vector3(0.13f, 0.13f, 0.13f), Vector3.zero, matBotBody, false));

            bodyRenderers = parts.ToArray();
            return visual;
        }

        private static void AddBotPart(List<Renderer> parts, GameObject part)
        {
            if (part == null) return;
            Renderer renderer = part.GetComponent<Renderer>();
            if (renderer != null) parts.Add(renderer);
        }

        /// <summary>
        /// Closed patrol loop: start anchor -> every room in ring order through the corridor doorways -> back to
        /// the start anchor. Consecutive duplicates (two rooms sharing the same doorway x) are collapsed.
        /// </summary>
        private static Vector3[] BuildBotRoute(int startRoom, bool reverse)
        {
            List<Vector3> points = new List<Vector3>(24);
            AddRoutePoint(points, new Vector3(BotRoomXs[startRoom], BotFloorY, BotRoomZs[startRoom]));
            for (int step = 1; step < 8; step++)
            {
                int prev = (startRoom + step - 1) % 8;
                int next = (startRoom + step) % 8;
                AddRoutePoint(points, new Vector3(BotRoomXs[prev], BotFloorY, 0f));
                AddRoutePoint(points, new Vector3(BotRoomXs[next], BotFloorY, 0f));
                AddRoutePoint(points, new Vector3(BotRoomXs[next], BotFloorY, BotRoomZs[next]));
            }
            int last = (startRoom + 7) % 8;
            AddRoutePoint(points, new Vector3(BotRoomXs[last], BotFloorY, 0f));
            AddRoutePoint(points, new Vector3(BotRoomXs[startRoom], BotFloorY, 0f));

            if (reverse && points.Count > 2)
            {
                Vector3 first = points[0];
                points.RemoveAt(0);
                points.Reverse();
                points.Insert(0, first);
            }
            return points.ToArray();
        }

        private static void AddRoutePoint(List<Vector3> points, Vector3 point)
        {
            if (points.Count > 0 && (points[points.Count - 1] - point).sqrMagnitude < 0.0001f) return;
            points.Add(point);
        }

        // ------------------------------------------------------------------ HUD

        private void BuildHud()
        {
            hudRoot = new GameObject("HUD_Root");

            DayCycleHud dayHud = hudRoot.AddComponent<DayCycleHud>();
            ZoneHud zoneHud = hudRoot.AddComponent<ZoneHud>();
            ObjectiveTrackerHud objectiveHud = hudRoot.AddComponent<ObjectiveTrackerHud>();
            CrosshairHud crosshairHud = hudRoot.AddComponent<CrosshairHud>();
            dataTaskUi = hudRoot.AddComponent<DataTaskUI>();
            codePanel = hudRoot.AddComponent<CodeTaskPanel>();
            wirePanel = hudRoot.AddComponent<WirePanel>();
            meetingPanel = hudRoot.AddComponent<MeetingPanel>();
            hudRoot.AddComponent<PauseMenu>();
            hudRoot.AddComponent<ControlsHelpHud>();
            hudRoot.AddComponent<FeedbackToastHud>();
            hudRoot.AddComponent<RoundFlowHud>();
            hudRoot.AddComponent<PlayerCarryVisual>();
            hudRoot.AddComponent<DebugStateOverlay>();

            SetRef(dayHud, "dayCycle", dayCycle);
            SetRef(dayHud, "gameManager", gameManager);
            SetRef(dayHud, "player", playerState);
            SetRef(zoneHud, "player", playerState);
            SetRef(zoneHud, "ventController", playerVentController);
            SetRef(objectiveHud, "player", playerState);
            SetRef(objectiveHud, "dataTaskManager", dataTaskManager);
            SetRef(objectiveHud, "fruitTaskManager", fruitTaskManager);
            SetRef(crosshairHud, "interactor", playerInteractor);
            SetRef(crosshairHud, "ventController", playerVentController);
            SetRef(dataTaskUi, "interactor", playerInteractor);
            SetRef(meetingPanel, "votingManager", votingManager);
            SetRef(meetingPanel, "dayCycle", dayCycle);
            // PauseMenu refs are optional (auto-resolved); wire them explicitly for deterministic scene setup.
            PauseMenu pauseMenu = hudRoot.GetComponent<PauseMenu>();
            SetRef(pauseMenu, "interactor", playerInteractor);
            SetRef(pauseMenu, "ventController", playerVentController);

            GameObject eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            eventSystemGo.AddComponent<StandaloneInputModule>();
        }

        // ------------------------------------------------------------------ Task stations

        private void BuildTaskStations()
        {
            Transform stations = CreateEmpty("TaskStations", worldRoot.transform, Vector3.zero, Vector3.zero).transform;

            BuildCodeTask(stations, "CodeTask_ClassroomA", "code_classroom", new Vector3(-2f, 0f, 7f), 180f);
            BuildCodeTask(stations, "CodeTask_Maintenance", "code_maintenance", new Vector3(19f, 0f, -10.5f), 0f);

            BuildWireTask(stations, "WireTask_ClassroomA", "wire_classroom", new Vector3(1f, 0f, 8.5f), 180f);
            BuildWireTask(stations, "WireTask_ComputerA", "wire_computer_a", new Vector3(-5f, 0f, -10.5f), 0f);
            BuildWireTask(stations, "WireTask_ComputerB", "wire_computer_b", new Vector3(0.5f, 0f, -10.5f), 0f);

            float[] dlXs = { 5.2f, 6.9f, 8.6f, 10.3f, 12.0f };
            for (int i = 0; i < dlXs.Length; i++)
            {
                downloadCandidates.Add(BuildDataStation(stations, $"DataTask_Download_{i + 1}", $"data_dl_lab_{i + 1}",
                    new Vector3(dlXs[i], 0f, 11.5f), 180f, DataStationKind.Download));
            }
            uploadStation = BuildDataStation(stations, "DataTask_Upload_ComputerRoom", "data_upload_computer",
                new Vector3(-2f, 0f, -10.5f), 0f, DataStationKind.Upload);

            dataTaskManager.SetCandidates(downloadCandidates, uploadStation);
            EditorUtility.SetDirty(dataTaskManager);

            float[] treeXs = { 15.5f, 18f, 20.5f, 23f };
            for (int i = 0; i < treeXs.Length; i++)
            {
                BuildFruitTree(stations, $"FruitTree_{i + 1}", i + 1, new Vector3(treeXs[i], 0f, 10.5f));
            }

            BuildJerrycanPickup(stations);
            BuildWaterFountain(stations);
            BuildFuelGenerator(stations);
            BuildDiagnosticScan(stations);
            BuildSupplyChests(stations);
            BuildDormRest(stations);
        }

        private void BuildDiagnosticScan(Transform parent)
        {
            // Science Lab east partition, clear of LabTable_2 at (11, 0, 6.1) and the download row at z 11.5.
            // yaw 270 turns local +z (screen face) toward world -x, into the room.
            GameObject root = CreateStationRoot("DiagnosticScan_ScienceLab", parent,
                new Vector3(12.95f, 0f, 4.3f), 270f, 0.8f, 1.5f, 0.55f);

            CreatePrimitive("Terminal", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.75f, 0f),
                new Vector3(0.8f, 1.5f, 0.5f), Vector3.zero, matTaskBody, false);
            CreatePrimitive("Screen", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.15f, 0.27f),
                new Vector3(0.55f, 0.36f, 0.04f), Vector3.zero, matScreen, false);
            CreatePrimitive("ScannerPad", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.82f, 0.31f),
                new Vector3(0.34f, 0.05f, 0.06f), Vector3.zero, matMetal, false);

            DiagnosticScanStation scan = root.AddComponent<DiagnosticScanStation>();
            SetFloat(scan, "scanHoldDuration", 2.5f);
            SetInt(scan, "maxNamedStations", 2);
        }

        private void BuildSupplyChests(Transform parent)
        {
            BuildSupplyChest(parent, "SupplyChest_Maintenance", "chest_maintenance",
                new Vector3(15.6f, 0f, -4.6f), 0f, 2);
            BuildSupplyChest(parent, "SupplyChest_Dormitory", "chest_dormitory",
                new Vector3(12.85f, 0f, -12f), 270f, 3);
        }

        private void BuildSupplyChest(Transform parent, string name, string id, Vector3 position, float yaw, int unlockDay)
        {
            GameObject root = CreateStationRoot(name, parent, position, yaw, 0.9f, 0.8f, 0.6f);

            CreatePrimitive("Base", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.3f, 0f),
                new Vector3(0.9f, 0.6f, 0.6f), Vector3.zero, matWood, false);
            CreatePrimitive("Lid", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.64f, 0f),
                new Vector3(0.94f, 0.12f, 0.64f), Vector3.zero, matMetal, false);
            CreatePrimitive("Latch", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.52f, 0.31f),
                new Vector3(0.14f, 0.12f, 0.05f), Vector3.zero, matScreen, false);

            GameObject opened = CreateEmpty("OpenedVisual", root.transform, new Vector3(0f, 0.82f, 0f), Vector3.zero);
            CreatePrimitive("CacheGlow", PrimitiveType.Sphere, opened.transform, Vector3.zero,
                new Vector3(0.2f, 0.2f, 0.2f), Vector3.zero, matScreen, false);
            opened.SetActive(false);

            SupplyChest chest = root.AddComponent<SupplyChest>();
            SetString(chest, "chestId", id);
            SetInt(chest, "unlockDay", unlockDay);
            SetFloat(chest, "riskRelief", 25f);
            SetRef(chest, "openedVisual", opened);
        }

        private void BuildDormRest(Transform parent)
        {
            // Cot in the middle of the Dormitory floor, clear of Bunk_0/Bunk_1 (x 4.15) and Lockers_South (z -14.1).
            GameObject root = CreateStationRoot("DormRest_Cot", parent,
                new Vector3(9.8f, 0f, -6.8f), 90f, 0.95f, 0.55f, 2.0f);

            CreatePrimitive("Frame", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.2f, 0f),
                new Vector3(0.95f, 0.4f, 2.0f), Vector3.zero, matWood, false);
            CreatePrimitive("Mattress", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.47f, 0f),
                new Vector3(0.85f, 0.16f, 1.85f), Vector3.zero, matWall, false);
            CreatePrimitive("Blanket", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.57f, -0.35f),
                new Vector3(0.87f, 0.06f, 1.05f), Vector3.zero, matTaskBody, false);
            CreatePrimitive("Pillow", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.58f, 0.72f),
                new Vector3(0.55f, 0.1f, 0.32f), Vector3.zero, matWall, false);

            DormRestInteractable rest = root.AddComponent<DormRestInteractable>();
            SetFloat(rest, "restHoldDuration", 2.0f);
        }

        private void BuildFuelGenerator(Transform parent)
        {
            // Maintenance room north-east corner, clear of the CodeTask desk at (19, 0, -10.5), the CodeTask
            // approach corridor, the east-wall workbench and the Maintenance vent at (22.5, -2.2).
            GameObject root = CreateStationRoot("FuelGenerator_Maintenance", parent,
                new Vector3(22.2f, 0f, -6.2f), 0f, 1.1f, 1.35f, 0.8f);

            CreatePrimitive("Housing", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.55f, 0f),
                new Vector3(1.0f, 1.1f, 0.7f), Vector3.zero, matTaskBody, false);
            CreatePrimitive("Tank", PrimitiveType.Cylinder, root.transform, new Vector3(0f, 1.15f, 0f),
                new Vector3(0.34f, 0.22f, 0.34f), Vector3.zero, matJerrycan, false);
            CreatePrimitive("Panel", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.72f, 0.37f),
                new Vector3(0.46f, 0.28f, 0.04f), Vector3.zero, matScreen, false);
            GameObject contam = CreateContaminationVisual(root, 1.65f);

            FuelGeneratorTask generator = root.AddComponent<FuelGeneratorTask>();
            SetString(generator, "stationId", "fuel_generator_maintenance");
            SetRef(generator, "contaminationVisual", contam);
            SetFloat(generator, "refuelHoldDuration", 2.5f);
            SetFloat(generator, "infectionRiskOnComplete", 25f);
        }

        private static GameObject CreateStationRoot(string name, Transform parent, Vector3 position, float yaw,
            float width, float height, float depth)
        {
            GameObject root = CreateEmpty(name, parent, position, new Vector3(0f, yaw, 0f));
            BoxCollider box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, height * 0.5f, 0f);
            box.size = new Vector3(width, height, depth);
            return root;
        }

        private GameObject CreateContaminationVisual(GameObject stationRoot, float y, float zOffset = 0f)
        {
            GameObject marker = CreateEmpty("ContaminationVisual", stationRoot.transform, new Vector3(0f, y, zOffset), Vector3.zero);
            CreatePrimitive("Orb", PrimitiveType.Sphere, marker.transform, Vector3.zero,
                new Vector3(0.28f, 0.28f, 0.28f), Vector3.zero, matContam, false);

            GameObject lightGo = CreateEmpty("Glow", marker.transform, Vector3.zero, Vector3.zero);
            Light glow = lightGo.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.color = new Color(1f, 0.25f, 0.95f);
            glow.intensity = 2.6f;
            glow.range = 5f;

            marker.SetActive(false);
            return marker;
        }

        private void BuildCodeTask(Transform parent, string name, string id, Vector3 position, float yaw)
        {
            GameObject root = CreateStationRoot(name, parent, position, yaw, 1.2f, 1.1f, 0.7f);
            if (id == "code_maintenance")
            {
                // Visibility pass: the Maintenance terminal rides a Grab3D school-desk + SM_RetroCRT instead
                // of the bare TaskBody cube. Root collider, station component and Screen emissive stay intact.
                PlacePropModel("school-desk", root.transform, Vector3.zero, 0f, 0.76f, false);
                Transform deskTop = CreateEmpty("CodeDeskTop", root.transform, new Vector3(0f, 0.76f, 0f), Vector3.zero).transform;
                PlaceArtModel("SM_RetroCRT", deskTop, Vector3.zero, 0f, 0.42f, false);
                // Emissive screen face sits just proud of the CRT glass (desk top 0.76 + CRT screen centre ~0.26).
                GameObject screen = CreatePrimitive("Screen", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.017f, 0.207f),
                    new Vector3(0.33f, 0.24f, 0.02f), Vector3.zero, matScreen, false);
                if (screen != null && screen.GetComponent<BoxCollider>() != null) Object.DestroyImmediate(screen.GetComponent<BoxCollider>());
            }
            else
            {
                CreatePrimitive("Desk", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.45f, 0f),
                    new Vector3(1.2f, 0.9f, 0.7f), Vector3.zero, matTaskBody, false);
                CreatePrimitive("Screen", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.02f, 0.28f),
                    new Vector3(0.65f, 0.34f, 0.06f), Vector3.zero, matScreen, false);
            }
            GameObject contam = CreateContaminationVisual(root, 1.45f);

            CodeTask task = root.AddComponent<CodeTask>();
            SetString(task, "stationId", id);
            SetRef(task, "contaminationVisual", contam);
            SetRef(task, "panel", codePanel);
            SetInt(task, "codeLength", 4);
            SetFloat(task, "infectionRiskOnComplete", 25f);
        }

        private void BuildWireTask(Transform parent, string name, string id, Vector3 position, float yaw)
        {
            GameObject root = CreateStationRoot(name, parent, position, yaw, 1.3f, 1.15f, 0.65f);
            CreatePrimitive("Desk", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.5f, 0f),
                new Vector3(1.3f, 1.0f, 0.65f), Vector3.zero, matTaskBody, false);
            CreatePrimitive("RouterA", PrimitiveType.Cube, root.transform, new Vector3(-0.32f, 1.07f, 0f),
                new Vector3(0.36f, 0.14f, 0.28f), Vector3.zero, matMetal, false);
            CreatePrimitive("RouterB", PrimitiveType.Cube, root.transform, new Vector3(0.32f, 1.07f, 0f),
                new Vector3(0.36f, 0.14f, 0.28f), Vector3.zero, matMetal, false);
            GameObject contam = CreateContaminationVisual(root, 1.5f);

            WireTask task = root.AddComponent<WireTask>();
            SetString(task, "stationId", id);
            SetRef(task, "contaminationVisual", contam);
            SetRef(task, "panel", wirePanel);
            SetInt(task, "wireCount", 4);
            SetFloat(task, "infectionRiskOnComplete", 25f);
        }

        private DataTaskStation BuildDataStation(Transform parent, string name, string id, Vector3 position, float yaw,
            DataStationKind kind)
        {
            GameObject root = CreateStationRoot(name, parent, position, yaw, 0.8f, 1.5f, 0.6f);
            CreatePrimitive("Terminal", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.75f, 0f),
                new Vector3(0.8f, 1.5f, 0.5f), Vector3.zero, matTaskBody, false);
            CreatePrimitive("Screen", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.15f, 0.27f),
                new Vector3(0.55f, 0.36f, 0.04f), Vector3.zero, matScreen, false);
            GameObject contam = CreateContaminationVisual(root, 1.85f);

            DataTaskStation station = root.AddComponent<DataTaskStation>();
            SetString(station, "stationId", id);
            SetInt(station, "kind", (int)kind);
            SetFloat(station, "downloadHoldDuration", 2.0f);
            SetFloat(station, "uploadHoldDuration", 3.0f);
            SetRef(station, "contaminationVisual", contam);
            SetFloat(station, "infectionRiskOnComplete", 25f);
            return station;
        }

        private void BuildFruitTree(Transform parent, string name, int treeIndex, Vector3 position)
        {
            // Canopy ellipsoid: radii (0.90, 0.70, 0.90) about y 2.35 -> y 1.65..3.05, 0.15 m below the ceiling underside (y 3.20).
            // Collider (1.8 x 2.6 x 1.5) covers the fruit ring with 0.7 m between neighbouring tree colliders in x
            // and keeps a 1.0 m gap to PottedPlant_East behind tree 4 in z.
            GameObject root = CreateStationRoot(name, parent, position, 0f, 1.8f, 2.6f, 1.5f);

            // Trunk spans y 0..2.4 and overlaps the canopy bottom at y 1.65.
            CreatePrimitive("Trunk", PrimitiveType.Cylinder, root.transform, new Vector3(0f, 1.2f, 0f),
                new Vector3(0.38f, 1.2f, 0.38f), Vector3.zero, matTrunk, false);
            CreatePrimitive("Canopy", PrimitiveType.Sphere, root.transform, new Vector3(0f, 2.35f, 0f),
                new Vector3(1.8f, 1.4f, 1.8f), Vector3.zero, matLeaf, false);

            // Four fruits, one per quadrant, seated on the outer canopy surface at y 2.10.
            // Canopy horizontal radius at y 2.10: 0.90 * sqrt(1 - ((2.10 - 2.35) / 0.70)^2) = 0.8406.
            // Fruit centres sit at horizontal radius 0.877 (+-0.62, +-0.62) -> 0.036 m proud of the surface.
            Vector3[] fruitPositions =
            {
                new Vector3(-0.62f, 2.10f, 0.62f),
                new Vector3(0.62f, 2.10f, 0.62f),
                new Vector3(-0.62f, 2.10f, -0.62f),
                new Vector3(0.62f, 2.10f, -0.62f)
            };
            List<Object> fruitVisuals = new List<Object>();
            for (int i = 0; i < fruitPositions.Length; i++)
            {
                GameObject fruit = CreatePrimitive($"Fruit_{i + 1}", PrimitiveType.Sphere, root.transform,
                    fruitPositions[i], new Vector3(0.24f, 0.24f, 0.24f), Vector3.zero, matFruit, false);
                fruitVisuals.Add(fruit);
            }

            // Marker on the canopy front (room side, local -z at yaw 0): canopy radius at y 2.62 is 0.830,
            // so z -0.86 puts the orb outside the leaves and 0.58 m below the ceiling.
            GameObject contam = CreateContaminationVisual(root, 2.62f, -0.86f);

            FruitTree tree = root.AddComponent<FruitTree>();
            SetString(tree, "stationId", $"fruit_tree_{treeIndex}");
            SetInt(tree, "treeIndex", treeIndex);
            SetFloat(tree, "pickHoldDuration", 0.55f);
            SetRef(tree, "contaminationVisual", contam);
            SetFloat(tree, "infectionRiskOnComplete", 25f);
            SetObjectList(tree, "fruitVisuals", fruitVisuals);
        }

        private void BuildJerrycanPickup(Transform parent)
        {
            GameObject can = CreatePrimitive("ItemPickup_Jerrycan", PrimitiveType.Cube, parent,
                new Vector3(-13.5f, 0.25f, -8f), new Vector3(0.34f, 0.5f, 0.26f), new Vector3(0f, 20f, 0f), matJerrycan, true);
            ItemPickup pickup = can.AddComponent<ItemPickup>();
            SetInt(pickup, "itemType", (int)CarryItemType.Jerrycan);
            SetString(pickup, "displayName", "Jerrycan");
        }

        private void BuildWaterFountain(Transform parent)
        {
            // Corridor north wall between vent_main_hall (x=-10) and the Main Hall doorway (x=-2).
            // yaw 180 puts local +z toward the corridor; root collider is on Default layer (0) for PlayerInteractor.
            GameObject root = CreateStationRoot("WaterFountain_Corridor", parent,
                new Vector3(-6.5f, 0f, 1.58f), 180f, 1.1f, 1.25f, 0.65f);

            CreatePrimitive("Pedestal", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.45f, 0f), new Vector3(0.26f, 0.9f, 0.26f), Vector3.zero, matTaskBody, false);
            CreatePrimitive("Basin", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.95f, 0f), new Vector3(1.0f, 0.18f, 0.56f), Vector3.zero, matMetal, false);
            CreatePrimitive("Water", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 1.055f, 0f), new Vector3(0.82f, 0.03f, 0.4f), Vector3.zero, matScreen, false);
            // Radius 0.07: yaw 180 with root z 1.58 and local z -0.25 puts the pipe at world z 1.76..1.90, flush on the wall face.
            CreatePrimitive("Pipe", PrimitiveType.Cylinder, root.transform,
                new Vector3(0f, 1.55f, -0.25f), new Vector3(0.14f, 0.75f, 0.14f), Vector3.zero, matMetal, false);
            CreatePrimitive("Spout", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 1.2f, -0.13f), new Vector3(0.07f, 0.07f, 0.22f), Vector3.zero, matMetal, false);
            GameObject contam = CreateContaminationVisual(root, 1.45f);

            WaterFountain fountain = root.AddComponent<WaterFountain>();
            SetString(fountain, "stationId", "water_fountain_corridor");
            SetFloat(fountain, "drinkHoldDuration", 1.2f);
            SetRef(fountain, "contaminationVisual", contam);
            SetFloat(fountain, "infectionRiskOnComplete", 30f);
        }

        // ------------------------------------------------------------------ Emergency button

        private void BuildEmergencyButton(Transform parent)
        {
            // North corridor wall inside the Main Hall, 2.1 m west of the doorway: visible on the walk from spawn to the corridor.
            // Root z 2.11 puts the backplate (local z 0.03, depth 0.08) on the wall face z 2.10 at 2.10..2.18.
            // Collider depth 0.26 spans z 1.98..2.24, covering the button front at local z 0.13 (world z 2.24).
            GameObject root = CreateEmpty("EmergencyButton_MainHall", parent, new Vector3(-15.6f, 0f, 2.11f), Vector3.zero);
            BoxCollider box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 1.4f, 0f);
            box.size = new Vector3(0.55f, 0.7f, 0.26f);

            CreatePrimitive("Backplate", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.4f, 0.03f),
                new Vector3(0.42f, 0.56f, 0.08f), Vector3.zero, matMetal, false);
            CreatePrimitive("Button", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.4f, 0.09f),
                new Vector3(0.24f, 0.24f, 0.08f), Vector3.zero, matJerrycan, false);

            EmergencyButton button = root.AddComponent<EmergencyButton>();
            SetString(button, "locationLabel", "Main Hall");
        }

        // ------------------------------------------------------------------ Vent graph

        private void BuildVents()
        {
            Transform vents = CreateEmpty("Vents", worldRoot.transform, Vector3.zero, Vector3.zero).transform;

            // Ring: Main Hall - Classroom A - Science Lab - Greenhouse - Maintenance - Dormitory - Computer Room - Cafeteria - (back).
            string[] ids =
            {
                "vent_main_hall", "vent_classroom_a", "vent_science_lab", "vent_greenhouse",
                "vent_maintenance", "vent_dormitory", "vent_computer_room", "vent_cafeteria"
            };
            string[] labels =
            {
                "Main Hall Vent", "Classroom A Vent", "Science Lab Vent", "Greenhouse Vent",
                "Maintenance Vent", "Dormitory Vent", "Computer Room Vent", "Cafeteria Vent"
            };
            Vector3[] positions =
            {
                new Vector3(-10f, 1.25f, 2.2f),
                new Vector3(2.5f, 1.25f, 2.2f),
                new Vector3(12.5f, 1.25f, 2.2f),
                new Vector3(23.5f, 1.25f, 2.2f),
                new Vector3(22.5f, 1.25f, -2.2f),
                new Vector3(12.4f, 1.25f, -2.2f),
                new Vector3(2.5f, 1.25f, -2.2f),
                new Vector3(-10f, 1.25f, -2.2f)
            };
            float[] yaws = { 0f, 0f, 0f, 0f, 180f, 180f, 180f, 180f };

            List<VentNode> nodes = new List<VentNode>();
            for (int i = 0; i < ids.Length; i++)
            {
                nodes.Add(BuildVentNode(vents, ids[i], labels[i], positions[i], yaws[i]));
            }

            List<Object> nodeObjects = new List<Object>();
            for (int i = 0; i < nodes.Count; i++) nodeObjects.Add(nodes[i]);

            // Ring edges.
            for (int i = 0; i < nodes.Count; i++)
            {
                VentNode a = nodes[i];
                VentNode b = nodes[(i + 1) % nodes.Count];
                a.AddConnection(b);
                b.AddConnection(a);
            }

            // Shortcut: Science Lab <-> Computer Room (across the corridor).
            nodes[2].AddConnection(nodes[6]);
            nodes[6].AddConnection(nodes[2]);

            // Persist every node's connection list through SerializedObject.
            for (int i = 0; i < nodes.Count; i++)
            {
                List<Object> connections = new List<Object>(nodes[i].Connections.Count);
                for (int j = 0; j < nodes[i].Connections.Count; j++) connections.Add(nodes[i].Connections[j]);
                SetObjectList(nodes[i], "connections", connections);
            }

            ventNetwork.SetNodes(nodes);
            EditorUtility.SetDirty(ventNetwork);
            for (int i = 0; i < nodes.Count; i++) EditorUtility.SetDirty(nodes[i]);
        }

        private VentNode BuildVentNode(Transform parent, string id, string label, Vector3 position, float yaw)
        {
            GameObject root = CreateEmpty(id, parent, position, new Vector3(0f, yaw, 0f));
            BoxCollider box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.12f, 0f);
            // D18: 0.25 depth spans +-2.075..+-2.325 at roots on +-2.2 (5 cm embedded in wall face +-2.10, 0.225 m proud).
            box.size = new Vector3(1.05f, 1.0f, 0.25f);

            // D14 V4 + D18: grill back face sits flush on the wall face; slats and bezel sit proud of it.
            CreatePrimitive("Grill", PrimitiveType.Cube, root.transform, Vector3.zero,
                new Vector3(1.0f, 0.75f, 0.2f), Vector3.zero, matVent, false);
            for (int i = 0; i < 4; i++)
            {
                CreatePrimitive($"Slat_{i}", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 0.24f - i * 0.16f, 0.11f), new Vector3(0.86f, 0.06f, 0.04f), Vector3.zero, matMetal, false);
            }
            CreatePrimitive("FrameTop", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.345f, 0.16f),
                new Vector3(1.0f, 0.06f, 0.06f), Vector3.zero, matMetal, false);
            CreatePrimitive("FrameBottom", PrimitiveType.Cube, root.transform, new Vector3(0f, -0.345f, 0.16f),
                new Vector3(1.0f, 0.06f, 0.06f), Vector3.zero, matMetal, false);
            CreatePrimitive("FrameLeft", PrimitiveType.Cube, root.transform, new Vector3(-0.47f, 0f, 0.16f),
                new Vector3(0.06f, 0.75f, 0.06f), Vector3.zero, matMetal, false);
            CreatePrimitive("FrameRight", PrimitiveType.Cube, root.transform, new Vector3(0.47f, 0f, 0.16f),
                new Vector3(0.06f, 0.75f, 0.06f), Vector3.zero, matMetal, false);

            Transform anchor = CreateEmpty("VentAnchor", root.transform, new Vector3(0f, 0.05f, 0.35f), Vector3.zero).transform;
            Transform exit = CreateEmpty("ExitPoint", root.transform, new Vector3(0f, -1.25f, 1.0f), Vector3.zero).transform;

            VentNode node = root.AddComponent<VentNode>();
            SetString(node, "ventId", id);
            SetString(node, "displayName", label);
            SetRef(node, "ventAnchor", anchor);
            SetRef(node, "exitPoint", exit);
            return node;
        }
    }
}
