using System.Collections.Generic;
using ToyLine.Core;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

namespace ToyLine.Game
{
    /// <summary>
    /// The arena in 3D (M1.5-A5). The round's map stands on the mat from Build on: books in stacks, letter blocks, a
    /// ruler on its edge, cups with handles, spools of thread (<see cref="ShowMap"/>). In the fight every fighter of
    /// <see cref="RunSession.Fight"/> is a <see cref="ToyKit"/> model at the table's toy scale (a hero 15% bigger, on a
    /// ring in its player's colour), moving between ticks, waddling as it walks, turned where it faces (a hero where
    /// it aims). A blow swings the tool, a shot flies (a cork, a pebble, a nut); a hit flashes the model white with the
    /// damage over it, a heal shows a green number. A downed hero lies on its side in a ring that fills as it is wound
    /// up (dim: as it winds itself up); a toy that is out flips and flies off the table. Jack-in-the-Box's landing ring
    /// glows where he will land. HP bars hang over the fighters that are hurt and over every hero. The local hero's aim
    /// is a ring on the table. The fight stays shown in Result until <see cref="ClearFight"/>.
    /// </summary>
    public sealed class ArenaView
    {
        public const float HeroScale = 1.15f;
        /// <summary>The height over the table that the pointer aims at and shots fly at (the toys' middle, table units).</summary>
        public const float AimHeight = 0.22f;
        public const float FlashSeconds = 0.15f;
        public const float DeathSeconds = 0.9f;
        private const float SwingSeconds = 0.24f;
        private const float FloaterSeconds = 0.8f;
        private const float FloaterStep = 30f;
        private const float TurnDegreesPerSecond = 720f;
        private static readonly Vector2 BarSize = new Vector2(54f, 7f);
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly Color DimRing = new Color32(120, 124, 132, 255);
        private static readonly Color RingOff = new Color32(44, 46, 54, 255);
        private static readonly Color TeamHurt = new Color32(255, 196, 186, 255);
        private static readonly Color JackDim = new Color32(120, 30, 28, 255);
        private static readonly Color JackLit = new Color32(236, 80, 60, 255);

        private sealed class UnitView
        {
            public int Id;
            public Transform Root;
            public Transform Body;
            public Transform Tool;
            public Quaternion ToolRest;
            /// <summary>The tool's part id (what its shots look like), null for none.</summary>
            public string ToolId;
            public Renderer[] Renderers;
            public Color[] Colors;
            public float Height;
            public float Scale;
            public Vector2 From;
            public Vector2 To;
            public bool Moving;
            public float Walk;
            public float Lie;
            public float Swing;
            public float Flash;
            public bool Tinted;
            public float Death = -1f;
            public Vector3 DeathFrom;
            public Vector3 DeathAway;
            public int Hp;
            public SegmentRing Ring;
            public SegmentRing Wind;
            public Transform Jack;
            public RectTransform Bar;
            public RectTransform BarFill;
            public Image BarImage;
        }

        private sealed class ShotView
        {
            public Transform T;
            public Vector2 From;
            public Vector2 To;
        }

        private sealed class Floater
        {
            public TextMeshProUGUI Label;
            public int Unit;
            public Vector3 World;
            /// <summary>Pixels above the fighter: a number shown while another over the same fighter is young goes above it.</summary>
            public float Lift;
            public float Age;
        }

        private readonly RoundWorld _world;
        private readonly Camera _camera;
        private readonly Transform _mapRoot;
        private readonly Transform _unitRoot;
        private readonly RectTransform _bars;
        private readonly RectTransform _effects;
        private readonly List<UnitView> _units = new List<UnitView>();
        private readonly Dictionary<int, ShotView> _shots = new Dictionary<int, ShotView>();
        private readonly List<int> _gone = new List<int>();
        private readonly HashSet<int> _flying = new HashSet<int>();
        private readonly List<Floater> _floaters = new List<Floater>();
        private readonly MaterialPropertyBlock _block = new MaterialPropertyBlock();
        private readonly SegmentRing _aim;
        private ArenaLayout _map;
        private ArenaSim _fight;
        private int _fightTick = -1;
        private int _events;

