using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>A bordered rectangle with a label and an optional HP bar: a part, a toy or a battle unit.</summary>
    public sealed class Tile
    {
        public const float BorderWidth = 3f;
        private const float HpHeight = 7f;

        private readonly RectTransform _hpFill;

        public Tile(Transform parent, string name, bool hpBar = false, float maxFont = 20f)
        {
            Root = Ui.Rect(parent, name);
            Border = Root.gameObject.AddComponent<Image>();
            Border.raycastTarget = false;
            Back = Ui.Panel(Root, "Back", Look.Tile);
            Back.rectTransform.Stretch(BorderWidth, BorderWidth, BorderWidth, BorderWidth);
            Label = Ui.Label(Back.transform, "Label", "", maxFont);
            Label.rectTransform.Stretch(4f, 2f, 4f, hpBar ? HpHeight + 4f : 2f);
            Label.enableAutoSizing = true;
            Label.fontSizeMin = 10f;
            Label.fontSizeMax = maxFont;
            Label.textWrappingMode = TextWrappingModes.NoWrap;
            Label.overflowMode = TextOverflowModes.Ellipsis;
            Label.lineSpacing = -8f;
            if (hpBar)
            {
                var back = Ui.Panel(Back.transform, "Hp", Look.HpBack).rectTransform;
                back.anchorMin = new Vector2(0f, 0f);
                back.anchorMax = new Vector2(1f, 0f);
                back.pivot = new Vector2(0.5f, 0f);
                back.offsetMin = new Vector2(4f, 3f);
                back.offsetMax = new Vector2(-4f, 3f + HpHeight);
                _hpFill = Ui.Panel(back, "Fill", Look.HpTeam).rectTransform.Stretch();
            }
        }

        public RectTransform Root { get; private set; }
        public Image Border { get; private set; }
        public Image Back { get; private set; }
        public TextMeshProUGUI Label { get; private set; }
        public Color FillColor { get { return _hpFill.GetComponent<Image>().color; } }

        public void Set(string text, Color back, Color border)
        {
            Label.SetIfChanged(text);
            Back.color = back;
            Border.color = border;
        }

        public void SetHp(float fraction, Color color)
        {
            if (_hpFill == null) return;
            _hpFill.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
            var image = _hpFill.GetComponent<Image>();
            if (image.color != color) image.color = color;
        }

        public bool Visible
        {
            get { return Root.gameObject.activeSelf; }
            set { if (Root.gameObject.activeSelf != value) Root.gameObject.SetActive(value); }
        }

        public void Destroy() { Object.Destroy(Root.gameObject); }
    }
}
