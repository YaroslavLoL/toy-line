using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// What follows the mouse in Build, in the player's color: the cursor dot, the part in hand (or the toy being
    /// moved), the shake when an action is refused, the "snatched!" cloud when a teammate took the part first, and
    /// pings (right click: a "!" in the pinging player's color for everyone; visual only).
    /// </summary>
    public sealed class HandView
    {
        public const float ShakeSeconds = 0.3f;
        public const float PingSeconds = 2f;
        public const float CloudSeconds = 1.2f;
        private static readonly Vector2 HandOffset = new Vector2(18f, -18f);

        private sealed class Mark
        {
            public RectTransform Ring;
            public TextMeshProUGUI Label;
            public Color Color;
            public float Age;
        }

        private readonly RectTransform _root;
        private readonly Tile _part;
        private readonly Tile _ghost;
        private readonly Image _cursor;
        private readonly TextMeshProUGUI _cloud;
        private readonly List<Mark> _pings = new List<Mark>();
        private float _shake;
        private float _cloudAge = -1f;
        private Vector2 _local;

        public HandView(RectTransform parent)
        {
            _root = Ui.Rect(parent, "Hand").Stretch();
            _part = new Tile(_root, "Part");
            _part.Root.At(new Vector2(0.5f, 0.5f), new Vector2(BeltView.TileW, BeltView.TileH));
            _part.Root.pivot = new Vector2(0f, 1f);
            _ghost = new Tile(_root, "Toy");
            _ghost.Root.At(new Vector2(0.5f, 0.5f), TableView.TileSize);
            _ghost.Root.pivot = new Vector2(0.5f, 0.5f);
            _cursor = Ui.Panel(_root, "Cursor", Look.Player);
            _cursor.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(14f, 14f));
            _cursor.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            _cloud = Ui.Label(_root, "Snatched", Strings.Get("hand.snatched"), Ui.Body, TextAlignmentOptions.Center, Ui.TextDark);
            _cloud.fontStyle = FontStyles.Bold;
            var cloudBack = Ui.Panel(_cloud.transform, "Back", Color.white).rectTransform.Stretch(-14f, -6f, -14f, -6f);
            cloudBack.SetAsFirstSibling();
            _cloud.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(170f, 44f));
            _cloud.gameObject.SetActive(false);
            _part.Visible = false;
            _ghost.Visible = false;
            Color = Look.Player;
        }

        /// <summary>The local player's color.</summary>
        public Color Color { get; set; }

        public bool IsShaking { get { return _shake > 0f; } }
        public int Pings { get { return _pings.Count; } }
        public bool HoldsPart { get { return _part.Visible; } }
        public string PartText { get { return _part.Label.text; } }
        public bool ShowsSnatched { get { return _cloud.gameObject.activeSelf; } }

        /// <summary><paramref name="local"/>: the pointer in the round screen's local space.</summary>
        public void Show(Vector2 local, PartStack hand, ToyBlueprint movingToy)
        {
            _local = local;
            var shake = _shake > 0f ? new Vector2(Mathf.Sin(_shake * 60f) * 10f * (_shake / ShakeSeconds), 0f) : Vector2.zero;
            _cursor.rectTransform.anchoredPosition = local;
            _cursor.color = Color;
            _cursor.gameObject.SetActive(true);
            _part.Visible = !hand.IsEmpty;
            if (!hand.IsEmpty)
            {
                _part.Set(Look.Part(hand), Look.Tile, Color);
                _part.Root.anchoredPosition = local + HandOffset + shake;
            }
            _ghost.Visible = movingToy != null;
            if (movingToy != null)
            {
                _ghost.Set(Look.Toy(movingToy), Look.ToyBack(movingToy), Color);
                _ghost.Root.anchoredPosition = local;
            }
        }

        public void Hide()
        {
            _part.Visible = false;
            _ghost.Visible = false;
            _cursor.gameObject.SetActive(false);
        }

        public void Shake() { _shake = ShakeSeconds; }

        /// <summary>"snatched!" over the hand: someone grabbed that part first.</summary>
        public void Snatched()
        {
            _cloudAge = 0f;
            _cloud.gameObject.SetActive(true);
            Shake();
        }

        public void Ping(Vector2 local) { Ping(local, Color); }

        public void Ping(Vector2 local, Color color)
        {
            var ring = Ui.Panel(_root, "Ping", new Color(color.r, color.g, color.b, 0.6f)).rectTransform;
            ring.At(new Vector2(0.5f, 0.5f), new Vector2(24f, 24f), local);
            var label = Ui.Label(_root, "PingMark", "!", Ui.H1, TextAlignmentOptions.Center, color);
            label.fontStyle = FontStyles.Bold;
            label.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(60f, 80f), local + new Vector2(0f, 46f));
            _pings.Add(new Mark { Ring = ring, Label = label, Color = color });
        }

        /// <summary>Real time, so effects look the same at any game speed.</summary>
        public void Tick(float unscaledDt)
        {
            if (_shake > 0f) _shake = Mathf.Max(0f, _shake - unscaledDt);
            if (_cloudAge >= 0f)
            {
                _cloudAge += unscaledDt;
                _cloud.rectTransform.anchoredPosition = _local + new Vector2(60f, 50f + 20f * _cloudAge);
                if (_cloudAge >= CloudSeconds)
                {
                    _cloudAge = -1f;
                    _cloud.gameObject.SetActive(false);
                }
            }
            for (int i = _pings.Count - 1; i >= 0; i--)
            {
                var m = _pings[i];
                m.Age += unscaledDt;
                if (m.Age >= PingSeconds)
                {
                    Object.Destroy(m.Ring.gameObject);
                    Object.Destroy(m.Label.gameObject);
                    _pings.RemoveAt(i);
                    continue;
                }
                float ring = Mathf.Repeat(m.Age, 0.6f) / 0.6f;
                m.Ring.sizeDelta = Vector2.one * Mathf.Lerp(24f, 120f, ring);
                m.Ring.GetComponent<Image>().color = new Color(m.Color.r, m.Color.g, m.Color.b, 0.6f * (1f - ring));
                float fade = m.Age > PingSeconds - 0.4f ? (PingSeconds - m.Age) / 0.4f : 1f;
                m.Label.alpha = fade;
            }
        }
    }
}
