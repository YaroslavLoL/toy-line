using System;
using System.Collections.Generic;

namespace ToyLine.Core
{
    /// <summary>
    /// How fighters nobody controls decide: enemies, helpers, heroes of players who left, bots (plan A3, brief §3.4).
    /// <list type="bullet">
    /// <item>Target by the head's behaviour, as in M0 with Euclidean distance: a standing Guard of the other side
    /// within guardRadius draws the AI (the nearest such Guard); otherwise Brawler and Guard take the nearest enemy,
    /// Sniper the one with the lowest HP, then the nearest. Kept until it falls or retargetTicks pass; ties go to the
    /// lower id.</item>
    /// <item>The way: straight when a body of the fighter's radius can go there without touching an obstacle, else
    /// down a distance field on the path grid (<see cref="NavPaths"/>; a separate grid per radius, so bosses have
    /// theirs), heading for the farthest of the next few path cells it can walk to straight.</item>
    /// <item>Melee closes in and strikes; ranged stops at rangedStopPercent of its reach and shoots only when the line
    /// is clear. A healer goes to the ally with the lowest share of HP; with nobody hurt it keeps near an ally.</item>
    /// <item>An AI hero first winds up a downed teammate within botWindRange when no enemy stands within botWindSafe of
    /// it.</item>
    /// <item>Jack-in-the-Box: every jumpEveryTicks after the countdown it marks a ring at the farthest standing hero
    /// (else the farthest team unit) and crouches; jackRingTicks later it lands there and strikes everyone standing in
    /// the ring. Tin General needs nothing here: it shoots, and its army aura is in the interval.</item>
    /// </list>
    /// Decisions read the fight's state only. The path cache is a pure function of the map and a cell, so clones share
    /// it and still decide exactly like the original.
    /// </summary>
    internal sealed class ArenaAi
    {
        /// <summary>How many path cells ahead the AI looks for one it can walk to straight.</summary>
        public const int Lookahead = 6;
        /// <summary>How far (in cells) to look for a free path cell around a point that is off the grid's free cells.</summary>
        public const int SearchRings = 8;

        private readonly ArenaSim _sim;
        private readonly Dictionary<int, NavPaths> _paths;

        public ArenaAi(ArenaSim sim) : this(sim, new Dictionary<int, NavPaths>())
        {
        }

        private ArenaAi(ArenaSim sim, Dictionary<int, NavPaths> paths)
        {
            _sim = sim;
            _paths = paths;
        }

        public ArenaAi CopyFor(ArenaSim sim) { return new ArenaAi(sim, _paths); }

        /// <summary>
        /// Path grids and fields by map and radius, kept from fight to fight on this thread: a field depends only on the
        /// map, the radius and the goal, so sharing them changes no decision.
        /// </summary>
        [ThreadStatic] private static Dictionary<ArenaLayout, Dictionary<int, NavPaths>> _shared;

        /// <summary>The path grid and fields for bodies of <paramref name="radius"/>.</summary>
        public NavPaths PathsFor(int radius)
        {
            NavPaths paths;
            if (_paths.TryGetValue(radius, out paths)) return paths;
            if (_shared == null) _shared = new Dictionary<ArenaLayout, Dictionary<int, NavPaths>>();
            Dictionary<int, NavPaths> byRadius;
            if (!_shared.TryGetValue(_sim.Layout, out byRadius))
            {
                byRadius = new Dictionary<int, NavPaths>();
                _shared.Add(_sim.Layout, byRadius);
            }
            ulong signature = NavPaths.SignatureOf(_sim.Layout, _sim.Arena, radius);
            if (!byRadius.TryGetValue(radius, out paths) || paths.Signature != signature)
            {
                paths = new NavPaths(_sim.Layout, new NavGrid(_sim.Layout, _sim.Arena, radius)) { Signature = signature };
                byRadius[radius] = paths;
            }
            _paths.Add(radius, paths);
            return paths;
        }

        public Intent Think(Fighter f, int tick)
        {
            if (f.RingLeft > 0) return new Intent { AimX = f.RingX, AimY = f.RingY }; // Jack crouches before the jump
            var intent = new Intent();
            if (f.Hero && WindUp(f, ref intent)) return intent;
            if (f.Stats.Kind == ToolKind.Heal)
            {
                Heal(f, ref intent);
                return intent;
            }
            var target = Target(f, tick);
            if (target == null) return Intent.Idle;
            intent.AimX = target.X;
            intent.AimY = target.Y;
            long d2 = Geometry.Dist2(f.X, f.Y, target.X, target.Y);
            if (f.Stats.Range <= 1)
            {
                long reach = _sim.MeleeReach(f) + target.Radius - 1;
                if (d2 <= reach * reach)
                {
                    intent.Attack = f.Stats.Damage > 0;
                    return intent;
                }
            }
            else
            {
                long reach = (long)_sim.ShotRange(f) * _sim.Arena.RangedStopPercent / 100;
                if (d2 <= reach * reach && _sim.Layout.LineClear(f.X, f.Y, target.X, target.Y, _sim.Arena.ProjectileRadius))
                {
                    intent.Attack = f.Stats.Damage > 0;
                    return intent;
                }
            }
            Steer(f, target.X, target.Y, ref intent);
            return intent;
        }

