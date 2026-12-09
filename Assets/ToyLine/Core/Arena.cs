using System;
using System.Collections.Generic;
using System.Linq;

namespace ToyLine.Core
{
    /// <summary>
    /// The arena fight's numbers (balance.json "arena", plan docs/m15-arena-tasks.md). Lengths are in mils: a thousandth
    /// of a cell, so a cell of the old board is 1000. x runs left (the team's start) to right (the enemy's), y from the
    /// near edge (the players' side of the table) to the far one. Times are in ticks.
    /// </summary>
    public sealed class ArenaConfig
    {
        public int Width;
        public int Depth;
        /// <summary>The team starts in x 0..TeamZone, the enemy in x Width−EnemyZone..Width; no obstacle reaches in.</summary>
        public int TeamZone;
        public int EnemyZone;
        /// <summary>Cell of the AI's path grid; Width and Depth are multiples of it.</summary>
        public int NavCell;
        /// <summary>Two obstacles (or an obstacle and the near or far edge) either touch or leave at least this much room.</summary>
        public int MinGap;
        public int UnitRadius;
        public int BossRadius;
        /// <summary>Speed in mils per tick = SpeedScale / moveTicks of the body.</summary>
        public int SpeedScale;
        /// <summary>A melee blow reaches this far beyond the attacker's edge.</summary>
        public int MeleeReach;
        /// <summary>Cosine of half the melee sector, in thousandths (500: a 120° sector).</summary>
        public int MeleeArcCos;
        public int MeleeTargets;
        /// <summary>A melee hit pushes its target this far away from the attacker (not a boss).</summary>
        public int Knockback;
        /// <summary>Mils per tick of the team's projectiles, and of the enemy's (slower, so they can be dodged).</summary>
        public int ProjectileSpeed;
        public int EnemyProjectileSpeed;
        /// <summary>A projectile flies range × this far.</summary>
        public int ProjectileRangePerCell;
        public int ProjectileRadius;
        /// <summary>A healer reaches range × this far.</summary>
        public int HealReachPerCell;
        public int AuraRadius;
        /// <summary>An AI within this distance of a living Guard of the other side attacks the nearest Guard.</summary>
        public int GuardRadius;
        public int DashTicks;
        public int DashSpeedPercent;
        public int DashCooldownTicks;
        /// <summary>A hero this close to a downed teammate can wind it up by holding the button WindTicks long.</summary>
        public int WindReach;
        public int WindTicks;
        public int WindHpPercent;
        /// <summary>A downed hero nobody winds up stands up by itself after this long.</summary>
        public int SelfWindTicks;
        public int SelfWindHpPercent;
        /// <summary>The 3-2-1 at the start: nobody acts.</summary>
        public int CountdownTicks;
        public int MaxTicks;
        /// <summary>
        /// Overtime, so a fight of healers does not stall to the timeout: from this tick (countdown included; 0 = never)
        /// nobody heals or regenerates, and every hit grows by OvertimeRampPercent for each second of overtime begun.
        /// </summary>
        public int OvertimeTicks;
        public int OvertimeRampPercent;
        /// <summary>A ranged AI stops at this share of its reach.</summary>
        public int RangedStopPercent;
        public int JackRingRadius;
        public int JackRingTicks;
        /// <summary>An AI hero goes to wind up a downed teammate this close, when no enemy stands within BotWindSafe of it.</summary>
        public int BotWindRange;
        public int BotWindSafe;

