using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// The shared conveyor in 3D: part models ride from left to right on the belt and drop off the end, and the belt's
    /// ribs move with them. Positions are interpolated between Core ticks, so the belt moves smoothly at any frame
    /// rate. The next part to come waits on the hopper at the left end, named under it.
    /// </summary>
    public sealed class BeltView
    {
        /// <summary>Parts on the belt are drawn a little larger than in a toy, so they read from across the table.</summary>
        public const float PartScale = 1.15f;
        private const float RibSpacing = 0.45f;

        private sealed class PartModel
        {
            public GameObject Go;
            public Bounds Local;

            public Bounds World
            {
                get { var b = Local; b.center += Go.transform.position; return b; }
            }
        }

        private readonly RoundWorld _world;
        private readonly Camera _camera;
        private readonly RectTransform _ui;
        private readonly Transform _root;
        private readonly Dictionary<int, PartModel> _parts = new Dictionary<int, PartModel>();
        private readonly List<Transform> _ribs = new List<Transform>();
        private readonly TextMeshProUGUI _next;
        private GameObject _nextModel;
        private PartStack _nextStack;

        public BeltView(RectTransform ui, RoundWorld world, Camera camera)
        {
            _world = world;
            _camera = camera;
            _ui = ui;
            _root = new GameObject("Belt parts").transform;
            _root.SetParent(world.Root, false);
            var ribs = new GameObject("Ribs").transform;
            ribs.SetParent(world.Root, false);
            var rib = ToyKit.Mat(new Color32(62, 64, 72, 255), 0f, 0.35f);
            int count = Mathf.FloorToInt((world.BeltEnd - world.BeltStart) / RibSpacing);
            for (int i = 0; i < count; i++)
                _ribs.Add(ToyKit.Piece(ribs, PrimitiveType.Cube, Vector3.zero, new Vector3(0.05f, 0.008f, RoundWorld.BeltDepth - 0.08f), rib).transform);
            _next = Ui.Label(ui, "Next", "", Ui.Small, TextAlignmentOptions.Top, Ui.TextDim);
            _next.rectTransform.At(Ui.Center, new Vector2(320f, 34f));
            _next.textWrappingMode = TextWrappingModes.NoWrap;
        }

        public int Count { get { return _parts.Count; } }
        public string NextText { get { return _next.text; } }

        public bool Shows(int instanceId) { return _parts.ContainsKey(instanceId); }

        /// <summary>Screen point of a belt part's middle, for tests.</summary>
        public Vector2 PartPoint(int instanceId, Camera camera) { return RoundWorld.ScreenOf(camera, _parts[instanceId].World.center); }

        /// <summary>The space a belt part takes (world), for the outline under the pointer.</summary>
        public Bounds PartBounds(int instanceId) { return _parts[instanceId].World; }

        /// <summary><paramref name="tickFraction"/>: how far the clock is into the next tick (0..1).</summary>
        public void Show(RunSession run, float tickFraction) { Show(run, tickFraction, null); }

        /// <summary><paramref name="taken"/>: parts the local player has grabbed and the run does not know yet (not drawn).</summary>
        public void Show(RunSession run, float tickFraction, System.Func<int, bool> taken)
        {
            var belt = run.Config.Belt;
            var seen = new HashSet<int>();
            foreach (var part in run.Belt)
            {
                if (taken != null && taken(part.InstanceId)) continue;
                seen.Add(part.InstanceId);
                PartModel model;
                if (!_parts.TryGetValue(part.InstanceId, out model))
                {
                    model = Build(part.Stack);
                    model.Go.name = "Part " + part.InstanceId;
                    _parts.Add(part.InstanceId, model);
                }
                float along = Mathf.Min(belt.Length, part.X + belt.SpeedPerTick * tickFraction) / belt.Length;
                model.Go.transform.localPosition = _world.BeltPoint(along);
            }
            RemoveExcept(seen);

            float length = _world.BeltEnd - _world.BeltStart;
            float travelled = (run.BuildTick + tickFraction) * belt.SpeedPerTick / belt.Length * (length - 0.7f);
            for (int i = 0; i < _ribs.Count; i++)
                _ribs[i].localPosition = new Vector3(_world.BeltStart + Mathf.Repeat(travelled + i * RibSpacing, _ribs.Count * RibSpacing) + 0.1f, RoundWorld.BeltTop + 0.004f, _world.BeltZ);

            ShowNext(run.Upcoming);
        }

        public void Clear()
        {
            RemoveExcept(new HashSet<int>());
            ShowNext(default(PartStack));
        }

        /// <summary>
        /// The belt part under a screen point, or 0. With four players parts ride closer together than their pick boxes
        /// are wide, so of the boxes the pointer is in, the part whose middle is nearest the pointer wins.
        /// </summary>
        public int PartAt(Vector2 screen, Camera camera)
        {
            var ray = camera.ScreenPointToRay(screen);
            int best = 0;
            float nearest = float.MaxValue;
            foreach (var kv in _parts)
            {
                var b = kv.Value.World;
                Vector3 point;
                if (!b.IntersectRay(ray) || !RoundWorld.OnPlane(ray, b.center.y, out point)) continue;
                float off = Mathf.Abs(point.x - b.center.x);
                if (off < nearest)
                {
                    nearest = off;
                    best = kv.Key;
                }
            }
            return best;
        }

        private PartModel Build(PartStack stack)
        {
            var go = ToyKit.Part(stack, _root);
            go.transform.localScale = Vector3.one * PartScale;
            var local = ToyKit.Bounds(go);
            local.center -= go.transform.position;
            // Easy to point at: the whole width of the belt, a hand's width along it.
            local.size = new Vector3(Mathf.Max(local.size.x, 0.6f), Mathf.Max(local.size.y, 0.4f), RoundWorld.BeltDepth);
            local.center = new Vector3(local.center.x, local.size.y * 0.5f, 0f);
            return new PartModel { Go = go, Local = local };
        }

        private void ShowNext(PartStack upcoming)
        {
            if (upcoming.Def != _nextStack.Def || upcoming.Stars != _nextStack.Stars || (_nextModel == null) != upcoming.IsEmpty)
            {
                if (_nextModel != null) Object.Destroy(_nextModel);
                _nextModel = null;
                _nextStack = upcoming;
                if (!upcoming.IsEmpty)
                {
                    _nextModel = ToyKit.Part(upcoming, _root);
                    _nextModel.name = "Next";
                    _nextModel.transform.localPosition = _world.HopperPoint;
                }
            }
            _next.SetIfChanged(upcoming.IsEmpty ? "" : Strings.Format("belt.next", Look.Part(upcoming)));
            if (upcoming.IsEmpty) return;
            Vector2 local;
            var under = new Vector3(_world.HopperPoint.x, 0f, _world.BeltZ - RoundWorld.HopperSize * 0.5f - 0.12f);
            if (RoundWorld.LocalOf(_camera, _ui, under, out local)) _next.rectTransform.anchoredPosition = local + new Vector2(0f, -16f);
        }

        private void RemoveExcept(HashSet<int> keep)
        {
            var gone = new List<int>();
            foreach (var id in _parts.Keys) if (!keep.Contains(id)) gone.Add(id);
            foreach (var id in gone)
            {
                Object.Destroy(_parts[id].Go);
                _parts.Remove(id);
            }
        }
    }
}
