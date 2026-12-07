using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// The shared conveyor: parts ride from left to right and drop off the end. Positions are interpolated between
    /// Core ticks, so the belt moves smoothly at any frame rate. Shows the next part to come.
    /// </summary>
    public sealed class BeltView
    {
        public const float TileW = 150f;
        public const float TileH = 62f;

        private readonly Dictionary<int, Tile> _parts = new Dictionary<int, Tile>();
        private readonly RectTransform _track;
        private readonly TMP_Text _next;

        public BeltView(RectTransform parent, float top, float height, float margin)
        {
            Root = Ui.Rect(parent, "Belt");
            Root.anchorMin = new Vector2(0f, 1f);
            Root.anchorMax = new Vector2(1f, 1f);
            Root.pivot = new Vector2(0.5f, 1f);
            Root.offsetMin = new Vector2(margin, -top - height);
            Root.offsetMax = new Vector2(-margin, -top);
            _track = Ui.Panel(Root, "Track", Look.Belt).rectTransform.Stretch();
            _next = Ui.Label(Root, "Next", "", Ui.Small, TextAlignmentOptions.BottomLeft, Ui.TextDim);
            _next.rectTransform.At(new Vector2(0f, 1f), new Vector2(700f, 34f), new Vector2(4f, 38f));
        }

        public RectTransform Root { get; private set; }
        public int Count { get { return _parts.Count; } }
        public string NextText { get { return _next.text; } }

        public RectTransform PartTile(int instanceId)
        {
            Tile tile;
            return _parts.TryGetValue(instanceId, out tile) ? tile.Root : null;
        }

        /// <summary><paramref name="tickFraction"/>: how far the clock is into the next tick (0..1).</summary>
        public void Show(RunSession run, float tickFraction) { Show(run, tickFraction, null); }

        /// <summary><paramref name="taken"/>: parts the local player has grabbed and the run does not know yet (not drawn).</summary>
        public void Show(RunSession run, float tickFraction, System.Func<int, bool> taken)
        {
            var belt = run.Config.Belt;
            float travel = Mathf.Max(1f, _track.rect.width - TileW);
            var seen = new HashSet<int>();
            foreach (var part in run.Belt)
            {
                if (taken != null && taken(part.InstanceId)) continue;
                seen.Add(part.InstanceId);
                Tile tile;
                if (!_parts.TryGetValue(part.InstanceId, out tile))
                {
                    tile = new Tile(_track, "Part " + part.InstanceId);
                    tile.Set(Look.Part(part.Stack), Look.Tile, Look.Family(part.Def.Family));
                    _parts.Add(part.InstanceId, tile);
                }
                float x = Mathf.Min(belt.Length, part.X + belt.SpeedPerTick * tickFraction) / belt.Length * travel;
                tile.Root.At(new Vector2(0f, 0.5f), new Vector2(TileW, TileH), new Vector2(x, 0f));
            }
            RemoveExcept(seen);
            _next.SetIfChanged(Strings.Format("belt.next", Look.Part(run.Upcoming)));
        }

        public void Clear()
        {
            RemoveExcept(new HashSet<int>());
            _next.SetIfChanged("");
        }

        /// <summary>The belt part under a screen point, or 0.</summary>
        public int PartAt(Vector2 screen, Camera camera)
        {
            foreach (var kv in _parts)
                if (RectTransformUtility.RectangleContainsScreenPoint(kv.Value.Root, screen, camera)) return kv.Key;
            return 0;
        }

        private void RemoveExcept(HashSet<int> keep)
        {
            var gone = new List<int>();
            foreach (var id in _parts.Keys) if (!keep.Contains(id)) gone.Add(id);
            foreach (var id in gone)
            {
                _parts[id].Destroy();
                _parts.Remove(id);
            }
        }
    }
}
