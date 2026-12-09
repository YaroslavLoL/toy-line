using System.Collections.Generic;
using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// The team's toys on the arena in Build: they stand in their start formation (<see cref="RunSession.Lineup"/>:
    /// heroes in front, helpers behind, player groups top to bottom) as 3D models on bases in their owner's colour, at
    /// the table's toy scale (<see cref="RoundWorld.ToyScale"/>, a hero 15% bigger, as in the fight), and screen points
    /// are picked through the table's plane, a toy by its shape. The fight itself is <see cref="ArenaView"/>'s (M1.5-A5).
    /// </summary>
    public sealed class TableView
    {
        private sealed class ToyModel
        {
            public GameObject Go;
            public PartStack Head;
            public PartStack Body;
            public PartStack Tool;
            public Color Color;
            public bool Hero;
            public int X = int.MinValue;
            public int Y = int.MinValue;
            /// <summary>The model's bounds around its origin; add its position for the world bounds.</summary>
            public Bounds Local;

            public Bounds World
            {
                get { var b = Local; b.center += Go.transform.position; return b; }
            }
        }

        private readonly RoundWorld _world;
        private readonly Transform _models;
        private readonly Dictionary<int, ToyModel> _toys = new Dictionary<int, ToyModel>();

        public TableView(RoundWorld world)
        {
            _world = world;
            _models = new GameObject("Toys").transform;
            _models.SetParent(world.Root, false);
        }

        public int ToysShown { get { int n = 0; foreach (var t in _toys.Values) if (t.Go.activeSelf) n++; return n; } }

        public bool ShowsToy(int toyId)
        {
            ToyModel model;
            return _toys.TryGetValue(toyId, out model) && model.Go.activeSelf;
        }

        /// <summary>The model of a toy on the board, null if it is not shown (tests).</summary>
        public GameObject ToyModelOf(int toyId)
        {
            ToyModel model;
            return _toys.TryGetValue(toyId, out model) && model.Go.activeSelf ? model.Go : null;
        }

        /// <summary>The arena point (mils) under a screen point: where the pointer meets the table.</summary>
        public bool ArenaAt(Vector2 screen, Camera camera, out int x, out int y)
        {
            x = y = -1;
            Vector3 point;
            return RoundWorld.OnPlane(camera.ScreenPointToRay(screen), 0f, out point) && _world.ArenaOf(point, out x, out y);
        }

        /// <summary>The toy whose model is under a screen point (the nearest), or −1; <paramref name="except"/> is skipped.</summary>
        public int ToyAt(Vector2 screen, Camera camera, int except = -1)
        {
            var ray = camera.ScreenPointToRay(screen);
            int best = -1;
            float nearest = float.MaxValue;
            foreach (var kv in _toys)
            {
                if (kv.Key == except || !kv.Value.Go.activeSelf) continue;
                float distance;
                if (kv.Value.World.IntersectRay(ray, out distance) && distance < nearest)
                {
                    nearest = distance;
                    best = kv.Key;
                }
            }
            return best;
        }

        /// <summary>Screen point of an arena point on the table, for tests.</summary>
        public Vector2 ArenaCenter(int x, int y, Camera camera) { return RoundWorld.ScreenOf(camera, _world.ArenaPoint(x, y)); }

        public Vector3 ArenaPoint(int x, int y) { return _world.ArenaPoint(x, y); }

        // ---------------------------------------------------------------- Build

        /// <summary>Shows the run's toys where they will start the fight; <paramref name="hiddenToy"/> (a toy being dragged) is left out.</summary>
        public void ShowToys(RunSession run, int hiddenToy = -1)
        {
            var seen = new HashSet<int>();
            foreach (var spot in run.Lineup())
            {
                var toy = spot.Toy;
                if (toy == null) continue;
                seen.Add(toy.ToyId);
                var color = OwnerColor(run, toy.Owner);
                ToyModel model;
                if (!_toys.TryGetValue(toy.ToyId, out model) || !Same(model, toy.Parts, color) || model.Hero != spot.Hero)
                {
                    if (model != null) Object.Destroy(model.Go);
                    model = Build(toy.Parts, color, spot.Hero);
                    model.Go.name = "Toy " + toy.ToyId;
                    _toys[toy.ToyId] = model;
                }
                if (model.X != spot.X || model.Y != spot.Y)
                {
                    model.X = spot.X;
                    model.Y = spot.Y;
                    model.Go.transform.localPosition = _world.ArenaPoint(spot.X, spot.Y);
                }
                bool visible = toy.ToyId != hiddenToy;
                if (model.Go.activeSelf != visible) model.Go.SetActive(visible);
            }
            var gone = new List<int>();
            foreach (var id in _toys.Keys) if (!seen.Contains(id)) gone.Add(id);
            foreach (var id in gone)
            {
                Object.Destroy(_toys[id].Go);
                _toys.Remove(id);
            }
        }

        /// <summary>A toy's base: its owner's colour, grey once they left.</summary>
        public static Color OwnerColor(RunSession run, int owner)
        {
            return owner < run.PlayerCount && run.Players[owner].Left ? Look.Left : Look.PlayerColor(owner);
        }

        public void HideToys()
        {
            foreach (var model in _toys.Values)
                if (model.Go.activeSelf) model.Go.SetActive(false);
        }

        private ToyModel Build(ToyBlueprint parts, Color color, bool hero)
        {
            var go = ToyKit.Toy(parts, color, _models);
            go.transform.localScale = Vector3.one * _world.ToyScale * (hero ? ArenaView.HeroScale : 1f);
            var local = ToyKit.Bounds(go);
            local.center -= go.transform.position;
            // A little wider than the model: easier to point at, still clear of its neighbours (a formation step apart).
            local.size = new Vector3(Mathf.Max(local.size.x, 0.7f), local.size.y, Mathf.Max(local.size.z, 0.7f));
            return new ToyModel { Go = go, Head = parts.Head, Body = parts.Body, Tool = parts.Tool, Color = color, Hero = hero, Local = local };
        }

        private static bool Same(ToyModel m, ToyBlueprint parts, Color color)
        {
            return Same(m.Head, parts.Head) && Same(m.Body, parts.Body) && Same(m.Tool, parts.Tool) && m.Color == color;
        }

        private static bool Same(PartStack a, PartStack b) { return a.Def == b.Def && a.Stars == b.Stars; }
    }
}
