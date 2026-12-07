using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// The 12×6 table. In Build it shows the team's toys (bordered in their owner's color); in Battle the units of
    /// a <see cref="BattleReplay"/>, moving between cells with interpolation, flashing white when hit, with damage
    /// numbers, falling off the table when they die.
    /// </summary>
    public sealed class TableView
    {
        public const float CellW = 132f;
        public const float CellH = 86f;
        public const float Gap = 3f;
        private const float FloaterSeconds = 0.8f;
        private const float FlashSeconds = 0.15f;
        private const float DeathSeconds = 0.6f;
        private const float TeleportSeconds = 0.15f;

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

        private readonly int _cols;
        private readonly int _rows;
        private readonly int _ticksPerSecond;
        private readonly RectTransform _pieces;
        private readonly RectTransform _effects;
        private readonly Dictionary<int, Tile> _toys = new Dictionary<int, Tile>();
        private readonly List<UnitView> _units = new List<UnitView>();
        private readonly List<Floater> _floaters = new List<Floater>();

        public TableView(RectTransform parent, BoardConfig board, int ticksPerSecond, float top)
        {
            _cols = board.Columns;
            _rows = board.Rows;
            _ticksPerSecond = ticksPerSecond;
            Root = Ui.Rect(parent, "Table").At(new Vector2(0.5f, 1f), new Vector2(_cols * CellW, _rows * CellH), new Vector2(0f, -top));
            var cells = Ui.Rect(Root, "Cells").Stretch();
            for (int y = 0; y < _rows; y++)
                for (int x = 0; x < _cols; x++)
                {
                    var cell = Ui.Panel(cells, "Cell " + x + "," + y, x < board.TeamColumns ? Look.TeamHalf : Look.EnemyHalf).rectTransform;
                    cell.At(new Vector2(0f, 1f), TileSize, TileOffset(x, y));
                }
            _pieces = Ui.Rect(Root, "Pieces").Stretch();
            _effects = Ui.Rect(Root, "Effects").Stretch();
        }

        public RectTransform Root { get; private set; }
        public static Vector2 TileSize { get { return new Vector2(CellW - 2f * Gap, CellH - 2f * Gap); } }
        public int ToyTiles { get { int n = 0; foreach (var t in _toys.Values) if (t.Visible) n++; return n; } }
        public int UnitTiles { get { return _units.Count; } }
        public int Floaters { get { return _floaters.Count; } }

        /// <summary>Top-left of a tile in cell (x, y), relative to the table's top-left corner; x and y may be fractional.</summary>
        public static Vector2 TileOffset(float x, float y) { return new Vector2(x * CellW + Gap, -(y * CellH + Gap)); }

        public RectTransform ToyTile(int toyId)
        {
            Tile tile;
            return _toys.TryGetValue(toyId, out tile) && tile.Visible ? tile.Root : null;
        }

        /// <summary>The cell under a screen point, if any.</summary>
        public bool CellAt(Vector2 screen, Camera camera, out int x, out int y)
        {
            x = y = -1;
            Vector2 local;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(Root, screen, camera, out local)) return false;
            float fx = local.x - Root.rect.xMin;
            float fy = Root.rect.yMax - local.y;
            if (fx < 0f || fy < 0f) return false;
            x = (int)(fx / CellW);
            y = (int)(fy / CellH);
            return x < _cols && y < _rows;
        }

        /// <summary>Screen point of a cell's center, for tests.</summary>
        public Vector2 CellCenter(int x, int y, Camera camera)
        {
            var local = new Vector3(Root.rect.xMin + (x + 0.5f) * CellW, Root.rect.yMax - (y + 0.5f) * CellH, 0f);
            return RectTransformUtility.WorldToScreenPoint(camera, Root.TransformPoint(local));
        }

        // ---------------------------------------------------------------- Build

        /// <summary>Shows the run's toys; <paramref name="hiddenToy"/> (a toy being dragged) is left out.</summary>
        public void ShowToys(RunSession run, int me, int hiddenToy)
        {
            if (_units.Count > 0) ClearBattle();
            var seen = new HashSet<int>();
            foreach (var toy in run.Toys)
            {
                seen.Add(toy.ToyId);
                Tile tile;
                if (!_toys.TryGetValue(toy.ToyId, out tile))
                {
                    tile = new Tile(_pieces, "Toy " + toy.ToyId);
                    _toys.Add(toy.ToyId, tile);
                }
                tile.Set(Look.Toy(toy.Parts), Look.ToyBack(toy.Parts), OwnerColor(run, toy.Owner));
                tile.Root.At(new Vector2(0f, 1f), TileSize, TileOffset(toy.X, toy.Y));
                tile.Visible = toy.ToyId != hiddenToy;
            }
            var gone = new List<int>();
            foreach (var id in _toys.Keys) if (!seen.Contains(id)) gone.Add(id);
            foreach (var id in gone)
            {
                _toys[id].Destroy();
                _toys.Remove(id);
            }
        }

        /// <summary>A toy's border: its owner's color, grey once they left.</summary>
        public static Color OwnerColor(RunSession run, int owner)
        {
            return owner < run.PlayerCount && run.Players[owner].Left ? Look.Left : Look.PlayerColor(owner);
        }

        public void HideToys()
        {
            foreach (var tile in _toys.Values) tile.Visible = false;
        }

        // ---------------------------------------------------------------- Battle

        public void ShowBattle(BattleReplay replay, RunSession run)
        {
            HideToys();
            ClearBattle();
            foreach (var u in replay.Units)
            {
                var tile = new Tile(_pieces, "Unit " + u.Id, hpBar: true, maxFont: u.Boss != null ? 22f : 18f);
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

        /// <summary>The cell a unit tile is at or moving to.</summary>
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

        private static void Place(UnitView view, Vector2 cell)
        {
            view.Tile.Root.At(new Vector2(0f, 1f), TileSize, TileOffset(cell.x, cell.y));
        }

        private void Float(UnitView view, string text, Color color)
        {
            var label = Ui.Label(_effects, "Floater", text, Ui.Body, TextAlignmentOptions.Center, color);
            label.fontStyle = FontStyles.Bold;
            var start = view.Tile.Root.anchoredPosition + new Vector2(TileSize.x * 0.5f, -TileSize.y * 0.45f);
            label.rectTransform.At(new Vector2(0f, 1f), new Vector2(120f, 40f), start - new Vector2(60f, -20f));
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
