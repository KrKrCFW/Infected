using UnityEngine;
using UnityEngine.Rendering;

namespace Infected
{
    /// <summary>
    /// One waiting-lobby student (bot_1..bot_5). Sits inactive until LobbyController's join timer
    /// calls Join(); then pops in, tints its Dex rig toward its accent colour, gets a name tag and
    /// a coloured floor ring so every student reads as a distinct character in the lobby.
    /// </summary>
    [DisallowMultipleComponent]
    public class LobbyActor : MonoBehaviour
    {
        [Header("Identity")]
        [SerializeField] private int playerId = 1;
        [SerializeField] private string displayName = "bot_1";

        [Header("Visuals")]
        [SerializeField] private Transform visualRoot;
        [SerializeField] private Renderer[] bodyRenderers = new Renderer[0];
        [SerializeField] private Color accent = new Color(0.98f, 0.68f, 0.28f, 1f);
        [SerializeField] private float tintStrength = 0.42f;
        [SerializeField] private float labelHeight = 2.2f;

        private static Font sharedLabelFont;
        private static Material sharedLabelMaterial;
        private static Shader sharedLabelShader;

        private TextMesh nameLabel;
        private bool joined;
        private bool tinted;
        private float joinAnim = 1f;
        private Vector3 baseScale = Vector3.one;

        public int PlayerId => playerId;
        public string DisplayName => displayName;
        public Color Accent => accent;
        public bool Joined => joined;

        private void Awake()
        {
            baseScale = transform.localScale;
        }

        /// <summary>Called by LobbyController when this student joins the lobby.</summary>
        public void Join()
        {
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            joined = true;
            joinAnim = 0f;
            transform.localScale = baseScale * 0.82f;
            EnsureNameLabel();
            ApplyTint();
            EnsureFloorRing();
            Sfx.Play(SfxId.UiOpen, 0.55f, 0.9f + 0.06f * Mathf.Abs(playerId % 5));
        }

        private void Start()
        {
            if (joined)
            {
                EnsureNameLabel();
                ApplyTint();
                EnsureFloorRing();
            }
        }

        private void Update()
        {
            if (!joined) return;
            if (joinAnim < 1f)
            {
                joinAnim = Mathf.Min(1f, joinAnim + Time.deltaTime * 3.2f);
                float eased = 1f - Mathf.Pow(1f - joinAnim, 3f);
                transform.localScale = baseScale * Mathf.Lerp(0.82f, 1f, eased);
            }
        }

        private void LateUpdate()
        {
            if (nameLabel == null) return;
            // Dynamic OS fonts rebuild their atlas when new glyphs appear; keep the shared material on the live texture.
            if (sharedLabelMaterial != null && sharedLabelFont != null && sharedLabelFont.material != null
                && sharedLabelMaterial.mainTexture != sharedLabelFont.material.mainTexture)
            {
                sharedLabelMaterial.mainTexture = sharedLabelFont.material.mainTexture;
            }
            Camera cam = Camera.main;
            if (cam == null) return;
            nameLabel.transform.rotation = cam.transform.rotation;
        }

        private void ApplyTint()
        {
            if (tinted || bodyRenderers == null || bodyRenderers.Length == 0) return;
            tinted = true;
            Color tint = Color.Lerp(Color.white, accent, Mathf.Clamp01(tintStrength));
            for (int r = 0; r < bodyRenderers.Length; r++)
            {
                Renderer renderer = bodyRenderers[r];
                if (renderer == null) continue;
                Material[] mats = renderer.materials;
                for (int m = 0; m < mats.Length; m++)
                {
                    Material mat = mats[m];
                    if (mat == null || !mat.HasProperty("_Color")) continue;
                    Color c = mat.color;
                    mat.color = new Color(c.r * tint.r, c.g * tint.g, c.b * tint.b, c.a);
                }
            }
        }

        private void EnsureFloorRing()
        {
            if (transform.Find("LobbyRing") != null) return;
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "LobbyRing";
            Collider col = ring.GetComponent<Collider>();
            if (col != null) Destroy(col);
            ring.transform.SetParent(transform, false);
            ring.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            ring.transform.localScale = new Vector3(1.05f, 0.012f, 1.05f);

            Shader shader = Shader.Find("Standard");
            Material mat = new Material(shader);
            mat.name = "LobbyRing (Runtime)";
            mat.color = accent;
            mat.SetColor("_EmissionColor", accent * 1.4f);
            mat.EnableKeyword("_EMISSION");
            mat.SetFloat("_Glossiness", 0.3f);
            ring.GetComponent<Renderer>().sharedMaterial = mat;
        }

        private void EnsureNameLabel()
        {
            if (nameLabel != null)
            {
                nameLabel.text = displayName;
                nameLabel.color = Color.Lerp(Color.white, accent, 0.55f);
                return;
            }

            GameObject go = new GameObject("LobbyNameLabel");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, labelHeight, 0f);
            go.layer = gameObject.layer;

            TextMesh mesh = go.AddComponent<TextMesh>();
            if (sharedLabelFont == null)
            {
                sharedLabelFont = Font.CreateDynamicFontFromOSFont(new[] { "Segoe UI", "Arial", "Tahoma" }, 48);
                if (sharedLabelFont == null) sharedLabelFont = Font.CreateDynamicFontFromOSFont(Font.GetOSInstalledFontNames(), 48);
            }
            if (sharedLabelFont != null)
            {
                mesh.font = sharedLabelFont;
                MeshRenderer fontRenderer = go.GetComponent<MeshRenderer>();
                if (fontRenderer != null && sharedLabelFont.material != null) fontRenderer.sharedMaterial = sharedLabelFont.material;
            }
            mesh.text = displayName;
            mesh.fontSize = 64;
            mesh.characterSize = 0.038f;
            mesh.anchor = TextAnchor.MiddleCenter;
            mesh.alignment = TextAlignment.Center;
            mesh.color = Color.Lerp(Color.white, accent, 0.55f);

            MeshRenderer renderer = go.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                Material depthMat = ResolveLabelMaterial();
                if (depthMat != null) renderer.sharedMaterial = depthMat;
            }
            nameLabel = mesh;
        }

        private static Material ResolveLabelMaterial()
        {
            if (sharedLabelMaterial != null) return sharedLabelMaterial;
            if (sharedLabelShader == null)
            {
                sharedLabelShader = Resources.Load<Shader>("Shaders/WorldText");
                if (sharedLabelShader == null) sharedLabelShader = Shader.Find("Infected/WorldText");
            }
            if (sharedLabelShader == null) return null;
            sharedLabelMaterial = new Material(sharedLabelShader);
            sharedLabelMaterial.name = "WorldText Lobby (Runtime)";
            sharedLabelMaterial.SetColor("_Color", Color.white);
            if (sharedLabelFont != null && sharedLabelFont.material != null)
            {
                sharedLabelMaterial.mainTexture = sharedLabelFont.material.mainTexture;
            }
            return sharedLabelMaterial;
        }
    }
}
