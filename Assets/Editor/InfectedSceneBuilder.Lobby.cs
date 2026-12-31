using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEditor;
using UnityEditor.SceneManagement;

namespace Infected.EditorTools
{
    /// <summary>
    /// Waiting-lobby scene (Assets/Scenes/WaitingLobby.unity): a cafeteria-style pre-game room where the
    /// local player and five students join one by one, then deploy to the school. Build index 0.
    /// Menu: Infected/Rebuild Waiting Lobby, Infected/Validate Waiting Lobby.
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        public const string LobbyScenePath = "Assets/Scenes/WaitingLobby.unity";

        private const float LobbyHalfX = 13f;
        private const float LobbyHalfZ = 9f;
        private const float LobbyWallHeight = 3.6f;
        private const float LobbyWallThickness = 0.2f;
        private static readonly Vector3 LobbyPlayerSpawn = new Vector3(0f, 0.05f, 2.2f);

        private static readonly Vector3[] LobbyActorPositions =
        {
            new Vector3(-4.6f, 0.05f, 5.3f),
            new Vector3(-2.3f, 0.05f, 5.7f),
            new Vector3(0f, 0.05f, 5.9f),
            new Vector3(2.3f, 0.05f, 5.7f),
            new Vector3(4.6f, 0.05f, 5.3f)
        };

        private static readonly Color[] LobbyActorAccents =
        {
            new Color(0.98f, 0.68f, 0.28f, 1f),
            new Color(0.22f, 0.78f, 0.78f, 1f),
            new Color(0.55f, 0.85f, 0.32f, 1f),
            new Color(0.70f, 0.48f, 0.96f, 1f),
            new Color(0.98f, 0.44f, 0.36f, 1f)
        };

        private Material matLobbyFloor, matLobbyWall, matLobbyCeiling, matLobbyWood, matLobbyMetal, matLobbyCounter,
            matLobbyGlass, matLobbyScreen, matLobbyFixture, matLobbyPlaque, matLobbyCork, matLobbyPlant, matLobbyPot,
            matLobbySeat, matLobbyTray, matLobbyGlassPanel, matLobbyNeon, matLobbyRed, matLobbyBeacon;
        // Phase 2: lobby baseboard / rubber cove sharing the school's dark scuffed wood PBR set.
        private Material matLobbyBase, matLobbyCove;

        private GameObject lobbyWorldRoot, lobbyManagersRoot;
        private LobbyController lobbyController;
        private LobbyHud lobbyHud;
        private LobbyStartConsole lobbyConsole;
        private LobbyActor[] lobbyActors;

        // ------------------------------------------------------------------ Menu entry points

        [MenuItem("Infected/Rebuild Waiting Lobby", true)]
        private static bool CanRebuildLobby() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Infected/Validate Waiting Lobby", true)]
        private static bool CanValidateLobby() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Infected/Rebuild Waiting Lobby")]
        public static void RebuildLobbyScene()
        {
            if (BuildLobbyScene()) Debug.Log($"[InfectedLobbyBuilder] Rebuilt {LobbyScenePath}.");
        }

        [MenuItem("Infected/Validate Waiting Lobby")]
        public static void ValidateLobbyScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            if (EditorSceneManager.GetActiveScene().path != LobbyScenePath)
            {
                if (!System.IO.File.Exists(LobbyScenePath))
                {
                    Debug.LogError($"[InfectedLobbyBuilder] {LobbyScenePath} does not exist yet. Use Infected/Rebuild Waiting Lobby first.");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                    return;
                }
                if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                try
                {
                    EditorSceneManager.OpenScene(LobbyScenePath, OpenSceneMode.Single);
                }
                catch (System.Exception ex)
                {
                    Debug.LogError($"[InfectedLobbyBuilder] Failed to open {LobbyScenePath}: {ex.Message}");
                    if (Application.isBatchMode) EditorApplication.Exit(1);
                    return;
                }
            }

            int errors = 0;
            try
            {
                errors = ValidateLobbyReferences();
            }
            catch (System.Exception ex)
            {
                Debug.LogError($"[InfectedLobbyBuilder] Validation threw: {ex.Message}\n{ex.StackTrace}");
                if (Application.isBatchMode) EditorApplication.Exit(1);
                return;
            }