        public List<string> Validate()
        {
            var e = new List<string>();
            if (NavCell < 1) e.Add("arena.navCell < 1");
            else if (Width < 1 || Depth < 1 || Width % NavCell != 0 || Depth % NavCell != 0) e.Add("arena.width and depth must be positive multiples of navCell");
            if (TeamZone < 1 || EnemyZone < 1 || TeamZone + EnemyZone >= Width) e.Add("arena: start zones invalid");
            if (UnitRadius < 1 || BossRadius < UnitRadius) e.Add("arena: radii invalid");
            if (MinGap < 2 * BossRadius) e.Add("arena.minGap must let a boss through (2 × bossRadius)");
            if (SpeedScale < 1) e.Add("arena.speedScale < 1");
            if (MeleeReach < 1 || MeleeArcCos <= -1000 || MeleeArcCos >= 1000 || MeleeTargets < 1 || Knockback < 0) e.Add("arena: melee invalid");
            if (ProjectileSpeed < 1 || EnemyProjectileSpeed < 1 || ProjectileRangePerCell < 1 || ProjectileRadius < 1) e.Add("arena: projectiles invalid");
            if (HealReachPerCell < 1 || AuraRadius < 1 || GuardRadius < 0) e.Add("arena: heal, aura or guard invalid");
            if (DashTicks < 1 || DashSpeedPercent < 100 || DashCooldownTicks < DashTicks) e.Add("arena: dash invalid");
            if (WindReach < 1 || WindTicks < 1 || SelfWindTicks <= WindTicks) e.Add("arena: wind-up invalid");
            if (WindHpPercent < 1 || WindHpPercent > 100 || SelfWindHpPercent < 1 || SelfWindHpPercent > 100) e.Add("arena: wind-up HP invalid");
            if (CountdownTicks < 0 || MaxTicks <= CountdownTicks) e.Add("arena: countdown or maxTicks invalid");
            if (OvertimeTicks < 0 || (OvertimeTicks > 0 && (OvertimeTicks < CountdownTicks || OvertimeTicks >= MaxTicks)) || OvertimeRampPercent < 0)
                e.Add("arena: overtime invalid");
            if (RangedStopPercent < 1 || RangedStopPercent > 100) e.Add("arena.rangedStopPercent invalid");
            if (JackRingRadius < 1 || JackRingTicks < 1) e.Add("arena: Jack's ring invalid");
            if (BotWindRange < WindReach || BotWindSafe < 0) e.Add("arena: bot wind-up invalid");
            return e;
        }
    }

    /// <summary>What a player fights with when they have no toy on the table: the bare wind-up key.</summary>
    public sealed class BareHeroConfig
    {
        public int Hp;
        public int Armor;
        public int MoveTicks;
        public int Damage;
        public int Range;
        public int Interval;
    }

    /// <summary>balance.json "hero": how a player's hero differs from the same toy as a helper.</summary>
    public sealed class HeroConfig
    {
        public int HpPercent;
        public int SpeedPercent;
        public BareHeroConfig Bare;

        public List<string> Validate()
        {
            var e = new List<string>();
            if (HpPercent < 1 || SpeedPercent < 1) e.Add("hero: percents invalid");
            if (Bare == null || Bare.Hp < 1 || Bare.Armor < 0 || Bare.MoveTicks < 1 || Bare.Damage < 1 || Bare.Range < 1 || Bare.Interval < 1) e.Add("hero.bare invalid");
            return e;
        }
    }

    public enum ObstacleShape { Box, Round }

    /// <summary>What an obstacle looks like on the table; the fight only knows its shape.</summary>
    public enum ObstacleLook { Book, Block, Ruler, Cup, Spool }

    /// <summary>
    /// A thing on the arena nothing passes: a box (centre, width along x, depth along y) or a round one (centre, radius).
    /// </summary>
    public sealed class Obstacle
    {
        public ObstacleShape Shape;
        public ObstacleLook Look;
        public int X;
        public int Y;
        /// <summary>Box only; even, so the half sizes are whole mils.</summary>
        public int W;
        public int D;
        /// <summary>Round only.</summary>
        public int R;

        public int HalfW { get { return Shape == ObstacleShape.Box ? W / 2 : R; } }
        public int HalfD { get { return Shape == ObstacleShape.Box ? D / 2 : R; } }
        public int MinX { get { return X - HalfW; } }
        public int MaxX { get { return X + HalfW; } }
        public int MinY { get { return Y - HalfD; } }
        public int MaxY { get { return Y + HalfD; } }

