using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game
{
    /// <summary>
    /// A point on the table as every machine agrees on it (M1.5-A6), for cursors and pings: <see cref="X"/> across and
    /// <see cref="Y"/> away from the near edge, in thousandths of a table unit. Each machine seats its own bench first, so
    /// over a bench <see cref="Bench"/> is 1 + that bench's player and <see cref="X"/> runs from the bench's left end;
    /// <see cref="Bench"/> 0 is the shared table (the belt, the arena) and <see cref="X"/> runs from the table's middle.
    /// </summary>
    public struct TablePoint
    {
        public int Bench;
        public int X;
        public int Y;
    }

    /// <summary>
    /// The round's table in 3D (M1.5-D3). Far to near: the arena (<see cref="ArenaWidth"/> table units wide, the team's
    /// start zone bluish, the enemy's reddish), the belt with its rollers and the hopper that holds the next part, then
    /// the benches along the players' edge (<see cref="BenchView"/> builds those). Sizes are table units; x runs to the
    /// right, z away from the players, y up from the table top (y = 0). Arena mils map onto the mat: x to the right,
    /// arena y away from the players (player 0's group stands farthest). This class owns the fixed scenery, the layout that
    /// every view and every pick uses, the outline under the pointer and the camera's aim; the views put the things
    /// that move on it.
    /// </summary>
    public sealed class RoundWorld
    {
        public const float BenchDepth = 1.3f;
        public const float BenchTop = 0.08f;
        public const float JigSize = 1f;
        public const float JigHeight = 1.15f;
        public const float BinSize = 0.8f;
        public const float BinHeight = 0.5f;
        public const float SeatPad = 0.15f;
        public const float SeatGap = 0.35f;
        public const float BeltDepth = 1f;
        public const float BeltTop = 0.1f;
        public const float HopperSize = 0.8f;
        public const float HopperHeight = 0.3f;
        /// <summary>The arena mat's width in table units (the old board's).</summary>
        public const float ArenaWidth = 12f;
        private const float Gap = 0.5f;
        private const float OutlineWidth = 0.05f;

        private readonly ArenaConfig _arena;
        private readonly float _perMil;
        private readonly int _frames;
        private readonly float[] _seatLeft;
        private readonly float[] _seatWidth;
        private readonly Transform[] _outline = new Transform[4];
        private readonly Renderer[] _outlineRenderers = new Renderer[4];
        private int _aimedWidth;
        private int _aimedHeight;
        private float _aimedTop = -1f;
        private float _aimedBottom = -1f;
        private Vector3 _tableView;
        private Vector3 _arenaView;

        public RoundWorld(Transform parent, ArenaConfig arena, int frames, int seats)
        {
            _arena = arena;
            _perMil = ArenaWidth / arena.Width;
            _frames = frames;
            Root = new GameObject("Round world").transform;
            Root.SetParent(parent, false);

            BenchZ = BenchDepth * 0.5f;
            BeltZ = BenchDepth + Gap + BeltDepth * 0.5f;
            ArenaNear = BenchDepth + Gap + BeltDepth + Gap;
            ArenaFar = ArenaNear + arena.Depth * _perMil;
            ArenaLeft = -ArenaWidth * 0.5f;
            BeltStart = ArenaLeft;
            BeltEnd = -ArenaLeft;
            HopperPoint = new Vector3(BeltStart - 0.2f - HopperSize * 0.5f, HopperHeight, BeltZ);

            _seatLeft = new float[seats];
            _seatWidth = new float[seats];
            float total = 0f;
            for (int s = 0; s < seats; s++)
            {
                _seatWidth[s] = SeatPad + frames * (JigSize + SeatPad) + (s == 0 ? BinSize + SeatPad : 0f);
                total += _seatWidth[s] + (s > 0 ? SeatGap : 0f);
            }
            float x = -total * 0.5f;
            for (int s = 0; s < seats; s++)
            {
                _seatLeft[s] = x;
                x += _seatWidth[s] + SeatGap;
            }

            BuildTable();
            BuildBelt();
            BuildOutline();
            Visible = false;
        }

        public Transform Root { get; private set; }

        public bool Visible
        {
            get { return Root.gameObject.activeSelf; }
            set { if (Root.gameObject.activeSelf != value) Root.gameObject.SetActive(value); }
        }

        public ArenaConfig Arena { get { return _arena; } }
        /// <summary>Table units per arena mil.</summary>
        public float PerMil { get { return _perMil; } }

        /// <summary>
        /// The scale of a toy on the arena (M1.5-A5): its base as wide as its body in the fight (arena.unitRadius), so
        /// toys that touch on the table touch in the fight. The same in Build, so nothing changes size when the fight starts.
        /// </summary>
        public float ToyScale { get { return _arena.UnitRadius * _perMil / ToyKit.BaseRadius; } }
        /// <summary>Centre line of the benches' frames.</summary>
        public float BenchZ { get; private set; }
        public float BeltZ { get; private set; }
        public float ArenaNear { get; private set; }
        public float ArenaFar { get; private set; }
        public float ArenaLeft { get; private set; }
        public float BeltStart { get; private set; }
        public float BeltEnd { get; private set; }
        /// <summary>The top of the hopper, where the next part stands.</summary>
        public Vector3 HopperPoint { get; private set; }

        /// <summary>Everything the camera must show, names under the benches included.</summary>
        public Bounds ViewBox
        {
            get
            {
                float left = Mathf.Min(HopperPoint.x - HopperSize * 0.5f, _seatLeft[0]) - 0.15f;
                float right = Mathf.Max(BeltEnd + 0.35f, _seatLeft[_seatLeft.Length - 1] + _seatWidth[_seatWidth.Length - 1]) + 0.15f;
                var min = new Vector3(left, 0f, -0.75f);
                var max = new Vector3(right, 0.9f, ArenaFar + 0.1f);
                var box = new Bounds();
                box.SetMinMax(min, max);
                return box;
            }
        }

        /// <summary>What the camera shows in a fight: the arena mat and the toys on it.</summary>
        public Bounds ArenaBox
        {
            get
            {
                var box = new Bounds();
                box.SetMinMax(new Vector3(ArenaLeft - 0.1f, 0f, ArenaNear - 0.1f), new Vector3(-ArenaLeft + 0.1f, 0.8f, ArenaFar + 0.1f));
                return box;
            }
        }

        // ---------------------------------------------------------------- layout

        /// <summary>The table point of an arena point (mils).</summary>
        public Vector3 ArenaPoint(float x, float y) { return new Vector3(ArenaLeft + x * _perMil, 0f, ArenaNear + y * _perMil); }

        /// <summary>The arena point (mils) of a table point; false off the arena.</summary>
        public bool ArenaOf(Vector3 point, out int x, out int y)
        {
            float fx = (point.x - ArenaLeft) / _perMil;
            float fy = (point.z - ArenaNear) / _perMil;
            x = Mathf.RoundToInt(fx);
            y = Mathf.RoundToInt(fy);
            return fx >= 0f && fy >= 0f && fx <= _arena.Width && fy <= _arena.Depth;
        }

        /// <summary>A point on the belt's surface, 0 at the left end (where parts come on) and 1 at the right.</summary>
        public Vector3 BeltPoint(float fraction)
        {
            const float inset = 0.35f;
            return new Vector3(Mathf.Lerp(BeltStart + inset, BeltEnd - inset, fraction), BeltTop, BeltZ);
        }

        public float SeatCenter(int seat) { return _seatLeft[seat] + _seatWidth[seat] * 0.5f; }
        public float SeatLeft(int seat) { return _seatLeft[seat]; }

        /// <summary>The middle of a seat's frame stands along x (its bench's name goes under it).</summary>
        public float FramesCenter(int seat) { return _seatLeft[seat] + (SeatPad + _frames * (JigSize + SeatPad)) * 0.5f; }
        public float SeatWidth(int seat) { return _seatWidth[seat]; }

        /// <summary>Where a toy put together on frame <paramref name="frame"/> of a seat stands (the middle of its stand).</summary>
        public Vector3 JigPoint(int seat, int frame)
        {
            return new Vector3(_seatLeft[seat] + SeatPad + frame * (JigSize + SeatPad) + JigSize * 0.5f, BenchTop, BenchZ);
        }

        /// <summary>The space a frame's stand takes, toy and all: pointing anywhere in it points at the frame.</summary>
        public Bounds JigVolume(int seat, int frame)
        {
            var p = JigPoint(seat, frame);
            return new Bounds(p + new Vector3(0f, JigHeight * 0.5f, 0f), new Vector3(JigSize, JigHeight, JigSize));
        }

        /// <summary>The bottom of the scrap bin, on the local player's bench.</summary>
        public Vector3 BinPoint
        {
            get { return new Vector3(_seatLeft[0] + SeatPad + _frames * (JigSize + SeatPad) + BinSize * 0.5f, BenchTop, BenchZ); }
        }

        public Bounds BinVolume
        {
            get { return new Bounds(BinPoint + new Vector3(0f, BinHeight * 0.7f, 0f), new Vector3(BinSize, BinHeight * 1.4f, BinSize)); }
        }

        // ---------------------------------------------------------------- table coordinates

        /// <summary>Pointers meet the table, and the others' cursors lie on it, at this height: the belt's top, over the benches'.</summary>
        public const float CursorHeight = BeltTop;

        /// <summary>
        /// The seat whose bench is under a table point (from the near edge to the belt, the gaps split between
        /// neighbours), or −1 (the belt, the arena, beside the benches).
        /// </summary>
        public int SeatAt(Vector3 point)
        {
            if (point.z > BeltZ - BeltDepth * 0.5f) return -1;
            for (int s = 0; s < _seatLeft.Length; s++)
            {
                float left = _seatLeft[s] - (s > 0 ? SeatGap * 0.5f : 0f);
                float right = _seatLeft[s] + _seatWidth[s] + (s < _seatLeft.Length - 1 ? SeatGap * 0.5f : 0f);
                if (point.x >= left && point.x < right) return s;
            }
            return -1;
        }

        /// <summary>A table point in <see cref="TablePoint"/> coordinates; <paramref name="seatPlayer"/> says whose bench a seat shows (−1: nobody's).</summary>
        public TablePoint ToTable(Vector3 point, System.Func<int, int> seatPlayer)
        {
            int seat = SeatAt(point);
            int player = seat >= 0 ? seatPlayer(seat) : -1;
            var at = new TablePoint { Y = Mathf.RoundToInt(point.z * 1000f) };
            if (player >= 0)
            {
                at.Bench = player + 1;
                at.X = Mathf.RoundToInt((point.x - _seatLeft[seat]) * 1000f);
            }
            else
            {
                at.X = Mathf.RoundToInt(point.x * 1000f);
            }
            return at;
        }

        /// <summary>
        /// Where <paramref name="at"/> is on this table, at <paramref name="height"/>; <paramref name="seatOf"/> says
        /// where a player's bench is seated here (−1: nowhere, and the point is not shown).
        /// </summary>
        public bool FromTable(TablePoint at, float height, System.Func<int, int> seatOf, out Vector3 point)
        {
            point = Vector3.zero;
            float x = at.X / 1000f;
            if (at.Bench > 0)
            {
                int seat = seatOf(at.Bench - 1);
                if (seat < 0 || seat >= _seatLeft.Length) return false;
                x += _seatLeft[seat];
            }
            point = new Vector3(x, height, at.Y / 1000f);
            return true;
        }

        // ---------------------------------------------------------------- picking

        /// <summary>Where a ray meets the horizontal plane at <paramref name="height"/>, if it does (in front of the camera).</summary>
        public static bool OnPlane(Ray ray, float height, out Vector3 point)
        {
            point = Vector3.zero;
            if (Mathf.Abs(ray.direction.y) < 1e-5f) return false;
            float t = (height - ray.origin.y) / ray.direction.y;
            if (t <= 0f) return false;
            point = ray.origin + ray.direction * t;
            return true;
        }

        /// <summary>The screen point of a world point (pixels of the camera's target).</summary>
        public static Vector2 ScreenOf(Camera camera, Vector3 world) { return camera.WorldToScreenPoint(world); }

        /// <summary>
        /// A world point in the local space of a UI rect that covers the camera's whole view (the round screen's layers);
        /// false behind the camera. Worked out from where the point falls on the screen and the rect's size, not through
        /// the canvas's plane: a Screen Space – Camera canvas catches up with its camera only when it renders, so in a
        /// frame where the camera moved (the flight to the arena) or the view changed size, the plane is still the last
        /// frame's and a point put through it lands off by that much (a whole screen off right after a resize).
        /// </summary>
        public static bool LocalOf(Camera camera, RectTransform rect, Vector3 world, out Vector2 local)
        {
            local = Vector2.zero;
            var screen = camera.WorldToScreenPoint(world);
            if (screen.z <= 0f) return false;
            var view = camera.pixelRect;
            var r = rect.rect;
            local = new Vector2(r.xMin + (screen.x - view.x) / view.width * r.width, r.yMin + (screen.y - view.y) / view.height * r.height);
            return true;
        }

        // ---------------------------------------------------------------- outline under the pointer

        /// <summary>A rectangle of four bars lying on the table around <paramref name="center"/>.</summary>
        public void Outline(Vector3 center, Vector2 size, Color color)
        {
            float w = size.x * 0.5f, d = size.y * 0.5f, y = center.y + 0.02f;
            Place(0, new Vector3(center.x, y, center.z - d), new Vector3(size.x + OutlineWidth, 0.03f, OutlineWidth), color);
            Place(1, new Vector3(center.x, y, center.z + d), new Vector3(size.x + OutlineWidth, 0.03f, OutlineWidth), color);
            Place(2, new Vector3(center.x - w, y, center.z), new Vector3(OutlineWidth, 0.03f, size.y + OutlineWidth), color);
            Place(3, new Vector3(center.x + w, y, center.z), new Vector3(OutlineWidth, 0.03f, size.y + OutlineWidth), color);
        }

        public void ClearOutline()
        {
            foreach (var bar in _outline)
                if (bar.gameObject.activeSelf) bar.gameObject.SetActive(false);
        }

        public bool OutlineShown { get { return _outline[0].gameObject.activeSelf; } }
        public Vector3 OutlineCenter { get { return (_outline[0].localPosition + _outline[1].localPosition) * 0.5f; } }

        private void Place(int i, Vector3 position, Vector3 size, Color color)
        {
            var bar = _outline[i];
            bar.localPosition = position;
            bar.localScale = size;
            var material = ToyKit.Mat(color, 0f, 0.2f);
            if (_outlineRenderers[i].sharedMaterial != material) _outlineRenderers[i].sharedMaterial = material;
            if (!bar.gameObject.activeSelf) bar.gameObject.SetActive(true);
        }

        private void BuildOutline()
        {
            var group = new GameObject("Outline").transform;
            group.SetParent(Root, false);
            for (int i = 0; i < 4; i++)
            {
                var bar = ToyKit.Piece(group, PrimitiveType.Cube, Vector3.zero, Vector3.one, ToyKit.Mat(Look.Player, 0f, 0.2f));
                bar.name = "Bar " + i;
                _outline[i] = bar.transform;
                _outlineRenderers[i] = bar.GetComponent<Renderer>();
                bar.SetActive(false);
            }
        }

        // ---------------------------------------------------------------- camera

        /// <summary>
        /// Aims the camera between two views (M1.5-A5): the whole table (<see cref="ViewBox"/> under the HUD, for Build)
        /// at <paramref name="toArena"/> 0, the arena (<see cref="ArenaBox"/> between the HUD and the fight's bottom bar,
        /// <paramref name="bottom"/>) at 1; in between it flies, easing in and out. <paramref name="top"/> and
        /// <paramref name="bottom"/> are fractions of the screen's height. Both views are solved again only when the
        /// screen's size or the bars change.
        /// </summary>
        public void Aim(Camera camera, float top, float bottom, float toArena)
        {
            if (camera == null) return;
            if (camera.pixelWidth != _aimedWidth || camera.pixelHeight != _aimedHeight || Mathf.Abs(top - _aimedTop) > 0.0001f || Mathf.Abs(bottom - _aimedBottom) > 0.0001f)
            {
                _aimedWidth = camera.pixelWidth;
                _aimedHeight = camera.pixelHeight;
                _aimedTop = top;
                _aimedBottom = bottom;
                World3D.Fit(camera, ViewBox, top + 0.01f, 0.015f, 0.015f);
                _tableView = camera.transform.position;
                World3D.Fit(camera, ArenaBox, top + 0.01f, bottom + 0.01f, 0.015f);
                _arenaView = camera.transform.position;
            }
            float k = Mathf.Clamp01(toArena);
            k = k * k * (3f - 2f * k);
            camera.transform.SetPositionAndRotation(Vector3.Lerp(_tableView, _arenaView, k), Quaternion.Euler(World3D.Pitch, 0f, 0f));
        }

        // ---------------------------------------------------------------- scenery

        // Dark walnut: the board, the belt and the benches stand out on it, and names in the players' colours read.
        private static readonly Color Wood = new Color32(82, 64, 52, 255);
        private static readonly Color TeamLight = new Color32(74, 88, 110, 255);
        private static readonly Color MiddleColor = new Color32(70, 72, 80, 255);
        private static readonly Color EnemyLight = new Color32(106, 72, 76, 255);

        private void BuildTable()
        {
            var view = ViewBox;
            float left = view.min.x - 0.4f, right = view.max.x + 0.4f, near = -0.95f, far = ArenaFar + 0.55f;
            ToyKit.Piece(Root, PrimitiveType.Cube, new Vector3((left + right) * 0.5f, -0.15f, (near + far) * 0.5f),
                new Vector3(right - left, 0.3f, far - near), ToyKit.Mat(Wood, 0f, 0.3f)).name = "Table";

            var arena = new GameObject("Arena").transform;
            arena.SetParent(Root, false);
            float width = ArenaWidth, depth = ArenaFar - ArenaNear, mid = (ArenaNear + ArenaFar) * 0.5f;
            ToyKit.Piece(arena, PrimitiveType.Cube, new Vector3(0f, 0.01f, mid), new Vector3(width + 0.16f, 0.02f, depth + 0.16f),
                ToyKit.Mat(new Color32(46, 48, 56, 255), 0f, 0.2f)).name = "Mat";
            float team = _arena.TeamZone * _perMil, enemy = _arena.EnemyZone * _perMil;
            Zone(arena, "Team zone", ArenaLeft, team, TeamLight);
            Zone(arena, "Middle", ArenaLeft + team, width - team - enemy, MiddleColor);
            Zone(arena, "Enemy zone", -ArenaLeft - enemy, enemy, EnemyLight);
            var line = ToyKit.Mat(new Color32(214, 204, 184, 255), 0f, 0.3f);
            ToyKit.Piece(arena, PrimitiveType.Cube, new Vector3(ArenaLeft + team, 0.035f, mid), new Vector3(0.05f, 0.02f, depth), line).name = "Team line";
            ToyKit.Piece(arena, PrimitiveType.Cube, new Vector3(-ArenaLeft - enemy, 0.035f, mid), new Vector3(0.05f, 0.02f, depth), line).name = "Enemy line";
        }

        private void Zone(Transform parent, string name, float left, float width, Color color)
        {
            float mid = (ArenaNear + ArenaFar) * 0.5f;
            ToyKit.Piece(parent, PrimitiveType.Cube, new Vector3(left + width * 0.5f, 0.026f, mid), new Vector3(width - 0.06f, 0.012f, ArenaFar - ArenaNear - 0.06f),
                ToyKit.Mat(color, 0f, 0.25f)).name = name;
        }

        private void BuildBelt()
        {
            var belt = new GameObject("Belt").transform;
            belt.SetParent(Root, false);
            float length = BeltEnd - BeltStart;
            float mid = (BeltStart + BeltEnd) * 0.5f;
            var frame = ToyKit.Mat(new Color32(70, 74, 84, 255), 0.4f, 0.45f);
            var rail = ToyKit.Mat(new Color32(150, 156, 168, 255), 0.6f, 0.55f);
            var rubber = ToyKit.Mat(new Color32(40, 42, 48, 255), 0f, 0.3f);
            ToyKit.Piece(belt, PrimitiveType.Cube, new Vector3(mid, 0.035f, BeltZ), new Vector3(length + 0.5f, 0.07f, BeltDepth + 0.2f), frame).name = "Frame";
            ToyKit.Piece(belt, PrimitiveType.Cube, new Vector3(mid, BeltTop - 0.015f, BeltZ), new Vector3(length, 0.03f, BeltDepth - 0.04f), rubber).name = "Surface";
            ToyKit.Piece(belt, PrimitiveType.Cube, new Vector3(mid, 0.08f, BeltZ - BeltDepth * 0.5f - 0.04f), new Vector3(length + 0.5f, 0.16f, 0.06f), rail).name = "Rail near";
            ToyKit.Piece(belt, PrimitiveType.Cube, new Vector3(mid, 0.08f, BeltZ + BeltDepth * 0.5f + 0.04f), new Vector3(length + 0.5f, 0.16f, 0.06f), rail).name = "Rail far";
            ToyKit.Piece(belt, PrimitiveType.Cylinder, new Vector3(BeltStart - 0.12f, 0.085f, BeltZ), new Vector3(0.17f, BeltDepth, 0.17f), rail, new Vector3(90f, 0f, 0f)).name = "Roller in";
            ToyKit.Piece(belt, PrimitiveType.Cylinder, new Vector3(BeltEnd + 0.12f, 0.085f, BeltZ), new Vector3(0.17f, BeltDepth, 0.17f), rail, new Vector3(90f, 0f, 0f)).name = "Roller out";

            var hopper = ToyKit.Mat(new Color32(88, 96, 110, 255), 0.3f, 0.4f);
            var h = HopperPoint;
            ToyKit.Piece(belt, PrimitiveType.Cube, new Vector3(h.x, HopperHeight * 0.5f, h.z), new Vector3(HopperSize, HopperHeight, HopperSize), hopper).name = "Hopper";
            ToyKit.Piece(belt, PrimitiveType.Cube, new Vector3(h.x, HopperHeight + 0.01f, h.z), new Vector3(HopperSize - 0.12f, 0.02f, HopperSize - 0.12f), rubber).name = "Hopper top";
            ToyKit.Piece(belt, PrimitiveType.Cube, new Vector3(h.x + HopperSize * 0.5f + 0.06f, 0.15f, h.z), new Vector3(0.12f, 0.06f, 0.5f), rail, new Vector3(0f, 0f, -25f)).name = "Chute";
        }
    }
}
