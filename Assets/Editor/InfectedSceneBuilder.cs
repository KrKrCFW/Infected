using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace Infected.EditorTools
{
    /// <summary>
    /// One-click generator for the playable demo school scene (Assets/Scenes/SchoolPrototype.unity).
    /// Stages the corridor, eight rooms, task stations, vent graph, local player rig and runtime HUD.
    /// Menu: Infected/Open Demo Scene, Infected/Rebuild Demo Scene, Infected/Validate Demo Scene.
    /// Auto-builds once on first project load when the scene file is missing.
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        public const string ScenePath = "Assets/Scenes/SchoolPrototype.unity";
        private const string MaterialsFolder = "Assets/Generated/Materials";
        private const string SessionKey = "Infected.DemoScene.AutoBuilt.v1";

        private const int PlayerLayer = 2; // Ignore Raycast: interaction raycasts never hit the player rig.

        private const float WallHeight = 3.2f;
        private const float WallThickness = 0.2f;
        private const float DoorWidth = 1.8f;

        private static readonly Vector3 PlayerSpawn = new Vector3(-13.5f, 0.05f, 9f);
        private const float PlayerSpawnYaw = 180f;

        private Light sunLight;
        private Light moonLight;
        private GameObject worldRoot;
        private GameObject managersRoot;
        private GameObject hudRoot;
        private GameObject playerRoot;

        private Material matFloor, matWall, matCeiling, matWood, matMetal, matTaskBody, matScreen, matContam,
            matTrunk, matLeaf, matFruit, matVent, matJerrycan, matFixture, matBotBody;
        // Visual polish pass: lintel plaster, fabric, plaque, night glass and the 8 zone accent emissives.
        private Material matWallLintel, matFabric, matPlaque, matNightGlass, matPaper;
        // Phase 2 trim: dark scuffed wood baseboards/skirting, institutional two-tone wainscot paint and
        // a rubber cove base for the corridors.
        private Material matBaseboard, matWainscot, matRubberBase;
        // East wing expansion: transparent glazing + cooler, larger-tiled courtyard paving.
        private Material matWindowGlass, matCourtyard;
        private Material[] matAccent;
        private static readonly string[] RoomAccentNames =
        {
            "Accent_MainHall", "Accent_ClassroomA", "Accent_ScienceLab", "Accent_Greenhouse",
            "Accent_Cafeteria", "Accent_ComputerRoom", "Accent_Dormitory", "Accent_Maintenance"
        };
        private static readonly Color[] RoomAccentColors =
        {
            new Color(0.98f, 0.68f, 0.28f),   // Main Hall — amber
            new Color(0.22f, 0.78f, 0.78f),   // Classroom A — teal
            new Color(0.28f, 0.88f, 0.58f),   // Science Lab — emerald
            new Color(0.55f, 0.85f, 0.32f),   // Greenhouse — lime
            new Color(0.98f, 0.52f, 0.24f),   // Cafeteria — orange
            new Color(0.34f, 0.56f, 0.98f),   // Computer Room — blue
            new Color(0.70f, 0.48f, 0.96f),   // Dormitory — violet
            new Color(0.95f, 0.34f, 0.30f)    // Maintenance — red
        };

        // ------------------------------------------------------------------ Menu + auto setup

        [InitializeOnLoadMethod]
        private static void ScheduleAutoSetup()
        {
            EditorApplication.delayCall += TryAutoBuildIfMissing;
        }

        private static void TryAutoBuildIfMissing()
        {
            // Headless builds drive the scene explicitly; never auto-mutate an unrelated batch project.
            if (Application.isBatchMode) return;
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
            if (SessionState.GetBool(SessionKey, false)) return;
            if (System.IO.File.Exists(ScenePath)) return;

            // Only generate over an empty, unmodified untitled scene so user work is never discarded.
            Scene active = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(active.path) || active.isDirty) return;

            try
            {
                if (BuildScene())
                {
                    SessionState.SetBool(SessionKey, true);
                    Debug.Log($"[InfectedSceneBuilder] First-time setup: generated {ScenePath}. Press Play to test.");
                }
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[InfectedSceneBuilder] Auto-build failed: {ex.Message}\n{ex.StackTrace}");
            }
        }

        [MenuItem("Infected/Open Demo Scene", true)]
        private static bool CanOpenDemoScene() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Infected/Rebuild Demo Scene", true)]
        private static bool CanRebuildDemoScene() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Infected/Validate Demo Scene", true)]
        private static bool CanValidateDemoScene() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Infected/Open Demo Scene")]
        public static void OpenDemoScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            if (!System.IO.File.Exists(ScenePath))
            {
                BuildScene();
                return;
            }

            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
        }

        [MenuItem("Infected/Rebuild Demo Scene")]
        public static void RebuildDemoScene()
        {
            if (BuildScene()) Debug.Log($"[InfectedSceneBuilder] Rebuilt {ScenePath}.");
        }

        [MenuItem("Infected/Validate Demo Scene")]
        public static void ValidateDemoScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            if (EditorSceneManager.GetActiveScene().path != ScenePath)
            {
                if (!System.IO.File.Exists(ScenePath))
                {
                    Debug.LogError($"[InfectedSceneBuilder] {ScenePath} does not exist yet. Use Infected/Rebuild Demo Scene before validating.");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                    return;
                }
                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                try
                {
                    EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
                }
                catch (System.Exception ex)
                {
                    Debug.LogError($"[InfectedSceneBuilder] Failed to open {ScenePath} for validation: {ex.Message}\n{ex.StackTrace}");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                    return;
                }
            }

            int errors;
            try
            {
                TaskStation[] stations = Object.FindObjectsOfType<TaskStation>(true);
                VentNode[] vents = Object.FindObjectsOfType<VentNode>(true);
                errors = ValidateSceneReferences(stations, vents);
                // Phase 2: the same model-prop pass the lobby runs, so Grab3D props stay present and
                // counted in the demo too. It only logs a summary and never adds to the error count.
                ValidateModelProps();
                PlayerState[] roster = Object.FindObjectsOfType<PlayerState>(true);
                int localCount = 0;
                for (int i = 0; i < roster.Length; i++) if (roster[i].IsLocalPlayer) localCount++;
                Debug.Log($"[InfectedSceneBuilder] Validation — task stations: {stations.Length}, vents: {vents.Length}, " +
                          $"players: {roster.Length} ({localCount} local + {roster.Length - localCount} bots), " +
                          $"cameras: {Object.FindObjectsOfType<Camera>(true).Length}, reference errors: {errors}.");
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[InfectedSceneBuilder] Validation threw an exception: {ex.Message}\n{ex.StackTrace}");
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }

            // Failures exit explicitly with a non-zero code; a clean result returns so -quit ends the batch
            // through Unity's normal shutdown path and writes the graceful exit marker.
            if (errors != 0 && Application.isBatchMode) EditorApplication.Exit(1);
        }

        // ------------------------------------------------------------------ Build orchestration

        /// <summary>Builds a complete scene from scratch and saves it to <see cref="ScenePath"/>.</summary>
        public static bool BuildScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[InfectedSceneBuilder] Refusing to rebuild while Play mode is active.");
                return false;
            }

            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                return false;
            }

            EnsureFolders();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            InfectedSceneBuilder builder = new InfectedSceneBuilder();
            builder.Run();

            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                Debug.LogError($"[InfectedSceneBuilder] Failed to save {ScenePath}.");
                return false;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // The asset GUID only exists after the scene is saved, so build settings are updated last.
            builder.RegisterSceneInBuildSettings();
            AssetDatabase.SaveAssets();
            return true;
        }

        private void Run()
        {
            LoadOrCreateMaterials();

            // Readable-horror pass: lift the flat ambient/bounce fill a notch so wainscoting, ceiling
            // grids and doorway silhouettes still read, without flattening the night (flashlight stays essential).
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.31f, 0.295f, 0.325f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.24f, 0.27f, 0.32f);
            RenderSettings.fogDensity = 0.024f;

            worldRoot = new GameObject("Environment");
            managersRoot = new GameObject("Managers");

            BuildLighting();
            BuildWorldGeometry();
            BuildManagers();
            BuildPlayer();
            BuildBots();
            BuildDressing();
            BuildHud();
            BuildTaskStations();
            BuildRoundFlow();
            BuildEmergencyButton(worldRoot.transform);
            BuildVents();

            Selection.activeGameObject = playerRoot;
        }

        private void RegisterSceneInBuildSettings()
        {
            string guidText = AssetDatabase.AssetPathToGUID(ScenePath);
            if (string.IsNullOrEmpty(guidText))
            {
                Debug.LogError($"[InfectedSceneBuilder] Scene GUID missing for {ScenePath}.");
                return;
            }
            // WaitingLobby stays at build index 0, the school at index 1 (also when the lobby is not built yet).
            string lobbyGuid = AssetDatabase.AssetPathToGUID(LobbyScenePath);
            EditorBuildSettings.scenes = BuildOrderedSceneList(LobbyScenePath, lobbyGuid);
            LogBuildSettingsOrder("[InfectedSceneBuilder]");
        }

        // ------------------------------------------------------------------ Materials

        private static void EnsureFolders()
        {
            System.IO.Directory.CreateDirectory("Assets/Scenes");
            System.IO.Directory.CreateDirectory(MaterialsFolder);
            System.IO.Directory.CreateDirectory(TexturesFolder);
            AssetDatabase.Refresh();
        }

        private void LoadOrCreateMaterials()
        {
            // Visual polish pass: every large surface now carries a procedural albedo texture
            // (tiled floor/ceiling are world-tiled via mainTextureScale; walls span V 0..1 = floor..ceiling).
            Texture2D texFloor, texCeiling, texWall, texWallUpper, texWood, texMetal;
            Texture2D nFloor, nCeiling, nWall, nWallUpper, nWood, nMetal;
            LoadGeneratedSurfaceTextures(out texFloor, out texCeiling, out texWall, out texWallUpper, out texWood, out texMetal,
                out nFloor, out nCeiling, out nWall, out nWallUpper, out nWood, out nMetal);

            // Phase 2 PBR polish: every large surface now carries a Metallic-Gloss Alpha (roughness) map and
            // an AO/grime map so the flashlight reacts to damp tiles, scuffed wood, dirty plaster and brushed
            // metal instead of a flat uniform plastic sheen. Tiling scales match real school proportions.
            Texture2D gFloor, gCeiling, gWall, gWallUpper, gWood, gMetal;
            Texture2D aFloor, aCeiling, aWall, aWallUpper, aWood, aMetal;
            LoadGeneratedPBRSurfaceMaps(out gFloor, out gCeiling, out gWall, out gWallUpper, out gWood, out gMetal,
                out aFloor, out aCeiling, out aWall, out aWallUpper, out aWood, out aMetal);

            matFloor = MakeMaterial("Floor", Color.white, Color.black, 0.32f, texFloor, new Vector2(8f, 8f), 0f, nFloor, 1.1f, gFloor, aFloor);
            matWall = MakeMaterial("Wall", Color.white, Color.black, 0.06f, texWall, null, 0f, nWall, 0.85f, gWall, aWall);
            matWallLintel = MakeMaterial("WallUpper", Color.white, Color.black, 0.06f, texWallUpper, null, 0f, nWallUpper, 0.7f, gWallUpper, aWallUpper);
            matCeiling = MakeMaterial("Ceiling", Color.white, Color.black, 0.02f, texCeiling, new Vector2(6f, 6f), 0f, nCeiling, 0.9f, gCeiling, aCeiling);
            matWood = MakeMaterial("Wood", Color.white, Color.black, 0.16f, texWood, new Vector2(2f, 1f), 0f, nWood, 1.0f, gWood, aWood);
            matMetal = MakeMaterial("Metal", Color.white, Color.black, 0.42f, texMetal, new Vector2(2f, 2f), 0.25f, nMetal, 0.85f, gMetal, aMetal);
            matFabric = MakeMaterial("Fabric", new Color(0.48f, 0.50f, 0.54f), Color.black);
            matPlaque = MakeMaterial("Plaque", new Color(0.055f, 0.06f, 0.07f), Color.black, 0.22f);
            matNightGlass = MakeMaterial("NightGlass", new Color(0.03f, 0.05f, 0.10f), new Color(0.16f, 0.28f, 0.50f) * 0.9f, 0.72f);
            matPaper = MakeMaterial("Paper", new Color(0.62f, 0.58f, 0.46f), Color.black);

            matAccent = new Material[RoomAccentNames.Length];
            for (int i = 0; i < RoomAccentNames.Length; i++)
            {
                Color c = RoomAccentColors[i];
                matAccent[i] = MakeMaterial(RoomAccentNames[i], c, c * 1.35f, 0.25f);
            }

            matTaskBody = MakeMaterial("TaskBody", new Color(0.16f, 0.19f, 0.24f), Color.black);
            matScreen = MakeMaterial("Screen", new Color(0.08f, 0.35f, 0.4f), new Color(0.1f, 0.9f, 0.85f) * 1.9f, 0.6f);
            matContam = MakeMaterial("Contamination", new Color(0.6f, 0.12f, 0.72f), new Color(1f, 0.15f, 0.95f) * 2.2f, 0.4f);
            matTrunk = MakeMaterial("Trunk", new Color(0.28f, 0.18f, 0.1f), Color.black);
            matLeaf = MakeMaterial("Leaves", new Color(0.13f, 0.34f, 0.14f), Color.black);
            matFruit = MakeMaterial("Fruit", new Color(0.72f, 0.1f, 0.1f), Color.black);
            matVent = MakeMaterial("Vent", new Color(0.19f, 0.18f, 0.21f), Color.black, 0.15f);
            matJerrycan = MakeMaterial("Jerrycan", new Color(0.78f, 0.22f, 0.12f), Color.black, 0.2f);
            // Readable-horror pass: brighter warm HDR tube emission so ceiling fixtures read as real light
            // sources against the dark ceiling and cast a visible wash on the surrounding tiles.
            matFixture = MakeMaterial("Fixture", new Color(0.96f, 0.93f, 0.84f), new Color(1f, 0.92f, 0.76f) * 3.3f);
            // Bots stay readable at night; BotController retints _Color / _EmissionColor per role via property block.
            matBotBody = MakeMaterial("BotBody", new Color(0.72f, 0.79f, 0.9f), new Color(0.05f, 0.06f, 0.08f) * 1f, 0.12f);

            // Phase 2 trim materials. Baseboards are dark scuffed institutional wood with the full wood
            // PBR set; the wainscot is the wall texture's lower band; the rubber cove is a matte floor trim.
            matBaseboard = MakeMaterial("Baseboard", new Color(0.16f, 0.12f, 0.09f), Color.black, 0.20f, texWood, new Vector2(1f, 1f), 0f, nWood, 1.0f, gWood, aWood);
            matWainscot = MakeMaterial("Wainscot", new Color(0.82f, 0.87f, 0.80f), Color.black, 0.18f, texWall, null, 0f, nWall, 0.85f, gWall, aWall);
            matRubberBase = MakeMaterial("RubberBase", new Color(0.10f, 0.11f, 0.13f), Color.black, 0.06f, texCeiling, new Vector2(1f, 1f), 0f, nCeiling, 0.7f, gCeiling, aCeiling);

            // East wing + courtyard: larger-tiled cooler courtyard paving (damp flagstones) and a
            // physically transparent Standard-shader window glass for the glazing and library windows.
            matCourtyard = MakeMaterial("CourtyardPaving", new Color(0.80f, 0.84f, 0.80f), Color.black, 0.30f, texFloor, new Vector2(4f, 5f), 0f, nFloor, 1.25f, gFloor, aFloor);
            matWindowGlass = MakeMaterial("WindowGlass", new Color(0.55f, 0.70f, 0.82f, 0.18f), new Color(0.06f, 0.09f, 0.13f) * 0.6f, 0.92f);
            ConfigureWindowGlass(matWindowGlass);
        }

        /// <summary>
        /// Switches the shared WindowGlass Standard material to Fade/Transparent blending so the courtyard
        /// and library glazing reads as real glass (sky, courtyard and sun shafts visible through it).
        /// </summary>
        private static void ConfigureWindowGlass(Material mat)
        {
            if (mat == null) return;
            mat.SetFloat("_Mode", 3f);
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.DisableKeyword("_ALPHATEST_ON");
            mat.EnableKeyword("_ALPHABLEND_ON");
            mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            mat.renderQueue = 3000;
            EditorUtility.SetDirty(mat);
        }

        private static Material MakeMaterial(string name, Color baseColor, Color emission, float glossiness = 0f,
            Texture2D albedo = null, Vector2? tiling = null, float metallic = 0f,
            Texture2D normalMap = null, float normalScale = 1f)
        {
            return MakeMaterial(name, baseColor, emission, glossiness, albedo, tiling, metallic,
                normalMap, normalScale, null, null);
        }

        /// <summary>
        /// Full PBR Standard-shader material factory. The optional <paramref name="glossMap"/> is bound to the
        /// Metallic-Gloss Alpha (roughness) slot and the <paramref name="aoMap"/> to the secondary-texture AO slot,
        /// so surface detail reacts to light realistically. Existing assets are mutated in place so material GUIDs
        /// never change across rebuilds.
        /// </summary>
        private static Material MakeMaterial(string name, Color baseColor, Color emission, float glossiness,
            Texture2D albedo, Vector2? tiling, float metallic,
            Texture2D normalMap, float normalScale, Texture2D glossMap, Texture2D aoMap)
        {
            string path = $"{MaterialsFolder}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader shader = Shader.Find("Standard");
            if (shader == null)
            {
                Debug.LogError("[InfectedSceneBuilder] Standard shader not found; generated materials may render wrong.");
                return mat;
            }

            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }

            mat.shader = shader;
            mat.color = baseColor;
            mat.mainTexture = albedo;
            mat.mainTextureScale = tiling ?? Vector2.one;
            if (normalMap != null)
            {
                mat.SetTexture("_BumpMap", normalMap);
                mat.SetFloat("_BumpScale", Mathf.Clamp(normalScale, 0f, 3f));
                mat.EnableKeyword("_NORMALMAP");
            }
            else
            {
                mat.SetTexture("_BumpMap", null);
                mat.SetFloat("_BumpScale", 1f);
                mat.DisableKeyword("_NORMALMAP");
            }
            mat.SetFloat("_Glossiness", Mathf.Clamp01(glossiness));
            mat.SetFloat("_Metallic", Mathf.Clamp01(metallic));
            mat.enableInstancing = true;

            // Full PBR maps: Metallic-Gloss Alpha carries the roughness map; the AO/grime map rides the
            // secondary-texture slot. Fall back to a flat uniform value when a map is absent so callers that
            // only want a solid PBR colour (accent, screen, task body) still render correctly.
            if (glossMap != null)
            {
                mat.SetTexture("_MetallicGlossMap", glossMap);
                mat.EnableKeyword("_METALLICGLOSSMAP");
                mat.SetFloat("_GlossMapScale", 1f);
            }
            else
            {
                mat.SetTexture("_MetallicGlossMap", null);
                mat.DisableKeyword("_METALLICGLOSSMAP");
                mat.SetFloat("_GlossMapScale", 1f);
            }

            if (aoMap != null)
            {
                mat.SetTexture("_OcclusionMap", aoMap);
                mat.EnableKeyword("_OCCLUSION");
                mat.SetFloat("_OcclusionStrength", 1f);
            }
            else
            {
                mat.SetTexture("_OcclusionMap", null);
                mat.DisableKeyword("_OCCLUSION");
                mat.SetFloat("_OcclusionStrength", 1f);
            }

            // Write all emission state on every rebuild so stale glow cannot survive when emission returns to black.
            mat.SetColor("_EmissionColor", emission);
            if (emission.maxColorComponent > 0f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            else
            {
                mat.DisableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
            }

            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ------------------------------------------------------------------ Scene reference validation

        private static int ValidateSceneReferences(TaskStation[] stations, VentNode[] vents)
        {
            int errors = 0;

            // Managers: exactly one of each; a missing singleton would otherwise pass with zero per-component checks.
            foreach (GameManager manager in RequireSingleton<GameManager>("GameManager", ref errors))
            {
                errors += ValidateRef(manager, "dayCycle");
            }

            RequireSingleton<SfxDirector>("SfxDirector", ref errors);

            foreach (DayCycleManager day in RequireSingleton<DayCycleManager>("DayCycleManager", ref errors))
            {
                errors += ValidateRef(day, "sunLight");
                errors += ValidateRef(day, "moonLight");
                errors += ValidateArrayMin(day, "phaseDurations", DayCycleManager.PhaseCount);
                errors += ValidateArrayMin(day, "lightingProfiles", DayCycleManager.PhaseCount);
            }

            foreach (VotingManager voting in RequireSingleton<VotingManager>("VotingManager", ref errors))
            {
                errors += ValidateRef(voting, "dayCycle");
                errors += ValidateRef(voting, "gameManager");
            }

            foreach (DataTaskManager data in RequireSingleton<DataTaskManager>("DataTaskManager", ref errors))
            {
                errors += ValidateArrayMin(data, "downloadCandidates", 1);
                errors += ValidateRef(data, "uploadStation");
            }

            RequireSingleton<FruitTaskManager>("FruitTaskManager", ref errors);

            foreach (VentNetwork network in RequireSingleton<VentNetwork>("VentNetwork", ref errors))
            {
                errors += ValidateArrayMin(network, "nodes", 1);
            }

            // Player roster: one local player rig plus the five scripted bots.
            errors += ValidateRoster();

            foreach (FirstPersonController fps in RequireSingleton<FirstPersonController>("FirstPersonController", ref errors))
            {
                errors += ValidateRef(fps, "cameraPivot");
                errors += ValidateRef(fps, "playerCamera");
            }

            foreach (PlayerInteractor interactor in RequireSingleton<PlayerInteractor>("PlayerInteractor", ref errors))
            {
                errors += ValidateRef(interactor, "cameraTransform");
            }

            foreach (PlayerControlLock controlLock in RequireSingleton<PlayerControlLock>("PlayerControlLock", ref errors))
            {
                errors += ValidateRef(controlLock, "motor");
                errors += ValidateRef(controlLock, "interactor");
            }

            RequireSingleton<PlayerVentController>("PlayerVentController", ref errors);

            foreach (PlayerFlashlight flashlight in Object.FindObjectsOfType<PlayerFlashlight>(true))
            {
                errors += ValidateRef(flashlight, "flashlight");
            }

            foreach (CodeTask task in Object.FindObjectsOfType<CodeTask>(true)) errors += ValidateRef(task, "panel");
            foreach (WireTask task in Object.FindObjectsOfType<WireTask>(true)) errors += ValidateRef(task, "panel");
            foreach (FruitTree tree in Object.FindObjectsOfType<FruitTree>(true)) errors += ValidateArrayMin(tree, "fruitVisuals", 1);

            foreach (DataTaskStation station in Object.FindObjectsOfType<DataTaskStation>(true))
            {
                errors += ValidateNonEmptyString(station, "stationId");
            }

            HashSet<string> stationIds = new HashSet<string>();
            foreach (TaskStation station in stations)
            {
                errors += ValidateNonEmptyString(station, "stationId");
                string stationId = ReadString(station, "stationId");
                if (!string.IsNullOrWhiteSpace(stationId) && !stationIds.Add(stationId))
                {
                    Debug.LogError($"[InfectedSceneBuilder] Duplicate stationId '{stationId}' on TaskStation '{station.name}'.");
                    errors++;
                }
            }

            WaterFountain[] fountains = Object.FindObjectsOfType<WaterFountain>(true);
            if (fountains.Length < 1)
            {
                Debug.LogError("[InfectedSceneBuilder] Expected at least 1 WaterFountain in the scene, found 0.");
                errors++;
            }
            foreach (WaterFountain fountain in fountains)
            {
                errors += ValidateRef(fountain, "contaminationVisual");
            }

            FuelGeneratorTask[] generators = Object.FindObjectsOfType<FuelGeneratorTask>(true);
            if (generators.Length < 1)
            {
                Debug.LogError("[InfectedSceneBuilder] Expected at least 1 FuelGeneratorTask in the scene, found 0.");
                errors++;
            }
            foreach (FuelGeneratorTask generator in generators)
            {
                errors += ValidateRef(generator, "contaminationVisual");
            }

            DiagnosticScanStation[] scans = Object.FindObjectsOfType<DiagnosticScanStation>(true);
            if (scans.Length < 1)
            {
                Debug.LogError("[InfectedSceneBuilder] Expected at least 1 DiagnosticScanStation in the scene, found 0.");
                errors++;
            }
            foreach (DiagnosticScanStation scan in scans)
            {
                errors += ValidatePositiveFloat(scan, "scanHoldDuration");
            }

            SupplyChest[] chests = Object.FindObjectsOfType<SupplyChest>(true);
            if (chests.Length < 2)
            {
                Debug.LogError($"[InfectedSceneBuilder] Expected at least 2 SupplyChests in the scene, found {chests.Length}.");
                errors++;
            }
            HashSet<string> chestIds = new HashSet<string>();
            foreach (SupplyChest chest in chests)
            {
                errors += ValidateNonEmptyString(chest, "chestId");
                string chestId = ReadString(chest, "chestId");
                if (!string.IsNullOrWhiteSpace(chestId) && !chestIds.Add(chestId))
                {
                    Debug.LogError($"[InfectedSceneBuilder] Duplicate chestId '{chestId}' on SupplyChest '{chest.name}'.");
                    errors++;
                }
                int unlockDay = ReadInt(chest, "unlockDay");
                if (unlockDay < 1 || unlockDay > DayCycleManager.DaysInCycle)
                {
                    Debug.LogError($"[InfectedSceneBuilder] SupplyChest '{chest.name}' has unlockDay {unlockDay}, expected 1..{DayCycleManager.DaysInCycle}.");
                    errors++;
                }
            }

            DormRestInteractable[] restPoints = Object.FindObjectsOfType<DormRestInteractable>(true);
            if (restPoints.Length < 1)
            {
                Debug.LogError("[InfectedSceneBuilder] Expected at least 1 DormRestInteractable in the scene, found 0.");
                errors++;
            }
            foreach (DormRestInteractable rest in restPoints)
            {
                errors += ValidatePositiveFloat(rest, "restHoldDuration");
            }

            // Every doorway gets a corridor-side and a room-side room-name plaque.
            RoomDoorSign[] roomSigns = Object.FindObjectsOfType<RoomDoorSign>(true);
            if (roomSigns.Length < 16)
            {
                Debug.LogError($"[InfectedSceneBuilder] Expected at least 16 RoomDoorSigns (8 doors x 2 faces), found {roomSigns.Length}.");
                errors++;
            }
            foreach (RoomDoorSign sign in roomSigns)
            {
                errors += ValidateNonEmptyString(sign, "label");
            }

            // HUD text/bar references are created lazily at runtime by each HUD component; only the
            // player/manager bindings that the builder serializes must be present in the scene asset.
            foreach (DataTaskUI dataUi in RequireSingleton<DataTaskUI>("DataTaskUI", ref errors))
            {
                errors += ValidateRef(dataUi, "interactor");
            }

            foreach (CrosshairHud crosshair in RequireSingleton<CrosshairHud>("CrosshairHud", ref errors))
            {
                errors += ValidateRef(crosshair, "interactor");
                errors += ValidateRef(crosshair, "ventController");
            }

            foreach (DayCycleHud hud in RequireSingleton<DayCycleHud>("DayCycleHud", ref errors))
            {
                errors += ValidateRef(hud, "dayCycle");
                errors += ValidateRef(hud, "gameManager");
                errors += ValidateRef(hud, "player");
            }

            foreach (ZoneHud zone in RequireSingleton<ZoneHud>("ZoneHud", ref errors))
            {
                errors += ValidateRef(zone, "player");
                errors += ValidateRef(zone, "ventController");
            }

            foreach (ObjectiveTrackerHud objectiveHud in RequireSingleton<ObjectiveTrackerHud>("ObjectiveTrackerHud", ref errors))
            {
                errors += ValidateRef(objectiveHud, "player");
                errors += ValidateRef(objectiveHud, "dataTaskManager");
                errors += ValidateRef(objectiveHud, "fruitTaskManager");
            }

            foreach (PauseMenu pause in RequireSingleton<PauseMenu>("PauseMenu", ref errors))
            {
                errors += ValidateRef(pause, "interactor");
                errors += ValidateRef(pause, "ventController");
            }

            // ControlsHelpHud and FeedbackToastHud auto-resolve their bindings at runtime; presence is the contract.
            RequireSingleton<ControlsHelpHud>("ControlsHelpHud", ref errors);
            RequireSingleton<FeedbackToastHud>("FeedbackToastHud", ref errors);

            foreach (MeetingPanel meeting in RequireSingleton<MeetingPanel>("MeetingPanel", ref errors))
            {
                errors += ValidateRef(meeting, "votingManager");
                errors += ValidateRef(meeting, "dayCycle");
            }

            if (Object.FindObjectsOfType<EmergencyButton>(true).Length < 1)
            {
                Debug.LogError("[InfectedSceneBuilder] Expected at least 1 EmergencyButton in the scene, found 0.");
                errors++;
            }

            HashSet<string> ventIds = new HashSet<string>();
            foreach (VentNode vent in vents)
            {
                errors += ValidateRef(vent, "ventAnchor");
                errors += ValidateRef(vent, "exitPoint");
                errors += ValidateArrayMin(vent, "connections", 1);
                string ventId = ReadString(vent, "ventId");
                if (string.IsNullOrWhiteSpace(ventId))
                {
                    Debug.LogError($"[InfectedSceneBuilder] VentNode ({vent.name}) has empty 'ventId'.");
                    errors++;
                }
                else if (!ventIds.Add(ventId))
                {
                    Debug.LogError($"[InfectedSceneBuilder] Duplicate ventId '{ventId}' on VentNode '{vent.name}'.");
                    errors++;
                }
            }

            errors += ValidateRoundFlow();

            return errors;
        }

        private const int ExpectedBotCount = 5;

        private static int ValidateRoster()
        {
            int errors = 0;
            PlayerState[] roster = Object.FindObjectsOfType<PlayerState>(true);
            int localCount = 0;
            HashSet<int> ids = new HashSet<int>();
            HashSet<string> botNames = new HashSet<string>();
            int botCount = 0;

            foreach (PlayerState player in roster)
            {
                if (player == null) continue;
                if (!ids.Add(player.PlayerId))
                {
                    Debug.LogError($"[InfectedSceneBuilder] Duplicate PlayerId {player.PlayerId} on '{player.name}'.");
                    errors++;
                }

                if (player.IsLocalPlayer)
                {
                    localCount++;
                    continue;
                }

                botCount++;
                BotController bot = player.GetComponent<BotController>();
                if (bot == null)
                {
                    Debug.LogError($"[InfectedSceneBuilder] Non-local player '{player.name}' has no BotController.");
                    errors++;
                    continue;
                }
                if (player.PlayerId <= 0)
                {
                    Debug.LogError($"[InfectedSceneBuilder] Bot '{player.name}' needs a positive unique PlayerId (got {player.PlayerId}).");
                    errors++;
                }
                if (player.name != player.DisplayName)
                {
                    Debug.LogError($"[InfectedSceneBuilder] Bot object name '{player.name}' does not match displayName '{player.DisplayName}'.");
                    errors++;
                }
                botNames.Add(player.DisplayName);
                errors += ValidateRef(bot, "visualRoot");
                errors += ValidateArrayMin(bot, "waypoints", 4);

                SerializedProperty dexDriver = new SerializedObject(bot).FindProperty("dexDriver");
                if (dexDriver != null && dexDriver.objectReferenceValue != null)
                {
                    // Authored Dex prefab: Animator + DexCharacterDriver replace the procedural stick rig.
                    errors += ValidateRef(bot, "dexDriver");
                    continue;
                }

                errors += ValidateArrayMin(bot, "bodyRenderers", 1);

                // Authored Quaternius student mesh: procedural StudentCharacterVisual replaces the limb pivots.
                SerializedProperty visualProp = new SerializedObject(bot).FindProperty("visualRoot");
                Transform botVisual = visualProp != null ? visualProp.objectReferenceValue as Transform : null;
                if (botVisual != null && botVisual.GetComponentInChildren<StudentCharacterVisual>(true) != null)
                {
                    continue;
                }

                errors += ValidateRef(bot, "leftLegPivot");
                errors += ValidateRef(bot, "rightLegPivot");
                errors += ValidateRef(bot, "leftArmPivot");
                errors += ValidateRef(bot, "rightArmPivot");
            }

            if (localCount != 1)
            {
                Debug.LogError($"[InfectedSceneBuilder] Expected exactly 1 local PlayerState, found {localCount}.");
                errors++;
            }
            if (botCount != ExpectedBotCount)
            {
                Debug.LogError($"[InfectedSceneBuilder] Expected {ExpectedBotCount} bots, found {botCount}.");
                errors++;
            }
            for (int i = 1; i <= ExpectedBotCount; i++)
            {
                string expected = $"bot_{i}";
                if (!botNames.Contains(expected))
                {
                    Debug.LogError($"[InfectedSceneBuilder] Missing bot '{expected}'.");
                    errors++;
                }
            }
            return errors;
        }

        private static T[] RequireSingleton<T>(string label, ref int errors) where T : Object
        {
            T[] instances = Object.FindObjectsOfType<T>(true);
            if (instances.Length != 1)
            {
                Debug.LogError($"[InfectedSceneBuilder] Expected 1 {label}, found {instances.Length}.");
                errors++;
            }
            return instances;
        }

        private static string ReadString(Object owner, string propertyName)
        {
            SerializedProperty prop = new SerializedObject(owner).FindProperty(propertyName);
            return prop != null ? prop.stringValue : string.Empty;
        }

        private static int ValidateRef(Object owner, string propertyName)
        {
            SerializedObject so = new SerializedObject(owner);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null)
            {
                Debug.LogError($"[InfectedSceneBuilder] {owner.GetType().Name} missing property '{propertyName}'.");
                return 1;
            }
            if (prop.objectReferenceValue == null)
            {
                Debug.LogError($"[InfectedSceneBuilder] {owner.GetType().Name} ({owner.name}) has unassigned '{propertyName}'.");
                return 1;
            }
            return 0;
        }

        private static int ValidateArrayMin(Object owner, string propertyName, int minimum)
        {
            SerializedObject so = new SerializedObject(owner);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null || !prop.isArray)
            {
                Debug.LogError($"[InfectedSceneBuilder] {owner.GetType().Name} missing array '{propertyName}'.");
                return 1;
            }
            if (prop.arraySize < minimum)
            {
                Debug.LogError($"[InfectedSceneBuilder] {owner.GetType().Name} ({owner.name}) '{propertyName}' has {prop.arraySize}, expected at least {minimum}.");
                return 1;
            }
            if (propertyName == "connections" || propertyName == "nodes" || propertyName == "downloadCandidates")
            {
                for (int i = 0; i < prop.arraySize; i++)
                {
                    if (prop.GetArrayElementAtIndex(i).objectReferenceValue == null)
                    {
                        Debug.LogError($"[InfectedSceneBuilder] {owner.GetType().Name} ({owner.name}) '{propertyName}[{i}]' is null.");
                        return 1;
                    }
                }
            }
            return 0;
        }

        private static int ReadInt(Object owner, string propertyName)
        {
            SerializedProperty prop = new SerializedObject(owner).FindProperty(propertyName);
            return prop != null ? prop.intValue : 0;
        }

        private static int ValidatePositiveFloat(Object owner, string propertyName)
        {
            SerializedProperty prop = new SerializedObject(owner).FindProperty(propertyName);
            if (prop == null || prop.floatValue <= 0f || float.IsNaN(prop.floatValue))
            {
                Debug.LogError($"[InfectedSceneBuilder] {owner.GetType().Name} ({owner.name}) '{propertyName}' must be > 0.");
                return 1;
            }
            return 0;
        }

        private static int ValidateNonEmptyString(Object owner, string propertyName)
        {
            SerializedObject so = new SerializedObject(owner);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null || string.IsNullOrWhiteSpace(prop.stringValue))
            {
                Debug.LogError($"[InfectedSceneBuilder] {owner.GetType().Name} ({owner.name}) has empty '{propertyName}'.");
                return 1;
            }
            return 0;
        }

        // ------------------------------------------------------------------ Shared helpers

        private static GameObject CreatePrimitive(string name, PrimitiveType type, Transform parent, Vector3 localPosition,
            Vector3 localScale, Vector3 localEuler, Material material, bool keepCollider)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            go.transform.localScale = localScale;

            Renderer renderer = go.GetComponent<Renderer>();
            if (renderer != null && material != null) renderer.sharedMaterial = material;

            if (!keepCollider)
            {
                Collider col = go.GetComponent<Collider>();
                if (col != null) Object.DestroyImmediate(col);
            }
            return go;
        }

        private static GameObject CreateEmpty(string name, Transform parent, Vector3 localPosition, Vector3 localEuler)
        {
            GameObject go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.Euler(localEuler);
            return go;
        }

        private static void SetLayerRecursive(GameObject root, int layer)
        {
            root.layer = layer;
            Transform t = root.transform;
            for (int i = 0; i < t.childCount; i++)
            {
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
            }
        }

        // ------------------------------------------------------------------ Serialized field wiring

        private static SerializedProperty FindRequired(Object target, string propertyName)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null)
            {
                Debug.LogError($"[InfectedSceneBuilder] {target.GetType().Name} has no serialized property '{propertyName}'.");
                return null;
            }
            return prop;
        }

        private static void SetRef(Object target, string propertyName, Object value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null)
            {
                Debug.LogError($"[InfectedSceneBuilder] {target.GetType().Name} has no serialized property '{propertyName}'.");
                return;
            }
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetFloat(Object target, string propertyName, float value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null) return;
            prop.floatValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetColor(Object target, string propertyName, Color value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null) return;
            prop.colorValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetInt(Object target, string propertyName, int value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null) return;
            prop.intValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetString(Object target, string propertyName, string value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null) return;
            prop.stringValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetBool(Object target, string propertyName, bool value)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null) return;
            prop.boolValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetObjectList(Object target, string propertyName, IList<Object> values)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null || !prop.isArray)
            {
                Debug.LogError($"[InfectedSceneBuilder] {target.GetType().Name} has no array property '{propertyName}'.");
                return;
            }

            prop.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++)
            {
                prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetFloatArray(Object target, string propertyName, float[] values)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null || !prop.isArray) return;
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                prop.GetArrayElementAtIndex(i).floatValue = values[i];
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetVector3Array(Object target, string propertyName, Vector3[] values)
        {
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty(propertyName);
            if (prop == null || !prop.isArray)
            {
                Debug.LogError($"[InfectedSceneBuilder] {target.GetType().Name} has no array property '{propertyName}'.");
                return;
            }
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                prop.GetArrayElementAtIndex(i).vector3Value = values[i];
            }
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }

        private static void SetLightingProfiles(DayCycleManager target)
        {
            // Pull the defaults from the runtime factory so the builder cannot drift from DayCycleManager.
            PhaseLighting[] defaults = DayCycleManager.CreateDefaultProfiles();
            SerializedObject so = new SerializedObject(target);
            SerializedProperty prop = so.FindProperty("lightingProfiles");
            if (prop == null || !prop.isArray)
            {
                Debug.LogError($"[InfectedSceneBuilder] {target.GetType().Name} has no array property 'lightingProfiles'.");
                return;
            }

            prop.ClearArray();
            for (int i = 0; i < defaults.Length; i++)
            {
                prop.InsertArrayElementAtIndex(i);
                SerializedProperty element = prop.GetArrayElementAtIndex(i);
                SerializedProperty sunColor = element.FindPropertyRelative("sunColor");
                if (sunColor == null)
                {
                    Debug.LogError($"[InfectedSceneBuilder] {nameof(PhaseLighting)} has no serialized field 'sunColor'.");
                    return;
                }

                PhaseLighting profile = defaults[i];
                sunColor.colorValue = profile.sunColor;
                element.FindPropertyRelative("sunIntensity").floatValue = profile.sunIntensity;
                element.FindPropertyRelative("sunEuler").vector3Value = profile.sunEuler;
                element.FindPropertyRelative("moonColor").colorValue = profile.moonColor;
                element.FindPropertyRelative("moonIntensity").floatValue = profile.moonIntensity;
                element.FindPropertyRelative("moonEuler").vector3Value = profile.moonEuler;
                // Readable-horror ambient pass (baked into the scene profiles without touching DayCycleManager):
                // indexes 0..4 = Morning, Day, Dusk, Night, Meeting. Lift bounce fill on the lit phases and give
                // Night/Meeting a small floor so silhouettes survive, keeping Night clearly the darkest phase.
                Color ambient = profile.ambientColor;
                switch (i)
                {
                    case 0: ambient *= 1.12f; break;                                   // Morning
                    case 1: ambient *= 1.14f; break;                                   // Day
                    case 2: ambient *= 1.22f; ambient.b = Mathf.Max(ambient.b, 0.14f); break; // Dusk
                    case 3: ambient.r = Mathf.Max(ambient.r * 1.25f, 0.048f);          // Night (small floor)
                            ambient.g = Mathf.Max(ambient.g * 1.25f, 0.056f);
                            ambient.b = Mathf.Max(ambient.b * 1.25f, 0.095f); break;
                    default: ambient *= 1.20f; break;                                  // Meeting
                }
                ambient.a = 1f;
                element.FindPropertyRelative("ambientColor").colorValue = ambient;
                element.FindPropertyRelative("fogColor").colorValue = profile.fogColor;
                element.FindPropertyRelative("fogDensity").floatValue = i == 3 ? profile.fogDensity * 0.94f : profile.fogDensity;
                element.FindPropertyRelative("skyColor").colorValue = profile.skyColor;
            }

            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(target);
        }
    }
}