        /// <summary>A circle of <paramref name="radius"/> at (x, y) does not overlap this obstacle (touching is clear).</summary>
        public bool Clear(long x, long y, long radius)
        {
            if (Shape == ObstacleShape.Round)
            {
                long dx = x - X, dy = y - Y, reach = R + radius;
                return dx * dx + dy * dy >= reach * reach;
            }
            long ax = Math.Abs(x - X), ay = Math.Abs(y - Y);
            if (radius == 0) return ax >= HalfW || ay >= HalfD;
            long ox = Math.Max(0, ax - HalfW), oy = Math.Max(0, ay - HalfD);
            return ox * ox + oy * oy >= radius * radius;
        }

        public override string ToString()
        {
            return Look + (Shape == ObstacleShape.Box ? " box " + W + "×" + D : " r" + R) + " at " + X + "," + Y;
        }
    }

    /// <summary>One map of arenas.json.</summary>
    public sealed class ArenaLayout
    {
        public string Id;
        /// <summary>Used on boss rounds only (and only there).</summary>
        public bool Boss;
        public List<Obstacle> Obstacles = new List<Obstacle>();

        /// <summary>Whether a body of <paramref name="radius"/> can go straight from one point to the other without overlapping an obstacle (touching is fine).</summary>
        public bool LineClear(int x1, int y1, int x2, int y2, int radius)
        {
            int minX = Math.Min(x1, x2) - radius, maxX = Math.Max(x1, x2) + radius;
            int minY = Math.Min(y1, y2) - radius, maxY = Math.Max(y1, y2) + radius;
            for (int i = 0; i < Obstacles.Count; i++)
            {
                var o = Obstacles[i];
                // Out of the swept box by at least the radius: nothing to check (touching is clear).
                if (maxX <= o.MinX || minX >= o.MaxX || maxY <= o.MinY || minY >= o.MaxY) continue;
                if (!Geometry.SweepClear(o, x1, y1, x2, y2, radius)) return false;
            }
            return true;
        }

        public override string ToString() { return Id; }
    }

    /// <summary>The arena maps (Data/arenas.json) and which one a round is fought on.</summary>
    public sealed class ArenaCatalog
    {
        public const int ArenaStream = 0xA4E4;

        private sealed class File
        {
            public List<ArenaLayout> Arenas = new List<ArenaLayout>();
        }

        private ArenaCatalog(List<ArenaLayout> layouts)
        {
            All = layouts;
        }

        public IReadOnlyList<ArenaLayout> All { get; private set; }

        public ArenaLayout Get(string id)
        {
            foreach (var a in All) if (a.Id == id) return a;
            throw new KeyNotFoundException("Unknown arena " + id);
        }

        /// <summary>The map of <paramref name="round"/>: drawn from the run's seed, among the boss maps on a boss round.</summary>
        public ArenaLayout For(ulong seed, int round, bool bossRound)
        {
            var options = All.Where(a => a.Boss == bossRound).ToList();
            var rng = new Rng(Rng.Derive(seed, round, ArenaStream));
            return options[rng.Range(0, options.Count)];
        }

        public static ArenaCatalog FromJson(string json, ArenaConfig cfg)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            var file = Json.Deserialize<File>(json);
            if (file == null || file.Arenas == null || file.Arenas.Count == 0) throw new FormatException("arenas.json: no arenas");
            var errors = Validate(file.Arenas, cfg);
            if (errors.Count > 0) throw new FormatException("arenas.json: " + string.Join("; ", errors));
            return new ArenaCatalog(file.Arenas);
        }

