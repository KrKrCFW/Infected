using UnityEngine;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Procedural radial progress ring drawn directly on the crosshair HUD.
    /// No sprite or prefab needed: builds a triangle strip ring in OnPopulateMesh.
    /// Used for Hold [E] actions (USB download/upload, fruit picking, future fuel generator).
    /// </summary>
    public class ProgressRingGraphic : MaskableGraphic
    {
        [SerializeField] private float radius = 40f;
        [SerializeField] private float thickness = 7f;
        [SerializeField] private int segments = 72;
        [SerializeField] private Color trackColor = new Color(1f, 1f, 1f, 0.18f);
        [SerializeField] private Color fillColor = new Color(0.42f, 0.95f, 0.72f, 0.98f);
        [SerializeField] private float progress = 0f;
        [SerializeField] private bool showRing = false;

        public float Progress => progress;
        public bool ShowRing => showRing;

        public void SetState(float newProgress, bool visible)
        {
            float clamped = Mathf.Clamp01(newProgress);
            bool changed = !Mathf.Approximately(clamped, progress) || visible != showRing;
            progress = clamped;
            showRing = visible;
            if (changed) SetVerticesDirty();
        }

        public void SetVisible(bool visible)
        {
            if (showRing == visible) return;
            showRing = visible;
            SetVerticesDirty();
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (!showRing) return;

            Rect rect = rectTransform.rect;
            Vector2 center = rect.center;
            float outer = Mathf.Min(radius, Mathf.Min(rect.width, rect.height) * 0.5f);
            float inner = Mathf.Max(0f, outer - Mathf.Max(1f, thickness));
            if (outer <= 1f) return;

            AddArc(vh, center, inner, outer, 0f, 360f, trackColor, Mathf.Max(12, segments));

            float clamped = Mathf.Clamp01(progress);
            if (clamped > 0.001f)
            {
                int arcSegments = Mathf.Max(3, Mathf.CeilToInt(segments * clamped));
                AddArc(vh, center, inner, outer, 0f, 360f * clamped, fillColor, arcSegments);
            }
        }

        private static void AddArc(
            VertexHelper vh, Vector2 center, float inner, float outer,
            float startDegrees, float endDegrees, Color color, int steps)
        {
            int startIndex = vh.currentVertCount;
            UIVertex vertex = UIVertex.simpleVert;
            vertex.color = color;
            vertex.uv0 = Vector2.zero;

            for (int i = 0; i <= steps; i++)
            {
                float t = (float)i / steps;
                float degrees = Mathf.Lerp(startDegrees, endDegrees, t);
                // Start at 12 o'clock and sweep clockwise.
                float radians = (90f - degrees) * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Cos(radians), Mathf.Sin(radians));

                vertex.position = (Vector3)(center + dir * outer);
                vh.AddVert(vertex);

                vertex.position = (Vector3)(center + dir * inner);
                vh.AddVert(vertex);
            }

            for (int i = 0; i < steps; i++)
            {
                int o0 = startIndex + i * 2;
                int i0 = o0 + 1;
                int o1 = o0 + 2;
                int i1 = o0 + 3;

                vh.AddTriangle(o0, o1, i1);
                vh.AddTriangle(o0, i1, o1);
            }
        }
    }
}