        public ArenaView(RectTransform parent, RoundWorld world, Camera camera)
        {
            _world = world;
            _camera = camera;
            _mapRoot = new GameObject("Map").transform;
            _mapRoot.SetParent(world.Root, false);
            _unitRoot = new GameObject("Fighters").transform;
            _unitRoot.SetParent(world.Root, false);
            Root = Ui.Rect(parent, "Arena").Stretch();
            _bars = Ui.Rect(Root, "Bars").Stretch();
            _effects = Ui.Rect(Root, "Effects").Stretch();
            _aim = new SegmentRing(world.Root, "Aim", 12, 0.2f, 0.035f);
            _aim.Visible = false;
        }

        /// <summary>The fight's UI layer: HP bars and numbers.</summary>
        public RectTransform Root { get; private set; }
        public ArenaLayout Map { get { return _map; } }
        public int Obstacles { get { return _mapRoot.childCount; } }
        public int Units { get { return _units.Count; } }
        public int Shots { get { return _shots.Count; } }
        public int Floaters { get { return _floaters.Count; } }
        public bool AimShown { get { return _aim.Visible; } }
        public Vector3 AimPoint { get { return _aim.Root.localPosition; } }

        /// <summary>A fighter is on the table while it is in the fight (a downed hero too, lying).</summary>
        public bool IsUnitVisible(int id) { return id < _units.Count && _units[id].Root.gameObject.activeSelf && _units[id].Death < 0f; }

        /// <summary>The arena point a fighter's model is moving to.</summary>
        public Vector2 UnitPoint(int id) { return _units[id].To; }

        /// <summary>Where a fighter's model stands on screen (pixels), at the height a pointer aims at it.</summary>
        public Vector2 UnitScreenPoint(int id)
        {
            return RoundWorld.ScreenOf(_camera, _units[id].Root.position + new Vector3(0f, AimHeight, 0f));
        }

        public GameObject UnitModel(int id) { return _units[id].Root.gameObject; }
        public bool IsLying(int id) { return _units[id].Lie > 0.5f; }
        public bool IsFlashing(int id) { return _units[id].Flash > 0f; }
        public bool HasHeroRing(int id) { return _units[id].Ring != null && _units[id].Ring.Visible; }
        public bool WindRingShown(int id) { return _units[id].Wind != null && _units[id].Wind.Visible; }
        public bool JackRingShown(int id) { return _units[id].Jack != null && _units[id].Jack.gameObject.activeSelf; }
        public bool BarShown(int id) { return _units[id].Bar.gameObject.activeSelf; }

        // ---------------------------------------------------------------- the map

        /// <summary>Builds the obstacles of <paramref name="map"/> (once per map).</summary>
        public void ShowMap(ArenaLayout map)
        {
            if (map == _map) return;
            _map = map;
            for (int i = _mapRoot.childCount - 1; i >= 0; i--) Object.Destroy(_mapRoot.GetChild(i).gameObject);
            _mapRoot.DetachChildren();
            if (map == null) return;
            for (int i = 0; i < map.Obstacles.Count; i++) AddObstacle(map.Obstacles[i], i);
        }

        private static readonly Color[] BookColors =
        {
            new Color32(176, 64, 58, 255), new Color32(58, 98, 160, 255), new Color32(70, 132, 84, 255), new Color32(196, 150, 60, 255), new Color32(110, 74, 140, 255),
        };

        private static readonly Color[] BlockColors =
        {
            new Color32(220, 84, 70, 255), new Color32(70, 140, 220, 255), new Color32(240, 190, 60, 255), new Color32(96, 180, 100, 255),
        };

        private void AddObstacle(Obstacle o, int index)
        {
            var root = new GameObject(o.Look + " " + index).transform;
            root.SetParent(_mapRoot, false);
            root.localPosition = _world.ArenaPoint(o.X, o.Y);
            float pm = _world.PerMil;
            switch (o.Look)
            {
                case ObstacleLook.Book: Books(root, o.W * pm, o.D * pm, index); break;
                case ObstacleLook.Block: Block(root, o.W * pm, o.D * pm, index); break;
                case ObstacleLook.Ruler: Ruler(root, o.W * pm, o.D * pm); break;
                case ObstacleLook.Cup: Cup(root, o.R * pm, index); break;
                case ObstacleLook.Spool: Spool(root, o.R * pm, index); break;
                default:
                    if (o.Shape == ObstacleShape.Round) ToyKit.Piece(root, PrimitiveType.Cylinder, new Vector3(0f, 0.25f, 0f), new Vector3(o.R * pm * 2f, 0.5f, o.R * pm * 2f), ToyKit.Palette.Steel);
                    else ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(0f, 0.25f, 0f), new Vector3(o.W * pm, 0.5f, o.D * pm), ToyKit.Palette.Steel);
                    break;
            }
        }

