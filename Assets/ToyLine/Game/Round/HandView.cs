using System.Collections.Generic;
using ToyLine.Core;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// What follows the mouse in Build, in the player's color: the cursor dot, the part in hand (or the toy being
    /// moved), the shake when Core refuses an action, and pings (right click; visual only).
    /// </summary>
    public sealed class HandView
    {
        public const float ShakeSeconds = 0.3f;
        public const float PingSeconds = 0.6f;
        private static readonly Vector2 HandOffset = new Vector2(18f, -18f);

        private readonly RectTransform _root;
        private readonly Tile _part;
        private readonly Tile _ghost;
        private readonly Image _cursor;
        private readonly List<KeyValuePair<RectTransform, float>> _pings = new List<KeyValuePair<RectTransform, float>>();
        private float _shake;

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
            _part.Visible = false;
            _ghost.Visible = false;
        }

        public bool IsShaking { get { return _shake > 0f; } }
        public int Pings { get { return _pings.Count; } }
        public bool HoldsPart { get { return _part.Visible; } }
        public string PartText { get { return _part.Label.text; } }

        /// <summary><paramref name="local"/>: the pointer in the round screen's local space.</summary>
        public void Show(Vector2 local, PartStack hand, ToyBlueprint movingToy)
        {
            var shake = _shake > 0f ? new Vector2(Mathf.Sin(_shake * 60f) * 10f * (_shake / ShakeSeconds), 0f) : Vector2.zero;
            _cursor.rectTransform.anchoredPosition = local;
            _cursor.gameObject.SetActive(true);
            _part.Visible = !hand.IsEmpty;
            if (!hand.IsEmpty)
            {
                _part.Set(Look.Part(hand), Look.Tile, Look.Player);
                _part.Root.anchoredPosition = local + HandOffset + shake;
            }
            _ghost.Visible = movingToy != null;
            if (movingToy != null)
            {
                _ghost.Set(Look.Toy(movingToy), Look.ToyBack(movingToy), Look.Player);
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

        public void Ping(Vector2 local)
        {
            var ring = Ui.Panel(_root, "Ping", new Color(Look.Player.r, Look.Player.g, Look.Player.b, 0.6f)).rectTransform;
            ring.At(new Vector2(0.5f, 0.5f), new Vector2(24f, 24f), local);
            _pings.Add(new KeyValuePair<RectTransform, float>(ring, 0f));
        }

        /// <summary>Real time, so effects look the same at any game speed.</summary>
        public void Tick(float unscaledDt)
        {
            if (_shake > 0f) _shake = Mathf.Max(0f, _shake - unscaledDt);
            for (int i = _pings.Count - 1; i >= 0; i--)
            {
                var ring = _pings[i].Key;
                float age = _pings[i].Value + unscaledDt;
                if (age >= PingSeconds)
                {
                    Object.Destroy(ring.gameObject);
                    _pings.RemoveAt(i);
                    continue;
                }
                float k = age / PingSeconds;
                ring.sizeDelta = Vector2.one * Mathf.Lerp(24f, 120f, k);
                ring.GetComponent<Image>().color = new Color(Look.Player.r, Look.Player.g, Look.Player.b, 0.6f * (1f - k));
                _pings[i] = new KeyValuePair<RectTransform, float>(ring, age);
            }
        }
    }
}