            if (errors != 0 && Application.isBatchMode) EditorApplication.Exit(1);
        }

        // ------------------------------------------------------------------ Build orchestration

        public static bool BuildLobbyScene()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogWarning("[InfectedLobbyBuilder] Refusing to rebuild while Play mode is active.");
                return false;
            }
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;

            EnsureFolders();
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            InfectedSceneBuilder builder = new InfectedSceneBuilder();
            builder.RunLobby();

            if (!EditorSceneManager.SaveScene(scene, LobbyScenePath))
            {
                Debug.LogError($"[InfectedLobbyBuilder] Failed to save {LobbyScenePath}.");
                return false;
            }

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            builder.RegisterLobbySceneInBuildSettings();
            AssetDatabase.SaveAssets();
            return true;
        }

        private void RunLobby()
        {
            LoadOrCreateLobbyMaterials();

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.34f, 0.31f, 0.28f);
            RenderSettings.fog = false;

            lobbyWorldRoot = new GameObject("Environment");
            lobbyManagersRoot = new GameObject("Managers");

            BuildLobbyLighting();
            BuildLobbyShell();
            BuildLobbyProps();
            BuildLobbyPlayer();
            BuildLobbyManagers();
            BuildLobbyActors();
            BuildLobbyConsole();
            BuildLobbyHud();

            // Player starts on the lobby spawn immediately; LobbyController.Start re-applies it defensively.
            if (playerRoot != null)
            {
                playerRoot.transform.position = LobbyPlayerSpawn;
                playerRoot.transform.rotation = Quaternion.identity;
                FirstPersonController fps = playerRoot.GetComponent<FirstPersonController>();
                if (fps != null) fps.SyncLookFromTransform();
            }
            if (lobbyController != null) SetRef(lobbyController, "playerSpawn", CreateLobbySpawnMarker().transform);
        }

        private GameObject CreateLobbySpawnMarker()
        {
            GameObject marker = CreateEmpty("LobbyPlayerSpawn", lobbyManagersRoot.transform, LobbyPlayerSpawn, Vector3.zero);
            return marker;
        }

        private void RegisterLobbySceneInBuildSettings()
        {
            string guidText = AssetDatabase.AssetPathToGUID(LobbyScenePath);
            if (string.IsNullOrEmpty(guidText))
            {
                Debug.LogError($"[InfectedLobbyBuilder] Scene GUID missing for {LobbyScenePath}.");
                return;
            }
            EditorBuildSettings.scenes = BuildOrderedSceneList(LobbyScenePath, guidText);
            LogBuildSettingsOrder("[InfectedLobbyBuilder]");
        }

        /// <summary>Lobby at index 0, school at index 1, any other registered scenes after them.</summary>
        private static EditorBuildSettingsScene[] BuildOrderedSceneList(string lobbyPath, string lobbyGuid)
        {
            List<EditorBuildSettingsScene> result = new List<EditorBuildSettingsScene>();
            if (!string.IsNullOrEmpty(lobbyGuid)) result.Add(MakeBuildSettingsEntry(lobbyPath, lobbyGuid));

            string schoolGuid = AssetDatabase.AssetPathToGUID(ScenePath);
            if (!string.IsNullOrEmpty(schoolGuid)) result.Add(MakeBuildSettingsEntry(ScenePath, schoolGuid));

            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            for (int i = 0; i < existing.Length; i++)
            {
                EditorBuildSettingsScene entry = existing[i];
                if (entry == null) continue;
                if (entry.path == lobbyPath || entry.path == ScenePath) continue;
                result.Add(entry);
            }
            return result.ToArray();
        }

        private static EditorBuildSettingsScene MakeBuildSettingsEntry(string path, string guidText)
        {
            EditorBuildSettingsScene entry = new EditorBuildSettingsScene(path, true);
            entry.guid = new GUID(guidText);
            entry.enabled = true;
            return entry;
        }

        private static void LogBuildSettingsOrder(string tag)
        {
            EditorBuildSettingsScene[] readback = EditorBuildSettings.scenes;
            for (int i = 0; i < readback.Length && i < 4; i++)
            {
                Debug.Log($"{tag} Build settings scene[{i}]: path='{readback[i].path}', enabled={readback[i].enabled}.");
            }
        }

        // ------------------------------------------------------------------ Materials

        private void LoadOrCreateLobbyMaterials()
        {
            Texture2D texFloor, texCeiling, texWall, texWallUpper, texWood, texMetal;
            Texture2D nFloor, nCeiling, nWall, nWallUpper, nWood, nMetal;
            LoadGeneratedSurfaceTextures(out texFloor, out texCeiling, out texWall, out texWallUpper, out texWood, out texMetal,
                out nFloor, out nCeiling, out nWall, out nWallUpper, out nWood, out nMetal);

            // Phase 2: the lobby shares the school's PBR maps so the tone is set the moment the game loads.
            Texture2D gFloor, gCeiling, gWall, gWallUpper, gWood, gMetal;
            Texture2D aFloor, aCeiling, aWall, aWallUpper, aWood, aMetal;
            LoadGeneratedPBRSurfaceMaps(out gFloor, out gCeiling, out gWall, out gWallUpper, out gWood, out gMetal,
                out aFloor, out aCeiling, out aWall, out aWallUpper, out aWood, out aMetal);

            matLobbyFloor = MakeMaterial("LobbyFloor", new Color(0.82f, 0.84f, 0.88f), Color.black, 0.38f, texFloor, new Vector2(6f, 6f), 0f, nFloor, 1.1f, gFloor, aFloor);
            matLobbyWall = MakeMaterial("LobbyWall", new Color(1f, 0.97f, 0.9f), Color.black, 0.08f, texWallUpper, new Vector2(6f, 1f), 0f, nWallUpper, 0.7f, gWallUpper, aWallUpper);
            matLobbyCeiling = MakeMaterial("LobbyCeiling", new Color(0.9f, 0.9f, 0.92f), Color.black, 0.04f, texCeiling, new Vector2(6f, 6f), 0f, nCeiling, 0.9f, gCeiling, aCeiling);
            matLobbyWood = MakeMaterial("LobbyWood", Color.white, Color.black, 0.22f, texWood, new Vector2(2f, 1f), 0f, nWood, 1.0f, gWood, aWood);
            matLobbyMetal = MakeMaterial("LobbyMetal", Color.white, Color.black, 0.46f, texMetal, new Vector2(2f, 2f), 0.35f, nMetal, 0.85f, gMetal, aMetal);
            // Phase 2: dark scuffed wood baseboard + rubber cove, sharing the school's PBR wood maps.
            matLobbyBase = MakeMaterial("LobbyBaseboard", new Color(0.16f, 0.12f, 0.09f), Color.black, 0.20f, texWood, new Vector2(1f, 1f), 0f, nWood, 1.0f, gWood, aWood);
            matLobbyCove = MakeMaterial("LobbyRubberBase", new Color(0.10f, 0.11f, 0.13f), Color.black, 0.06f, texCeiling, new Vector2(1f, 1f), 0f, nCeiling, 0.7f, gCeiling, aCeiling);
            matLobbyCounter = MakeMaterial("LobbyCounter", new Color(0.84f, 0.80f, 0.72f), Color.black, 0.32f);
            matLobbyGlass = MakeMaterial("LobbyGlass", new Color(0.06f, 0.10f, 0.18f), new Color(0.18f, 0.30f, 0.55f) * 0.55f, 0.74f);
            matLobbyScreen = MakeMaterial("LobbyScreen", new Color(0.08f, 0.35f, 0.4f), new Color(0.14f, 0.92f, 0.86f) * 1.25f, 0.6f);
            matLobbyFixture = MakeMaterial("LobbyFixture", new Color(1f, 0.96f, 0.84f), new Color(1f, 0.9f, 0.7f) * 1.5f);
            matLobbyPlaque = MakeMaterial("LobbyPlaque", new Color(0.055f, 0.06f, 0.07f), Color.black, 0.22f);
            matLobbyCork = MakeMaterial("LobbyCork", new Color(0.55f, 0.40f, 0.24f), Color.black);
            matLobbyPlant = MakeMaterial("LobbyPlant", new Color(0.16f, 0.42f, 0.18f), new Color(0.03f, 0.10f, 0.03f) * 0.6f, 0.12f);
            matLobbyPot = MakeMaterial("LobbyPot", new Color(0.62f, 0.30f, 0.20f), Color.black);
            matLobbySeat = MakeMaterial("LobbySeat", new Color(0.96f, 0.52f, 0.22f), Color.black, 0.24f);
            matLobbyTray = MakeMaterial("LobbyTray", new Color(0.30f, 0.48f, 0.78f), Color.black, 0.3f);
            matLobbyGlassPanel = MakeMaterial("LobbyGlassPanel", new Color(0.55f, 0.75f, 0.82f), new Color(0.08f, 0.20f, 0.24f) * 0.8f, 0.8f);
            matLobbyNeon = MakeMaterial("LobbyNeon", new Color(0.22f, 0.82f, 0.62f), new Color(0.22f, 0.95f, 0.7f) * 1.7f, 0.3f);
            matLobbyRed = MakeMaterial("LobbyRed", new Color(0.78f, 0.22f, 0.20f), new Color(0.35f, 0.05f, 0.04f) * 0.5f, 0.3f);
            matLobbyBeacon = MakeMaterial("LobbyBeacon", new Color(1f, 0.62f, 0.22f), new Color(1f, 0.55f, 0.18f) * 1.6f, 0.4f);
        }

        // ------------------------------------------------------------------ Lighting + shell

        private void BuildLobbyLighting()
        {
            GameObject lighting = CreateEmpty("Lighting", lobbyManagersRoot.transform, Vector3.zero, Vector3.zero);

            Light key = CreateDirectional(lighting.transform, "LobbyKeyLight", new Color(1f, 0.95f, 0.88f), 0.55f,
                new Vector3(52f, -28f, 0f), LightShadows.Soft);
            key.shadowStrength = 0.6f;

            Vector3[] lightPositions =
            {
                new Vector3(-8f, 3.15f, -4f), new Vector3(-8f, 3.15f, 3.5f),
                new Vector3(0f, 3.15f, -3.5f), new Vector3(0f, 3.15f, 3.2f),
                new Vector3(8f, 3.15f, -4f), new Vector3(8f, 3.15f, 3.5f)
            };
            for (int i = 0; i < lightPositions.Length; i++)
            {
                CreateRoomLight(lighting.transform, $"LobbyLamp_{i}", lightPositions[i], 12.5f, 1.05f, new Color(1f, 0.9f, 0.76f));
            }
            CreateRoomLight(lighting.transform, "LobbyCounterGlow", new Vector3(-11.6f, 2.3f, 1f), 7f, 0.9f, new Color(1f, 0.72f, 0.42f));
            CreateRoomLight(lighting.transform, "LobbyConsoleGlow", new Vector3(0f, 2.3f, 7.4f), 6f, 0.8f, new Color(0.3f, 0.9f, 0.75f));
        }

        private void BuildLobbyShell()
        {
            float h = LobbyWallHeight;
            float hh = h * 0.5f;
            float t = LobbyWallThickness;
            float ix = LobbyHalfX; // inner face x
            float iz = LobbyHalfZ; // inner face z
            float spanX = ix * 2f + t * 2f; // outer span across x
            float spanZ = iz * 2f + t * 2f;

            Transform shell = CreateEmpty("Shell", lobbyWorldRoot.transform, Vector3.zero, Vector3.zero).transform;

            CreatePrimitive("LobbyFloor", PrimitiveType.Cube, shell, new Vector3(0f, -0.05f, 0f),
                new Vector3(ix * 2f, 0.1f, iz * 2f), Vector3.zero, matLobbyFloor, true);
            GameObject ceiling = CreatePrimitive("LobbyCeiling", PrimitiveType.Cube, shell, new Vector3(0f, h + 0.05f, 0f),
                new Vector3(ix * 2f, 0.1f, iz * 2f), Vector3.zero, matLobbyCeiling, true);
            Renderer ceilingRenderer = ceiling.GetComponent<Renderer>();
            if (ceilingRenderer != null) ceilingRenderer.shadowCastingMode = ShadowCastingMode.Off;

            Transform walls = CreateEmpty("Walls", shell, Vector3.zero, Vector3.zero).transform;
            CreatePrimitive("LobbyWall_North", PrimitiveType.Cube, walls, new Vector3(0f, hh, iz + t * 0.5f),
                new Vector3(spanX, h, t), Vector3.zero, matLobbyWall, true);
            CreatePrimitive("LobbyWall_South", PrimitiveType.Cube, walls, new Vector3(0f, hh, -(iz + t * 0.5f)),
                new Vector3(spanX, h, t), Vector3.zero, matLobbyWall, true);
            CreatePrimitive("LobbyWall_West", PrimitiveType.Cube, walls, new Vector3(-(ix + t * 0.5f), hh, 0f),
                new Vector3(t, h, spanZ), Vector3.zero, matLobbyWall, true);
            CreatePrimitive("LobbyWall_East", PrimitiveType.Cube, walls, new Vector3(ix + t * 0.5f, hh, 0f),
                new Vector3(t, h, spanZ), Vector3.zero, matLobbyWall, true);

            // Wainscot panels + accent stripe + skirting (visual only, layer 2).
            Transform trim = LobbyRoot(shell, "Trim");
            for (int side = 0; side < 4; side++)
            {
                bool ns = side < 2;
                float sign = side % 2 == 0 ? 1f : -1f;
                string tag = ns ? (sign > 0 ? "N" : "S") : (sign > 0 ? "E" : "W");
                float length = ns ? ix * 2f - 0.04f : iz * 2f - 0.04f;
                float face = ns ? sign * (iz - 0.02f) : sign * (ix - 0.02f);
                for (int s = -1; s <= 1; s += 2)
                {
                    float pos = ns ? s * (ix - 0.02f) : s * (iz - 0.02f);
                    LobbyBox(trim, $"Wainscot_{tag}_{s}", ns ? new Vector3(pos, 0.62f, face) : new Vector3(face, 0.62f, pos),
                        ns ? new Vector3(s > 0 ? 0.04f : length, 1.2f, 0.04f) : new Vector3(0.04f, 1.2f, s > 0 ? 0.04f : length), matLobbyWood);
                }
                LobbyBox(trim, $"Rail_{tag}", ns ? new Vector3(0f, 1.24f, face) : new Vector3(face, 1.24f, 0f),
                    ns ? new Vector3(length, 0.07f, 0.08f) : new Vector3(0.08f, 0.07f, length), matLobbyMetal);
                LobbyBox(trim, $"Skirt_{tag}", ns ? new Vector3(0f, 0.07f, face) : new Vector3(face, 0.07f, 0f),
                    ns ? new Vector3(length, 0.14f, 0.07f) : new Vector3(0.07f, 0.14f, length), matLobbyBase);
                LobbyBox(trim, $"SkirtCove_{tag}", ns ? new Vector3(0f, 0.165f, face) : new Vector3(face, 0.165f, 0f),
                    ns ? new Vector3(length, 0.05f, 0.075f) : new Vector3(0.075f, 0.05f, length), matLobbyCove);
                LobbyBox(trim, $"AccentStripe_{tag}", ns ? new Vector3(0f, 3.22f, face) : new Vector3(face, 3.22f, 0f),
                    ns ? new Vector3(length, 0.10f, 0.045f) : new Vector3(0.045f, 0.10f, length), matLobbyNeon);
            }

            // Ceiling light panels (emissive) above each lamp point.
            Vector3[] panels =
            {
                new Vector3(-8f, h - 0.06f, -4f), new Vector3(-8f, h - 0.06f, 3.5f),
                new Vector3(0f, h - 0.06f, -3.5f), new Vector3(0f, h - 0.06f, 3.2f),
                new Vector3(8f, h - 0.06f, -4f), new Vector3(8f, h - 0.06f, 3.5f)
            };
            for (int i = 0; i < panels.Length; i++)
            {
                LobbyBox(trim, $"CeilingPanel_{i}", panels[i], new Vector3(2.6f, 0.06f, 0.9f), matLobbyFixture);
            }

            // North wall windows (dark night glass, emissive moon tint).
            for (int w = 0; w < 2; w++)
            {
                float x = w == 0 ? -6.6f : 6.6f;
                LobbyBox(trim, $"Window_{w}", new Vector3(x, 2.2f, iz - 0.04f), new Vector3(3.4f, 1.3f, 0.06f), matLobbyGlass);
                LobbyBox(trim, $"WindowFrameTop_{w}", new Vector3(x, 2.9f, iz - 0.07f), new Vector3(3.6f, 0.1f, 0.1f), matLobbyWood);
                LobbyBox(trim, $"WindowFrameBottom_{w}", new Vector3(x, 1.5f, iz - 0.07f), new Vector3(3.6f, 0.1f, 0.1f), matLobbyWood);
                LobbyBox(trim, $"WindowMullion_{w}", new Vector3(x, 2.2f, iz - 0.075f), new Vector3(0.09f, 1.32f, 0.1f), matLobbyWood);
            }

            // Welcome plaque above the deployment console.
            DressRoomSign(trim, "LobbySign_WaitingLobby", "WAITING LOBBY", new Vector3(0f, 3.02f, iz - 0.08f), 180f, matLobbyNeon);
        }

        private Transform LobbyRoot(Transform parent, string name)
        {
            Transform t = CreateEmpty(name, parent, Vector3.zero, Vector3.zero).transform;
            return t;
        }

        private static GameObject LobbyBox(Transform parent, string name, Vector3 pos, Vector3 scale, Material material)
        {
            GameObject go = CreatePrimitive(name, PrimitiveType.Cube, parent, pos, scale, Vector3.zero, material, false);
            go.layer = DressLayer;
            return go;
        }

        private static GameObject LobbyShape(Transform parent, string name, PrimitiveType type, Vector3 pos, Vector3 scale, Material material)
        {
            GameObject go = CreatePrimitive(name, type, parent, pos, scale, Vector3.zero, material, false);
            go.layer = DressLayer;
            return go;
        }

        // ------------------------------------------------------------------ Props

        private void BuildLobbyProps()
        {
            Transform props = LobbyRoot(lobbyWorldRoot.transform, "Props");

            // Serving counter along the west wall.
            Transform counter = LobbyRoot(props, "ServingCounter");
            LobbyBox(counter, "Base", new Vector3(-11.5f, 0.46f, 1.0f), new Vector3(1.3f, 0.92f, 6.4f), matLobbyCounter);
            LobbyBox(counter, "Kick", new Vector3(-10.88f, 0.12f, 1.0f), new Vector3(0.06f, 0.24f, 6.4f), matLobbyMetal);
            LobbyBox(counter, "Top", new Vector3(-11.42f, 0.97f, 1.0f), new Vector3(1.5f, 0.08f, 6.6f), matLobbyMetal);
            LobbyBox(counter, "SneezeGuardGlass", new Vector3(-10.86f, 1.36f, 1.0f), new Vector3(0.05f, 0.5f, 6.2f), matLobbyGlassPanel);
            LobbyBox(counter, "SneezeGuardRail", new Vector3(-10.86f, 1.64f, 1.0f), new Vector3(0.08f, 0.07f, 6.3f), matLobbyMetal);
            for (int i = 0; i < 4; i++)
            {
                float z = -1.3f + i * 1.55f;
                LobbyBox(counter, $"TrayRail_{i}", new Vector3(-11.0f, 1.03f, z), new Vector3(0.9f, 0.04f, 1.2f), matLobbyMetal);
                LobbyBox(counter, $"HotLamp_{i}", new Vector3(-11.3f, 1.66f, z), new Vector3(0.42f, 0.08f, 0.42f), matLobbyFixture);
                LobbyBox(counter, $"FoodWell_{i}", new Vector3(-11.3f, 1.02f, z), new Vector3(0.55f, 0.06f, 0.9f), matLobbySeat);
            }
            // Menu boards on the west wall behind the counter.
            for (int i = 0; i < 3; i++)
            {
                float z = -1.4f + i * 1.7f;
                LobbyBox(counter, $"MenuBoard_{i}", new Vector3(-12.93f, 2.55f, z), new Vector3(0.05f, 0.85f, 1.35f), matLobbyPlaque);
                LobbyBox(counter, $"MenuStripA_{i}", new Vector3(-12.9f, 2.84f, z), new Vector3(0.03f, 0.05f, 1.1f), matLobbyNeon);
                LobbyBox(counter, $"MenuStripB_{i}", new Vector3(-12.9f, 2.68f, z), new Vector3(0.03f, 0.04f, 0.9f), matLobbyFixture);
                LobbyBox(counter, $"MenuStripC_{i}", new Vector3(-12.9f, 2.54f, z), new Vector3(0.03f, 0.04f, 1.0f), matLobbyFixture);
                LobbyBox(counter, $"MenuStripD_{i}", new Vector3(-12.9f, 2.40f, z), new Vector3(0.03f, 0.04f, 0.8f), matLobbyFixture);
            }

            // Cafeteria tables (east side) with benches and trays.
            Vector3[] tableCenters =
            {
                new Vector3(6.6f, 0f, -4.6f), new Vector3(6.6f, 0f, -1.0f), new Vector3(10.2f, 0f, -4.6f)
            };
            for (int i = 0; i < tableCenters.Length; i++)
            {
                Transform table = LobbyRoot(props, $"CafeteriaTable_{i}");
                Vector3 c = tableCenters[i];
                table.localPosition = c;
                LobbyBox(table, "Top", new Vector3(0f, 0.76f, 0f), new Vector3(3.4f, 0.08f, 1.15f), matLobbyCounter);
                LobbyBox(table, "Edge", new Vector3(0f, 0.72f, 0f), new Vector3(3.46f, 0.05f, 1.2f), matLobbyMetal);
                LobbyBox(table, "Pedestal", new Vector3(0f, 0.36f, 0f), new Vector3(0.18f, 0.72f, 1.0f), matLobbyMetal);
                LobbyBox(table, "Foot", new Vector3(0f, 0.03f, 0f), new Vector3(1.0f, 0.06f, 1.2f), matLobbyMetal);
                for (int s = -1; s <= 1; s += 2)
                {
                    LobbyBox(table, $"Bench_{s}", new Vector3(0f, 0.45f, s * 0.86f), new Vector3(3.2f, 0.07f, 0.34f), matLobbySeat);
                    LobbyBox(table, $"BenchLegA_{s}", new Vector3(-1.3f, 0.22f, s * 0.86f), new Vector3(0.09f, 0.44f, 0.3f), matLobbyMetal);
                    LobbyBox(table, $"BenchLegB_{s}", new Vector3(1.3f, 0.22f, s * 0.86f), new Vector3(0.09f, 0.44f, 0.3f), matLobbyMetal);
                }
                // Trays, cups and plates on top.
                Vector3[] trays = { new Vector3(-1.0f, 0.82f, 0.12f), new Vector3(0.15f, 0.82f, -0.16f), new Vector3(1.1f, 0.82f, 0.2f) };
                for (int t = 0; t < trays.Length; t++)
                {
                    LobbyBox(table, $"Tray_{t}", trays[t], new Vector3(0.62f, 0.035f, 0.44f), t == (i % 3) ? matLobbySeat : matLobbyTray);
                    LobbyShape(table, $"Plate_{t}", PrimitiveType.Cylinder, trays[t] + new Vector3(0.08f, 0.035f, 0f),
                        new Vector3(0.26f, 0.015f, 0.26f), matLobbyCounter);
                    LobbyShape(table, $"Cup_{t}", PrimitiveType.Cylinder, trays[t] + new Vector3(-0.18f, 0.08f, 0.1f),
                        new Vector3(0.075f, 0.07f, 0.075f), matLobbyGlassPanel);
                }
                // Pendant lamps over the table.
                for (int p = -1; p <= 1; p += 2)
                {
                    LobbyBox(table, $"PendantCord_{p}", new Vector3(p * 1.1f, 3.0f, 0f), new Vector3(0.03f, 1.2f, 0.03f), matLobbyPlaque);
                    LobbyShape(table, $"PendantShade_{p}", PrimitiveType.Cylinder, new Vector3(p * 1.1f, 2.36f, 0f),
                        new Vector3(0.36f, 0.12f, 0.36f), matLobbyMetal);
                    LobbyShape(table, $"PendantBulb_{p}", PrimitiveType.Sphere, new Vector3(p * 1.1f, 2.28f, 0f),
                        new Vector3(0.18f, 0.18f, 0.18f), matLobbyFixture);
                }
            }

            // Vending machines along the south wall.
            for (int v = 0; v < 2; v++)
            {
                float x = v == 0 ? -8.2f : -6.9f;
                Transform machine = LobbyRoot(props, $"VendingMachine_{v}");
                machine.localPosition = new Vector3(x, 0f, -8.5f);
                LobbyBox(machine, "Body", new Vector3(0f, 0.95f, 0f), new Vector3(1.1f, 1.9f, 0.72f), matLobbyRed);
                LobbyBox(machine, "FrontGlass", new Vector3(0f, 1.15f, 0.365f), new Vector3(0.86f, 1.05f, 0.02f), matLobbyGlass);
                LobbyBox(machine, "Header", new Vector3(0f, 1.74f, 0.37f), new Vector3(0.9f, 0.18f, 0.02f), matLobbyNeon);
                LobbyBox(machine, "Keypad", new Vector3(0.36f, 0.62f, 0.37f), new Vector3(0.2f, 0.34f, 0.03f), matLobbyMetal);
                LobbyBox(machine, "Slot", new Vector3(0f, 0.28f, 0.37f), new Vector3(0.5f, 0.12f, 0.03f), matLobbyPlaque);
                for (int row = 0; row < 3; row++)
                {
                    for (int col = 0; col < 4; col++)
                    {
                        LobbyBox(machine, $"Product_{row}_{col}", new Vector3(-0.3f + col * 0.2f, 0.82f + row * 0.28f, 0.375f),
                            new Vector3(0.12f, 0.2f, 0.03f), (row + col) % 2 == 0 ? matLobbySeat : matLobbyTray);
                    }
                }
            }

            // Lockers along the south wall.
            Transform lockers = LobbyRoot(props, "Lockers");
            for (int i = 0; i < 7; i++)
            {
                float x = 0.2f + i * 0.62f;
                LobbyBox(lockers, $"LockerBody_{i}", new Vector3(x, 0.95f, -8.62f), new Vector3(0.6f, 1.9f, 0.52f), matLobbyMetal);
                LobbyBox(lockers, $"LockerDoor_{i}", new Vector3(x, 0.95f, -8.34f), new Vector3(0.52f, 1.78f, 0.03f), i % 2 == 0 ? matLobbyCounter : matLobbyMetal);
                LobbyBox(lockers, $"LockerVentA_{i}", new Vector3(x, 1.6f, -8.32f), new Vector3(0.3f, 0.04f, 0.02f), matLobbyPlaque);
                LobbyBox(lockers, $"LockerVentB_{i}", new Vector3(x, 1.5f, -8.32f), new Vector3(0.3f, 0.04f, 0.02f), matLobbyPlaque);
                LobbyBox(lockers, $"LockerHandle_{i}", new Vector3(x + 0.16f, 0.98f, -8.31f), new Vector3(0.05f, 0.16f, 0.05f), matLobbyPlaque);
            }

            // Bulletin board + wall clock on the east wall.
            LobbyBox(props, "BulletinBoard", new Vector3(12.92f, 1.75f, 2.0f), new Vector3(0.06f, 1.15f, 2.7f), matLobbyWood);
            LobbyBox(props, "BulletinCork", new Vector3(12.88f, 1.75f, 2.0f), new Vector3(0.04f, 0.95f, 2.4f), matLobbyCork);
            Vector2[] notes = { new Vector2(1.2f, 1.95f), new Vector2(1.9f, 2.15f), new Vector2(2.6f, 1.8f), new Vector2(1.65f, 1.5f), new Vector2(2.45f, 1.42f) };
            for (int n = 0; n < notes.Length; n++)
            {
                LobbyBox(props, $"Notice_{n}", new Vector3(12.85f, notes[n].y, notes[n].x), new Vector3(0.02f, 0.24f, 0.2f),
                    n % 2 == 0 ? matLobbyCounter : matLobbyFixture);
            }
            LobbyShape(props, "WallClockRim", PrimitiveType.Cylinder, new Vector3(12.92f, 2.9f, 5.6f), new Vector3(0.62f, 0.03f, 0.62f), matLobbyPlaque);
            LobbyShape(props, "WallClockFace", PrimitiveType.Cylinder, new Vector3(12.88f, 2.9f, 5.6f), new Vector3(0.52f, 0.03f, 0.52f), matLobbyCounter);

            // Potted plants in the corners.
            Vector3[] plantSpots =
            {
                new Vector3(11.9f, 0f, 7.9f), new Vector3(-11.9f, 0f, 7.9f),
                new Vector3(11.9f, 0f, -7.6f), new Vector3(-11.9f, 0f, -7.9f)
            };
            for (int p = 0; p < plantSpots.Length; p++)
            {
                Transform plant = LobbyRoot(props, $"Plant_{p}");
                plant.localPosition = plantSpots[p];
                LobbyShape(plant, "Pot", PrimitiveType.Cylinder, new Vector3(0f, 0.28f, 0f), new Vector3(0.52f, 0.28f, 0.52f), matLobbyPot);
                LobbyShape(plant, "Soil", PrimitiveType.Cylinder, new Vector3(0f, 0.56f, 0f), new Vector3(0.44f, 0.02f, 0.44f), matLobbyPlaque);
                LobbyShape(plant, "Trunk", PrimitiveType.Cylinder, new Vector3(0f, 0.86f, 0f), new Vector3(0.1f, 0.34f, 0.1f), matLobbyWood);
                LobbyShape(plant, "LeavesA", PrimitiveType.Sphere, new Vector3(0f, 1.34f, 0f), new Vector3(0.82f, 0.82f, 0.82f), matLobbyPlant);
                LobbyShape(plant, "LeavesB", PrimitiveType.Sphere, new Vector3(0.24f, 1.18f, 0.12f), new Vector3(0.56f, 0.56f, 0.56f), matLobbyPlant);
                LobbyShape(plant, "LeavesC", PrimitiveType.Sphere, new Vector3(-0.22f, 1.2f, -0.1f), new Vector3(0.52f, 0.52f, 0.52f), matLobbyPlant);
            }

            // Trash bins + floor mat in front of the deployment console.
            LobbyShape(props, "TrashBin_A", PrimitiveType.Cylinder, new Vector3(-6.4f, 0.36f, 7.6f), new Vector3(0.52f, 0.36f, 0.52f), matLobbyMetal);
            LobbyShape(props, "TrashBin_B", PrimitiveType.Cylinder, new Vector3(4.2f, 0.36f, -8.2f), new Vector3(0.52f, 0.36f, 0.52f), matLobbyMetal);
            LobbyBox(props, "DeployPad", new Vector3(0f, 0.012f, 7.0f), new Vector3(3.2f, 0.024f, 1.9f), matLobbyPlaque);
            LobbyBox(props, "DeployPadGlow", new Vector3(0f, 0.028f, 7.0f), new Vector3(2.8f, 0.02f, 0.09f), matLobbyNeon);
            LobbyBox(props, "DeployPadGlow2", new Vector3(0f, 0.028f, 7.0f), new Vector3(0.09f, 0.02f, 1.5f), matLobbyNeon);

            // Wall bench along the east wall near the spawn.
            LobbyBox(props, "WaitingBenchSeat", new Vector3(12.4f, 0.46f, -1.2f), new Vector3(0.7f, 0.09f, 3.6f), matLobbySeat);
            LobbyBox(props, "WaitingBenchBack", new Vector3(12.72f, 0.86f, -1.2f), new Vector3(0.08f, 0.62f, 3.6f), matLobbySeat);
            LobbyBox(props, "WaitingBenchLegA", new Vector3(12.4f, 0.22f, -2.7f), new Vector3(0.62f, 0.44f, 0.1f), matLobbyMetal);
            LobbyBox(props, "WaitingBenchLegB", new Vector3(12.4f, 0.22f, 0.3f), new Vector3(0.62f, 0.44f, 0.1f), matLobbyMetal);

            // Hold-E rest spot on the waiting bench: trigger-only box so it never blocks walking.
            GameObject benchSpot = CreateEmpty("LobbyBenchInteract", props, new Vector3(11.85f, 1.0f, -1.2f), Vector3.zero);
            BoxCollider benchTrigger = benchSpot.AddComponent<BoxCollider>();
            benchTrigger.isTrigger = true;
            benchTrigger.size = new Vector3(0.9f, 1.3f, 2.2f);
            benchSpot.AddComponent<BenchRestInteractable>();

            // Imported Grab3D FBX props (helper in InfectedSceneBuilder.PropModels.cs).
            Transform modelProps = LobbyRoot(props, "ModelProps");
            PlaceLobbyModelProps(modelProps);
        }

        // ------------------------------------------------------------------ Player + managers

        private void BuildLobbyPlayer()
        {
            BuildPlayer();
            if (playerRoot != null)
            {
                playerRoot.transform.position = LobbyPlayerSpawn;
                playerRoot.transform.rotation = Quaternion.identity;
            }
        }

        private void BuildLobbyManagers()
        {
            SfxDirector sfx = lobbyManagersRoot.AddComponent<SfxDirector>();
            SetFloat(sfx, "masterVolume", 0.7f);
            SetInt(sfx, "maxVoices", 8);

            lobbyController = lobbyManagersRoot.AddComponent<LobbyController>();
            SetFloat(lobbyController, "firstJoinDelay", 0.8f);
            SetFloat(lobbyController, "joinInterval", 0.65f);
            SetFloat(lobbyController, "countdownSeconds", 3f);
        }

        private void BuildLobbyHud()
        {
            GameObject hudRoot = new GameObject("HUD_Root");

            lobbyHud = hudRoot.AddComponent<LobbyHud>();
            CrosshairHud crosshair = hudRoot.AddComponent<CrosshairHud>();
            SetRef(lobbyHud, "controller", lobbyController);
            SetRef(crosshair, "interactor", playerInteractor);

            GameObject eventSystemGo = new GameObject("EventSystem");
            eventSystemGo.AddComponent<EventSystem>();
            eventSystemGo.AddComponent<StandaloneInputModule>();

            if (lobbyController != null) SetRef(lobbyController, "hud", lobbyHud);
        }

        private void BuildLobbyActors()
        {
            GameObject actorsRoot = new GameObject("LobbyActors");
            lobbyActors = new LobbyActor[LobbyActorPositions.Length];

            for (int i = 0; i < LobbyActorPositions.Length; i++)
            {
                int playerId = i + 1;
                string displayName = $"bot_{playerId}";
                GameObject root = CreateEmpty($"LobbyActor_{playerId}", actorsRoot.transform,
                    LobbyActorPositions[i], new Vector3(0f, 180f, 0f));

                // Visual priority: Quaternius student FBX for bot_{playerId} -> Dex prefab -> stick figure.
                Transform visual = null;
                DexCharacterDriver dexDriver = null;
                StudentCharacterVisual studentVisual;
                bool usingStudent = BuildStudentVisual(root.transform, playerId, out visual, out _, out studentVisual);
                if (!usingStudent)
                {
                    if (studentVisual != null) Object.DestroyImmediate(studentVisual);
                    if (visual != null) Object.DestroyImmediate(visual.gameObject);
                    bool usingDex = BuildDexBotVisual(root.transform, out visual, out dexDriver);
                    if (!usingDex)
                    {
                        Renderer[] fallbackParts;
                        Transform ll, rl, la, ra;
                        visual = BuildBotVisual(root.transform, out fallbackParts, out ll, out rl, out la, out ra);
                    }
                }
                if (dexDriver != null) dexDriver.enabled = true;

                Renderer[] renderers = visual != null ? visual.GetComponentsInChildren<Renderer>(true) : new Renderer[0];

                LobbyActor actor = root.AddComponent<LobbyActor>();
                SetInt(actor, "playerId", playerId);
                SetString(actor, "displayName", displayName);
                SetRef(actor, "visualRoot", visual);
                SetObjectList(actor, "bodyRenderers", renderers);
                SetColor(actor, "accent", LobbyActorAccents[i]);
                SetFloat(actor, "tintStrength", 0.36f);
                SetFloat(actor, "labelHeight", 2.18f);

                root.layer = PlayerLayer;
                if (visual != null) SetLayerRecursive(visual.gameObject, PlayerLayer);
                root.SetActive(false);
                lobbyActors[i] = actor;
            }

            if (lobbyController != null) SetObjectList(lobbyController, "actors", lobbyActors);
        }

        private void BuildLobbyConsole()
        {
            GameObject root = CreateEmpty("DeploymentConsole", lobbyWorldRoot.transform, new Vector3(0f, 0f, 8.05f), new Vector3(0f, 180f, 0f));
            BoxCollider box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.85f, 0f);
            box.size = new Vector3(1.2f, 1.7f, 0.75f);

            CreatePrimitive("Pedestal", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.5f, 0f),
                new Vector3(0.95f, 1.0f, 0.5f), Vector3.zero, matLobbyMetal, false);
            CreatePrimitive("TopPlate", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.02f, 0f),
                new Vector3(1.1f, 0.06f, 0.62f), Vector3.zero, matLobbyCounter, false);
            CreatePrimitive("Screen", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.22f, -0.2f),
                new Vector3(0.78f, 0.34f, 0.05f), new Vector3(-24f, 0f, 0f), matLobbyScreen, false);
            CreatePrimitive("ScreenHousing", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.22f, -0.17f),
                new Vector3(0.86f, 0.42f, 0.06f), new Vector3(-24f, 0f, 0f), matLobbyPlaque, false);

            GameObject beaconGo = CreatePrimitive("Beacon", PrimitiveType.Sphere, root.transform, new Vector3(-0.34f, 1.2f, -0.1f),
                new Vector3(0.18f, 0.18f, 0.18f), Vector3.zero, matLobbyBeacon, false);
            Renderer beaconRenderer = beaconGo.GetComponent<Renderer>();

            GameObject lightGo = CreateEmpty("BeaconLight", root.transform, new Vector3(-0.5f, 1.85f, -0.25f), Vector3.zero);
            Light beacon = lightGo.AddComponent<Light>();
            beacon.type = LightType.Point;
            beacon.color = new Color(1f, 0.62f, 0.22f);
            beacon.intensity = 0.8f;
            beacon.range = 3.4f;
            beacon.shadows = LightShadows.None;

            lobbyConsole = root.AddComponent<LobbyStartConsole>();
            SetRef(lobbyConsole, "controller", lobbyController);
            SetRef(lobbyConsole, "beacon", beacon);
            SetRef(lobbyConsole, "beaconRenderer", beaconRenderer);

            if (lobbyController != null) SetRef(lobbyController, "startConsole", lobbyConsole);
        }

        // ------------------------------------------------------------------ Validation

        public static int ValidateLobbyReferences()
        {
            int errors = 0;

            LobbyController controller = Object.FindObjectOfType<LobbyController>(true);
            if (controller == null)
            {
                Debug.LogError("[InfectedLobbyBuilder] LobbyController missing.");
                errors++;
            }
            else
            {
                errors += ValidateRef(controller, "hud");
                errors += ValidateRef(controller, "startConsole");
                errors += ValidateRef(controller, "playerSpawn");
                errors += ValidateArrayMin(controller, "actors", 5);
            }

            LobbyHud hud = Object.FindObjectOfType<LobbyHud>(true);
            if (hud == null)
            {
                Debug.LogError("[InfectedLobbyBuilder] LobbyHud missing.");
                errors++;
            }
            else
            {
                errors += ValidateRef(hud, "controller");
            }

            LobbyStartConsole console = Object.FindObjectOfType<LobbyStartConsole>(true);
            if (console == null)
            {
                Debug.LogError("[InfectedLobbyBuilder] LobbyStartConsole missing.");
                errors++;
            }
            else
            {
                errors += ValidateRef(console, "controller");
                errors += ValidateRef(console, "beacon");
                errors += ValidateRef(console, "beaconRenderer");
                Collider col = console.GetComponent<Collider>();
                if (col == null)
                {
                    Debug.LogError("[InfectedLobbyBuilder] LobbyStartConsole has no collider; PlayerInteractor can never target it.");
                    errors++;
                }
            }

            LobbyActor[] actors = Object.FindObjectsOfType<LobbyActor>(true);
            if (actors.Length != 5)
            {
                Debug.LogError($"[InfectedLobbyBuilder] Expected 5 LobbyActors, found {actors.Length}.");
                errors++;
            }
            HashSet<int> ids = new HashSet<int>();
            foreach (LobbyActor actor in actors)
            {
                errors += ValidateRef(actor, "visualRoot");
                errors += ValidateNonEmptyString(actor, "displayName");
                errors += ValidateArrayMin(actor, "bodyRenderers", 1);
                int id = ReadInt(actor, "playerId");
                if (id < 1 || id > 5 || !ids.Add(id))
                {
                    Debug.LogError($"[InfectedLobbyBuilder] LobbyActor '{actor.name}' has invalid or duplicate playerId {id}.");
                    errors++;
                }
            }

            PlayerState local = PlayerState.LocalPlayer != null ? PlayerState.LocalPlayer : Object.FindObjectOfType<PlayerState>(true);
            if (local == null)
            {
                Debug.LogError("[InfectedLobbyBuilder] Local PlayerState missing.");
                errors++;
            }

            Camera cam = Object.FindObjectOfType<Camera>(true);
            if (cam == null)
            {
                Debug.LogError("[InfectedLobbyBuilder] No camera in the lobby scene.");
                errors++;
            }

            if (Object.FindObjectOfType<FirstPersonController>(true) == null)
            {
                Debug.LogError("[InfectedLobbyBuilder] FirstPersonController missing.");
                errors++;
            }

            if (Object.FindObjectOfType<PlayerInteractor>(true) == null)
            {
                Debug.LogError("[InfectedLobbyBuilder] PlayerInteractor missing.");
                errors++;
            }

            if (Object.FindObjectOfType<SfxDirector>(true) == null)
            {
                Debug.LogError("[InfectedLobbyBuilder] SfxDirector missing.");
                errors++;
            }

            ValidateModelProps();
            Debug.Log($"[InfectedLobbyBuilder] Validation — lobby controller: {(controller != null ? "ok" : "missing")}, " +
                      $"actors: {actors.Length}, cameras: {Object.FindObjectsOfType<Camera>(true).Length}, errors: {errors}.");
            return errors;
        }
    }
}