        /// <summary>Every problem found, so one test run lists every bad map.</summary>
        public static List<string> Validate(IList<ArenaLayout> layouts, ArenaConfig cfg)
        {
            var e = new List<string>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var a in layouts)
            {
                string who = string.IsNullOrEmpty(a.Id) ? "(no id)" : a.Id;
                if (string.IsNullOrEmpty(a.Id)) e.Add("an arena has no id");
                else if (!ids.Add(a.Id)) e.Add(who + ": duplicate id");
                if (a.Obstacles == null) { e.Add(who + ": no obstacle list"); continue; }
                int before = e.Count;
                for (int i = 0; i < a.Obstacles.Count; i++) CheckObstacle(e, who, i, a.Obstacles[i], cfg);
                if (e.Count > before) continue; // shapes first; the rest assumes them sane
                for (int i = 0; i < a.Obstacles.Count; i++)
                    for (int j = i + 1; j < a.Obstacles.Count; j++)
                        CheckPair(e, who, i, j, a.Obstacles[i], a.Obstacles[j], cfg.MinGap);
                if (e.Count > before) continue;
                CheckReach(e, who, a, cfg, cfg.UnitRadius, "a toy");
                CheckReach(e, who, a, cfg, cfg.BossRadius, "a boss");
            }
            if (!layouts.Any(a => !a.Boss)) e.Add("no arena for ordinary rounds");
            if (!layouts.Any(a => a.Boss)) e.Add("no arena for boss rounds");
            return e;
        }

        private static void CheckObstacle(List<string> e, string who, int i, Obstacle o, ArenaConfig cfg)
        {
            string what = who + " obstacle " + i + " (" + o + ")";
            if (o.Shape == ObstacleShape.Box)
            {
                if (o.W <= 0 || o.D <= 0 || o.W % 2 != 0 || o.D % 2 != 0 || o.R != 0) { e.Add(what + ": a box needs even w and d > 0 and no r"); return; }
                if (o.Look != ObstacleLook.Book && o.Look != ObstacleLook.Block && o.Look != ObstacleLook.Ruler) e.Add(what + ": not a box look");
            }
            else
            {
                if (o.R <= 0 || o.W != 0 || o.D != 0) { e.Add(what + ": a round obstacle needs r > 0 and no w or d"); return; }
                if (o.Look != ObstacleLook.Cup && o.Look != ObstacleLook.Spool) e.Add(what + ": not a round look");
            }
            // A step of a moving body must not reach past the obstacle's middle (ArenaSim.MoveSubStep), or it is pushed out on the far side.
            int half = o.Shape == ObstacleShape.Box ? Math.Min(o.W, o.D) / 2 : o.R;
            if (half + cfg.UnitRadius <= ArenaSim.MoveSubStep) e.Add(what + ": too thin, a dash could pass through it");
            if (o.MinY < 0 || o.MaxY > cfg.Depth || o.MinX < 0 || o.MaxX > cfg.Width) { e.Add(what + ": outside the arena"); return; }
            if (o.MinX < cfg.TeamZone) e.Add(what + ": in the team's start zone");
            if (o.MaxX > cfg.Width - cfg.EnemyZone) e.Add(what + ": in the enemy's start zone");
            int near = o.MinY, far = cfg.Depth - o.MaxY;
            if (near > 0 && near < cfg.MinGap) e.Add(what + ": " + near + " from the near edge, less than " + cfg.MinGap);
            if (far > 0 && far < cfg.MinGap) e.Add(what + ": " + far + " from the far edge, less than " + cfg.MinGap);
        }

        /// <summary>Two obstacles may touch (a wall) but not overlap; if they do not touch, a boss must pass between them.</summary>
        private static void CheckPair(List<string> e, string who, int i, int j, Obstacle a, Obstacle b, int minGap)
        {
            if (b.Shape == ObstacleShape.Box && a.Shape == ObstacleShape.Round)
            {
                var t = a; a = b; b = t;
            }
            bool overlap, touch, wide;
            long g = minGap;
            if (a.Shape == ObstacleShape.Box && b.Shape == ObstacleShape.Box)
            {
                long ax = Math.Abs((long)a.X - b.X), ay = Math.Abs((long)a.Y - b.Y);
                long sx = a.HalfW + b.HalfW, sy = a.HalfD + b.HalfD;
                overlap = ax < sx && ay < sy;
                long dx = Math.Max(0, ax - sx), dy = Math.Max(0, ay - sy);
                touch = !overlap && dx == 0 && dy == 0;
                wide = dx * dx + dy * dy >= g * g;
            }
            else if (a.Shape == ObstacleShape.Box)
            {
                long dx = Math.Max(0, Math.Abs((long)b.X - a.X) - a.HalfW), dy = Math.Max(0, Math.Abs((long)b.Y - a.Y) - a.HalfD);
                long q = dx * dx + dy * dy, r = b.R;
                overlap = q < r * r;
                touch = q == r * r;
                wide = q >= (r + g) * (r + g);
            }
            else
            {
                long dx = (long)a.X - b.X, dy = (long)a.Y - b.Y, q = dx * dx + dy * dy, r = a.R + b.R;
                overlap = q < r * r;
                touch = q == r * r;
                wide = q >= (r + g) * (r + g);
            }
            if (overlap) e.Add(who + ": obstacles " + i + " and " + j + " overlap");
            else if (!touch && !wide) e.Add(who + ": obstacles " + i + " and " + j + " leave a gap narrower than " + minGap);
        }

        /// <summary>Every free cell of the path grid is reachable from the others, and both start zones have free cells.</summary>
        private static void CheckReach(List<string> e, string who, ArenaLayout a, ArenaConfig cfg, int radius, string what)
        {
            var grid = new NavGrid(a, cfg, radius);
            int start = -1;
            bool team = false, enemy = false;
            for (int i = 0; i < grid.Count; i++)
            {
                if (!grid.IsFree(i)) continue;
                int x = grid.CenterX(i);
                if (x < cfg.TeamZone) { team = true; if (start < 0) start = i; }
                if (x > cfg.Width - cfg.EnemyZone) enemy = true;
            }
            if (!team || !enemy) { e.Add(who + ": no room for " + what + " in a start zone"); return; }
            var dist = grid.Distances(start);
            int cut = 0;
            for (int i = 0; i < grid.Count; i++) if (grid.IsFree(i) && dist[i] < 0) cut++;
            if (cut > 0) e.Add(who + ": " + cut + " cells " + what + " cannot reach from the team's start");
        }
    }

    /// <summary>
    /// The AI's path grid for one radius: a cell is free when a circle of that radius at its centre is inside the arena
    /// and clear of every obstacle. <see cref="Distances"/> is a distance field (10 per straight step, 14 per diagonal;
    /// a diagonal only when both straight neighbours are free, so paths do not cut corners).
    /// </summary>
    public sealed class NavGrid
    {
        public const int Straight = 10;
        public const int Diagonal = 14;

        private static readonly int[] StepX = { 1, -1, 0, 0, 1, 1, -1, -1 };
        private static readonly int[] StepY = { 0, 0, 1, -1, 1, -1, 1, -1 };

        private readonly bool[] _free;
        /// <summary>Per cell, a bit per step in <see cref="StepX"/> order: the neighbour is free and, on a diagonal, no corner is cut.</summary>
        private readonly byte[] _moves;
        private readonly int[] _offset = new int[StepX.Length];
        /// <summary>Dial's buckets, reused by every <see cref="Distances"/> call.</summary>
        private int[][] _bucket;
        private int[] _bucketCount;

        public NavGrid(ArenaLayout layout, ArenaConfig cfg, int radius)
        {
            Cell = cfg.NavCell;
            Cols = cfg.Width / Cell;
            Rows = cfg.Depth / Cell;
            Radius = radius;
            _free = new bool[Cols * Rows];
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Cols; c++)
                {
                    int x = c * Cell + Cell / 2, y = r * Cell + Cell / 2;
                    bool free = x >= radius && y >= radius && x <= cfg.Width - radius && y <= cfg.Depth - radius;
                    if (free)
                        foreach (var o in layout.Obstacles)
                            if (!o.Clear(x, y, radius)) { free = false; break; }
                    _free[r * Cols + c] = free;
                }
            }
            for (int s = 0; s < StepX.Length; s++) _offset[s] = StepY[s] * Cols + StepX[s];
            _moves = new byte[_free.Length];
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Cols; c++)
                {
                    if (!_free[r * Cols + c]) continue;
                    int m = 0;
                    for (int s = 0; s < StepX.Length; s++)
                    {
                        int nc = c + StepX[s], nr = r + StepY[s];
                        if (!IsFree(nc, nr)) continue;
                        if (s >= 4 && (!IsFree(nc, r) || !IsFree(c, nr))) continue;
                        m |= 1 << s;
                    }
                    _moves[r * Cols + c] = (byte)m;
                }
            }
        }

        public int Cell { get; private set; }
        public int Cols { get; private set; }
        public int Rows { get; private set; }
        public int Radius { get; private set; }
        public int Count { get { return _free.Length; } }

        public bool IsFree(int index) { return _free[index]; }
        public bool IsFree(int col, int row) { return col >= 0 && row >= 0 && col < Cols && row < Rows && _free[row * Cols + col]; }
        public int Index(int col, int row) { return row * Cols + col; }
        public int CenterX(int index) { return (index % Cols) * Cell + Cell / 2; }
        public int CenterY(int index) { return (index / Cols) * Cell + Cell / 2; }

        /// <summary>Whether a body in cell <paramref name="index"/> may step to the neighbour <paramref name="step"/> (0..7: +x, −x, +y, −y, then the diagonals).</summary>
        public bool CanStep(int index, int step) { return (_moves[index] & (1 << step)) != 0; }

        /// <summary>The cell one <paramref name="step"/> from <paramref name="index"/> (check <see cref="CanStep"/> first).</summary>
        public int Neighbour(int index, int step) { return index + _offset[step]; }

        /// <summary>The cell a point is in (clamped to the grid).</summary>
        public int IndexOf(int x, int y)
        {
            int c = Math.Min(Cols - 1, Math.Max(0, x / Cell)), r = Math.Min(Rows - 1, Math.Max(0, y / Cell));
            return r * Cols + c;
        }

        /// <summary>
        /// Cost to reach every cell from <paramref name="from"/> (−1: cannot). Dial's algorithm: costs are 10 and 14, so
        /// 15 buckets in a ring hold everything still to do. Not for two threads at once (the buckets are reused).
        /// </summary>
        public int[] Distances(int from)
        {
            var dist = new int[_free.Length];
            for (int i = 0; i < dist.Length; i++) dist[i] = -1;
            if (!_free[from]) return dist;
            const int Buckets = Diagonal + 1;
            if (_bucket == null)
            {
                // A cell sits in one bucket at most once at a time: the costs it is queued with differ and lie within 14 of each other.
                _bucket = new int[Buckets][];
                for (int b = 0; b < Buckets; b++) _bucket[b] = new int[_free.Length];
                _bucketCount = new int[Buckets];
            }
            else
            {
                Array.Clear(_bucketCount, 0, Buckets);
            }
            dist[from] = 0;
            _bucket[0][_bucketCount[0]++] = from;
            int pending = 1;
            for (int cost = 0; pending > 0; cost++)
            {
                int b = cost % Buckets;
                var bucket = _bucket[b];
                for (int k = 0; k < _bucketCount[b]; k++)
                {
                    int i = bucket[k];
                    pending--;
                    if (dist[i] != cost) continue; // queued again later with a lower cost
                    int moves = _moves[i];
                    for (int s = 0; s < 8; s++)
                    {
                        if ((moves & (1 << s)) == 0) continue;
                        int n = i + _offset[s];
                        int d = cost + (s >= 4 ? Diagonal : Straight);
                        if (dist[n] >= 0 && dist[n] <= d) continue;
                        dist[n] = d;
                        int nb = d % Buckets;
                        _bucket[nb][_bucketCount[nb]++] = n;
                        pending++;
                    }
                }
                _bucketCount[b] = 0;
            }
            return dist;
        }
    }

    /// <summary>Integer helpers for the fight: exact, the same on every machine.</summary>
    public static class IntMath
    {
        /// <summary>⌊√long.MaxValue⌋: the largest root whose square fits in a long.</summary>
        public const long MaxRoot = 3037000499L;

        /// <summary>⌊√n⌋ for n ≥ 0.</summary>
        public static long Sqrt(long n)
        {
            if (n < 0) throw new ArgumentOutOfRangeException("n");
            if (n < 2) return n;
            // The double square root is only a guess; the integer checks make the answer exact on every machine. The
            // guess is kept at or below MaxRoot, so neither square overflows.
            long r = Math.Min((long)Math.Sqrt(n), MaxRoot);
            while (r * r > n) r--;
            while (r < MaxRoot && (r + 1) * (r + 1) <= n) r++;
            return r;
        }
    }
}
