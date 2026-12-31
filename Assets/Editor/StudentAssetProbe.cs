using System.Text;
using UnityEditor;
using UnityEngine;

namespace Infected.EditorTools
{
    /// <summary>
    /// Diagnostic pass over imported FBX models (characters and props): logs bounds, orientation,
    /// sub-renderers, material slots and triangle counts so the scene builders can place them by numbers.
    /// </summary>
    public static class StudentAssetProbe
    {
        public static void Run()
        {
            ProbeFolder("Assets/Characters/Students", "*.fbx");
            ProbeFolder("Assets/Models/Props/Grab3D", "*.fbx");
        }

        private static void ProbeFolder(string folder, string pattern)
        {
            string[] guids = AssetDatabase.FindAssets("t:Model", new[] { folder });
            foreach (string guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".fbx", System.StringComparison.OrdinalIgnoreCase)) continue;
                Probe(path);
            }
        }

        private static void Probe(string path)
        {
            GameObject model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (model == null)
            {
                Debug.LogError($"[AssetProbe] Failed to load model at {path}.");
                return;
            }

            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(model);
            instance.transform.position = Vector3.zero;
            instance.transform.rotation = Quaternion.identity;
            Bounds? bounds = null;
            int renderers = 0;
            int tris = 0;
            int mats = 0;
            StringBuilder matList = new StringBuilder();
            foreach (Renderer r in instance.GetComponentsInChildren<Renderer>(true))
            {
                renderers++;
                if (!bounds.HasValue) bounds = r.bounds;
                else { Bounds b = bounds.Value; b.Encapsulate(r.bounds); bounds = b; }
                MeshFilter mf = r.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null) tris += mf.sharedMesh.triangles.Length / 3;
                foreach (Material m in r.sharedMaterials)
                {
                    mats++;
                    if (m != null) matList.Append(m.name).Append(" [").Append(m.shader != null ? m.shader.name : "null").Append("], ");
                }
            }
            Animator animator = instance.GetComponentInChildren<Animator>(true);
            Bounds bb = bounds ?? new Bounds(Vector3.zero, Vector3.zero);
            Debug.Log($"[AssetProbe] {path} | size=({bb.size.x:F2},{bb.size.y:F2},{bb.size.z:F2}) center=({bb.center.x:F2},{bb.center.y:F2},{bb.center.z:F2}) minY={bb.min.y:F2} renderers={renderers} tris={tris} mats={mats} animator={(animator != null ? animator.runtimeAnimatorController != null ? "controller" : "no-ctrl" : "none")} | {matList}");
            Object.DestroyImmediate(instance);
        }
    }
}