        // ---------------------------------------------------------------- targets

        private Fighter Target(Fighter f, int tick)
        {
            var all = _sim.Fighters;
            if (f.Target >= 0 && all[f.Target].Standing && tick % _sim.Config.Battle.RetargetTicks != 0) return all[f.Target];
            Fighter best = null;
            long bestD = long.MaxValue;
            long guard2 = (long)_sim.Arena.GuardRadius * _sim.Arena.GuardRadius;
            foreach (var e in all)
            {
                if (!e.Standing || e.Side == f.Side || e.Stats.Behavior != Behavior.Guard) continue;
                long d = Geometry.Dist2(f.X, f.Y, e.X, e.Y);
                if (d <= guard2 && d < bestD)
                {
                    best = e;
                    bestD = d;
                }
            }
            if (best == null)
            {
                bool sniper = f.Stats.Behavior == Behavior.Sniper;
                long bestHp = long.MaxValue;
                foreach (var e in all)
                {
                    if (!e.Standing || e.Side == f.Side) continue;
                    long d = Geometry.Dist2(f.X, f.Y, e.X, e.Y);
                    long hp = sniper ? e.Hp : 0;
                    if (hp < bestHp || (hp == bestHp && d < bestD))
                    {
                        best = e;
                        bestHp = hp;
                        bestD = d;
                    }
                }
            }
            f.Target = best != null ? best.Id : -1;
            return best;
        }

        /// <summary>To the ally with the lowest share of HP (not itself) and heal it in reach; nobody hurt: keep near the nearest ally, a non-healer first.</summary>
        private void Heal(Fighter f, ref Intent intent)
        {
            Fighter patient = null;
            long bestShare = long.MaxValue;
            foreach (var a in _sim.Fighters)
            {
                if (!a.Standing || a.Side != f.Side || a == f || a.Hp >= a.Stats.MaxHp) continue;
                long share = (long)a.Hp * 1000 / a.Stats.MaxHp;
                if (share < bestShare)
                {
                    patient = a;
                    bestShare = share;
                }
            }
            if (patient != null)
            {
                intent.AimX = patient.X;
                intent.AimY = patient.Y;
                long reach = _sim.HealReach(f, patient) - 1;
                if (Geometry.Dist2(f.X, f.Y, patient.X, patient.Y) <= reach * reach) intent.Attack = true;
                else Steer(f, patient.X, patient.Y, ref intent);
                return;
            }

            Fighter buddy = null;
            bool buddyHeals = true;
            long buddyD = long.MaxValue;
            foreach (var a in _sim.Fighters)
            {
                if (!a.Standing || a.Side != f.Side || a == f) continue;
                bool heals = a.Stats.Kind == ToolKind.Heal;
                long d = Geometry.Dist2(f.X, f.Y, a.X, a.Y);
                if ((buddyHeals && !heals) || (heals == buddyHeals && d < buddyD))
                {
                    buddy = a;
                    buddyHeals = heals;
                    buddyD = d;
                }
            }
            if (buddy == null) return;
            intent.AimX = buddy.X;
            intent.AimY = buddy.Y;
            long keep = _sim.HealReach(f, buddy) / 2;
            if (buddyD > keep * keep) Steer(f, buddy.X, buddy.Y, ref intent);
        }

        /// <summary>An AI hero goes to the nearest downed teammate within botWindRange and holds Wind, unless an enemy stands within botWindSafe.</summary>
        private bool WindUp(Fighter f, ref Intent intent)
        {
            var a = _sim.Arena;
            Fighter down = null;
            long downD = (long)a.BotWindRange * a.BotWindRange + 1;
            foreach (var t in _sim.Fighters)
            {
                if (!t.Hero || !t.Alive || !t.Down || t.Side != f.Side) continue;
                long d = Geometry.Dist2(f.X, f.Y, t.X, t.Y);
                if (d < downD)
                {
                    down = t;
                    downD = d;
                }
            }
            if (down == null) return false;
            long safe2 = (long)a.BotWindSafe * a.BotWindSafe;
            foreach (var e in _sim.Fighters)
                if (e.Standing && e.Side != f.Side && Geometry.Dist2(f.X, f.Y, e.X, e.Y) < safe2) return false;
            intent.AimX = down.X;
            intent.AimY = down.Y;
            long reach = a.WindReach * 3L / 4; // well inside, so a push from a teammate does not break the wind-up
            if (downD <= reach * reach) intent.Wind = true;
            else Steer(f, down.X, down.Y, ref intent);
            return true;
        }

