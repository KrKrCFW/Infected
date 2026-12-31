using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Infected.EditorTools
{
    /// <summary>
    /// Builds and verifies the DEX character assets under Assets/Characters/Dex:
    /// FBX import settings, Standard materials, AnimatorController, prefab and showcase scene.
    /// Menu: Infected/Dex/Rebuild Character Asset, Infected/Dex/Render Previews, Infected/Dex/Validate Character Asset.
    /// Headless: -executeMethod Infected.EditorTools.DexAssetBuilder.RebuildAll
    /// </summary>
    public static class DexAssetBuilder
    {
        public const string DexFolder = "Assets/Characters/Dex";
        public const string MaterialsFolder = DexFolder + "/Materials";
        public const string FbxSource = "CharacterPreviews/blender/Dex.fbx";
        public const string FbxPath = DexFolder + "/Dex.fbx";
        public const string ControllerPath = DexFolder + "/Dex.controller";
        public const string PrefabPath = DexFolder + "/Dex.prefab";
        public const string ShowcaseScenePath = "Assets/Scenes/DexShowcase.unity";
        public const string PreviewFolder = "CharacterPreviews/previews";
        public const string AnimatorRootName = "Dex";

        private const float WalkClipSpeed = 1f;
        private const float RunClipSpeed = 1f;
        private const float WorkClipSpeed = 1f;

        private struct MatSpec
        {
            public string Name;
            public string Hex;
            public float Roughness;
            public float Metallic;
            public string EmissionHex;
            public float EmissionStrength;

            public MatSpec(string name, string hex, float roughness, float metallic = 0f, string emissionHex = null, float emissionStrength = 0f)
            {
                Name = name; Hex = hex; Roughness = roughness; Metallic = metallic;
                EmissionHex = emissionHex; EmissionStrength = emissionStrength;
            }
        }

        // Mirrors CharacterPreviews/blender/dex_common.py setup_materials(). Keep both lists in sync.
        private static readonly MatSpec[] MaterialTable =
        {
            new MatSpec("Dex_Skin", "#dfa07a", 0.56f),
            new MatSpec("Dex_SkinMark", "#8b5a42", 0.74f),
            new MatSpec("Dex_MouthLip", "#92564a", 0.52f),
            new MatSpec("Dex_MouthInner", "#2b100e", 0.72f),
            new MatSpec("Dex_Teeth", "#f3ecda", 0.25f),
            new MatSpec("Dex_Hair", "#603218", 0.50f),
            new MatSpec("Dex_HairLight", "#81451f", 0.46f),
            new MatSpec("Dex_HairDark", "#40200e", 0.56f),
            new MatSpec("Dex_EyeWhite", "#f4efe2", 0.16f),
            new MatSpec("Dex_IrisDark", "#33200f", 0.30f),
            new MatSpec("Dex_Iris", "#6b441f", 0.18f),
            new MatSpec("Dex_Pupil", "#090807", 0.12f),
            new MatSpec("Dex_Glint", "#ffffff", 0.10f, 0f, "#ffffff", 0.5f),
            new MatSpec("Dex_Denim", "#2c4366", 0.78f),
            new MatSpec("Dex_DenimLight", "#3a5780", 0.76f),
            new MatSpec("Dex_DenimDark", "#20324e", 0.82f),
            new MatSpec("Dex_DenimDirt", "#2f3b4a", 0.92f),
            new MatSpec("Dex_ShirtRed", "#a52e29", 0.80f),
            new MatSpec("Dex_PatchTan", "#9f7a4c", 0.85f),
            new MatSpec("Dex_Leather", "#5b3925", 0.72f),
            new MatSpec("Dex_LeatherDark", "#3b2416", 0.76f),
            new MatSpec("Dex_LeatherScuff", "#94795c", 0.82f),
            new MatSpec("Dex_MetalDark", "#3a3c3f", 0.44f, 0.72f),
            new MatSpec("Dex_Metal", "#8a8d90", 0.32f, 0.90f),
            new MatSpec("Dex_Brass", "#96733e", 0.38f, 0.85f),
            new MatSpec("Dex_DeviceRim", "#9a4c29", 0.58f, 0.35f),
            new MatSpec("Dex_GoggleGlass", "#142127", 0.08f, 0.55f),
            new MatSpec("Dex_GoggleGlint", "#bfd8e2", 0.06f, 0.10f, "#8fb7c7", 0.3f),
            new MatSpec("Dex_TapeYellow", "#cf9d28", 0.62f),
            new MatSpec("Dex_BootSole", "#2c2c2b", 0.84f),
            new MatSpec("Dex_DeviceTape", "#b29b77", 0.86f),
            new MatSpec("Dex_DeviceLens", "#ffe3a4", 0.18f, 0f, "#ffdf9a", 6.0f),
            new MatSpec("Dex_PCB", "#397247", 0.62f),
            new MatSpec("Dex_WireTeal", "#35a59b", 0.55f),
        };

        private static readonly string[] MaterialAliases =
        {
            "Dex_SkinWarm", "Dex_SkinInner", "Dex_Freckle", "Dex_Smudge", "Dex_SmudgeLight",
            "Dex_Brow", "Dex_EyeRim", "Dex_Tongue", "Dex_LeatherLight", "Dex_Lace",
            "Dex_BootUpper", "Dex_BootSteel", "Dex_Chip", "Dex_DeviceBody", "Dex_BrassDark",
            "Dex_Copper", "Dex_DeviceLensRim", "Dex_Indicator", "Dex_TapeCore", "Dex_WireBlack", "Dex_WireRed"
        };

        private static readonly string[] ClipNames = { "Idle", "Walk", "Run", "Work" };
        private static readonly string[] ClipStateNames = { "Idle", "Walk", "Run", "Work" };

        // ------------------------------------------------------------------ menu

        [MenuItem("Infected/Dex/Rebuild Character Asset", true)]
        [MenuItem("Infected/Dex/Render Previews", true)]
        [MenuItem("Infected/Dex/Validate Character Asset", true)]
        private static bool CanRunDexTools() => !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem("Infected/Dex/Rebuild Character Asset")]
        public static void RebuildCharacterAsset()
        {
            EnsureFolders();
            SyncFbx();
            AssetDatabase.Refresh();
            ConfigureFbxImporter(out AnimationClip[] clips);
            Dictionary<string, Material> materials = BuildMaterials();
            AnimatorController controller = BuildController(clips);
            GameObject prefab = BuildPrefab(materials, controller);
            BuildShowcaseScene(prefab);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log($"[DexAssetBuilder] Rebuilt: {FbxPath}, {materials.Count} materials, {clips.Length} clips, {PrefabPath}, {ShowcaseScenePath}.");
        }

        [MenuItem("Infected/Dex/Validate Character Asset")]
        public static void ValidateCharacterAsset()
        {
            bool ok = ValidateInternal(out string summary);
            Debug.Log($"[DexAssetBuilder] Validation {(ok ? "PASSED" : "FAILED")} — {summary}");
            if (!ok)
            {
                if (Application.isBatchMode) EditorApplication.Exit(1);
                else throw new InvalidOperationException("Dex character asset validation failed: " + summary);
            }
        }

        [MenuItem("Infected/Dex/Render Previews")]
        public static void RenderPreviews()
        {
            RenderPreviewInternal();
        }

        /// <summary>Headless entry point: rebuild everything, validate, and render preview PNGs.</summary>
        public static void RebuildAll()
        {
            RebuildCharacterAsset();
            ValidateCharacterAsset();
            RenderPreviewInternal();
        }

        // ------------------------------------------------------------------ folders + fbx import

        private static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Characters")) AssetDatabase.CreateFolder("Assets", "Characters");
            if (!AssetDatabase.IsValidFolder(DexFolder)) AssetDatabase.CreateFolder("Assets/Characters", "Dex");
            if (!AssetDatabase.IsValidFolder(MaterialsFolder)) AssetDatabase.CreateFolder(DexFolder, "Materials");
            Directory.CreateDirectory(PreviewFolder);
        }

        private static void SyncFbx()
        {
            if (!File.Exists(FbxSource))
                throw new FileNotFoundException("[DexAssetBuilder] Missing source FBX. Run CharacterPreviews/blender/build_dex.py first.", FbxSource);
            Directory.CreateDirectory(DexFolder);
            bool needsCopy = !File.Exists(FbxPath) ||
                             new FileInfo(FbxSource).LastWriteTimeUtc > new FileInfo(FbxPath).LastWriteTimeUtc.AddSeconds(1) ||
                             new FileInfo(FbxSource).Length != new FileInfo(FbxPath).Length;
            if (needsCopy)
            {
                File.Copy(FbxSource, FbxPath, true);
                AssetDatabase.ImportAsset(FbxPath, ImportAssetOptions.ForceUpdate);
            }
        }

        private static void ConfigureFbxImporter(out AnimationClip[] clips)
        {
            ModelImporter importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (importer == null) throw new InvalidOperationException("Dex.fbx importer not found at " + FbxPath);

            importer.globalScale = 1f;
            importer.useFileScale = true;
            importer.useFileScale = true;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
            importer.importVisibility = false;
            importer.importAnimation = true;
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
            importer.animationCompression = ModelImporterAnimationCompression.Off;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.isReadable = false;
            importer.meshCompression = ModelImporterMeshCompression.Off;
            importer.weldVertices = true;
            importer.indexFormat = ModelImporterIndexFormat.Auto;
            importer.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
            importer.materialLocation = ModelImporterMaterialLocation.InPrefab;

            importer.SaveAndReimport();

            ModelImporterClipAnimation[] defaults = importer.defaultClipAnimations;
            Debug.Log($"[DexAssetBuilder] FBX takes: {string.Join(", ", defaults.Select(c => $"'{c.takeName}' ({c.firstFrame}..{c.lastFrame})"))}");

            List<ModelImporterClipAnimation> configured = new List<ModelImporterClipAnimation>();
            foreach (string wanted in ClipNames)
            {
                ModelImporterClipAnimation source = defaults.FirstOrDefault(c =>
                    string.Equals(c.takeName, wanted, StringComparison.OrdinalIgnoreCase) ||
                    c.takeName.EndsWith("|" + wanted, StringComparison.OrdinalIgnoreCase) ||
                    c.takeName.EndsWith("_" + wanted, StringComparison.OrdinalIgnoreCase));
                if (source == null)
                    throw new InvalidOperationException($"FBX take for clip '{wanted}' not found. Takes: {string.Join(", ", defaults.Select(c => c.takeName))}");

                source.name = wanted;
                source.loopTime = true;
                source.loopPose = true;
                source.lockRootRotation = false;
                source.lockRootHeightY = false;
                source.lockRootPositionXZ = false;
                source.keepOriginalOrientation = true;
                source.keepOriginalPositionY = true;
                source.keepOriginalPositionXZ = true;
                source.heightFromFeet = false;
                source.mirror = false;
                configured.Add(source);
            }

            importer.clipAnimations = configured.ToArray();
            importer.SaveAndReimport();
            AssetDatabase.Refresh();

            clips = LoadClips();
            if (clips.Length < ClipNames.Length)
                throw new InvalidOperationException($"Expected {ClipNames.Length} clips on {FbxPath}, found {clips.Length}: {string.Join(", ", clips.Select(c => c.name))}");
        }

        private static AnimationClip[] LoadClips()
        {
            return AssetDatabase.LoadAllAssetsAtPath(FbxPath)
                .OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__", StringComparison.Ordinal))
                .OrderBy(c => Array.IndexOf(ClipNames, c.name))
                .ToArray();
        }

        // ------------------------------------------------------------------ materials

        private static Dictionary<string, Material> BuildMaterials()
        {
            Shader standard = Shader.Find("Standard");
            if (standard == null) throw new InvalidOperationException("Built-in Standard shader not found.");

            Dictionary<string, Material> result = new Dictionary<string, Material>(StringComparer.OrdinalIgnoreCase);
            foreach (MatSpec spec in MaterialTable)
            {
                string path = $"{MaterialsFolder}/{spec.Name}.mat";
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null)
                {
                    mat = new Material(standard) { name = spec.Name };
                    AssetDatabase.CreateAsset(mat, path);
                }
                else if (mat.shader != standard)
                {
                    mat.shader = standard;
                }

                Color baseColor = ParseColor(spec.Hex);
                mat.SetColor("_Color", baseColor);
                mat.SetFloat("_Metallic", Mathf.Clamp01(spec.Metallic));
                mat.SetFloat("_Glossiness", Mathf.Clamp01(1f - spec.Roughness));
                mat.SetFloat("_GlossMapScale", Mathf.Clamp01(1f - spec.Roughness));
                mat.SetFloat("_SpecularHighlights", 1f);
                mat.SetFloat("_GlossyReflections", 1f);
                mat.SetFloat("_Mode", 0f);
                mat.SetOverrideTag("RenderType", "Opaque");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Geometry;

                if (!string.IsNullOrEmpty(spec.EmissionHex) && spec.EmissionStrength > 0f)
                {
                    Color emission = ParseColor(spec.EmissionHex);
                    // Scale so the lens still reads as glowing in a scene without post-processing bloom.
                    float boost = Mathf.Clamp(spec.EmissionStrength, 0.25f, 4.0f);
                    mat.EnableKeyword("_EMISSION");
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                    mat.SetColor("_EmissionColor", emission * boost);
                }
                else
                {
                    mat.DisableKeyword("_EMISSION");
                    mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
                    mat.SetColor("_EmissionColor", Color.black);
                }

                EditorUtility.SetDirty(mat);
                result[spec.Name] = mat;
            }
            return result;
        }

        private static Color ParseColor(string hex)
        {
            Color color;
            if (!ColorUtility.TryParseHtmlString(hex, out color))
                throw new InvalidOperationException("Bad hex color: " + hex);
            return color;
        }

        private static Material ResolveMaterial(string importedName, Dictionary<string, Material> materials)
        {
            string clean = (importedName ?? string.Empty).Trim();
            int dot = clean.IndexOf('.');
            if (dot > 0) clean = clean.Substring(0, dot);
            if (materials.TryGetValue(clean, out Material exact)) return exact;

            // Blender sometimes exports "MaterialName" with a numeric suffix on the mesh material slot.
            foreach (KeyValuePair<string, Material> kv in materials)
            {
                if (clean.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            }
            string alias = MaterialAliases.FirstOrDefault(a => string.Equals(a, clean, StringComparison.OrdinalIgnoreCase));
            if (alias != null && materials.TryGetValue(alias, out Material viaAlias)) return viaAlias;
            return null;
        }

        // ------------------------------------------------------------------ animator controller

        private static AnimatorController BuildController(AnimationClip[] clips)
        {
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) != null)
                AssetDatabase.DeleteAsset(ControllerPath);

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            controller.AddParameter("MoveSpeed", AnimatorControllerParameterType.Float);
            controller.AddParameter("Working", AnimatorControllerParameterType.Bool);

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            AnimatorState idle = AddState(sm, "Idle", FindClip(clips, "Idle"), new Vector3(240, 60, 0));
            AnimatorState walk = AddState(sm, "Walk", FindClip(clips, "Walk"), new Vector3(460, 40, 0));
            AnimatorState run = AddState(sm, "Run", FindClip(clips, "Run"), new Vector3(680, 20, 0));
            AnimatorState work = AddState(sm, "Work", FindClip(clips, "Work"), new Vector3(460, 180, 0));

            walk.speed = WalkClipSpeed;
            run.speed = RunClipSpeed;
            work.speed = WorkClipSpeed;
            sm.defaultState = idle;

            // Idle <-> Work while stationary.
            AddTransition(idle, work, 0.14f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.If, 0f, "Working"); });
            AddTransition(work, idle, 0.16f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.IfNot, 0f, "Working"); });
            // Idle -> Walk/Run when speed rises.
            AddTransition(idle, walk, 0.12f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.Greater, 0.12f, "MoveSpeed"); t.AddCondition(AnimatorConditionMode.IfNot, 0f, "Working"); });
            AddTransition(idle, run, 0.12f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.Greater, 3.0f, "MoveSpeed"); t.AddCondition(AnimatorConditionMode.IfNot, 0f, "Working"); });
            // Walk <-> Run by threshold; Walk -> Idle when stopped.
            AddTransition(walk, run, 0.14f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.Greater, 3.0f, "MoveSpeed"); });
            AddTransition(run, walk, 0.16f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.Less, 2.8f, "MoveSpeed"); });
            AddTransition(walk, idle, 0.14f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.Less, 0.1f, "MoveSpeed"); });
            AddTransition(run, idle, 0.14f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.Less, 0.1f, "MoveSpeed"); });
            // Any moving state can enter Work only through Idle, so Work returns to the right locomotion via Idle if the driver flips Working while moving.
            AddTransition(work, walk, 0.16f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.Greater, 0.12f, "MoveSpeed"); });
            AddTransition(work, run, 0.16f, t => { t.hasExitTime = false; t.AddCondition(AnimatorConditionMode.Greater, 3.0f, "MoveSpeed"); });

            EditorUtility.SetDirty(controller);
            return controller;
        }

        private static AnimationClip FindClip(AnimationClip[] clips, string name)
        {
            AnimationClip clip = clips.FirstOrDefault(c => string.Equals(c.name, name, StringComparison.OrdinalIgnoreCase));
            if (clip == null) throw new InvalidOperationException("Missing animation clip " + name);
            return clip;
        }

        private static AnimatorState AddState(AnimatorStateMachine sm, string name, AnimationClip clip, Vector3 position)
        {
            AnimatorState state = sm.AddState(name, position);
            state.motion = clip;
            state.writeDefaultValues = true;
            return state;
        }

        private static void AddTransition(AnimatorState from, AnimatorState to, float duration, Action<AnimatorStateTransition> configure)
        {
            AnimatorStateTransition transition = from.AddTransition(to);
            transition.hasExitTime = false;
            transition.hasFixedDuration = true;
            transition.duration = duration;
            transition.offset = 0f;
            transition.interruptionSource = TransitionInterruptionSource.None;
            configure(transition);
        }

        // ------------------------------------------------------------------ prefab

        private static GameObject BuildPrefab(Dictionary<string, Material> materials, AnimatorController controller)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            if (model == null) throw new InvalidOperationException("Failed to load imported model at " + FbxPath);

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            instance.name = AnimatorRootName;
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) throw new InvalidOperationException("Imported Dex model has no renderers.");
            foreach (Renderer renderer in renderers)
            {
                Material[] slotMaterials = renderer.sharedMaterials;
                if (slotMaterials.Length == 0) slotMaterials = new Material[1];
                for (int i = 0; i < slotMaterials.Length; i++)
                {
                    string importedName = slotMaterials[i] != null ? slotMaterials[i].name : null;
                    Material resolved = ResolveMaterial(importedName, materials);
                    if (resolved == null)
                    {
                        Debug.LogWarning($"[DexAssetBuilder] Renderer {renderer.name} slot {i} had no resolvable material ('{importedName}'); using Dex_Denim.");
                        resolved = materials["Dex_Denim"];
                    }
                    slotMaterials[i] = resolved;
                }
                renderer.sharedMaterials = slotMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                renderer.receiveShadows = true;
            }

            Animator animator = instance.GetComponent<Animator>();
            if (animator == null) animator = instance.AddComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            animator.updateMode = AnimatorUpdateMode.Normal;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            DexCharacterDriver driver = instance.GetComponent<DexCharacterDriver>();
            if (driver == null) driver = instance.AddComponent<DexCharacterDriver>();
            SerializedObject driverObject = new SerializedObject(driver);
            driverObject.FindProperty("animator").objectReferenceValue = animator;
            driverObject.FindProperty("moveSpeedParameter").stringValue = "MoveSpeed";
            driverObject.FindProperty("workingParameter").stringValue = "Working";
            driverObject.FindProperty("driveFromTransform").boolValue = true;
            driverObject.ApplyModifiedPropertiesWithoutUndo();

            AttachFlashlight(instance);

            if (File.Exists(PrefabPath)) AssetDatabase.DeleteAsset(PrefabPath);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(instance, PrefabPath);
            UnityEngine.Object.DestroyImmediate(instance);
            if (prefab == null) throw new InvalidOperationException("Failed to save prefab at " + PrefabPath);
            Debug.Log($"[DexAssetBuilder] Prefab saved: {PrefabPath} (renderers {renderers.Length}, root '{prefab.name}').");
            return prefab;
        }

        private static void AttachFlashlight(GameObject root)
        {
            Transform deviceBone = FindDeep(root.transform, "device");
            if (deviceBone == null)
            {
                Debug.LogWarning("[DexAssetBuilder] Bone 'device' not found in imported hierarchy; flashlight light skipped.");
                return;
            }

            // Blender device bone points tail along the gadget barrel (0.25 m). In Unity bone +Y follows the bone.
            Transform existing = deviceBone.Find("LensFlashlight");
            if (existing != null) UnityEngine.Object.DestroyImmediate(existing.gameObject);

            GameObject lightGo = new GameObject("LensFlashlight");
            lightGo.transform.SetParent(deviceBone, false);
            lightGo.transform.localPosition = new Vector3(0f, 0.285f, 0f);
            lightGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
            Light spot = lightGo.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.color = new Color(1f, 0.86f, 0.62f, 1f);
            spot.intensity = 2.4f;
            spot.range = 9f;
            spot.spotAngle = 46f;
            spot.innerSpotAngle = 22f;
            spot.shadows = LightShadows.None;
            spot.renderMode = LightRenderMode.Auto;
        }

        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        // ------------------------------------------------------------------ showcase scene

        private static void BuildShowcaseScene(GameObject prefab)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            GameObject env = new GameObject("Environment");
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "ShowcaseFloor";
            floor.transform.SetParent(env.transform, false);
            floor.transform.localScale = new Vector3(4f, 1f, 4f);
            floor.transform.localPosition = Vector3.zero;
            Material floorMat = BuildSceneMaterial("DexShowcase_Floor", new Color(0.12f, 0.16f, 0.21f, 1f), 0.72f, 0f);
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;

            GameObject backdrop = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backdrop.name = "ShowcaseBackdrop";
            backdrop.transform.SetParent(env.transform, false);
            backdrop.transform.localPosition = new Vector3(0f, 2.5f, -4.2f);
            backdrop.transform.localScale = new Vector3(12f, 7f, 0.2f);
            Material backdropMat = BuildSceneMaterial("DexShowcase_Backdrop", new Color(0.18f, 0.24f, 0.31f, 1f), 0.9f, 0f);
            backdrop.GetComponent<Renderer>().sharedMaterial = backdropMat;

            GameObject character = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            character.name = "Dex";
            character.transform.position = new Vector3(0f, 0.02f, 0f);
            character.transform.rotation = Quaternion.identity;
            DexShowcase showcase = character.AddComponent<DexShowcase>();
            SerializedObject showcaseObject = new SerializedObject(showcase);
            showcaseObject.FindProperty("driver").objectReferenceValue = character.GetComponent<DexCharacterDriver>();
            showcaseObject.ApplyModifiedPropertiesWithoutUndo();

            // Key light, cool fill, warm rim + the gadget's own glow.
            CreateLight("KeyLight", LightType.Directional, new Vector3(50f, -32f, 0f), new Color(1f, 0.94f, 0.86f), 1.25f, 0f, true);
            CreateLight("FillLight", LightType.Directional, new Vector3(18f, 142f, 0f), new Color(0.62f, 0.76f, 1f), 0.55f, 0f, false);
            CreateLight("RimLight", LightType.Directional, new Vector3(12f, 200f, 0f), new Color(0.70f, 0.84f, 1f), 0.85f, 0f, false);
            GameObject gadgetGlow = CreateLight("GadgetGlow", LightType.Point, new Vector3(0.1f, 0.82f, 0.36f), new Color(1f, 0.80f, 0.48f), 1.3f, 2.6f, false);
            gadgetGlow.transform.SetParent(character.transform, false);

            Camera camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.transform.position = new Vector3(1.55f, 1.32f, 3.45f);
            camera.transform.LookAt(new Vector3(0f, 1.0f, 0f));
            camera.fieldOfView = 35f;
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 60f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.11f, 0.15f, 1f);
            camera.allowHDR = true;
            camera.gameObject.AddComponent<AudioListener>();

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.42f, 0.50f, 0.62f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.22f, 0.27f, 0.34f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.10f, 0.12f, 0.15f, 1f);

            Directory.CreateDirectory(Path.GetDirectoryName(ShowcaseScenePath));
            bool saved = EditorSceneManager.SaveScene(scene, ShowcaseScenePath);
            if (!saved) throw new InvalidOperationException("Failed to save showcase scene " + ShowcaseScenePath);
            Debug.Log($"[DexAssetBuilder] Showcase scene saved: {ShowcaseScenePath}");
        }

        private static Material BuildSceneMaterial(string name, Color color, float glossiness, float metallic)
        {
            string folder = DexFolder + "/Scene";
            if (!AssetDatabase.IsValidFolder(folder)) AssetDatabase.CreateFolder(DexFolder, "Scene");
            string path = $"{folder}/{name}.mat";
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader standard = Shader.Find("Standard");
            if (mat == null)
            {
                mat = new Material(standard) { name = name };
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_Color", color);
            mat.SetFloat("_Glossiness", glossiness);
            mat.SetFloat("_Metallic", metallic);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        private static GameObject CreateLight(string name, LightType type, Vector3 euler, Color color, float intensity, float range, bool shadows)
        {
            GameObject go = new GameObject(name);
            go.transform.eulerAngles = euler;
            Light light = go.AddComponent<Light>();
            light.type = type;
            light.color = color;
            light.intensity = intensity;
            light.range = range > 0f ? range : 10f;
            light.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            if (type == LightType.Directional) light.shadowStrength = 0.75f;
            return go;
        }

        // ------------------------------------------------------------------ validation

        private static bool ValidateInternal(out string summary)
        {
            StringBuilder issues = new StringBuilder();
            int issueCount = 0;
            Action<string> fail = msg => { issueCount++; issues.Append(msg).Append("; "); };

            ModelImporter importer = AssetImporter.GetAtPath(FbxPath) as ModelImporter;
            if (importer == null) fail("Dex.fbx importer missing");
            else if (!importer.importAnimation) fail("FBX animation import disabled");

            AnimationClip[] clips = LoadClips();
            foreach (string wanted in ClipNames)
            {
                AnimationClip clip = clips.FirstOrDefault(c => string.Equals(c.name, wanted, StringComparison.OrdinalIgnoreCase));
                if (clip == null) { fail($"clip {wanted} missing"); continue; }
                if (clip.length < 0.1f) fail($"clip {wanted} has zero length");
            }
            string clipSummary = string.Join(", ", clips.Select(c => $"{c.name}:{c.length:0.00}s"));
            string loopSummary = string.Join(", ", clips.Select(c => $"{c.name}:{(c.isLooping ? "loop" : "once")}"));

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) fail("prefab missing");
            else
            {
                Animator animator = prefab.GetComponent<Animator>();
                if (animator == null) fail("prefab Animator missing");
                else if (animator.runtimeAnimatorController == null) fail("prefab Animator has no controller");

                DexCharacterDriver driver = prefab.GetComponent<DexCharacterDriver>();
                if (driver == null) fail("prefab DexCharacterDriver missing");

                Renderer[] renderers = prefab.GetComponentsInChildren<Renderer>(true);
                int materialSlots = 0;
                int missingSlots = 0;
                HashSet<string> usedMaterials = new HashSet<string>();
                foreach (Renderer renderer in renderers)
                {
                    foreach (Material mat in renderer.sharedMaterials)
                    {
                        materialSlots++;
                        if (mat == null) { missingSlots++; fail($"null material on {renderer.name}"); }
                        else
                        {
                            usedMaterials.Add(mat.name);
                            if (mat.shader == null || mat.shader.name != "Standard") fail($"non-Standard material {mat.name}");
                        }
                    }
                }
                if (renderers.Length == 0) fail("no renderers on prefab");
                if (missingSlots == 0) summarySlots = materialSlots;
                usedMaterialCount = usedMaterials.Count;
                rendererCount = renderers.Length;

                Transform device = FindDeep(prefab.transform, "device");
                if (device == null) fail("device bone missing");
                Transform lightTransform = FindDeep(prefab.transform, "LensFlashlight");
                if (lightTransform == null || lightTransform.GetComponent<Light>() == null) fail("LensFlashlight missing");
            }

            if (!File.Exists(ShowcaseScenePath)) fail("showcase scene missing");
            if (!File.Exists(ControllerPath)) fail("controller missing");

            summary = $"clip count {clips.Length} ({clipSummary}); loop flags ({loopSummary}); renderers {rendererCount}; material slots {summarySlots}; unique materials {usedMaterialCount}; issues {issueCount}" +
                      (issueCount > 0 ? "; PROBLEMS: " + issues : string.Empty);
            return issueCount == 0;
        }

        private static int rendererCount;
        private static int summarySlots;
        private static int usedMaterialCount;

        // ------------------------------------------------------------------ previews

        private static void RenderPreviewInternal()
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (prefab == null) throw new InvalidOperationException("Dex prefab missing; run Rebuild Character Asset first.");
            AnimationClip[] clips = LoadClips();
            Directory.CreateDirectory(PreviewFolder);

            Scene previewScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject stage = new GameObject("PreviewStage");
            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.transform.SetParent(stage.transform, false);
            floor.transform.localScale = new Vector3(2.5f, 1f, 2.5f);
            Material floorMat = new Material(Shader.Find("Standard")) { hideFlags = HideFlags.HideAndDontSave };
            floorMat.SetColor("_Color", new Color(0.20f, 0.25f, 0.31f, 1f));
            floorMat.SetFloat("_Glossiness", 0.18f);
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;

            // Remove the always-animating Animator influence while sampling clips for the still frames.
            Animator anim = instance.GetComponent<Animator>();
            if (anim != null) anim.enabled = false;
            // Batch-mode rendering samples clips outside the player loop; force skinning matrices to rebuild per render.
            foreach (SkinnedMeshRenderer skinned in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                skinned.forceMatrixRecalculationPerRender = true;
                skinned.updateWhenOffscreen = true;
            }

            CreateLight("PreviewKey", LightType.Directional, new Vector3(42f, -36f, 0f), new Color(1f, 0.94f, 0.86f), 1.35f, 0f, true);
            CreateLight("PreviewFill", LightType.Directional, new Vector3(16f, 138f, 0f), new Color(0.62f, 0.76f, 1f), 0.62f, 0f, false);
            CreateLight("PreviewRim", LightType.Directional, new Vector3(16f, 196f, 0f), new Color(0.70f, 0.84f, 1f), 0.95f, 0f, false);

            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.30f, 0.37f, 0.47f, 1f);
            RenderSettings.ambientEquatorColor = new Color(0.16f, 0.20f, 0.26f, 1f);
            RenderSettings.ambientGroundColor = new Color(0.07f, 0.08f, 0.11f, 1f);
            RenderSettings.fog = false;

            GameObject camGo = new GameObject("PreviewCamera");
            Camera cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.075f, 0.10f, 0.14f, 1f);
            cam.fieldOfView = 33f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 50f;
            cam.allowHDR = true;

            const int width = 900;
            const int height = 1120;
            RenderTexture rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            rt.Create();
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            RenderTexture previousTarget = RenderTexture.active;
            cam.targetTexture = rt;

            string[] poseClips = { "Idle", "Idle", "Walk", "Run", "Work", "Run" };
            string[] poseFiles = { "02_dex_hero.png", "02_dex_front.png", "02_dex_walk.png", "02_dex_run.png", "02_dex_work.png", "02_dex_run_side.png" };
            Vector3[] camPositions =
            {
                new Vector3(-1.75f, 1.34f, 3.55f),
                new Vector3(0.10f, 1.20f, 4.05f),
                new Vector3(2.20f, 1.30f, 3.35f),
                new Vector3(-2.45f, 1.26f, 3.05f),
                new Vector3(1.25f, 1.42f, 3.15f),
                new Vector3(4.15f, 1.18f, 0.35f),
            };
            float[] poseTimes = { 0.45f, 0.45f, 0.26f, 0.16f, 0.62f, 0.16f };
            Vector3 lookAt = new Vector3(0f, 1.03f, 0f);

            try
            {
                for (int i = 0; i < poseFiles.Length; i++)
                {
                    AnimationClip clip = clips.FirstOrDefault(c => string.Equals(c.name, poseClips[i], StringComparison.OrdinalIgnoreCase));
                    if (clip != null) clip.SampleAnimation(instance, poseTimes[i]);
                    cam.transform.position = camPositions[i];
                    cam.transform.LookAt(lookAt);
                    RenderTexture.active = rt;
                    cam.Render();
                    tex.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    tex.Apply(false);
                    string outPath = Path.Combine(PreviewFolder, poseFiles[i]);
                    File.WriteAllBytes(outPath, tex.EncodeToPNG());
                    Debug.Log($"[DexAssetBuilder] Rendered preview {outPath} ({new FileInfo(outPath).Length / 1024} KB, pose {poseClips[i]}).");
                }
            }
            finally
            {
                RenderTexture.active = previousTarget;
                cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt);
                UnityEngine.Object.DestroyImmediate(tex);
                UnityEngine.Object.DestroyImmediate(floorMat);
            }

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        }
    }
}
