using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using Cursor = ToyLine.Core.Net.Cursor;

namespace ToyLine.Game
{
    /// <summary>
    /// The others' cursors in Build and everyone's pings, on the table itself (M1.5-A6, the former D5). A cursor is a
    /// flat diamond in the player's colour where their pointer meets the table, their name beside it, and the part in
    /// their hand hanging over it as a model (with its name under theirs). Positions arrive 20 times a second in table
    /// coordinates (<see cref="TablePoint"/>), so every screen shows a cursor over the same belt part or frame whatever
    /// its size; each new one is reached over <see cref="InterpolateSeconds"/>, so the cursors glide instead of jumping.
    /// A ping is a ring spreading on the table with a "!" over it, for <see cref="PingSeconds"/>.
    /// </summary>
    public sealed class CursorsView
    {
        public const float InterpolateSeconds = 0.1f;
        public const float PingSeconds = 2f;
        private const float MarkSize = 0.16f;
        /// <summary>How high a teammate's part hangs over their cursor.</summary>
        private const float HoldOver = 0.45f;
        private const float RingSeconds = 0.6f;
        private const float RingRadius = 0.12f;
        private const float RingSpread = 4.5f;

        private sealed class View
        {
            public Transform Mark;
            public TextMeshProUGUI Name;
            public TextMeshProUGUI Held;
            public GameObject Part;
            public PartStack PartStack;
            public Cursor Last;
            public Vector3 From;
            public Vector3 To;
            public float T = 1f;
            public bool Shown;
        }

        private sealed class PingMark
        {
            public SegmentRing Ring;
            public TextMeshProUGUI Label;
            public Vector3 At;
            public float Age;
        }

        private readonly RoundWorld _world;
        private readonly BenchView _bench;
        private readonly Camera _camera;
        private readonly RectTransform _root;
        private readonly Transform _models;
        private readonly Dictionary<int, View> _views = new Dictionary<int, View>();
        private readonly List<PingMark> _pings = new List<PingMark>();

        public CursorsView(RectTransform parent, RoundWorld world, BenchView bench, Camera camera)
        {
            _world = world;
            _bench = bench;
            _camera = camera;
            _root = Ui.Rect(parent, "Cursors").Stretch();
            _models = new GameObject("Cursors").transform;
            _models.SetParent(world.Root, false);
        }

        public int Visible
        {
            get { int n = 0; foreach (var v in _views.Values) if (v.Shown) n++; return n; }
        }

        /// <summary>Where a player's cursor lies on the table (tests).</summary>
        public bool Position(int player, out Vector3 point)
        {
            View v;
            point = Vector3.zero;
            if (!_views.TryGetValue(player, out v) || !v.Shown) return false;
            point = v.Mark.localPosition;
            return true;
        }

        /// <summary>The part a player's cursor holds, as its label says ("" for none).</summary>
        public string HeldText(int player)
        {
            View v;
            return _views.TryGetValue(player, out v) && v.Shown && !v.PartStack.IsEmpty ? v.Held.text : "";
        }

        /// <summary>The model of the part a player's cursor holds, null for none (tests).</summary>
        public GameObject HeldModel(int player)
        {
            View v;
            return _views.TryGetValue(player, out v) && v.Shown && v.Part != null ? v.Part : null;
        }

        /// <summary>Where a table point is on this table (a bench point goes to wherever that player's bench is seated here).</summary>
        public bool PointOf(TablePoint at, out Vector3 point)
        {
            return _world.FromTable(at, RoundWorld.CursorHeight, _bench.SeatOf, out point);
        }

        public void Show(IReadOnlyDictionary<int, Cursor> cursors, RunSession run, GameSession session, float unscaledDt)
        {
            foreach (var kv in cursors)
            {
                int player = kv.Key;
                if (player == session.LocalPlayer || player >= run.PlayerCount || run.Players[player].Left) continue;
                var c = kv.Value;
                Vector3 target;
                if (!PointOf(new TablePoint { Bench = c.Bench, X = c.X, Y = c.Y }, out target)) continue;
                View v;
                if (!_views.TryGetValue(player, out v)) _views[player] = v = Create(player, session.NameOf(player));
                if (!ReferenceEquals(c, v.Last))
                {
                    v.From = v.Last == null || !v.Shown ? target : Vector3.Lerp(v.From, v.To, Mathf.Clamp01(v.T / InterpolateSeconds));
                    v.To = target;
                    v.T = 0f;
                    v.Last = c;
                    var def = run.Catalog.Contains(c.Held) ? run.Catalog.Get(c.Held) : null;
                    Hold(v, def != null ? new PartStack(def, Mathf.Max(1, c.Stars)) : default(PartStack));
                }
                v.T += unscaledDt;
                Show(v, true);
                Place(v, Vector3.Lerp(v.From, v.To, Mathf.Clamp01(v.T / InterpolateSeconds)));
            }
            foreach (var kv in _views)
            {
                Cursor c;
                int player = kv.Key;
                bool live = player < run.PlayerCount && !run.Players[player].Left && cursors.TryGetValue(player, out c) && ReferenceEquals(c, kv.Value.Last);
                if (!live) Show(kv.Value, false);
            }
        }