        // ---------------------------------------------------------------- the way

        /// <summary>Sets the walk direction (length 1000) towards (x, y): straight when the way is clear, else along the path grid.</summary>
        private void Steer(Fighter f, int x, int y, ref Intent intent)
        {
            int wx = x, wy = y;
            if (!_sim.Layout.LineClear(f.X, f.Y, x, y, f.Radius))
            {
                var paths = PathsFor(f.Radius);
                int way = paths.Waypoint(f.X, f.Y, x, y);
                if (way >= 0)
                {
                    wx = paths.Grid.CenterX(way);
                    wy = paths.Grid.CenterY(way);
                }
            }
            Geometry.Normalize(wx - f.X, wy - f.Y, 1000, out intent.MoveX, out intent.MoveY);
        }

        // ---------------------------------------------------------------- bosses

        /// <summary>After everyone has acted: Jack-in-the-Box's rings and landings.</summary>
        public void AfterTick(int tick)
        {
            int t = tick - _sim.Arena.CountdownTicks;
            foreach (var f in _sim.Fighters)
            {
                if (f.Boss == null || f.Boss.JumpEveryTicks <= 0 || !f.Standing) continue;
                if (f.RingLeft > 0)
                {
                    f.RingLeft--;
                    if (f.RingLeft == 0) Land(f, tick);
                }
                else if (t > 0 && t % f.Boss.JumpEveryTicks == 0)
                {
                    MarkRing(f, tick);
                }
            }
        }

        private void MarkRing(Fighter jack, int tick)
        {
            var far = Farthest(jack, true) ?? Farthest(jack, false);
            if (far == null) return;
            int x = far.X, y = far.Y;
            _sim.Fit(jack.Radius, ref x, ref y);
            jack.RingX = x;
            jack.RingY = y;
            jack.RingLeft = _sim.Arena.JackRingTicks;
            jack.Target = far.Id;
            _sim.Emit(tick, ArenaEventType.Ring, jack.Id, far.Id, 0, x, y);
        }

        private void Land(Fighter jack, int tick)
        {
            _sim.Place(jack, jack.RingX, jack.RingY);
            _sim.Emit(tick, ArenaEventType.Land, jack.Id, -1, 0, jack.RingX, jack.RingY);
            long r2 = (long)_sim.Arena.JackRingRadius * _sim.Arena.JackRingRadius;
            foreach (var e in _sim.Fighters)
                if (e.Standing && e.Side != jack.Side && Geometry.Dist2(jack.RingX, jack.RingY, e.X, e.Y) <= r2)
                    _sim.Damage(jack.Id, e, jack.Stats.Damage, tick);
        }

        /// <summary>The standing opponent farthest from <paramref name="f"/> (heroes only, or anyone); ties to the lower id.</summary>
        private Fighter Farthest(Fighter f, bool heroes)
        {
            Fighter best = null;
            long bestD = -1;
            foreach (var e in _sim.Fighters)
            {
                if (!e.Standing || e.Side == f.Side || (heroes && !e.Hero)) continue;
                long d = Geometry.Dist2(f.X, f.Y, e.X, e.Y);
                if (d > bestD)
                {
                    best = e;
                    bestD = d;
                }
            }
            return best;
        }
    }

    /// <summary>
    /// Paths on one <see cref="NavGrid"/>: distance fields to a cell, cached. A field depends only on the grid and the
    /// cell, so the cache never changes a decision; clones of a fight share it.
    /// </summary>
    public sealed class NavPaths
    {
        public const int CacheLimit = 128;

        private readonly Dictionary<int, int[]> _fields = new Dictionary<int, int[]>();
        private readonly ArenaLayout _layout;

        public NavPaths(ArenaLayout layout, NavGrid grid)
        {
            if (layout == null) throw new ArgumentNullException("layout");
            if (grid == null) throw new ArgumentNullException("grid");
            _layout = layout;
            Grid = grid;
        }

        /// <summary>The grid, for bodies of its <see cref="NavGrid.Radius"/>.</summary>
        public NavGrid Grid { get; private set; }
        /// <summary>Fields computed so far (cache misses), for tests and profiling.</summary>
        public int FieldsBuilt { get; private set; }

        /// <summary>What the grid was built from (<see cref="SignatureOf"/>): a changed map or arena size gets a new grid.</summary>
        public ulong Signature { get; set; }