        /// <summary>Two or three books lying in a stack, each a little turned; the pages show on one long side.</summary>
        private static void Books(Transform root, float w, float d, int index)
        {
            int count = 2 + index % 2;
            float y = 0f;
            var pages = ToyKit.Mat(new Color32(236, 228, 206, 255), 0f, 0.2f);
            for (int i = 0; i < count; i++)
            {
                float h = 0.16f + 0.04f * ((index + i) % 3);
                float shrink = 1f - 0.05f * i;
                float turn = (i % 2 == 0 ? 1f : -1f) * (2f + 2f * ((index + i) % 2));
                var book = new GameObject("Book " + i).transform;
                book.SetParent(root, false);
                book.localPosition = new Vector3(0f, y, 0f);
                book.localRotation = Quaternion.Euler(0f, turn, 0f);
                var cover = ToyKit.Mat(BookColors[(index * 2 + i) % BookColors.Length], 0f, 0.35f);
                float bw = w * shrink * 0.94f, bd = d * shrink * 0.94f;
                ToyKit.Piece(book, PrimitiveType.Cube, new Vector3(0f, h * 0.5f, 0f), new Vector3(bw, h, bd), cover).name = "Cover";
                ToyKit.Piece(book, PrimitiveType.Cube, new Vector3(0.012f, h * 0.5f, -0.012f), new Vector3(bw - 0.03f, h - 0.04f, bd - 0.01f), pages).name = "Pages";
                y += h;
            }
        }

