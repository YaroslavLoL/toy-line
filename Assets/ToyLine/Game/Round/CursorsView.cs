using System.Collections.Generic;
using ToyLine.Core;
using ToyLine.Core.Net;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Cursor = ToyLine.Core.Net.Cursor;

namespace ToyLine.Game
{
    /// <summary>
    /// Teammates' cursors in Build: a diamond in the player's color with their name, and the part they hold. Positions
    /// arrive 20 times a second (in reference units, 1920×1080); each new one is reached over
    /// <see cref="InterpolateSeconds"/>, so the cursors glide instead of jumping.
    /// </summary>
    public sealed class CursorsView
    {
        public const float InterpolateSeconds = 0.1f;
        private const float PartW = 120f;
        private const float PartH = 50f;

        private sealed class View
        {
            public RectTransform Root;
            public Image Dot;
            public TextMeshProUGUI Name;
            public Tile Part;
            public Cursor Last;
            public Vector2 From;
            public Vector2 To;
            public float T = 1f;
        }

        private readonly RectTransform _root;
        private readonly Dictionary<int, View> _views = new Dictionary<int, View>();

        public CursorsView(RectTransform parent)
        {
            _root = Ui.Rect(parent, "Cursors").Stretch();
        }

        public int Visible
        {
            get { int n = 0; foreach (var v in _views.Values) if (v.Root.gameObject.activeSelf) n++; return n; }
        }

        /// <summary>Where a player's cursor is drawn (local units of the round screen), for tests.</summary>
        public bool Position(int player, out Vector2 local)
        {
            View v;
            local = Vector2.zero;
            if (!_views.TryGetValue(player, out v) || !v.Root.gameObject.activeSelf) return false;
            local = v.Root.anchoredPosition;
            return true;
        }

        public string HeldText(int player)
        {
            View v;
            return _views.TryGetValue(player, out v) && v.Part.Visible ? v.Part.Label.text : "";
        }

        /// <summary><paramref name="toLocal"/> maps reference units to the round screen's local space.</summary>
        public void Show(IReadOnlyDictionary<int, Cursor> cursors, RunSession run, GameSession session, System.Func<Vector2, Vector2> toLocal, float unscaledDt)
        {
            foreach (var kv in cursors)
            {
                int player = kv.Key;
                if (player == session.LocalPlayer || player >= run.PlayerCount || run.Players[player].Left) continue;
                View v;
                if (!_views.TryGetValue(player, out v)) _views[player] = v = Create(player, session.NameOf(player));
                var c = kv.Value;
                var target = toLocal(new Vector2(c.X, c.Y));
                if (!ReferenceEquals(c, v.Last))
                {
                    v.From = v.Last == null ? target : Vector2.Lerp(v.From, v.To, Mathf.Clamp01(v.T / InterpolateSeconds));
                    v.To = target;
                    v.T = 0f;
                    v.Last = c;
                    var def = run.Catalog.Contains(c.Held) ? run.Catalog.Get(c.Held) : null;
                    v.Part.Visible = def != null;
                    if (def != null) v.Part.Set(Look.Part(new PartStack(def, Mathf.Max(1, c.Stars))), Look.Tile, Look.PlayerColor(player));
                }
                v.T += unscaledDt;
                v.Root.anchoredPosition = Vector2.Lerp(v.From, v.To, Mathf.Clamp01(v.T / InterpolateSeconds));
                if (!v.Root.gameObject.activeSelf) v.Root.gameObject.SetActive(true);
            }
            foreach (var kv in _views)
            {
                if (cursors.ContainsKey(kv.Key) && kv.Key < run.PlayerCount && !run.Players[kv.Key].Left) continue;
                if (kv.Value.Root.gameObject.activeSelf) kv.Value.Root.gameObject.SetActive(false);
            }
        }

        public void Hide()
        {
            foreach (var v in _views.Values)
                if (v.Root.gameObject.activeSelf) v.Root.gameObject.SetActive(false);
        }

        private View Create(int player, string name)
        {
            var color = Look.PlayerColor(player);
            var root = Ui.Rect(_root, "Cursor " + (player + 1)).At(new Vector2(0.5f, 0.5f), new Vector2(14f, 14f));
            var dot = Ui.Panel(root, "Dot", color);
            dot.rectTransform.Stretch();
            dot.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            var label = Ui.Label(root, "Name", name, Ui.Small - 4f, TextAlignmentOptions.TopLeft, color);
            label.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(220f, 30f), new Vector2(118f, -22f));
            var part = new Tile(root, "Part");
            part.Root.At(new Vector2(0.5f, 0.5f), new Vector2(PartW, PartH), new Vector2(14f + PartW * 0.5f, -46f - PartH * 0.5f));
            part.Visible = false;
            return new View { Root = root, Dot = dot, Name = label, Part = part };
        }
    }
}
