using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace Infected.EditorTools
{
    /// <summary>
    /// Imported Grab3D FBX prop placement shared by the WaitingLobby and school scene builders.
    /// The source models are authored Z-up (width X, depth Y, height Z, bottom at z = 0), so every instance
    /// gets a -90 degree X base rotation first; yaw then turns the prop's front (+Z after the base rotation)
    /// around world Y. Placed roots are named "ModelProp_&lt;file&gt;" so ValidateModelProps can count them.
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        private const string PropModelFolder = "Assets/Models/Props/Grab3D";
        private const string ArtModelFolder = "Assets/Art/Models";
        private const string ModelPropPrefix = "ModelProp_";
        // Added to yaw around the base-rotated up axis; 0 assumes the model front lies on local +Z after
        // Quaternion.Euler(-90, 0, 0). Set to 180 (or 90/270) if a source model turns out to face backwards.
        private const float PropFrontYawOffset = 0f;

        private static readonly Quaternion PropZUpToYUp = Quaternion.Euler(-90f, 0f, 0f);

        // ------------------------------------------------------------------ Core placement helper

        /// <summary>
        /// Instantiates one Grab3D FBX prop. Rotation: Z-up -> Y-up base fix, then yaw around world Y.
        /// Scale: uniform, so renderer-bounds height equals targetHeight (targetHeight &lt;= 0 keeps native size).
        /// Position: bounds bottom rests on the parent's floor plane (parent.position.y), bounds centre X/Z
        /// lands on <paramref name="position"/> (expressed in the parent's local space). Never throws; a missing
        /// or renderer-less model logs one warning and returns null. Layers are inherited untouched.
        /// </summary>
        private static GameObject PlacePropModel(string modelFileName, Transform parent, Vector3 position,
            float yaw, float targetHeight, bool addCollider)
        {
            string baseName = System.IO.Path.GetFileNameWithoutExtension(modelFileName ?? string.Empty);
            if (string.IsNullOrEmpty(baseName)) return null;
            string assetPath = $"{PropModelFolder}/{baseName}.fbx";

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                // Generated low-poly models are authored as prefabs beside the Grab3D FBX pack.
                string prefabPath = $"{PropModelFolder}/{baseName}.prefab";
                prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
                if (prefab != null) assetPath = prefabPath;
            }
            if (prefab == null)
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Prop model missing at {assetPath}; skipping '{baseName}'.");
                return null;
            }

            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (instance == null)
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Could not instantiate prop model {assetPath}; skipping.");
                return null;
            }

            instance.name = ModelPropPrefix + baseName;
            if (parent != null) instance.transform.SetParent(parent, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.rotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(-90f, PropFrontYawOffset, 0f);
            instance.transform.localScale = Vector3.one;

            Bounds bounds;
            if (!TryComputePropBounds(instance, out bounds))
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Prop model {assetPath} has no usable renderer bounds; skipping.");
                Object.DestroyImmediate(instance);
                return null;
            }

            // Bounds are world-space: after the -90 degree X fix the source Z height lies on world Y.
            float scale = targetHeight > 0f && bounds.size.y > 0.0001f ? targetHeight / bounds.size.y : 1f;
            instance.transform.localScale = new Vector3(scale, scale, scale);

            if (!TryComputePropBounds(instance, out bounds))
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Prop model {assetPath} lost its renderer bounds after scaling; skipping.");
                Object.DestroyImmediate(instance);
                return null;
            }

            Vector3 target = parent != null ? parent.TransformPoint(position) : position;
            float floorY = parent != null ? parent.position.y : 0f;
            Vector3 offset = new Vector3(target.x - bounds.center.x, floorY - bounds.min.y, target.z - bounds.center.z);
            instance.transform.position += offset;

            if (addCollider)
            {
                Bounds finalBounds = bounds;
                finalBounds.center += offset;
                BoxCollider box = instance.AddComponent<BoxCollider>();
                box.center = instance.transform.InverseTransformPoint(finalBounds.center);
                Vector3 localSize = instance.transform.InverseTransformVector(finalBounds.size);
                box.size = new Vector3(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y), Mathf.Abs(localSize.z));
            }

            return instance;
        }

        /// <summary>
        /// Instantiates one of the pipeline-exported SM_* props from Assets/Art/Models. Unlike the Grab3D
        /// set these FBX files are already exported Y-up with baked space transform (Unity rotation zero,
        /// scale one), so no -90 degree X base rotation is applied; yaw turns the model front (+Z) around Y.
        /// Target height scales the model uniformly to fit the spot; bottom rests on the parent's floor plane.
        /// </summary>
        private static GameObject PlaceArtModel(string modelFileName, Transform parent, Vector3 position,
            float yaw, float targetHeight, bool addCollider)
        {
            string baseName = System.IO.Path.GetFileNameWithoutExtension(modelFileName ?? string.Empty);
            if (string.IsNullOrEmpty(baseName)) return null;
            string assetPath = $"{ArtModelFolder}/{baseName}.fbx";

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (prefab == null)
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Art model missing at {assetPath}; skipping '{baseName}'.");
                return null;
            }

            GameObject instance = PrefabUtility.InstantiatePrefab(prefab) as GameObject;
            if (instance == null)
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Could not instantiate art model {assetPath}; skipping.");
                return null;
            }

            instance.name = ModelPropPrefix + baseName;
            if (parent != null) instance.transform.SetParent(parent, false);
            instance.transform.localPosition = Vector3.zero;
            instance.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            instance.transform.localScale = Vector3.one;

            Bounds bounds;
            if (!TryComputePropBounds(instance, out bounds))
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Art model {assetPath} has no usable renderer bounds; skipping.");
                Object.DestroyImmediate(instance);
                return null;
            }

            float scale = targetHeight > 0f && bounds.size.y > 0.0001f ? targetHeight / bounds.size.y : 1f;
            instance.transform.localScale = new Vector3(scale, scale, scale);

            if (!TryComputePropBounds(instance, out bounds))
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Art model {assetPath} lost its renderer bounds after scaling; skipping.");
                Object.DestroyImmediate(instance);
                return null;
            }

            Vector3 target = parent != null ? parent.TransformPoint(position) : position;
            float floorY = parent != null ? parent.position.y : 0f;
            Vector3 offset = new Vector3(target.x - bounds.center.x, floorY - bounds.min.y, target.z - bounds.center.z);
            instance.transform.position += offset;

            if (addCollider)
            {
                Bounds finalBounds = bounds;
                finalBounds.center += offset;
                BoxCollider box = instance.AddComponent<BoxCollider>();
                box.center = instance.transform.InverseTransformPoint(finalBounds.center);
                Vector3 localSize = instance.transform.InverseTransformVector(finalBounds.size);
                box.size = new Vector3(Mathf.Abs(localSize.x), Mathf.Abs(localSize.y), Mathf.Abs(localSize.z));
            }

            return instance;
        }

        private static bool TryComputePropBounds(GameObject root, out Bounds bounds)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            bounds = new Bounds(root.transform.position, Vector3.zero);
            bool hasAny = false;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null) continue;
                if (!hasAny)
                {
                    bounds = r.bounds;
                    hasAny = true;
                }
                else
                {
                    bounds.Encapsulate(r.bounds);
                }
            }
            return hasAny && bounds.size.sqrMagnitude > 0.0000001f;
        }

        // ------------------------------------------------------------------ WaitingLobby layout

        /// <summary>
        /// Lobby prop pass, parented under the "Props/ModelProps" root. Conservative placement:
        /// spawn (0, 2.2), the actor line (z 5.3..5.9), the console volume (0, 8.05) and the direct
        /// spawn-to-console lane stay clear. 14 props.
        /// </summary>
        private void PlaceLobbyModelProps(Transform parent)
        {
            if (parent == null) return;

            // Cafeteria seating: east half, clear of the procedural tables (z -5.5..-0.1) and the wait bench.
            PlacePropModel("cafeteria-table", parent, new Vector3(7.0f, 0f, 5.8f), 0f, 0.76f, true);
            PlacePropModel("cafeteria-table", parent, new Vector3(10.2f, 0f, 5.8f), 0f, 0.76f, true);
            PlacePropModel("cafeteria-table", parent, new Vector3(8.6f, 0f, 2.6f), 0f, 0.76f, true);

            // Serving counter on the north wall, west of the console collider (x -0.6..0.6). Front faces -Z (yaw 180).
            PlacePropModel("cafeteria-serving-counter", parent, new Vector3(-4.6f, 0f, 8.45f), 180f, 1.4f, true);

            // Vending machine on the east wall between the bulletin board (z <= 3.35) and the wall clock (z 5.6).
            // Front faces -X (yaw 270).
            GameObject lobbyVending = PlacePropModel("vending-machine", parent, new Vector3(12.56f, 0f, 4.2f), 270f, 1.85f, true);
            if (lobbyVending != null) lobbyVending.AddComponent<SnackVendor>();

            // Lockers continuing the procedural row along the south wall. Front faces +Z (yaw 0).
            PlacePropModel("school-locker", parent, new Vector3(5.25f, 0f, -8.6f), 0f, 1.9f, true);
            PlacePropModel("school-locker", parent, new Vector3(6.4f, 0f, -8.6f), 0f, 1.9f, true);

            // Chalkboard on the south wall between the locker run and the south-east plant. Front faces +Z (yaw 0).
            PlacePropModel("chalkboard", parent, new Vector3(9.2f, 0f, -8.52f), 0f, 2.0f, true);

            // Bookshelves on the west wall south of the serving counter. Front faces +X (yaw 90).
            PlacePropModel("bookshelf", parent, new Vector3(-12.8f, 0f, -4.3f), 90f, 1.8f, true);
            PlacePropModel("bookshelf", parent, new Vector3(-12.8f, 0f, -5.15f), 90f, 1.8f, true);

            // South-west study nook: desk facing east (yaw 90), desk chair plus a pulled-out chair, monitor on top.
            PlacePropModel("school-desk", parent, new Vector3(-10.5f, 0f, -6.2f), 90f, 0.76f, true);
            PlacePropModel("stackable-school-chair", parent, new Vector3(-11.15f, 0f, -6.2f), 90f, 0.82f, true);
            PlacePropModel("stackable-school-chair", parent, new Vector3(-11.05f, 0f, -7.0f), 70f, 0.82f, true);
            Transform deskTop = CreateEmpty("StudyDeskTop", parent, new Vector3(-10.5f, 0.76f, -6.2f), Vector3.zero).transform;
            PlaceArtModel("SM_RetroCRT", deskTop, new Vector3(0.06f, 0f, 0f), 270f, 0.42f, false);

            // Non-credit water cooler on the east wall south of the vending machine (z 4.2), clear of the actor line.
            BuildWaterCooler(parent, new Vector3(12.32f, 0f, 0.6f), 270f);
        }

        // ------------------------------------------------------------------ School room layout

        /// <summary>
        /// School prop pass called from BuildDressing once the room roots exist. Adds FBX props under the
        /// existing Room_Greenhouse / Room_Cafeteria / Room_ComputerRoom roots, clear of station approach lanes.
        /// </summary>
        private void PlaceSchoolModelProps(Transform dressingRoot)
        {
            if (dressingRoot == null) return;

            Transform greenhouse = dressingRoot.Find("Room_Greenhouse");
            if (greenhouse != null) PlaceGreenhouseModelProps(greenhouse);

            Transform cafeteria = dressingRoot.Find("Room_Cafeteria");
            if (cafeteria != null) PlaceCafeteriaModelProps(cafeteria);

            Transform computerRoom = dressingRoot.Find("Room_ComputerRoom");
            if (computerRoom != null) PlaceComputerRoomModelProps(computerRoom);

            Transform maintenance = dressingRoot.Find("Room_Maintenance");
            if (maintenance != null) PlaceMaintenanceModelProps(maintenance);
        }

        /// <summary>
        /// Visibility pass: replaces the bare Maintenance crate cubes with Grab3D furniture. No colliders
        /// (visual dressing on the room root) so station approach lanes, vent placement and bot waypoints
        /// stay exactly as validated. East wall locker + parts desk/chair in the old crate corner, supply
        /// bookcase on the west wall north of Shelf_0.
        /// </summary>
        private void PlaceMaintenanceModelProps(Transform room)
        {
            // East wall (inner face x = 24.4): metal tool locker, front facing -X (yaw 270).
            PlacePropModel("school-locker", room, new Vector3(24.14f, 0f, -4.2f), 270f, 1.9f, false);

            // Parts desk + pulled-out chair in the old Crate_0/1/2 corner, clear of the FuelGenerator
            // (z -6.6..-5.8) and the Maintenance vent at (22.5, -2.2).
            PlacePropModel("school-desk", room, new Vector3(22.4f, 0f, -4.3f), 0f, 0.76f, false);
            PlacePropModel("stackable-school-chair", room, new Vector3(22.4f, 0f, -3.55f), 180f, 0.82f, false);

            // West wall (inner face x = 13.6): supply bookcase north of Shelf_0 at z -7.0, front facing +X (yaw 90).
            PlacePropModel("bookshelf", room, new Vector3(13.78f, 0f, -4.4f), 90f, 1.8f, false);

            // Readable-horror pass: west-wall parts desk between the bookcase and Shelf_0 (x <= 14.6,
            // clear of SupplyChest at x 15.15..16.05), CRT monitor on top and a pulled-out chair facing it.
            PlacePropModel("school-desk", room, new Vector3(13.98f, 0f, -5.72f), 90f, 0.76f, false);
            Transform partsDeskTop = CreateEmpty("MaintenancePartsDeskTop", room, new Vector3(13.98f, 0.76f, -5.72f), new Vector3(0f, 90f, 0f)).transform;
            PlaceArtModel("SM_RetroCRT", partsDeskTop, Vector3.zero, 0f, 0.42f, false);
            PlacePropModel("stackable-school-chair", room, new Vector3(14.78f, 0f, -5.72f), 270f, 0.82f, false);

            // Priority art-pass: pipeline SM_MaintenanceCrate pair against the south wall, clear of the
            // CodeTask desk (19, -10.5), FuelGenerator (22.2, -6.2), shelves and bot lane. Visual dressing only.
            PlaceArtModel("SM_MaintenanceCrate", room, new Vector3(16.55f, 0f, -12.85f), 10f, 0.58f, false);
            PlaceArtModel("SM_MaintenanceCrate", room, new Vector3(17.25f, 0f, -13.05f), -14f, 0.46f, false);
        }

        private void PlaceGreenhouseModelProps(Transform room)
        {
            // West wall inner face x = 13.6; fronts face +X (yaw 90). Bookcase run south of PottedPlant_West
            // (foliage z 7.85..8.55), potting desk between the shelves and the fruit-tree row (colliders x >= 14.6).
            PlacePropModel("bookshelf", room, new Vector3(13.76f, 0f, 6.4f), 90f, 1.8f, true);
            PlacePropModel("bookshelf", room, new Vector3(13.76f, 0f, 7.25f), 90f, 1.8f, true);
            PlacePropModel("bookshelf", room, new Vector3(13.76f, 0f, 9.3f), 90f, 1.8f, true);
            PlacePropModel("school-desk", room, new Vector3(13.86f, 0f, 10.25f), 90f, 0.76f, true);

            // Low-poly greenhouse tree in the east open floor (x >= 14.6, z 10.6), clear of planters,
            // potted plants and the fruit-tree colliders. No collider so navigation lanes stay untouched.
            EnsureLowPolyTreePrefab();
            PlacePropModel("low-poly-tree", room, new Vector3(21.9f, 0f, 10.6f), 25f, 3.4f, false);
        }

        private const string LowPolyTreePrefabPath = "Assets/Models/Props/Grab3D/low-poly-tree.prefab";

        /// <summary>
        /// Authors a small procedural low-poly tree prefab once (trunk + three foliage cones) so the
        /// greenhouse has an imported-style tree prop without an external download.
        /// </summary>
        private static void EnsureLowPolyTreePrefab()
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(LowPolyTreePrefabPath) != null) return;

            GameObject root = new GameObject("low-poly-tree");
            Material trunkMat = MakeMaterial("TreeTrunk", new Color(0.36f, 0.24f, 0.14f), Color.black, 0.08f);
            Material leafMat = MakeMaterial("TreeLeaves", new Color(0.18f, 0.44f, 0.2f), Color.black, 0.12f);

            GameObject trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            trunk.name = "Trunk";
            trunk.transform.SetParent(root.transform, false);
            trunk.transform.localPosition = new Vector3(0f, 0.7f, 0f);
            trunk.transform.localScale = new Vector3(0.22f, 0.7f, 0.22f);
            Object.DestroyImmediate(trunk.GetComponent<Collider>());
            trunk.GetComponent<Renderer>().sharedMaterial = trunkMat;

            float[] heights = { 1.55f, 2.15f, 2.75f };
            float[] radii = { 1.1f, 0.85f, 0.6f };
            float[] scalesY = { 0.6f, 0.55f, 0.5f };
            for (int i = 0; i < heights.Length; i++)
            {
                GameObject cone = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                cone.name = $"Foliage_{i}";
                cone.transform.SetParent(root.transform, false);
                cone.transform.localPosition = new Vector3(0f, heights[i], 0f);
                // Built-in cylinder scaled to a cone-like tier with 6-ish sides trimmed via low scale.
                cone.transform.localScale = new Vector3(radii[i], scalesY[i], radii[i]);
                Object.DestroyImmediate(cone.GetComponent<Collider>());
                cone.GetComponent<Renderer>().sharedMaterial = leafMat;
            }

            PrefabUtility.SaveAsPrefabAsset(root, LowPolyTreePrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
        }

        private void PlaceCafeteriaModelProps(Transform room)
        {
            // East half, clear of the jerrycan lane (x -14.6..-12.4), door lane and the three procedural tables.
            PlacePropModel("cafeteria-table", room, new Vector3(-9.5f, 0f, -6.5f), 0f, 0.76f, true);
            PlacePropModel("cafeteria-table", room, new Vector3(-9.6f, 0f, -8.9f), 0f, 0.76f, true);

            // Serving counters on the south wall (inner face z = -14.4), either side of the trash bins at
            // x -15.2 and -11.8. Fronts face +Z (yaw 0), backs flush to the wall.
            PlacePropModel("cafeteria-serving-counter", room, new Vector3(-8.7f, 0f, -13.87f), 0f, 1.4f, true);
            PlacePropModel("cafeteria-serving-counter", room, new Vector3(-18.3f, 0f, -13.87f), 0f, 1.4f, true);

            // Vending machine on the east wall (inner face x = -7.6), south of the potted plant. Front faces -X (yaw 270).
            GameObject cafeteriaVending = PlacePropModel("vending-machine", room, new Vector3(-8.03f, 0f, -4.4f), 270f, 1.85f, true);
            if (cafeteriaVending != null) cafeteriaVending.AddComponent<SnackVendor>();

            // Non-credit water cooler on the east wall (inner face x = -7.6), north of the vending machine, clear of the door lane.
            BuildWaterCooler(room, new Vector3(-7.95f, 0f, -2.7f), 270f);
        }

        private void PlaceComputerRoomModelProps(Transform room)
        {
            // West wall (inner face x = -7.4): locker pair + bookcase between the potted plant and the
            // WireTask desk at (-5, -10.5). Fronts face +X (yaw 90).
            PlacePropModel("school-locker", room, new Vector3(-7.01f, 0f, -6.0f), 90f, 1.9f, true);
            PlacePropModel("school-locker", room, new Vector3(-7.01f, 0f, -7.1f), 90f, 1.9f, true);
            PlacePropModel("bookshelf", room, new Vector3(-7.24f, 0f, -8.5f), 90f, 1.8f, true);

            // South wall (inner face z = -14.4): two pupil desks between the procedural Desk_1 (x -3.3) and
            // the fire cabinet (x 1.68..2.12), monitors on top facing the room (+Z, yaw 0), chairs north of the desks
            // facing the screens (yaw 180). East of the racks and well south of the station row at z -10.5.
            PlacePropModel("school-desk", room, new Vector3(-1.3f, 0f, -13.95f), 0f, 0.76f, true);
            PlacePropModel("school-desk", room, new Vector3(-0.1f, 0f, -13.95f), 0f, 0.76f, true);
            Transform deskTopA = CreateEmpty("ComputerDeskTop_A", room, new Vector3(-1.3f, 0.76f, -13.95f), Vector3.zero).transform;
            Transform deskTopB = CreateEmpty("ComputerDeskTop_B", room, new Vector3(-0.1f, 0.76f, -13.95f), Vector3.zero).transform;
            PlaceArtModel("SM_RetroCRT", deskTopA, Vector3.zero, 0f, 0.42f, false);
            PlaceArtModel("SM_RetroCRT", deskTopB, Vector3.zero, 0f, 0.42f, false);
            PlacePropModel("stackable-school-chair", room, new Vector3(-1.3f, 0f, -13.25f), 180f, 0.82f, true);
            PlacePropModel("stackable-school-chair", room, new Vector3(-0.1f, 0f, -13.25f), 180f, 0.82f, true);
        }

        // ------------------------------------------------------------------ Water coolers (non-credit)

        /// <summary>
        /// Small procedural water cooler with the same hold-E WaterCooler pattern as SnackVendor.
        /// Kept out of task credit, the opening gate and the model-prop count.
        /// </summary>
        private static GameObject BuildWaterCooler(Transform parent, Vector3 position, float yaw)
        {
            if (parent == null) return null;
            GameObject root = CreateEmpty("WaterCooler", parent, position, new Vector3(0f, yaw, 0f));

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "CoolerBody";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.52f, 0f);
            body.transform.localScale = new Vector3(0.42f, 1.04f, 0.4f);
            Object.DestroyImmediate(body.GetComponent<Collider>());
            Renderer bodyRenderer = body.GetComponent<Renderer>();
            if (bodyRenderer != null) bodyRenderer.sharedMaterial = ResolveExtraPropMaterial("CoolerBody", new Color(0.82f, 0.84f, 0.86f));

            GameObject bottle = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            bottle.name = "CoolerBottle";
            bottle.transform.SetParent(root.transform, false);
            bottle.transform.localPosition = new Vector3(0f, 1.26f, 0f);
            bottle.transform.localScale = new Vector3(0.3f, 0.24f, 0.3f);
            Object.DestroyImmediate(bottle.GetComponent<Collider>());
            Renderer bottleRenderer = bottle.GetComponent<Renderer>();
            if (bottleRenderer != null) bottleRenderer.sharedMaterial = ResolveExtraPropMaterial("CoolerBottle", new Color(0.25f, 0.62f, 0.88f));

            BoxCollider box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.78f, 0f);
            box.size = new Vector3(0.52f, 1.56f, 0.5f);

            root.AddComponent<WaterCooler>();
            return root;
        }

        private static Material ResolveExtraPropMaterial(string name, Color color)
        {
            return MakeMaterial(name, color, Color.black, 0.35f);
        }

        // ------------------------------------------------------------------ Validation

        /// <summary>
        /// Counts scene objects placed through PlacePropModel (prefixed "ModelProp_") and logs the summary.
        /// Returns the number placed; logs a warning when none exist. Does not affect reference error counts.
        /// </summary>
        private static int ValidateModelProps()
        {
            Transform[] transforms = Object.FindObjectsOfType<Transform>(true);
            int count = 0;
            int colliders = 0;
            HashSet<string> models = new HashSet<string>();
            for (int i = 0; i < transforms.Length; i++)
            {
                Transform t = transforms[i];
                if (t == null || !t.name.StartsWith(ModelPropPrefix, System.StringComparison.Ordinal)) continue;
                count++;
                if (t.GetComponent<Collider>() != null) colliders++;
                models.Add(t.name.Substring(ModelPropPrefix.Length));
            }

            Debug.Log($"[InfectedSceneBuilder] Model props placed: {count} across {models.Count} model types (with colliders: {colliders}).");
            if (count == 0) Debug.LogWarning("[InfectedSceneBuilder] No ModelProp_ FBX props found in the scene.");
            return count;
        }
    }
}