        public void Hide()
        {
            foreach (var v in _views.Values) Show(v, false);
        }

        private void Place(View v, Vector3 at)
        {
            v.Mark.localPosition = at;
            if (v.Part != null)
            {
                float bob = Mathf.Sin(Time.unscaledTime * 3f + v.Mark.GetInstanceID()) * 0.03f;
                v.Part.transform.localPosition = at + new Vector3(0f, HoldOver + bob, 0f);
                v.Part.transform.localRotation = Quaternion.Euler(0f, Mathf.Sin(Time.unscaledTime * 1.7f) * 12f, 0f);
            }
            Vector2 local;
            if (RoundWorld.LocalOf(_camera, _root, at, out local))
            {
                v.Name.rectTransform.anchoredPosition = local + new Vector2(124f, -16f);
                v.Held.rectTransform.anchoredPosition = local + new Vector2(124f, -40f);
            }
        }

        private static void Show(View v, bool on)
        {
            if (v.Shown == on) return;
            v.Shown = on;
            v.Mark.gameObject.SetActive(on);
            v.Name.gameObject.SetActive(on);
            v.Held.gameObject.SetActive(on && !v.PartStack.IsEmpty);
            if (v.Part != null) v.Part.SetActive(on);
        }

        private void Hold(View v, PartStack part)
        {
            bool same = part.IsEmpty ? v.PartStack.IsEmpty : !v.PartStack.IsEmpty && part.Def == v.PartStack.Def && part.Stars == v.PartStack.Stars;
            if (same) return;
            v.PartStack = part;
            if (v.Part != null) Object.Destroy(v.Part);
            v.Part = null;
            v.Held.gameObject.SetActive(v.Shown && !part.IsEmpty);
            if (part.IsEmpty) return;
            v.Part = ToyKit.Part(part, _models);
            v.Part.name = "Held";
            v.Part.transform.localScale = Vector3.one * BeltView.PartScale;
            v.Part.SetActive(v.Shown);
            v.Held.SetIfChanged(Look.Part(part));
        }

        private View Create(int player, string name)
        {
            var color = Look.PlayerColor(player);
            var mark = ToyKit.Piece(_models, PrimitiveType.Cube, Vector3.zero, new Vector3(MarkSize, 0.012f, MarkSize), ToyKit.Mat(color, 0f, 0.3f), new Vector3(0f, 45f, 0f));
            mark.name = "Cursor " + (player + 1);
            mark.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var label = Ui.Label(_root, "Name " + (player + 1), name, Ui.Small - 4f, TextAlignmentOptions.TopLeft, color);
            label.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(220f, 30f));
            var held = Ui.Label(_root, "Held " + (player + 1), "", Ui.Small - 6f, TextAlignmentOptions.TopLeft, color);
            held.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(220f, 26f));
            var v = new View { Mark = mark.transform, Name = label, Held = held, Shown = true };
            Show(v, false);
            return v;
        }

        // ---------------------------------------------------------------- pings

        public int Pings { get { return _pings.Count; } }

        /// <summary>A ring spreading on the table at <paramref name="at"/> and a "!" over it, in <paramref name="color"/>.</summary>
        public void Ping(Vector3 at, Color color)
        {
            var ring = new SegmentRing(_models, "Ping", 20, RingRadius, 0.03f);
            ring.Set(color);
            ring.Root.localPosition = at + new Vector3(0f, 0.01f, 0f);
            var label = Ui.Label(_root, "Ping !", "!", Ui.H1, TextAlignmentOptions.Center, color);
            label.fontStyle = FontStyles.Bold;
            label.rectTransform.At(new Vector2(0.5f, 0.5f), new Vector2(60f, 80f));
            var mark = new PingMark { Ring = ring, Label = label, At = at };
            _pings.Add(mark);
            Over(mark, 0f);
        }

        /// <summary>Real time, so pings last as long at any game speed; they show in the fight too.</summary>
        public void TickPings(float unscaledDt)
        {
            for (int i = _pings.Count - 1; i >= 0; i--)
            {
                var m = _pings[i];
                if (!Over(m, unscaledDt)) continue;
                m.Ring.Destroy();
                Object.Destroy(m.Label.gameObject);
                _pings.RemoveAt(i);
            }
        }

        /// <summary>Moves a ping on by <paramref name="dt"/>; true once it is over.</summary>
        private bool Over(PingMark m, float dt)
        {
            m.Age += dt;
            if (m.Age >= PingSeconds) return true;
            float spread = Mathf.Repeat(m.Age, RingSeconds) / RingSeconds;
            float scale = Mathf.Lerp(1f, RingSpread, spread);
            m.Ring.Root.localScale = new Vector3(scale, 1f, scale);
            Vector2 local;
            if (RoundWorld.LocalOf(_camera, _root, m.At + new Vector3(0f, 0.35f, 0f), out local)) m.Label.rectTransform.anchoredPosition = local;
            m.Label.alpha = m.Age > PingSeconds - 0.4f ? (PingSeconds - m.Age) / 0.4f : 1f;
            return false;
        }
    }
}
