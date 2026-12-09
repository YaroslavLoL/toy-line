using TMPro;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// A short text on a dark tag that sits over a place on the 3D table (a bench's owner, the bin, the next part):
    /// readable on any colour under it. The tag hangs from its point or is centred on it.
    /// </summary>
    public sealed class NameTag
    {
        private const float PadX = 12f;
        private const float PadY = 4f;
        private static readonly Color Back = new Color(0.09f, 0.09f, 0.11f, 0.82f);

        private readonly RectTransform _root;
        private readonly TextMeshProUGUI _label;

        public NameTag(RectTransform parent, string name, float size, bool hangs)
        {
            _root = Ui.Panel(parent, name, Back).rectTransform;
            _root.anchorMin = _root.anchorMax = new Vector2(0.5f, 0.5f);
            _root.pivot = new Vector2(0.5f, hangs ? 1f : 0.5f);
            _label = Ui.Label(_root, "Text", "", size, TextAlignmentOptions.Center);
            _label.rectTransform.Stretch();
            _label.textWrappingMode = TextWrappingModes.NoWrap;
            Visible = false;
        }

        public string Text { get { return _label.text; } }
        /// <summary>The tag itself (tests: where it is drawn).</summary>
        public RectTransform Rect { get { return _root; } }

        public bool Visible
        {
            get { return _root.gameObject.activeSelf; }
            set { if (_root.gameObject.activeSelf != value) _root.gameObject.SetActive(value); }
        }

        public void Set(string text, Color color)
        {
            if (_label.text != text)
            {
                _label.text = text;
                var size = _label.GetPreferredValues(text);
                _root.sizeDelta = new Vector2(size.x + 2f * PadX, size.y + 2f * PadY);
            }
            _label.color = color;
            Visible = !string.IsNullOrEmpty(text);
        }

        /// <summary>Over a world point (nothing if it is behind the camera).</summary>
        public void Place(Camera camera, RectTransform space, Vector3 world, Vector2 nudge = default(Vector2))
        {
            Vector2 local;
            if (RoundWorld.LocalOf(camera, space, world, out local)) _root.anchoredPosition = local + nudge;
        }
    }
}