        public static ulong SignatureOf(ArenaLayout layout, ArenaConfig cfg, int radius)
        {
            ulong h = Hash.Mix(Hash.Offset, radius);
            h = Hash.Mix(h, cfg.Width);
            h = Hash.Mix(h, cfg.Depth);
            h = Hash.Mix(h, cfg.NavCell);
            foreach (var o in layout.Obstacles)
            {
                h = Hash.Mix(h, (int)o.Shape);
                h = Hash.Mix(h, o.X);
                h = Hash.Mix(h, o.Y);
                h = Hash.Mix(h, o.W);
                h = Hash.Mix(h, o.D);
                h = Hash.Mix(h, o.R);
            }
            return h;
        }

        /// <summary>Cost from every cell to <paramref name="cell"/> (−1: cannot reach).</summary>
        public int[] Field(int cell)
        {
            int[] field;
            if (_fields.TryGetValue(cell, out field)) return field;
            if (_fields.Count >= CacheLimit) _fields.Clear();
            field = Grid.Distances(cell);
            _fields.Add(cell, field);
            FieldsBuilt++;
            return field;
        }

        /// <summary>
        /// The free cell nearest to (x, y) by its centre, its own cell first; with a field, only cells that reach the
        /// field's goal. −1 if there is none within <paramref name="maxRings"/> cells.
        /// </summary>
        public int NearestFree(int x, int y, int[] field, int maxRings)
        {
            var g = Grid;
            int own = g.IndexOf(x, y);
            if (g.IsFree(own) && (field == null || field[own] >= 0)) return own;
            int c0 = own % g.Cols, r0 = own / g.Cols;
            int best = -1, foundRing = -1;
            long bestD = long.MaxValue;
            for (int ring = 1; ring <= maxRings; ring++)
            {
                if (foundRing >= 0 && ring > foundRing + 1) break; // a farther ring can still hold a nearer centre, not two farther
                for (int r = r0 - ring; r <= r0 + ring; r++)
                {
                    for (int c = c0 - ring; c <= c0 + ring; c++)
                    {
                        if (Math.Max(Math.Abs(r - r0), Math.Abs(c - c0)) != ring || !g.IsFree(c, r)) continue;
                        int i = g.Index(c, r);
                        if (field != null && field[i] < 0) continue;
                        long d = Geometry.Dist2(x, y, g.CenterX(i), g.CenterY(i));
                        if (d < bestD)
                        {
                            best = i;
                            bestD = d;
                            if (foundRing < 0) foundRing = ring;
                        }
                    }
                }
            }
            return best;
        }

        /// <summary>The neighbour one step nearer the field's goal (no cutting corners); −1 at the goal.</summary>
        public int Downhill(int[] field, int cell)
        {
            var g = Grid;
            int best = -1, bestD = field[cell];
            for (int s = 0; s < 8; s++)
            {
                if (!g.CanStep(cell, s)) continue;
                int n = g.Neighbour(cell, s);
                if (field[n] >= 0 && field[n] < bestD)
                {
                    best = n;
                    bestD = field[n];
                }
            }
            return best;
        }

        /// <summary>
        /// The path cell a body at (x, y) should head for on its way to (tx, ty): of the next <see cref="ArenaAi.Lookahead"/>
        /// cells down the field, the farthest it can walk to straight, or the first one if it can walk to none. Off the
        /// free cells it heads back to the nearest one first. −1: no path (walk straight).
        /// </summary>
        public int Waypoint(int x, int y, int tx, int ty)
        {
            int radius = Grid.Radius;
            // The goal is the free cell nearest the middle of the 2 × 2 block the target is in: a moving target changes
            // the field half as often, and the last few hundred mils are walked straight.
            int block = 2 * Grid.Cell;
            int goal = NearestFree(tx / block * block + Grid.Cell, ty / block * block + Grid.Cell, null, ArenaAi.SearchRings);
            if (goal < 0) return -1;
            var field = Field(goal);
            int start = NearestFree(x, y, field, ArenaAi.SearchRings);
            if (start < 0) return -1;
            int way = -1, first = -1;
            int c = start;
            if (start != Grid.IndexOf(x, y))
            {
                first = start;
                if (!_layout.LineClear(x, y, Grid.CenterX(start), Grid.CenterY(start), radius)) return start;
                way = start;
            }
            for (int k = 0; k < ArenaAi.Lookahead; k++)
            {
                c = Downhill(field, c);
                if (c < 0) break;
                if (first < 0) first = c;
                if (!_layout.LineClear(x, y, Grid.CenterX(c), Grid.CenterY(c), radius)) break;
                way = c;
            }
            return way >= 0 ? way : first;
        }
    }
}