        /// <summary>A wooden letter block: a coloured cube with a letter on its top and on the face to the players.</summary>
        private static void Block(Transform root, float w, float d, int index)
        {
            float h = Mathf.Min(w, d);
            var color = BlockColors[index % BlockColors.Length];
            ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(0f, h * 0.5f, 0f), new Vector3(w, h, d), ToyKit.Mat(color, 0f, 0.4f)).name = "Block";
            string letter = ((char)('A' + index % 26)).ToString();
            Letter(root, letter, new Vector3(0f, h + 0.003f, 0f), Quaternion.Euler(90f, 0f, 0f), new Vector2(w * 0.8f, d * 0.8f));
            Letter(root, letter, new Vector3(0f, h * 0.5f, -d * 0.5f - 0.003f), Quaternion.identity, new Vector2(w * 0.8f, h * 0.8f));
        }

        private static void Letter(Transform root, string text, Vector3 at, Quaternion turn, Vector2 size)
        {
            var go = new GameObject("Letter " + text);
            go.transform.SetParent(root, false);
            var label = go.AddComponent<TextMeshPro>();
            label.text = text;
            label.alignment = TextAlignmentOptions.Center;
            label.enableAutoSizing = true;
            label.fontSizeMin = 0.1f;
            label.fontSizeMax = 40f;
            label.fontStyle = FontStyles.Bold;
            label.color = new Color32(250, 246, 236, 255);
            label.rectTransform.sizeDelta = size;
            go.transform.localPosition = at;
            go.transform.localRotation = turn;
        }

        /// <summary>A school ruler standing on its long edge, with marks along the top.</summary>
        private static void Ruler(Transform root, float w, float d)
        {
            const float h = 0.42f;
            var wood = ToyKit.Mat(new Color32(226, 196, 118, 255), 0f, 0.35f);
            ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(0f, h * 0.5f, 0f), new Vector3(w, h, d), wood).name = "Ruler";
            bool alongZ = d >= w;
            float length = alongZ ? d : w;
            int marks = Mathf.Max(2, Mathf.FloorToInt(length / 0.2f));
            var ink = ToyKit.Palette.Dark;
            for (int i = 1; i < marks; i++)
            {
                float t = -length * 0.5f + length * i / marks;
                float mark = i % 5 == 0 ? 0.12f : 0.06f;
                var at = alongZ ? new Vector3(-w * 0.5f - 0.002f, h - mark * 0.5f, t) : new Vector3(t, h - mark * 0.5f, -d * 0.5f - 0.002f);
                var size = alongZ ? new Vector3(0.006f, mark, 0.015f) : new Vector3(0.015f, mark, 0.006f);
                ToyKit.Piece(root, PrimitiveType.Cube, at, size, ink).name = "Mark " + i;
            }
        }

        /// <summary>A mug: the body, a rim, tea inside, a handle to the right.</summary>
        private static void Cup(Transform root, float r, int index)
        {
            float h = Mathf.Clamp(r * 1.3f, 0.45f, 0.75f);
            var colors = new[] { new Color32(236, 234, 228, 255), new Color32(120, 170, 210, 255), new Color32(214, 120, 110, 255) };
            var body = ToyKit.Mat(colors[index % colors.Length], 0f, 0.6f);
            ToyKit.Piece(root, PrimitiveType.Cylinder, new Vector3(0f, h * 0.5f, 0f), new Vector3(r * 2f, h, r * 2f), body).name = "Mug";
            ToyKit.Piece(root, PrimitiveType.Cylinder, new Vector3(0f, h - 0.03f, 0f), new Vector3(r * 1.8f, 0.07f, r * 1.8f), ToyKit.Mat(new Color32(110, 62, 34, 255), 0f, 0.7f)).name = "Tea";
            float x = r + 0.07f;
            ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(x, h * 0.72f, 0f), new Vector3(0.14f, 0.05f, 0.05f), body).name = "Handle top";
            ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(x, h * 0.32f, 0f), new Vector3(0.14f, 0.05f, 0.05f), body).name = "Handle bottom";
            ToyKit.Piece(root, PrimitiveType.Cube, new Vector3(x + 0.05f, h * 0.52f, 0f), new Vector3(0.05f, h * 0.45f, 0.05f), body).name = "Handle side";
        }

        /// <summary>A spool of thread: two wooden flanges and the thread between them.</summary>
        private static void Spool(Transform root, float r, int index)
        {
            const float h = 0.5f;
            var wood = ToyKit.Mat(new Color32(196, 150, 96, 255), 0f, 0.3f);
            var threads = new[] { new Color32(200, 60, 80, 255), new Color32(60, 120, 200, 255), new Color32(90, 170, 90, 255) };
            ToyKit.Piece(root, PrimitiveType.Cylinder, new Vector3(0f, 0.03f, 0f), new Vector3(r * 2f, 0.06f, r * 2f), wood).name = "Flange bottom";
            ToyKit.Piece(root, PrimitiveType.Cylinder, new Vector3(0f, h - 0.03f, 0f), new Vector3(r * 2f, 0.06f, r * 2f), wood).name = "Flange top";
            ToyKit.Piece(root, PrimitiveType.Cylinder, new Vector3(0f, h * 0.5f, 0f), new Vector3(r * 1.7f, h - 0.1f, r * 1.7f), ToyKit.Mat(threads[index % threads.Length], 0f, 0.25f)).name = "Thread";
        }

        // ---------------------------------------------------------------- the aim mark

        /// <summary>The local hero's aim: a ring on the table at an arena point (mils), or nothing.</summary>
        public void ShowAim(bool show, int x, int y, Color color)
        {
            _aim.Visible = show;
            if (!show) return;
            _aim.Root.localPosition = _world.ArenaPoint(x, y) + new Vector3(0f, 0.035f, 0f);
            _aim.Set(color);
        }

        // ---------------------------------------------------------------- the fight

        /// <summary>
        /// Shows <paramref name="run"/>'s fight: models for its fighters the first time, then where they are, with
        /// <paramref name="tickFraction"/> of the way from the last tick's spot to this tick's. <paramref name="dt"/>
        /// (game time) runs the walks, swings, flashes, numbers and falls. A client's own hero can be drawn where it
        /// will be instead (<see cref="GameSession.PredictHero"/>): <paramref name="guessK"/> of the way from
        /// <paramref name="guessNow"/> to <paramref name="guessAhead"/>, facing as there; everything else about it
        /// (health, down, swings) stays the confirmed fight's.
        /// </summary>
        public void ShowFight(RunSession run, float tickFraction, float dt, Fighter guessNow = null, Fighter guessAhead = null, float guessK = 0f)
        {
            var fight = run.Fight;
            if (fight == null) return;
            if (fight != _fight) StartFight(run);
            bool ticked = fight.Tick != _fightTick;
            _fightTick = fight.Tick;
            float k = run.Phase == Phase.Battle ? Mathf.Clamp01(tickFraction) : 1f;
            Events(fight);
            var a = fight.Arena;
            for (int i = 0; i < _units.Count; i++)
            {
                var f = fight.Fighters[i];
                bool guessed = guessNow != null && guessAhead != null && f.Id == guessNow.Id && f.Alive;
                Unit(_units[i], f, a, ticked, k, dt, guessed ? guessNow : null, guessed ? guessAhead : null, guessK);
            }
            Projectiles(fight, ticked, k);
            UpdateFloaters(dt);
        }

        public void ClearFight()
        {
            if (_fight == null && _units.Count == 0) return;
            foreach (var v in _units)
            {
                Object.Destroy(v.Root.gameObject);
                if (v.Jack != null) Object.Destroy(v.Jack.gameObject);
                Object.Destroy(v.Bar.gameObject);
            }
            _units.Clear();
            foreach (var s in _shots.Values) Object.Destroy(s.T.gameObject);
            _shots.Clear();
            foreach (var f in _floaters) Object.Destroy(f.Label.gameObject);
            _floaters.Clear();
            _fight = null;
            _fightTick = -1;
            _events = 0;
        }

        private void StartFight(RunSession run)
        {
            ClearFight();
            _fight = run.Fight;
            _events = _fight.Events.Count;
            foreach (var f in _fight.Fighters) _units.Add(NewUnit(f, run));
        }

        private UnitView NewUnit(Fighter f, RunSession run)
        {
            var v = new UnitView { Id = f.Id, Hp = f.Hp, From = new Vector2(f.X, f.Y), To = new Vector2(f.X, f.Y) };
            v.Root = new GameObject("Fighter " + f.Id).transform;
            v.Root.SetParent(_unitRoot, false);
            v.Body = new GameObject("Body").transform;
            v.Body.SetParent(v.Root, false);
            var color = f.Side == Side.Enemy ? Look.Enemy : TableView.OwnerColor(run, f.Owner);
            var blueprint = Blueprint(f, run);
            GameObject model;
            if (f.Boss != null) model = ToyKit.Boss(f.Boss, v.Body);
            else if (blueprint != null) model = ToyKit.Toy(blueprint, color, v.Body);
            else model = ToyKit.Key(color, v.Body);
            v.Scale = _world.ToyScale * (f.Hero ? HeroScale : 1f);
            model.transform.localScale = Vector3.one * v.Scale;
            var bounds = ToyKit.Bounds(model);
            v.Height = bounds.max.y - model.transform.position.y;
            if (blueprint != null && !blueprint.Tool.IsEmpty)
            {
                v.ToolId = blueprint.Tool.Def.Id;
                v.Tool = model.transform.Find(blueprint.Tool.Def.Id);
                if (v.Tool != null) v.ToolRest = v.Tool.localRotation;
            }
            v.Renderers = model.GetComponentsInChildren<Renderer>();
            v.Colors = new Color[v.Renderers.Length];
            for (int i = 0; i < v.Renderers.Length; i++) v.Colors[i] = v.Renderers[i].sharedMaterial.color;

            float radius = f.Radius * _world.PerMil;
            if (f.Hero)
            {
                v.Ring = new SegmentRing(v.Root, "Hero ring", 18, radius * 1.3f, 0.04f);
                v.Ring.Set(color);
                v.Wind = new SegmentRing(v.Root, "Wind ring", 16, radius * 1.75f, 0.05f, 0.03f);
                v.Wind.Visible = false;
            }
            if (f.Boss != null && f.Boss.Id == "jack_in_the_box")
            {
                float ring = _fight.Arena.JackRingRadius * _world.PerMil;
                v.Jack = ToyKit.Piece(_unitRoot, PrimitiveType.Cylinder, Vector3.zero, new Vector3(ring * 2f, 0.012f, ring * 2f), ToyKit.Mat(new Color32(150, 40, 36, 255), 0f, 0.2f)).transform;
                v.Jack.name = "Jack's ring";
                v.Jack.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                v.Jack.gameObject.SetActive(false);
            }

            var bar = Ui.Panel(_bars, "Hp " + f.Id, Look.HpBack).rectTransform;
            bar.At(Ui.Center, BarSize);
            var fill = Ui.Panel(bar, "Fill", f.Side == Side.Team ? Look.HpTeam : Look.HpEnemy);
            fill.rectTransform.anchorMin = Vector2.zero;
            fill.rectTransform.anchorMax = Vector2.one;
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            fill.rectTransform.offsetMin = new Vector2(1f, 1f);
            fill.rectTransform.offsetMax = new Vector2(-1f, -1f);
            v.Bar = bar;
            v.BarFill = fill.rectTransform;
            v.BarImage = fill;
            bar.gameObject.SetActive(false);

            v.Root.localPosition = _world.ArenaPoint(f.X, f.Y);
            v.Root.localRotation = Facing(f);
            return v;
        }

        /// <summary>A toy faces −z; this turns it to where the fighter faces (arena y runs along table z).</summary>
        private static Quaternion Facing(Fighter f)
        {
            var dir = new Vector3(f.FaceX, 0f, f.FaceY);
            return dir.sqrMagnitude > 0f ? Quaternion.LookRotation(-dir.normalized) : Quaternion.identity;
        }

        private void Unit(UnitView v, Fighter f, ArenaConfig a, bool ticked, float k, float dt, Fighter guessNow, Fighter guessAhead, float guessK)
        {
            var facing = f;
            if (guessAhead != null)
            {
                v.From = new Vector2(guessNow.X, guessNow.Y);
                v.To = new Vector2(guessAhead.X, guessAhead.Y);
                v.Moving = (v.To - v.From).sqrMagnitude > 1f;
                k = Mathf.Clamp01(guessK);
                facing = guessAhead;
            }
            else if (ticked)
            {
                v.From = v.To;
                v.To = new Vector2(f.X, f.Y);
                v.Moving = (v.To - v.From).sqrMagnitude > 1f;
            }
            if (!v.Root.gameObject.activeSelf) return;
            var p = Vector2.Lerp(v.From, v.To, k);
            var at = _world.ArenaPoint(p.x, p.y);

            if (!f.Alive)
            {
                Fall(v, at, dt);
                return;
            }
            v.Root.localPosition = at;
            v.Root.localRotation = Quaternion.RotateTowards(v.Root.localRotation, Facing(facing), TurnDegreesPerSecond * dt);

            v.Lie = Mathf.MoveTowards(v.Lie, f.Down ? 1f : 0f, dt * 5f);
            if (v.Moving && f.Standing) v.Walk += dt * 14f;
            float roll = f.Standing && v.Moving ? Mathf.Sin(v.Walk) * 9f : 0f;
            float bob = f.Standing && v.Moving ? Mathf.Abs(Mathf.Sin(v.Walk)) * 0.025f : 0f;
            float lean = 0f;
            if (v.Swing > 0f)
            {
                v.Swing = Mathf.Max(0f, v.Swing - dt);
                float s = Mathf.Sin(Mathf.PI * (1f - v.Swing / SwingSeconds));
                lean = -10f * s;
                if (v.Tool != null) v.Tool.localRotation = v.ToolRest * Quaternion.Euler(-75f * s, 0f, 0f);
            }
            else if (v.Tool != null && v.Tool.localRotation != v.ToolRest)
            {
                v.Tool.localRotation = v.ToolRest;
            }
            float squash = f.RingLeft > 0 ? 0.8f : 1f; // Jack crouches while his ring glows
            v.Body.localRotation = Quaternion.Euler(lean, 0f, roll + 90f * v.Lie);
            v.Body.localPosition = new Vector3(0f, bob + 0.18f * v.Scale * v.Lie, 0f);
            v.Body.localScale = new Vector3(1f, squash, 1f);

            if (v.Flash > 0f)
            {
                v.Flash = Mathf.Max(0f, v.Flash - dt);
                Tint(v, v.Flash / FlashSeconds);
            }
            else if (v.Tinted)
            {
                Untint(v);
            }

            if (v.Ring != null) v.Ring.Visible = f.Standing;
            if (v.Wind != null)
            {
                v.Wind.Visible = f.Down;
                if (f.Down)
                {
                    var owner = v.Ring != null ? Look.PlayerColor(f.Owner) : Look.Player;
                    if (f.WindProgress > 0) v.Wind.Set(f.WindProgress / (float)a.WindTicks, owner, RingOff);
                    else v.Wind.Set(f.DownTicks / (float)a.SelfWindTicks, DimRing, RingOff);
                }
            }
            if (v.Jack != null)
            {
                bool ring = f.RingLeft > 0;
                if (v.Jack.gameObject.activeSelf != ring) v.Jack.gameObject.SetActive(ring);
                if (ring)
                {
                    v.Jack.localPosition = _world.ArenaPoint(f.RingX, f.RingY) + new Vector3(0f, 0.04f, 0f);
                    float glow = 0.5f + 0.5f * Mathf.Sin(Time.time * 18f);
                    v.Jack.GetComponent<Renderer>().sharedMaterial = ToyKit.Mat(glow > 0.5f ? JackLit : JackDim, 0f, 0.2f);
                }
            }
            Bar(v, f);
        }

        /// <summary>A toy that is out flips over and flies off the table, away from the arena's middle.</summary>
        private void Fall(UnitView v, Vector3 at, float dt)
        {
            if (v.Death < 0f)
            {
                v.Death = 0f;
                v.DeathFrom = at;
                var middle = _world.ArenaPoint(_world.Arena.Width * 0.5f, _world.Arena.Depth * 0.5f);
                var away = at - middle;
                away.y = 0f;
                v.DeathAway = away.sqrMagnitude > 0.0001f ? away.normalized : Vector3.left;
                if (v.Ring != null) v.Ring.Visible = false;
                if (v.Wind != null) v.Wind.Visible = false;
                if (v.Jack != null) v.Jack.gameObject.SetActive(false);
                v.Bar.gameObject.SetActive(false);
                Untint(v);
            }
            v.Death += dt;
            float d = Mathf.Clamp01(v.Death / DeathSeconds);
            v.Root.localPosition = v.DeathFrom + v.DeathAway * (4f * d) + new Vector3(0f, 3.2f * d * (1.1f - d), 0f);
            v.Body.localRotation = Quaternion.Euler(-540f * d, 0f, 200f * d);
            if (d >= 1f) v.Root.gameObject.SetActive(false);
        }

        private void Bar(UnitView v, Fighter f)
        {
            bool show = f.Standing && (f.Hero || f.Hp < f.Stats.MaxHp);
            if (v.Bar.gameObject.activeSelf != show) v.Bar.gameObject.SetActive(show);
            if (!show) return;
            Vector2 local;
            if (RoundWorld.LocalOf(_camera, _bars, v.Root.position + new Vector3(0f, v.Height + 0.1f, 0f), out local)) v.Bar.anchoredPosition = local;
            float fraction = f.Stats.MaxHp > 0 ? Mathf.Clamp01(f.Hp / (float)f.Stats.MaxHp) : 0f;
            v.BarFill.anchorMax = new Vector2(fraction, 1f);
        }

        private void Tint(UnitView v, float white)
        {
            for (int i = 0; i < v.Renderers.Length; i++)
            {
                _block.Clear();
                _block.SetColor(BaseColorId, Color.Lerp(v.Colors[i], Color.white, white));
                v.Renderers[i].SetPropertyBlock(_block);
            }
            v.Tinted = true;
        }

        private static void Untint(UnitView v)
        {
            if (!v.Tinted) return;
            foreach (var r in v.Renderers) r.SetPropertyBlock(null);
            v.Tinted = false;
        }

        /// <summary>The fight's new events: blows swing, hits flash with a number, heals show a green one.</summary>
        private void Events(ArenaSim fight)
        {
            var events = fight.Events;
            for (; _events < events.Count; _events++)
            {
                var e = events[_events];
                switch (e.Type)
                {
                    case ArenaEventType.Swing:
                        if (e.Unit >= 0 && e.Unit < _units.Count) _units[e.Unit].Swing = SwingSeconds;
                        break;
                    case ArenaEventType.Shoot:
                        if (e.Unit >= 0 && e.Unit < _units.Count) _units[e.Unit].Swing = SwingSeconds * 0.6f;
                        break;
                    case ArenaEventType.Hit:
                        if (e.Target >= 0 && e.Target < _units.Count)
                        {
                            var t = _units[e.Target];
                            t.Flash = FlashSeconds;
                            Float(t, "-" + e.Amount, fight.Fighters[e.Target].Side == Side.Team ? TeamHurt : Color.white);
                        }
                        break;
                    case ArenaEventType.Heal:
                        if (e.Target >= 0 && e.Target < _units.Count) Float(_units[e.Target], "+" + e.Amount, Look.HpTeam);
                        break;
                    case ArenaEventType.Up:
                        if (e.Target >= 0 && e.Target < _units.Count) Float(_units[e.Target], Strings.Get("fight.up"), Look.HpTeam);
                        break;
                }
            }
        }

        // ---------------------------------------------------------------- shots

        private void Projectiles(ArenaSim fight, bool ticked, float k)
        {
            if (ticked)
            {
                _flying.Clear();
                foreach (var p in fight.Projectiles)
                {
                    _flying.Add(p.Id);
                    ShotView s;
                    var at = new Vector2(p.X, p.Y);
                    if (!_shots.TryGetValue(p.Id, out s))
                    {
                        s = new ShotView { T = Shot(p, fight), From = at, To = at };
                        _shots[p.Id] = s;
                    }
                    else
                    {
                        s.From = s.To;
                        s.To = at;
                    }
                }
                _gone.Clear();
                foreach (var id in _shots.Keys) if (!_flying.Contains(id)) _gone.Add(id);
                foreach (var id in _gone)
                {
                    Object.Destroy(_shots[id].T.gameObject);
                    _shots.Remove(id);
                }
            }
            foreach (var s in _shots.Values)
            {
                var p = Vector2.Lerp(s.From, s.To, k);
                s.T.localPosition = _world.ArenaPoint(p.x, p.y) + new Vector3(0f, AimHeight, 0f);
            }
        }

        /// <summary>A shot's model, by what fired it: a cork from a Cork Popper, a nut from the Tin General, else a pebble.</summary>
        private Transform Shot(Projectile p, ArenaSim fight)
        {
            var root = new GameObject("Shot " + p.Id).transform;
            root.SetParent(_unitRoot, false);
            var shooter = p.Shooter >= 0 && p.Shooter < fight.Fighters.Count ? fight.Fighters[p.Shooter] : null;
            string tool = p.Shooter >= 0 && p.Shooter < _units.Count ? _units[p.Shooter].ToolId : null;
            float s = _world.ToyScale * 1.4f;
            var dir = new Vector3(p.DirX, 0f, p.DirY);
            root.localRotation = dir.sqrMagnitude > 0f ? Quaternion.LookRotation(dir.normalized) : Quaternion.identity;
            if (shooter != null && shooter.Boss != null)
            {
                ToyKit.Piece(root, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.18f, 0.07f, 0.18f) * s, ToyKit.Palette.Steel, new Vector3(90f, 0f, 0f)).name = "Nut";
                ToyKit.Piece(root, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.08f, 0.075f, 0.08f) * s, ToyKit.Palette.Dark, new Vector3(90f, 0f, 0f)).name = "Hole";
            }
            else if (tool == "cork_popper")
            {
                ToyKit.Piece(root, PrimitiveType.Cylinder, Vector3.zero, new Vector3(0.12f, 0.1f, 0.12f) * s, ToyKit.Palette.Cork, new Vector3(90f, 0f, 0f)).name = "Cork";
            }
            else
            {
                ToyKit.Piece(root, PrimitiveType.Sphere, Vector3.zero, new Vector3(0.12f, 0.11f, 0.12f) * s, ToyKit.Mat(new Color32(128, 124, 120, 255), 0f, 0.3f)).name = "Pebble";
            }
            return root;
        }

        // ---------------------------------------------------------------- numbers

        private void Float(UnitView v, string text, Color color)
        {
            var label = Ui.Label(_effects, "Floater", text, Ui.Body, TextAlignmentOptions.Center, color);
            label.fontStyle = FontStyles.Bold;
            label.rectTransform.At(Ui.Center, new Vector2(140f, 44f));
            float lift = 0f;
            foreach (var o in _floaters)
                if (o.Unit == v.Id && o.Age < FloaterSeconds * 0.5f) lift = Mathf.Max(lift, o.Lift + FloaterStep);
            var f = new Floater { Label = label, Unit = v.Id, Lift = Mathf.Min(lift, 3f * FloaterStep), World = v.Root.position + new Vector3(0f, v.Height + 0.25f, 0f) };
            _floaters.Add(f);
            PlaceFloater(f);
        }

        private void PlaceFloater(Floater f)
        {
            Vector2 local;
            float k = f.Age / FloaterSeconds;
            if (RoundWorld.LocalOf(_camera, _effects, f.World, out local)) f.Label.rectTransform.anchoredPosition = local + new Vector2(0f, f.Lift + 46f * k);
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
                PlaceFloater(f);
                f.Label.alpha = 1f - k * k;
            }
        }

        /// <summary>Team fighters come from the run's toys (by toy id), enemies from the army's toys (by generation index).</summary>
        public static ToyBlueprint Blueprint(Fighter f, RunSession run)
        {
            if (f.Side == Side.Enemy)
                return run.Army != null && f.Boss == null && f.SourceId >= 0 && f.SourceId < run.Army.Toys.Count ? run.Army.Toys[f.SourceId] : null;
            var toy = f.SourceId > 0 ? run.FindToy(f.SourceId) : null;
            return toy != null ? toy.Parts : null;
        }
    }
}
