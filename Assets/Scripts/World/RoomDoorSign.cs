using UnityEngine;
using UnityEngine.Rendering;

namespace Infected
{
    /// <summary>
    /// World-space room name plaque text (e.g. "SCIENCE LAB") mounted above a doorway.
    /// The editor builder places the plaque box and accent strips; this component creates the
    /// TextMesh at runtime using a shared OS dynamic font (Unity 2022 has no built-in Arial) and
    /// fits it inside the plaque once the glyph mesh reports real bounds.
    /// Unity's default font material (GUI/Text Shader) hardcodes ZTest Always, which makes every
    /// sign bleed through walls. A shared depth-tested material (Infected/WorldText) keeps each
    /// plaque visible only from the side it is mounted on.
    /// </summary>
    public class RoomDoorSign : MonoBehaviour
    {
        [SerializeField] private string label = "ROOM";
        [SerializeField] private Color textColor = new Color(0.98f, 0.94f, 0.82f, 1f);
        [SerializeField] private float maxTextWidth = 1.72f;
        [SerializeField] private float maxTextHeight = 0.20f;
        [SerializeField] private float textOffset = 0.045f;

        private static Font sharedSignFont;
        private static Material sharedTextMaterial;
        private static Shader sharedTextShader;
        private TextMesh textMesh;

        public string Label => label;

        private void Awake()
        {
            EnsureText();
        }

        private void OnEnable()
        {
            if (Application.isPlaying) EnsureText();
        }

        private void LateUpdate()
        {
            if (textMesh == null) return;

            RefreshMaterialTexture();
            if (!enabled) return;

            MeshRenderer renderer = textMesh.GetComponent<MeshRenderer>();
            if (renderer == null) return;

            // Renderer bounds may be empty on the first frame; retry until the glyph mesh exists.
            Bounds bounds = renderer.bounds;
            if (bounds.size.x < 0.0005f || bounds.size.y < 0.0005f) return;

            float parentScale = Mathf.Max(0.0001f, Mathf.Abs(transform.lossyScale.x));
            float width = bounds.size.x / parentScale;
            float height = bounds.size.y / parentScale;
            float factor = Mathf.Min(maxTextWidth / width, maxTextHeight / height);
            if (factor > 0.01f)
            {
                textMesh.transform.localScale = Vector3.one * Mathf.Clamp(factor, 0.15f, 3.0f);
                enabled = false;
            }
        }

        private void EnsureText()
        {
            if (textMesh != null) return;
            GameObject go = new GameObject("Label");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0f, -textOffset);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one;
            go.layer = gameObject.layer;

            TextMesh mesh = go.AddComponent<TextMesh>();
            mesh.text = string.IsNullOrEmpty(label) ? "ROOM" : label;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.fontSize = 72;
            mesh.characterSize = 0.05f;
            mesh.lineSpacing = 1f;
            mesh.color = textColor;

            Font font = ResolveFont();
            if (font != null) mesh.font = font;

            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                Material textMat = ResolveTextMaterial(font);
                if (textMat != null) renderer.sharedMaterial = textMat;
                else if (font != null && font.material != null) renderer.sharedMaterial = font.material;
            }
            textMesh = mesh;
        }

        private void RefreshMaterialTexture()
        {
            if (sharedTextMaterial == null || sharedSignFont == null) return;
            Material atlas = sharedSignFont.material;
            if (atlas == null) return;
            Texture tex = atlas.mainTexture;
            if (tex != null && sharedTextMaterial.mainTexture != tex) sharedTextMaterial.mainTexture = tex;
        }

        private static Font ResolveFont()
        {
            if (sharedSignFont != null) return sharedSignFont;
            sharedSignFont = Font.CreateDynamicFontFromOSFont(new[] { "Bahnschrift", "Segoe UI", "Arial", "Tahoma" }, 72);
            if (sharedSignFont == null) sharedSignFont = Font.CreateDynamicFontFromOSFont(Font.GetOSInstalledFontNames(), 72);
            return sharedSignFont;
        }

        private static Material ResolveTextMaterial(Font font)
        {
            if (sharedTextMaterial != null) return sharedTextMaterial;
            if (sharedTextShader == null)
            {
                sharedTextShader = Resources.Load<Shader>("Shaders/WorldText");
                if (sharedTextShader == null) sharedTextShader = Shader.Find("Infected/WorldText");
            }
            if (sharedTextShader == null) return null;

            sharedTextMaterial = new Material(sharedTextShader);
            sharedTextMaterial.name = "WorldText (Runtime)";
            sharedTextMaterial.SetColor("_Color", Color.white);
            if (font != null && font.material != null) sharedTextMaterial.mainTexture = font.material.mainTexture;
            return sharedTextMaterial;
        }
    }
}
