using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Infected.EditorTools
{
    /// <summary>
    /// Quaternius student bodies for bot_1..bot_5 and the five lobby actors. Each FBX is instantiated as a
    /// prefab instance under a neutral "Visual" wrapper, normalized to a uniform height with feet at local
    /// y=0 and centered on X/Z, then given a StudentCharacterVisual for procedural idle/walk life.
    /// Builders fall back to the Dex prefab, then the stick figure, when a model is missing.
    /// </summary>
    public partial class InfectedSceneBuilder
    {
        // Quaternius models face +Z on import; set 180f if a pack ships facing backwards (-Z).
        private const float StudentModelYawOffset = 0f;
        // Uniform height so the five different source meshes read as the same scale of person (1.8–2.0 m).
        private const float StudentModelTargetHeight = 1.85f;
        // Below this the FBX has no usable mesh bounds and the caller should fall back.
        private const float StudentModelMinHeight = 0.2f;
        private const float StudentModelMaxHeight = 8f;
        private const string StudentModelFolder = "Assets/Characters/Students/";

        // bot_1..bot_5 (playerId 1..5) -> FBX file name. Index is (playerId - 1); spread men/women.
        private static readonly string[] StudentModelFiles =
        {
            "Student_Casual",      // bot_1
            "Student_Hoodie",      // bot_2
            "Student_WomanCasual", // bot_3
            "Student_Worker",      // bot_4
            "Student_Punk"         // bot_5
        };

        // Alternate cast baked under the same CastRoot: swaps in the three reserve outfits
        // (Suit, WomanWorker, WomanSuit) on the next lobby session. StudentCastSelector activates one set.
        private static readonly string[] StudentReserveModelFiles =
        {
            "Student_Suit",        // bot_1
            "Student_Hoodie",      // bot_2
            "Student_WomanWorker", // bot_3
            "Student_Worker",      // bot_4
            "Student_WomanSuit"    // bot_5
        };

        private static string GetStudentModelPath(int playerId, bool alternateCast = false)
        {
            string[] files = alternateCast ? StudentReserveModelFiles : StudentModelFiles;
            int count = files.Length;
            int index = ((playerId - 1) % count + count) % count;
            return StudentModelFolder + files[index] + ".fbx";
        }

        /// <summary>
        /// Instantiates the student FBX assigned to playerId under ownerRoot. Returns false (leaving outputs
        /// empty) when the FBX is missing or has no usable renderer bounds so the caller can fall back.
        /// </summary>
        private static bool BuildStudentVisual(Transform ownerRoot, int playerId, out Transform visual,
            out Renderer[] bodyRenderers, out StudentCharacterVisual studentVisual)
        {
            visual = null;
            bodyRenderers = new Renderer[0];
            studentVisual = null;
            if (ownerRoot == null) return false;

            // CastRoot holds the base outfit set ("Visual") and the reserve set ("VisualAlt").
            GameObject castRoot = new GameObject("CastRoot");
            castRoot.transform.SetParent(ownerRoot, false);
            castRoot.transform.localPosition = Vector3.zero;
            castRoot.transform.localRotation = Quaternion.identity;
            castRoot.transform.localScale = Vector3.one;

            Transform baseVisual = null;
            Renderer[] baseRenderers = null;
            StudentCharacterVisual baseMotion = null;
            bool baseOk = BuildStudentCastMesh(castRoot.transform, "Visual", playerId, false, ownerRoot,
                out baseVisual, out baseRenderers, out baseMotion);
            if (!baseOk)
            {
                Object.DestroyImmediate(castRoot);
                return false;
            }

            Transform altVisual = null;
            Renderer[] altRenderers = null;
            StudentCharacterVisual altMotion = null;
            bool altOk = BuildStudentCastMesh(castRoot.transform, "VisualAlt", playerId, true, ownerRoot,
                out altVisual, out altRenderers, out altMotion);

            List<Renderer> all = new List<Renderer>(baseRenderers);
            if (altOk && altRenderers != null) all.AddRange(altRenderers);

            StudentCastSelector selector = castRoot.AddComponent<StudentCastSelector>();
            if (altOk)
            {
                SetRef(selector, "baseSet", baseVisual != null ? baseVisual.gameObject : null);
                SetRef(selector, "alternateSet", altVisual != null ? altVisual.gameObject : null);
                if (altVisual != null) altVisual.gameObject.SetActive(false);
            }
            EditorUtility.SetDirty(selector);
            EditorUtility.SetDirty(castRoot);

            visual = castRoot.transform;
            bodyRenderers = all.ToArray();
            studentVisual = baseMotion;
            return true;
        }

        private static bool BuildStudentCastMesh(Transform castRoot, string wrapperName, int playerId, bool alternate,
            Transform ownerRoot, out Transform visual, out Renderer[] bodyRenderers, out StudentCharacterVisual studentVisual)
        {
            visual = null;
            bodyRenderers = new Renderer[0];
            studentVisual = null;

            string path = GetStudentModelPath(playerId, alternate);
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null)
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Student model missing at {path}; skipping {(alternate ? "alternate" : "base")} cast model.");
                return false;
            }

            GameObject wrapper = new GameObject(wrapperName);
            wrapper.transform.SetParent(castRoot, false);
            wrapper.transform.localPosition = Vector3.zero;
            wrapper.transform.localRotation = Quaternion.identity;
            wrapper.transform.localScale = Vector3.one;

            GameObject instance = PrefabUtility.InstantiatePrefab(model) as GameObject;
            if (instance == null)
            {
                Object.DestroyImmediate(wrapper);
                return false;
            }
            instance.name = "StudentMesh";

            // Work in world space at the origin/identity before parenting so renderer.bounds are axis-aligned
            // to the wrapper's local frame regardless of where the owning bot/actor sits or how it is yawed.
            instance.transform.SetParent(null, false);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            Renderer[] renderers = instance.GetComponentsInChildren<Renderer>(true);
            List<Renderer> validRenderers = new List<Renderer>(renderers.Length);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null) validRenderers.Add(renderers[i]);
            }

            if (!TryGetRendererBounds(validRenderers, out Bounds initialBounds))
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Student model {path} has no measurable renderer bounds; falling back.");
                Object.DestroyImmediate(instance);
                Object.DestroyImmediate(wrapper);
                return false;
            }

            float height = initialBounds.size.y;
            if (height < StudentModelMinHeight || height > StudentModelMaxHeight || float.IsNaN(height))
            {
                Debug.LogWarning($"[InfectedSceneBuilder] Student model {path} has implausible height {height:0.###} m; falling back.");
                Object.DestroyImmediate(instance);
                Object.DestroyImmediate(wrapper);
                return false;
            }

            // 1) Scale to the shared target height. 2) Yaw per the pack's facing convention. 3) Re-measure and
            // shift so bounds.min.y == 0 and the X/Z bounds center sits on the owner's local axis.
            float scale = StudentModelTargetHeight / height;
            instance.transform.localScale = Vector3.one * scale;
            instance.transform.rotation = Quaternion.Euler(0f, StudentModelYawOffset, 0f);

            if (!TryGetRendererBounds(validRenderers, out Bounds scaledBounds))
            {
                Object.DestroyImmediate(instance);
                Object.DestroyImmediate(wrapper);
                return false;
            }

            instance.transform.position = new Vector3(-scaledBounds.center.x, -scaledBounds.min.y, -scaledBounds.center.z);

            // Re-parent keeping the computed local TRS (wrapper is identity, so world == wrapper-local).
            instance.transform.SetParent(wrapper.transform, false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance);

            StudentCharacterVisual motion = instance.AddComponent<StudentCharacterVisual>();
            motion.SetMotionSource(ownerRoot);
            motion.SetPhaseOffset(1.37f * Mathf.Abs(playerId));
            EditorUtility.SetDirty(motion);
            EditorUtility.SetDirty(instance);
            EditorUtility.SetDirty(wrapper);

            visual = wrapper.transform;
            bodyRenderers = validRenderers.ToArray();
            studentVisual = motion;
            return true;
        }

        private static bool TryGetRendererBounds(List<Renderer> renderers, out Bounds bounds)
        {
            bounds = new Bounds(Vector3.zero, Vector3.zero);
            bool any = false;
            if (renderers == null) return false;
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null) continue;
                Bounds b = renderer.bounds;
                // Skip empty meshes/particles: a zero-size bound at the origin would drag the center off-axis.
                if (b.size.x <= 0f && b.size.y <= 0f && b.size.z <= 0f) continue;
                if (!any)
                {
                    bounds = b;
                    any = true;
                }
                else
                {
                    bounds.Encapsulate(b);
                }
            }
            return any;
        }
    }
}
