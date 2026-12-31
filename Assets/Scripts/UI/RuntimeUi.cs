using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Infected
{
    /// <summary>
    /// Small runtime UGUI factory. Lets every HUD and task panel build itself when no scene references are wired,
    /// so the prototype works with zero UI prefab setup. All graphics are plain UGUI (no TextMeshPro dependency).
    /// </summary>
    public static class RuntimeUi
    {
        private static Font cachedFont;
        private static Sprite cachedCircleSprite;

        public static readonly Color PanelBackground = new Color(0.055f, 0.065f, 0.085f, 0.94f);
        public static readonly Color PanelBorder = new Color(0.35f, 0.42f, 0.52f, 0.9f);
        public static readonly Color TextPrimary = new Color(0.93f, 0.95f, 0.98f, 1f);
        public static readonly Color TextMuted = new Color(0.62f, 0.68f, 0.76f, 1f);
        public static readonly Color Accent = new Color(0.35f, 0.85f, 0.72f, 1f);
        public static readonly Color Danger = new Color(0.95f, 0.36f, 0.38f, 1f);
        public static readonly Color Contamination = new Color(0.82f, 0.25f, 0.95f, 1f);

        // HUD polish tokens (2026 pass). Modal constants untouched so Wire/Code panels keep their look.
        public static readonly Color HudPanelFill = new Color(0.04f, 0.05f, 0.07f, 0.86f);
        public static readonly Color HudPanelBorder = new Color(0.55f, 0.64f, 0.76f, 0.28f);
        public static readonly Color HudBarTrack = new Color(1f, 1f, 1f, 0.12f);
        public const float HudEdgeMargin = 24f;
        public const float HudPadX = 16f;
        public const float HudAccentWidth = 4f;
        public const float HudBorderThickness = 1f;
        public const float HudBarHeight = 8f;
        public const int HudSortingOrder = 10;
        public const int ModalSortingOrder = 30;

        public static Font GetFont()
        {
            if (cachedFont != null) return cachedFont;

            try
            {
                cachedFont = Font.CreateDynamicFontFromOSFont(
                    new[] { "Segoe UI", "Arial", "Calibri", "Tahoma" }, 24);
            }
            catch (System.Exception)
            {
                cachedFont = null;
            }

            if (cachedFont == null)
            {
                cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            }
            if (cachedFont == null)
            {
                cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
            }

            return cachedFont;
        }

        /// <summary>Procedural soft-edged disc used for crosshair dots, buttons and wire ports.</summary>
        public static Sprite GetCircleSprite()
        {
            if (cachedCircleSprite != null) return cachedCircleSprite;

            const int size = 64;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.name = "RuntimeCircle";
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            tex.hideFlags = HideFlags.HideAndDontSave;

            Color[] pixels = new Color[size * size];
            float center = (size - 1) * 0.5f;
            float outer = size * 0.5f - 1.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                    float alpha = Mathf.Clamp01(outer - d);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply();

            cachedCircleSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
            cachedCircleSprite.name = "RuntimeCircleSprite";
            cachedCircleSprite.hideFlags = HideFlags.HideAndDontSave;
            return cachedCircleSprite;
        }

        public static Canvas CreateOverlayCanvas(string name, int sortingOrder)
        {
            GameObject go = new GameObject(name);
            go.layer = 5;

            Canvas canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;

            CanvasScaler scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        /// <summary>Returns the RectTransform this component should parent UI under, creating a root canvas if needed.</summary>
        public static RectTransform GetOrCreateUiRoot(Component owner, string canvasNameIfMissing, int sortingOrder)
        {
            if (owner == null) return null;

            // Only reuse the owner's own RectTransform when it actually sits under a Canvas (audit A13 LOW-3).
            RectTransform existing = owner.transform as RectTransform;
            if (existing != null && owner.GetComponentInParent<Canvas>() != null) return existing;

            Canvas parentCanvas = owner.GetComponentInParent<Canvas>();
            if (parentCanvas != null) return parentCanvas.transform as RectTransform;

            // HUDCanvas is the shared HUD root and must always sit above the world and below modals (order 30),
            // even when a caller that passes 0 builds it first (V03 F5).
            int effectiveOrder = sortingOrder;
            if (canvasNameIfMissing == "HUDCanvas" && effectiveOrder < HudSortingOrder) effectiveOrder = HudSortingOrder;

            // One shared root canvas per name so HUD components do not stack duplicate overlay canvases.
            // Inactive candidates are reused and re-activated instead of spawning a duplicate (V03 F6).
            if (!string.IsNullOrEmpty(canvasNameIfMissing))
            {
                Canvas[] canvases = Object.FindObjectsOfType<Canvas>(true);
                for (int i = 0; i < canvases.Length; i++)
                {
                    Canvas candidate = canvases[i];
                    if (candidate != null && candidate.name == canvasNameIfMissing && candidate.isRootCanvas)
                    {
                        if (!candidate.gameObject.activeSelf) candidate.gameObject.SetActive(true);
                        if (!candidate.enabled) candidate.enabled = true;
                        // Reused canvas must never outrank the caller's requested order.
                        if (candidate.sortingOrder < effectiveOrder) candidate.sortingOrder = effectiveOrder;
                        return candidate.transform as RectTransform;
                    }
                }
            }

            return CreateOverlayCanvas(canvasNameIfMissing, effectiveOrder).transform as RectTransform;
        }

        public static RectTransform CreateUiObject(string name, Transform parent)
        {
            GameObject go = new GameObject(name, typeof(RectTransform));
            go.layer = 5;
            RectTransform rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>Stretch-fill helper with optional per-side padding.</summary>
        public static void Stretch(RectTransform rt, float left = 0f, float right = 0f, float top = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        /// <summary>Places a rect with fixed anchors/pivot/size/position (used for HUD corners and centered elements).</summary>
        public static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 anchoredPosition, Vector2 sizeDelta)
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = anchoredPosition;
            rt.sizeDelta = sizeDelta;
        }

        public static Image CreateImage(Transform parent, string name, Color color, bool raycastTarget = false)
        {
            RectTransform rt = CreateUiObject(name, parent);
            Image image = rt.gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = raycastTarget;
            return image;
        }

        public static Image CreateCircleImage(Transform parent, string name, Color color, float size, bool raycastTarget = false)
        {
            Image image = CreateImage(parent, name, color, raycastTarget);
            image.sprite = GetCircleSprite();
            image.type = Image.Type.Simple;
            image.rectTransform.sizeDelta = new Vector2(size, size);
            return image;
        }

        /// <summary>Adds a 1px four-edge border inside an Image panel. Idempotent; all lines are non-raycast.</summary>
        public static void EnsureBorder(Image panel, Color color)
        {
            if (panel == null || panel.transform.Find("BorderTop") != null) return;
            Transform parent = panel.transform;

            Image top = CreateImage(parent, "BorderTop", color);
            top.rectTransform.anchorMin = new Vector2(0f, 1f);
            top.rectTransform.anchorMax = new Vector2(1f, 1f);
            top.rectTransform.pivot = new Vector2(0.5f, 1f);
            top.rectTransform.anchoredPosition = Vector2.zero;
            top.rectTransform.sizeDelta = new Vector2(0f, HudBorderThickness);

            Image bottom = CreateImage(parent, "BorderBottom", color);
            bottom.rectTransform.anchorMin = new Vector2(0f, 0f);
            bottom.rectTransform.anchorMax = new Vector2(1f, 0f);
            bottom.rectTransform.pivot = new Vector2(0.5f, 0f);
            bottom.rectTransform.anchoredPosition = Vector2.zero;
            bottom.rectTransform.sizeDelta = new Vector2(0f, HudBorderThickness);

            Image left = CreateImage(parent, "BorderLeft", color);
            left.rectTransform.anchorMin = new Vector2(0f, 0f);
            left.rectTransform.anchorMax = new Vector2(0f, 1f);
            left.rectTransform.pivot = new Vector2(0f, 0.5f);
            left.rectTransform.anchoredPosition = Vector2.zero;
            left.rectTransform.sizeDelta = new Vector2(HudBorderThickness, 0f);

            Image right = CreateImage(parent, "BorderRight", color);
            right.rectTransform.anchorMin = new Vector2(1f, 0f);
            right.rectTransform.anchorMax = new Vector2(1f, 1f);
            right.rectTransform.pivot = new Vector2(1f, 0.5f);
            right.rectTransform.anchoredPosition = Vector2.zero;
            right.rectTransform.sizeDelta = new Vector2(HudBorderThickness, 0f);
        }

        /// <summary>Full-height left accent strip inside a panel.</summary>
        public static Image AddAccentStrip(Image panel, string name, Color color)
        {
            if (panel == null) return null;
            Image strip = CreateImage(panel.transform, name, color);
            RectTransform rt = strip.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(HudAccentWidth, 0f);
            return strip;
        }

        /// <summary>Adds a drop shadow to a UGUI Text (used where text sits over 3D). No asset required.</summary>
        public static Shadow AddTextShadow(Text label, float distance = 1f, float alpha = 0.75f)
        {
            if (label == null) return null;
            Shadow shadow = label.GetComponent<Shadow>();
            if (shadow == null) shadow = label.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, alpha);
            shadow.effectDistance = new Vector2(distance, -distance);
            shadow.useGraphicAlpha = true;
            return shadow;
        }

        public static Text CreateText(
            Transform parent,
            string name,
            string text,
            int fontSize,
            Color color,
            TextAnchor alignment,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 anchoredPosition,
            Vector2 sizeDelta,
            FontStyle style = FontStyle.Normal)
        {
            RectTransform rt = CreateUiObject(name, parent);
            Place(rt, anchor, pivot, anchoredPosition, sizeDelta);

            Text label = rt.gameObject.AddComponent<Text>();
            label.font = GetFont();
            label.text = text ?? string.Empty;
            label.fontSize = fontSize;
            label.color = color;
            label.alignment = alignment;
            label.fontStyle = style;
            label.raycastTarget = false;
            label.supportRichText = true;
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        public static Button CreateButton(
            Transform parent,
            string name,
            string label,
            Color background,
            Color labelColor,
            int fontSize,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 anchoredPosition,
            Vector2 sizeDelta,
            UnityAction onClick,
            out Text labelText)
        {
            Image image = CreateImage(parent, name, background, true);
            Place(image.rectTransform, anchor, pivot, anchoredPosition, sizeDelta);

            Button button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            ColorBlock colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.18f, 1.18f, 1.18f, 1f);
            colors.pressedColor = new Color(0.78f, 0.78f, 0.78f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.5f);
            colors.colorMultiplier = 1f;
            colors.fadeDuration = 0.05f;
            button.colors = colors;

            labelText = CreateText(
                image.transform, "Label", label, fontSize, labelColor, TextAnchor.MiddleCenter,
                new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), Vector2.zero, sizeDelta, FontStyle.Bold);

            if (onClick != null) button.onClick.AddListener(onClick);
            return button;
        }

        /// <summary>Creates a horizontal fill bar (background + fill returning its RectTransform for anchorMax updates).</summary>
        public static RectTransform CreateBar(
            Transform parent,
            string name,
            Color background,
            Color fillColor,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 anchoredPosition,
            Vector2 sizeDelta)
        {
            Image bg = CreateImage(parent, name, background, false);
            Place(bg.rectTransform, anchor, pivot, anchoredPosition, sizeDelta);

            Image fill = CreateImage(bg.transform, "Fill", fillColor, false);
            RectTransform fillRt = fill.rectTransform;
            fillRt.anchorMin = Vector2.zero;
            fillRt.anchorMax = new Vector2(0f, 1f);
            fillRt.pivot = new Vector2(0f, 0.5f);
            fillRt.offsetMin = Vector2.zero;
            fillRt.offsetMax = Vector2.zero;
            return fillRt;
        }

        public static void SetBarFill(RectTransform fill, float normalized)
        {
            if (fill == null) return;
            fill.anchorMax = new Vector2(Mathf.Clamp01(normalized), 1f);
        }

        public static void EnsureEventSystem()
        {
            EventSystem[] all = Object.FindObjectsOfType<EventSystem>(true);
            EventSystem keep = null;
            for (int i = 0; i < all.Length; i++)
            {
                EventSystem candidate = all[i];
                if (candidate == null) continue;
                // Prefer the live EventSystem.current when duplicates exist so current stays valid this frame.
                if (keep == null || candidate == EventSystem.current || candidate.gameObject.activeInHierarchy)
                {
                    keep = candidate;
                    if (candidate == EventSystem.current || candidate.gameObject.activeInHierarchy) break;
                }
            }

            if (keep == null)
            {
                GameObject go = new GameObject("EventSystem");
                go.AddComponent<EventSystem>();
                go.AddComponent<StandaloneInputModule>();
                return;
            }

            if (!keep.gameObject.activeSelf) keep.gameObject.SetActive(true);
            // An EventSystem without an input module silently ignores every modal button click.
            if (keep.GetComponent<BaseInputModule>() == null)
                keep.gameObject.AddComponent<StandaloneInputModule>();

            // Collapse duplicates so only one EventSystem remains (V03 F6).
            for (int i = 0; i < all.Length; i++)
            {
                EventSystem extra = all[i];
                if (extra == null || extra == keep) continue;
                if (Application.isPlaying) Object.Destroy(extra.gameObject);
                else Object.DestroyImmediate(extra.gameObject);
            }
        }
    }
}
