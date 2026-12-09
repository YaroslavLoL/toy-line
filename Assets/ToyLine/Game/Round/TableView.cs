using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// The arena mat. In Build the team's toys stand in their start formation (<see cref="RunSession.Lineup"/>: heroes
    /// in front, helpers behind, player groups top to bottom) as 3D models on bases in their owner's colour, and screen
    /// points are picked through the table's plane, a toy by its shape. In the fight, until M1.5-A5 brings the arena in
    /// 3D, every fighter of <see cref="RunSession.Fight"/> is an M0 tile over its arena point, moving between ticks
    /// with interpolation, flashing white when hit, with damage numbers, falling off the table when it is out.
    /// </summary>
    public sealed class TableView
    {
        public static readonly Vector2 TileSize = new Vector2(96f, 64f);
        private const float FloaterSeconds = 0.8f;
        private const float FlashSeconds = 0.15f;
        private const float DeathSeconds = 0.6f;

        private sealed class ToyModel
        {
            public GameObject Go;
            public PartStack Head;
            public PartStack Body;
            public PartStack Tool;
            public Color Color;
            public int X = int.MinValue;
            public int Y = int.MinValue;
            /// <summary>The model's bounds around its origin; add its position for the world bounds.</summary>
            public Bounds Local;

            public Bounds World
            {
                get { var b = Local; b.center += Go.transform.position; return b; }
            }
        }

        private sealed class UnitView
        {
            public Tile Tile;
            public CanvasGroup Group;
            public Vector2 From;
            public Vector2 To;
            public int Hp;
            public float Flash;
            public float Death = -1f;
            public Color Back;
        }

        private sealed class Floater
        {
            public TextMeshProUGUI Label;
            public Vector2 Start;
            public float Age;
        }

        private readonly RoundWorld _world;
        private readonly Camera _camera;
        private ArenaSim _fight;
        private int _fightTick = -1;
        private readonly Transform _models;
        private readonly RectTransform _pieces;
        private readonly RectTransform _effects;
        private readonly Dictionary<int, ToyModel> _toys = new Dictionary<int, ToyModel>();
        private readonly List<UnitView> _units = new List<UnitView>();
        private readonly List<Floater> _floaters = new List<Floater>();

        public TableView(RectTransform parent, RoundWorld world, Camera camera)
        {
            _world = world;
            _camera = camera;
            _models = new GameObject("Toys").transform;
            _models.SetParent(world.Root, false);
            Root = Ui.Rect(parent, "Battle").Stretch();
            _pieces = Ui.Rect(Root, "Pieces").Stretch();
            _effects = Ui.Rect(Root, "Effects").Stretch();
        }

        /// <summary>The fight's UI layer (until M1.5-A5).</summary>
        public RectTransform Root { get; private set; }
        public int ToysShown { get { int n = 0; foreach (var t in _toys.Values) if (t.Go.activeSelf) n++; return n; } }
        public int UnitTiles { get { return _units.Count; } }
        public int Floaters { get { return _floaters.Count; } }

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
            if (_units.Count > 0) ClearBattle();
            var seen = new HashSet<int>();
            foreach (var spot in run.Lineup())
            {
                var toy = spot.Toy;
                if (toy == null) continue;
                seen.Add(toy.ToyId);
                var color = OwnerColor(run, toy.Owner);
                ToyModel model;
                if (!_toys.TryGetValue(toy.ToyId, out model) || !Same(model, toy.Parts, color))
                {
                    if (model != null) Object.Destroy(model.Go);
                    model = Build(toy.Parts, color);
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

        private ToyModel Build(ToyBlueprint parts, Color color)
        {
            var go = ToyKit.Toy(parts, color, _models);
            var local = ToyKit.Bounds(go);
            local.center -= go.transform.position;
            // A little wider than the model: easier to point at, still clear of its neighbours.
            local.size = new Vector3(Mathf.Max(local.size.x, 0.8f), local.size.y, Mathf.Max(local.size.z, 0.8f));
            return new ToyModel { Go = go, Head = parts.Head, Body = parts.Body, Tool = parts.Tool, Color = color, Local = local };
        }

        private static bool Same(ToyModel m, ToyBlueprint parts, Color color)
        {
            return Same(m.Head, parts.Head) && Same(m.Body, parts.Body) && Same(m.Tool, parts.Tool) && m.Color == color;
        }

        private static bool Same(PartStack a, PartStack b) { return a.Def == b.Def && a.Stars == b.Stars; }

        // ---------------------------------------------------------------- the fight

        /// <summary>
        /// Shows <paramref name="run"/>'s fight: tiles for its fighters the first time, then where they are, with
        /// <paramref name="tickFraction"/> of the way from the last tick's spot to this tick's. <paramref name="dt"/>
        /// runs the flashes, numbers and falls.
        /// </summary>
        public void ShowFight(RunSession run, float tickFraction, float dt)
        {
            var fight = run.Fight;
            if (fight == null) return;
            if (fight != _fight) StartFight(run);
            bool ticked = fight.Tick != _fightTick;
            _fightTick = fight.Tick;
            for (int i = 0; i < _units.Count; i++)
            {
                var view = _units[i];
                var f = fight.Fighters[i];
                var at = new Vector2(f.X, f.Y);
                if (ticked)
                {
                    view.From = view.To;
                    view.To = at;
                }
                Place(view, Vector2.Lerp(view.From, view.To, run.Phase == Phase.Battle ? Mathf.Clamp01(tickFraction) : 1f));
                if (f.Hp < view.Hp)
                {
                    view.Flash = FlashSeconds;
                    Float(view, "-" + (view.Hp - f.Hp), Color.white);
                }
                else if (f.Hp > view.Hp && view.Hp > 0)
                {
                    Float(view, "+" + (f.Hp - view.Hp), Look.HpTeam);
                }
                view.Hp = f.Hp;
                view.Tile.SetHp(f.Stats.MaxHp > 0 ? f.Hp / (float)f.Stats.MaxHp : 0f, f.Side == Side.Team ? Look.HpTeam : Look.HpEnemy);

                var back = view.Back;
                if (view.Flash > 0f)
                {
                    view.Flash -= dt;
                    view.Tile.Back.color = Color.Lerp(back, Color.white, Mathf.Clamp01(view.Flash / FlashSeconds));
                }
                else if (view.Tile.Back.color != back)
                {
                    view.Tile.Back.color = back;
                }

                bool out_ = f.Hp <= 0 && !f.Down;
                if (out_ && view.Death < 0f) view.Death = 0f;
                if (view.Death >= 0f)
                {
                    view.Death += dt;
                    float k = Mathf.Clamp01(view.Death / DeathSeconds);
                    view.Group.alpha = 1f - k;
                    view.Tile.Root.anchoredPosition += new Vector2(0f, -140f * k * k);
                    view.Tile.Root.localRotation = Quaternion.Euler(0f, 0f, (f.Side == Side.Team ? 1f : -1f) * 35f * k);
                    if (k >= 1f) view.Tile.Visible = false;
                }
                else
                {
                    view.Group.alpha = f.Down ? 0.5f : 1f;
                }
            }
            UpdateFloaters(dt);
        }

        private void StartFight(RunSession run)
        {
            HideToys();
            ClearBattle();
            _fight = run.Fight;
            _fightTick = -1;
            foreach (var f in _fight.Fighters)
            {
                var tile = new Tile(_pieces, "Unit " + f.Id, hpBar: true, maxFont: f.Boss != null ? 18f : 14f);
                var back = UnitBack(f, run);
                tile.Set(UnitText(f, run), back, f.Side == Side.Enemy ? Look.Enemy : OwnerColor(run, f.Owner));
                var at = new Vector2(f.X, f.Y);
                var view = new UnitView
                {
                    Tile = tile,
                    Back = back,
                    Group = tile.Root.gameObject.AddComponent<CanvasGroup>(),
                    From = at,
                    To = at,
                    Hp = f.Hp,
                };
                tile.Root.At(Ui.Center, TileSize, Vector2.zero);
                Place(view, at);
                tile.SetHp(1f, f.Side == Side.Team ? Look.HpTeam : Look.HpEnemy);
                _units.Add(view);
            }
        }

        /// <summary>A fighter is on screen while it is in the fight (downed heroes too, faded).</summary>
        public bool IsUnitVisible(int fighterId) { return fighterId < _units.Count && _units[fighterId].Tile.Visible && _units[fighterId].Death < 0f; }

        /// <summary>The arena point a fighter's tile is moving to.</summary>
        public Vector2 UnitPoint(int fighterId) { return _units[fighterId].To; }

        public void ClearBattle()
        {
            foreach (var view in _units) view.Tile.Destroy();
            _units.Clear();
            foreach (var f in _floaters) Object.Destroy(f.Label.gameObject);
            _floaters.Clear();
            _fight = null;
            _fightTick = -1;
        }

        /// <summary>The tile over its arena point.</summary>
        private void Place(UnitView view, Vector2 point)
        {
            Vector2 local;
            // No answer for a frame (the camera just changed its target, as a screenshot does): the tile stays put
            // rather than jumping to the middle of the screen.
            if (RoundWorld.LocalOf(_camera, Root, _world.ArenaPoint(point.x, point.y), out local)) view.Tile.Root.At(Ui.Center, TileSize, local);
        }

        /// <summary>Where a fighter's tile is on screen, in pixels, for tests.</summary>
        public Vector2 UnitScreenPoint(int fighterId)
        {
            return RectTransformUtility.WorldToScreenPoint(_camera, _units[fighterId].Tile.Root.position);
        }

        private void Float(UnitView view, string text, Color color)
        {
            var label = Ui.Label(_effects, "Floater", text, Ui.Body, TextAlignmentOptions.Center, color);
            label.fontStyle = FontStyles.Bold;
            var start = view.Tile.Root.anchoredPosition + new Vector2(0f, TileSize.y * 0.3f);
            label.rectTransform.At(Ui.Center, new Vector2(120f, 40f), start);
            _floaters.Add(new Floater { Label = label, Start = label.rectTransform.anchoredPosition });
        }

        private void UpdateFloaters(float dt)
        {
            for (int i = _floaters.Count - 1; i >= 0; i--)
            {
                var f = _floaters[i];
                f.Age += dt;
                float k = f.Age / FloaterSeconds;
                if (k >= 1f)
                {
                    Object.Destroy(f.Label.gameObject);
                    _floaters.RemoveAt(i);
                    continue;
                }
                f.Label.rectTransform.anchoredPosition = f.Start + new Vector2(0f, 40f * k);
                f.Label.alpha = 1f - k * k;
            }
        }

        private static string UnitText(Fighter f, RunSession run)
        {
            if (f.Boss != null) return f.Boss.Name + "\n" + Strings.Get("unit.boss");
            var blueprint = Blueprint(f, run);
            string text = blueprint != null ? Look.Toy(blueprint) : f.Label;
            return f.Hero ? Strings.Get("unit.hero") + "\n" + text : text;
        }

        private static Color UnitBack(Fighter f, RunSession run)
        {
            if (f.Boss != null) return Color.Lerp(Look.Tile, Look.Enemy, 0.35f);
            var blueprint = Blueprint(f, run);
            return blueprint != null ? Look.ToyBack(blueprint) : Look.Tile;
        }

        /// <summary>Team fighters come from the run's toys (by toy id), enemies from the army's toys (by generation index).</summary>
        private static ToyBlueprint Blueprint(Fighter f, RunSession run)
        {
            if (f.Side == Side.Enemy)
                return run.Army != null && f.Boss == null && f.SourceId >= 0 && f.SourceId < run.Army.Toys.Count ? run.Army.Toys[f.SourceId] : null;
            var toy = f.SourceId > 0 ? run.FindToy(f.SourceId) : null;
            return toy != null ? toy.Parts : null;
        }
    }
}
