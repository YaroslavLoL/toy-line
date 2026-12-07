using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// The M0 placeholder look, built from code: flat panels, TextMeshPro text, plain buttons. Sizes are in canvas
    /// units of the 1920×1080 reference resolution.
    /// </summary>
    public static class Ui
    {
        public const int UiLayer = 5;

        public static readonly Color Background = new Color32(40, 44, 52, 255);
        public static readonly Color Surface = new Color32(54, 60, 71, 255);
        public static readonly Color SurfaceDark = new Color32(29, 32, 39, 255);
        public static readonly Color ButtonColor = new Color32(84, 94, 110, 255);
        public static readonly Color Primary = new Color32(232, 168, 62, 255);
        public static readonly Color Text = new Color32(234, 236, 240, 255);
        public static readonly Color TextDim = new Color32(152, 160, 173, 255);
        public static readonly Color TextDark = new Color32(30, 26, 20, 255);
        public static readonly Color Good = new Color32(118, 204, 124, 255);
        public static readonly Color Bad = new Color32(236, 98, 86, 255);
        public static readonly Color Shade = new Color(0f, 0f, 0f, 0.7f);

        public const float TitleSize = 120f;
        public const float H1 = 64f;
        public const float H2 = 44f;
        public const float Body = 32f;
        public const float Small = 24f;

        public static readonly Vector2 Center = new Vector2(0.5f, 0.5f);

        public static RectTransform Rect(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform)) { layer = UiLayer };
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            return rt;
        }

        /// <summary>Fills the parent, minus the given margins.</summary>
        public static RectTransform Stretch(this RectTransform rt, float left = 0f, float top = 0f, float right = 0f, float bottom = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = Center;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        /// <summary>A fixed-size rect pinned to a point of its parent (0..1 on both axes); the pivot is the same point.</summary>
        public static RectTransform At(this RectTransform rt, Vector2 anchor, Vector2 size, Vector2 offset = default(Vector2))
        {
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = anchor;
            rt.sizeDelta = size;
            rt.anchoredPosition = offset;
            return rt;
        }

        /// <summary>A full-width strip along the top or bottom edge of the parent.</summary>
        public static RectTransform Band(this RectTransform rt, bool top, float height)
        {
            float y = top ? 1f : 0f;
            rt.anchorMin = new Vector2(0f, y);
            rt.anchorMax = new Vector2(1f, y);
            rt.pivot = new Vector2(0.5f, y);
            rt.sizeDelta = new Vector2(0f, height);
            rt.anchoredPosition = Vector2.zero;
            return rt;
        }

        /// <summary>Preferred size inside a layout group (and the rect size outside one).</summary>
        public static T Size<T>(this T component, float width, float height, float flexibleWidth = 0f) where T : Component
        {
            LayoutElement layout;
            if (!component.TryGetComponent(out layout)) layout = component.gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth = width;
            layout.preferredHeight = height;
            layout.minHeight = height;
            layout.flexibleWidth = flexibleWidth;
            ((RectTransform)component.transform).sizeDelta = new Vector2(width, height);
            return component;
        }

        public static Image Panel(Transform parent, string name, Color color, bool blocksClicks = false)
        {
            var image = Rect(parent, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = blocksClicks;
            return image;
        }

        public static TextMeshProUGUI Label(Transform parent, string name, string text, float size,
            TextAlignmentOptions align = TextAlignmentOptions.Center, Color? color = null)
        {
            var label = Rect(parent, name).gameObject.AddComponent<TextMeshProUGUI>();
            label.text = text;
            label.fontSize = size;
            label.alignment = align;
            label.color = color ?? Text;
            label.raycastTarget = false;
            return label;
        }

        public static Button Button(Transform parent, string name, string label, Action onClick, Vector2 size,
            Color? color = null, float fontSize = Body)
        {
            var rt = Rect(parent, name);
            Color fill = color ?? ButtonColor;
            var image = rt.gameObject.AddComponent<Image>();
            image.color = fill;
            var button = rt.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            var colors = button.colors;
            colors.normalColor = new Color(0.88f, 0.88f, 0.88f, 1f);
            colors.highlightedColor = Color.white;
            colors.selectedColor = colors.normalColor;
            colors.pressedColor = new Color(0.68f, 0.68f, 0.68f, 1f);
            colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.45f);
            colors.fadeDuration = 0.06f;
            button.colors = colors;
            button.Size(size.x, size.y);
            var text = Label(rt, "Label", label, fontSize, TextAlignmentOptions.Center, IsLight(fill) ? TextDark : Text);
            text.rectTransform.Stretch(12f, 4f, 12f, 4f);
            button.onClick.AddListener(() =>
            {
                // Mouse first: drop the selection so Space or Enter never presses the last clicked button again.
                if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
                onClick();
            });
            return button;
        }

        public static TMP_Text LabelOf(Button button) { return button.GetComponentInChildren<TMP_Text>(true); }

        public static TMP_InputField InputField(Transform parent, string name, string placeholder, Vector2 size, float fontSize = Body)
        {
            var rt = Rect(parent, name);
            rt.gameObject.SetActive(false);
            var background = rt.gameObject.AddComponent<Image>();
            background.color = SurfaceDark;
            var area = Rect(rt, "Text Area").Stretch(18f, 6f, 18f, 6f);
            area.gameObject.AddComponent<RectMask2D>();
            var hint = Label(area, "Placeholder", placeholder, fontSize, TextAlignmentOptions.MidlineLeft, TextDim);
            hint.fontStyle = FontStyles.Italic;
            hint.rectTransform.Stretch();
            var text = Label(area, "Text", "", fontSize, TextAlignmentOptions.MidlineLeft);
            text.rectTransform.Stretch();
            var field = rt.gameObject.AddComponent<TMP_InputField>();
            field.targetGraphic = background;
            field.textViewport = area;
            field.textComponent = text;
            field.placeholder = hint;
            field.pointSize = fontSize;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.Size(size.x, size.y);
            rt.gameObject.SetActive(true);
            return field;
        }

        public static RectTransform Column(Transform parent, string name, float spacing, TextAnchor align = TextAnchor.MiddleCenter, RectOffset padding = null)
        {
            var rt = Rect(parent, name);
            var group = rt.gameObject.AddComponent<VerticalLayoutGroup>();
            Configure(group, spacing, align, padding);
            return rt;
        }

        public static RectTransform Row(Transform parent, string name, float spacing, TextAnchor align = TextAnchor.MiddleCenter, RectOffset padding = null)
        {
            var rt = Rect(parent, name);
            var group = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            Configure(group, spacing, align, padding);
            return rt;
        }

        public static void Gap(Transform parent, float size)
        {
            var layout = Rect(parent, "Gap").gameObject.AddComponent<LayoutElement>();
            layout.minHeight = layout.preferredHeight = size;
            layout.minWidth = layout.preferredWidth = size;
        }

        /// <summary>Sets the text only when it changed, so per-frame refreshes do not rebuild the mesh.</summary>
        public static void SetIfChanged(this TMP_Text label, string text)
        {
            if (label.text != text) label.text = text;
        }

        public static void SetVisible(this Component component, bool visible)
        {
            if (component.gameObject.activeSelf != visible) component.gameObject.SetActive(visible);
        }

        public static bool IsVisible(this Component component) { return component.gameObject.activeInHierarchy; }

        private static void Configure(HorizontalOrVerticalLayoutGroup group, float spacing, TextAnchor align, RectOffset padding)
        {
            group.spacing = spacing;
            group.childAlignment = align;
            group.padding = padding ?? new RectOffset();
            group.childControlWidth = true;
            group.childControlHeight = true;
            group.childForceExpandWidth = false;
            group.childForceExpandHeight = false;
        }

        private static bool IsLight(Color c) { return 0.299f * c.r + 0.587f * c.g + 0.114f * c.b > 0.6f; }
    }
}
