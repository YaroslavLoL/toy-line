using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// The 12×6 board. In Build the team's toys stand on it as 3D models on bases in their owner's colour, and screen
    /// points are picked through the table's plane, a toy by its shape first (so pointing at a tall toy's head still
    /// picks that toy). In Battle, until M1.5-D4, the units of a <see cref="BattleReplay"/> are the M0 tiles drawn over
    /// their 3D cells, moving between cells with interpolation, flashing white when hit, with damage numbers, falling
    /// off the table when they die.
    /// </summary>
    public sealed class TableView
    {
        public static readonly Vector2 TileSize = new Vector2(112f, 76f);
        private const float FloaterSeconds = 0.8f;
        private const float FlashSeconds = 0.15f;
        private const float DeathSeconds = 0.6f;
        private const float TeleportSeconds = 0.15f;

        private sealed class ToyModel
        {
            public GameObject Go;
            public PartStack Head;
            public PartStack Body;
            public PartStack Tool;
            public Color Color;
            public int X = -1;
            public int Y = -1;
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
            public float MoveTime;
            public float MoveDuration;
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
        private readonly int _ticksPerSecond;
        private readonly Transform _models;
        private readonly RectTransform _pieces;
        private readonly RectTransform _effects;
        private readonly Dictionary<int, ToyModel> _toys = new Dictionary<int, ToyModel>();
        private readonly List<UnitView> _units = new List<UnitView>();
        private readonly List<Floater> _floaters = new List<Floater>();

        public TableView(RectTransform parent, RoundWorld world, Camera camera, int ticksPerSecond)
        {
            _world = world;
            _camera = camera;
            _ticksPerSecond = ticksPerSecond;
            _models = new GameObject("Toys").transform;
            _models.SetParent(world.Root, false);
            Root = Ui.Rect(parent, "Battle").Stretch();
            _pieces = Ui.Rect(Root, "Pieces").Stretch();
            _effects = Ui.Rect(Root, "Effects").Stretch();
        }

        /// <summary>The battle's UI layer (until M1.5-D4).</summary>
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

        /// <summary>The cell under a screen point: where the pointer meets the table.</summary>
        public bool CellAt(Vector2 screen, Camera camera, out int x, out int y)
        {
            x = y = -1;
            Vector3 point;
            return RoundWorld.OnPlane(camera.ScreenPointToRay(screen), 0f, out point) && _world.CellOf(point, out x, out y);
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

        /// <summary>Where a toy let go at a screen point goes: the cell of the toy pointed at, else the cell under the pointer.</summary>
        public bool TargetCell(Vector2 screen, Camera camera, int movingToy, out int x, out int y)
        {
            int other = ToyAt(screen, camera, movingToy);
            if (other >= 0)
            {
                x = _toys[other].X;
                y = _toys[other].Y;
                return true;
            }
            return CellAt(screen, camera, out x, out y);
        }

        /// <summary>Screen point of a cell's middle on the table, for tests.</summary>
        public Vector2 CellCenter(int x, int y, Camera camera) { return RoundWorld.ScreenOf(camera, _world.CellPoint(x, y)); }

        public Vector3 CellPoint(int x, int y) { return _world.CellPoint(x, y); }

        // ---------------------------------------------------------------- Build

        /// <summary>Shows the run's toys; <paramref name="hiddenToy"/> (a toy being dragged) is left out.</summary>
        public void ShowToys(RunSession run, int me, int hiddenToy)
        {
            if (_units.Count > 0) ClearBattle();
            var seen = new HashSet<int>();
            foreach (var toy in run.Toys)
            {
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
                if (model.X != toy.X || model.Y != toy.Y)
                {
                    model.X = toy.X;
                    model.Y = toy.Y;
                    model.Go.transform.localPosition = _world.CellPoint(toy.X, toy.Y);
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
            // A little wider than the model: easier to point at, still inside its cell.
            local.size = new Vector3(Mathf.Max(local.size.x, 0.8f), local.size.y, Mathf.Max(local.size.z, 0.8f));
            return new ToyModel { Go = go, Head = parts.Head, Body = parts.Body, Tool = parts.Tool, Color = color, Local = local };
        }

        private static bool Same(ToyModel m, ToyBlueprint parts, Color color)
        {
            return Same(m.Head, parts.Head) && Same(m.Body, parts.Body) && Same(m.Tool, parts.Tool) && m.Color == color;
        }

        private static bool Same(PartStack a, PartStack b) { return a.Def == b.Def && a.Stars == b.Stars; }

        // ---------------------------------------------------------------- Battle

        public void ShowBattle(BattleReplay replay, RunSession run)
        {
            HideToys();
            ClearBattle();
            foreach (var u in replay.Units)
            {
                var tile = new Tile(_pieces, "Unit " + u.Id, hpBar: true, maxFont: u.Boss != null ? 20f : 16f);
                var back = UnitBack(u, replay.Report, run);
                var toy = u.Side == Side.Team && run != null ? run.FindToy(u.SourceId) : null;
                tile.Set(UnitText(u, replay.Report, run), back, u.Side == Side.Enemy ? Look.Enemy : toy != null ? OwnerColor(run, toy.Owner) : Look.Player);
                var view = new UnitView
                {
                    Tile = tile,
                    Back = back,
                    Group = tile.Root.gameObject.AddComponent<CanvasGroup>(),
                    From = new Vector2(u.X, u.Y),
                    To = new Vector2(u.X, u.Y),
                };
                Place(view, view.To);
                tile.SetHp(1f, u.Side == Side.Team ? Look.HpTeam : Look.HpEnemy);
                _units.Add(view);
            }
        }

        public void OnEvent(BattleEvent e, BattleReplay replay)
        {
            switch (e.Type)
            {
                case BattleEventType.Move:
                case BattleEventType.Teleport:
                {
                    var view = _units[e.Unit];
                    view.From = Current(view);
                    view.To = new Vector2(e.X, e.Y);
                    view.MoveTime = 0f;
                    view.MoveDuration = e.Type == BattleEventType.Teleport
                        ? TeleportSeconds
                        : Mathf.Max(0.05f, replay.Units[e.Unit].Stats.MoveTicks / (float)_ticksPerSecond);
                    break;
                }
                case BattleEventType.Attack:
                    _units[e.Target].Flash = FlashSeconds;
                    Float(_units[e.Target], "-" + e.Amount, Color.white);
                    break;
                case BattleEventType.Heal:
                    Float(_units[e.Target], "+" + e.Amount, Look.HpTeam);
                    break;
                case BattleEventType.Death:
                    _units[e.Unit].Death = 0f;
                    break;
            }
        }

        /// <summary>Advances the animations by <paramref name="dt"/> seconds of battle time.</summary>
        public void Animate(float dt, BattleReplay replay)
        {
            for (int i = 0; i < _units.Count; i++)
            {
                var view = _units[i];
                var unit = replay.Units[i];
                if (view.MoveTime < view.MoveDuration) view.MoveTime += dt;
                Place(view, Current(view));
                view.Tile.SetHp(unit.Stats.MaxHp > 0 ? unit.Hp / (float)unit.Stats.MaxHp : 0f, unit.Side == Side.Team ? Look.HpTeam : Look.HpEnemy);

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

                if (view.Death >= 0f)
                {
                    view.Death += dt;
                    float k = Mathf.Clamp01(view.Death / DeathSeconds);
                    view.Group.alpha = 1f - k;
                    view.Tile.Root.anchoredPosition += new Vector2(0f, -140f * k * k);
                    view.Tile.Root.localRotation = Quaternion.Euler(0f, 0f, (unit.Side == Side.Team ? 1f : -1f) * 35f * k);
                    if (k >= 1f) view.Tile.Visible = false;
                }
            }
            UpdateFloaters(dt);
        }

        public bool IsUnitVisible(int unitId) { return unitId < _units.Count && _units[unitId].Tile.Visible; }

        /// <summary>The cell a unit is at or moving to.</summary>
        public Vector2 UnitCell(int unitId) { return _units[unitId].To; }

        public void ClearBattle()
        {
            foreach (var view in _units) view.Tile.Destroy();
            _units.Clear();
            foreach (var f in _floaters) Object.Destroy(f.Label.gameObject);
            _floaters.Clear();
        }

        private static Vector2 Current(UnitView view)
        {
            if (view.MoveDuration <= 0f) return view.To;
            return Vector2.Lerp(view.From, view.To, Mathf.Clamp01(view.MoveTime / view.MoveDuration));
        }

        /// <summary>The tile over the middle of its 3D cell (between two cells while moving).</summary>
        private void Place(UnitView view, Vector2 cell)
        {
            Vector2 local;
            RoundWorld.LocalOf(_camera, Root, _world.CellPoint(cell.x, cell.y), out local);
            view.Tile.Root.At(Ui.Center, TileSize, local);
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

        private static string UnitText(BattleReplay.Unit u, BattleReport report, RunSession run)
        {
            if (u.Boss != null) return u.Boss.Name + "\n" + Strings.Get("unit.boss");
            var blueprint = Blueprint(u, report, run);
            return blueprint != null ? Look.Toy(blueprint) : u.Label;
        }

        private static Color UnitBack(BattleReplay.Unit u, BattleReport report, RunSession run)
        {
            if (u.Boss != null) return Color.Lerp(Look.Tile, Look.Enemy, 0.35f);
            var blueprint = Blueprint(u, report, run);
            return blueprint != null ? Look.ToyBack(blueprint) : Look.Tile;
        }

        /// <summary>Team units come from the run's toys (by toy id), enemies from the army's toys (by generation index).</summary>
        private static ToyBlueprint Blueprint(BattleReplay.Unit u, BattleReport report, RunSession run)
        {
            if (u.Side == Side.Enemy)
                return u.SourceId >= 0 && u.SourceId < report.Army.Toys.Count ? report.Army.Toys[u.SourceId] : null;
            var toy = run != null ? run.FindToy(u.SourceId) : null;
            return toy != null ? toy.Parts : null;
        }
    }
}
