using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// What follows the mouse in Build, in the player's colour: the cursor dot; the part in hand, hanging over the
    /// table just below and right of the pointer (its shadow shows where it is); the toy being moved, lifted over the
    /// cell under the pointer; the shake when an action is refused; the "snatched!" cloud when a teammate took the
    /// part first; and pings (right click: a "!" in the pinging player's colour for everyone; visual only).
    /// </summary>
    public sealed class HandView
    {
        public const float ShakeSeconds = 0.3f;
        public const float PingSeconds = 2f;
        public const float CloudSeconds = 1.2f;
        /// <summary>How high the part in hand hangs over the table, and the toy being moved.</summary>
        public const float HoldHeight = 0.85f;
        public const float LiftHeight = 0.3f;
        private static readonly Vector3 HoldOffset = new Vector3(0.3f, 0f, -0.22f);

        private sealed class Mark
        {
            public RectTransform Ring;
            public TextMeshProUGUI Label;
            public Color Color;
            public float Age;
        }

        private readonly Transform _models;
        private readonly RectTransform _root;
        private readonly Image _cursor;
        private readonly TextMeshProUGUI _cloud;
        private readonly List<Mark> _pings = new List<Mark>();
        private GameObject _part;
        private PartStack _partStack;
        private GameObject _toy;
        private ToyBlueprint _toyParts;
        private string _toyKey;
        private float _shake;
        private float _cloudAge = -1f;
        private Vector2 _local;

        public HandView(RectTransform parent, RoundWorld world)
        {
            _models = new GameObject("Hand").transform;
            _models.SetParent(world.Root, false);
            _root = Ui.Rect(parent, "Hand").Stretch();
            _cursor = Ui.Panel(_root, "Cursor", Look.Player);
            _cursor.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(14f, 14f));
            _cursor.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            _cloud = Ui.Label(_root, "Snatched", Strings.Get("hand.snatched"), Ui.Body, TextAlignmentOptions.Center, Ui.TextDark);
            _cloud.fontStyle = FontStyles.Bold;
            var cloudBack = Ui.Panel(_cloud.transform, "Back", Color.white).rectTransform.Stretch(-14f, -6f, -14f, -6f);
            cloudBack.SetAsFirstSibling();
            _cloud.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(170f, 44f));
            _cloud.gameObject.SetActive(false);
            Color = Look.Player;
        }

        /// <summary>The local player's colour.</summary>
        public Color Color { get; set; }

        public bool IsShaking { get { return _shake > 0f; } }
        public int Pings { get { return _pings.Count; } }
        public bool HoldsPart { get { return _part != null && _part.activeSelf; } }
        public bool MovesToy { get { return _toy != null && _toy.activeSelf; } }
        public bool ShowsSnatched { get { return _cloud.gameObject.activeSelf; } }
        /// <summary>The part in hand's model, null when the hand is empty (tests).</summary>
        public GameObject PartModel { get { return HoldsPart ? _part : null; } }

        /// <summary>
        /// <paramref name="local"/>: the pointer in the round screen's local space; <paramref name="ray"/>: the camera's
        /// ray through it, for the part in hand; <paramref name="toyPosition"/>: where the toy being moved is drawn.
        /// </summary>
        public void Show(Vector2 local, Ray ray, PartStack hand, ToyBlueprint movingToy, Vector3 toyPosition)
        {
            _local = local;
            float shake = _shake > 0f ? Mathf.Sin(_shake * 60f) * 0.12f * (_shake / ShakeSeconds) : 0f;
            _cursor.rectTransform.anchoredPosition = local + new Vector2(shake * 80f, 0f);
            _cursor.color = Color;
            if (!_cursor.gameObject.activeSelf) _cursor.gameObject.SetActive(true);

            Vector3 point;
            if (!hand.IsEmpty && RoundWorld.OnPlane(ray, HoldHeight, out point))
            {
                if (_part == null || hand.Def != _partStack.Def || hand.Stars != _partStack.Stars)
                {
                    if (_part != null) Object.Destroy(_part);
                    _part = ToyKit.Part(hand, _models);
                    _part.name = "In hand";
                    _part.transform.localScale = Vector3.one * BeltView.PartScale;
                    _partStack = hand;
                }
                _part.transform.position = point + HoldOffset + new Vector3(shake, Mathf.Sin(Time.unscaledTime * 3f) * 0.03f, 0f);
                _part.transform.localRotation = Quaternion.Euler(0f, Mathf.Sin(Time.unscaledTime * 1.7f) * 12f, shake * 60f);
                if (!_part.activeSelf) _part.SetActive(true);
            }
            else if (_part != null && _part.activeSelf)
            {
                _part.SetActive(false);
            }

            if (movingToy != null)
            {
                string key = movingToy.ToString() + Color;
                if (_toy == null || _toyParts != movingToy || _toyKey != key)
                {
                    if (_toy != null) Object.Destroy(_toy);
                    _toy = ToyKit.Toy(movingToy, Color, _models);
                    _toy.name = "Moving";
                    _toyParts = movingToy;
                    _toyKey = key;
                }
                _toy.transform.position = toyPosition + new Vector3(shake, 0f, 0f);
                if (!_toy.activeSelf) _toy.SetActive(true);
            }
            else if (_toy != null && _toy.activeSelf)
            {
                _toy.SetActive(false);
            }
        }

        public void Hide()
        {
            if (_part != null && _part.activeSelf) _part.SetActive(false);
            if (_toy != null && _toy.activeSelf) _toy.SetActive(false);
            if (_cursor.gameObject.activeSelf) _cursor.gameObject.SetActive(false);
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
