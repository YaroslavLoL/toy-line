using System;
using System.Collections.Generic;

namespace ToyLine.Core
{
    /// <summary>
    /// What a fighter wants this tick: a player's keys and mouse, or the AI's decision. Plain fields so it goes over
    /// the wire as it is (A6).
    /// </summary>
    public struct Intent : IEquatable<Intent>
    {
        /// <summary>Direction to walk, each −1000..1000; longer than 1000 is cut to 1000 (WASD diagonals walk no faster).</summary>
        public int MoveX;
        public int MoveY;
        /// <summary>The point aimed at, in arena mils.</summary>
        public int AimX;
        public int AimY;
        /// <summary>Use the tool (held).</summary>
        public bool Attack;
        /// <summary>Start a dash (heroes only; ignored while it recharges).</summary>
        public bool Dash;
        /// <summary>Wind up a downed teammate in reach (held).</summary>
        public bool Wind;

        public static readonly Intent Idle = new Intent();

        public bool Equals(Intent o)
        {
            return MoveX == o.MoveX && MoveY == o.MoveY && AimX == o.AimX && AimY == o.AimY && Attack == o.Attack && Dash == o.Dash && Wind == o.Wind;
        }

        public override bool Equals(object obj) { return obj is Intent && Equals((Intent)obj); }
        public override int GetHashCode() { return ((MoveX * 31 + MoveY) * 31 + AimX) * 31 + AimY + (Attack ? 1 : 0) + (Dash ? 2 : 0) + (Wind ? 4 : 0); }

        public override string ToString()
        {
            return "move " + MoveX + "," + MoveY + " aim " + AimX + "," + AimY + (Attack ? " attack" : "") + (Dash ? " dash" : "") + (Wind ? " wind" : "");
        }
    }

    /// <summary>One fighter as it enters the arena.</summary>
    public sealed class ArenaUnit
    {
        public UnitStats Stats;
        /// <summary>Start position in mils.</summary>
        public int X;
        public int Y;
        /// <summary>The player whose toy this is; −1 for the enemy.</summary>
        public int Owner = -1;
        /// <summary>The player's hero: it takes the player's intents (or the AI's once the player is gone), and is downed, not destroyed.</summary>
        public bool Hero;
        /// <summary>ToyId of a team toy, the generation index of an enemy, −1 for a bare hero.</summary>
        public int SourceId;
        public string Label;
        public BossConfig Boss;

        public static ArenaUnit FromToy(ToyBlueprint toy, SynergyLevels synergy, BalanceConfig cfg, int owner, bool hero, int x, int y, int sourceId)
        {
            var stats = UnitStats.From(toy, synergy, cfg);
            if (hero) stats.MaxHp = Math.Max(1, stats.MaxHp * cfg.Hero.HpPercent / 100);
            return new ArenaUnit { Stats = stats, X = x, Y = y, Owner = owner, Hero = hero, SourceId = sourceId, Label = toy.ToString() };
        }

        /// <summary>A player with no toy fights as the bare wind-up key (balance "hero.bare"; the hero HP bonus is not applied).</summary>
        public static ArenaUnit Bare(BalanceConfig cfg, int owner, int x, int y)
        {
            var b = cfg.Hero.Bare;
            var stats = new UnitStats
            {
                MaxHp = b.Hp,
                Armor = b.Armor,
                Damage = b.Damage,
                Range = b.Range,
                Interval = Math.Max(cfg.Battle.MinInterval, b.Interval),
                MoveTicks = b.MoveTicks,
                Kind = ToolKind.Attack,
                Behavior = Behavior.Brawler,
            };
            return new ArenaUnit { Stats = stats, X = x, Y = y, Owner = owner, Hero = true, SourceId = -1, Label = "bare" };
        }

        /// <summary>A boss: its numbers scaled for the player count (balance "army.bossScalePercent").</summary>
        public static ArenaUnit FromBoss(BossConfig boss, int players, BalanceConfig cfg, int x, int y, int sourceId)
        {
            var stats = new UnitStats
            {
                MaxHp = (boss.Hp * cfg.BossScalePercent(players) + 50) / 100,
                Armor = boss.Armor,
                Damage = (boss.Damage * cfg.BossScalePercent(players) + 50) / 100,
                Range = boss.Range,
                Interval = Math.Max(cfg.Battle.MinInterval, boss.Interval),
                MoveTicks = boss.MoveTicks,
                Kind = ToolKind.Attack,
                Behavior = boss.Behavior,
            };
            return new ArenaUnit { Stats = stats, X = x, Y = y, SourceId = sourceId, Label = boss.Id, Boss = boss };
        }

        /// <summary>An enemy toy.</summary>
        public static ArenaUnit FromEnemy(UnitStats stats, int x, int y, int sourceId, string label)
        {
            return new ArenaUnit { Stats = stats, X = x, Y = y, SourceId = sourceId, Label = label };
        }
    }

    /// <summary>A fighter during the arena fight. Read-only for the game; only <see cref="ArenaSim"/> changes it.</summary>
    public sealed class Fighter
    {
        public int Id;
        public Side Side;
        public int Owner;
        public bool Hero;
        /// <summary>A hero the AI drives (its player left, or a bot).</summary>
        public bool Ai;
        public UnitStats Stats;
        public BossConfig Boss;
        public int SourceId;
        public string Label;
        public int Radius;
        /// <summary>Mils per tick at a full walk.</summary>
        public int Speed;

        public int Hp;
        public int X;
        public int Y;
        /// <summary>Where it looks, a direction of length ~1000.</summary>
        public int FaceX = 1000;
        public int FaceY;
        public int Cooldown;
        public int DashLeft;
        public int DashCooldown;
        public int DashX;
        public int DashY;
        /// <summary>A hero at 0 HP lies here until it is wound up.</summary>
        public bool Down;
        public int DownTicks;
        public int WindProgress;
        /// <summary>False once a toy (not a hero) is out of the fight.</summary>
        public bool Alive = true;
        /// <summary>The AI's current target (fighter id), −1 for none.</summary>
        public int Target = -1;
        /// <summary>Jack-in-the-Box: ticks until it lands on its ring (0: no ring).</summary>
        public int RingLeft;
        public int RingX;
        public int RingY;

        /// <summary>In the fight and on its feet: can act, be hit, block.</summary>
        public bool Standing { get { return Alive && !Down; } }
        public bool Dashing { get { return DashLeft > 0; } }

        public Fighter Copy()
        {
            return (Fighter)MemberwiseClone();
        }
    }

    /// <summary>A projectile in flight.</summary>
    public sealed class Projectile
    {
        public int Id;
        /// <summary>The fighter that fired it.</summary>
        public int Shooter;
        public Side Side;
        public int X;
        public int Y;
        /// <summary>Direction of length ~1000.</summary>
        public int DirX;
        public int DirY;
        public int Speed;
        /// <summary>How much farther it may fly.</summary>
        public int Left;
        public int Damage;

        public Projectile Copy() { return (Projectile)MemberwiseClone(); }
    }

    public enum ArenaEventType
    {
        /// <summary>A melee blow (Unit; X, Y the direction).</summary>
        Swing,
        /// <summary>A projectile fired (Unit; Target = projectile id).</summary>
        Shoot,
        /// <summary>Damage (Unit = who dealt it, −1 for none; Target = who took it; Amount).</summary>
        Hit,
        /// <summary>A projectile that struck an obstacle or flew out (Target = projectile id; X, Y where).</summary>
        Miss,
        Heal,
        Regen,
        Dash,
        /// <summary>A hero fell (Target).</summary>
        Down,
        /// <summary>A downed hero is back up (Target; Unit = the winder, −1 when it got up by itself).</summary>
        Up,
        /// <summary>A toy is out (Target).</summary>
        Death,
        /// <summary>Jack's ring appears (Unit; X, Y its centre).</summary>
        Ring,
        /// <summary>Jack lands (Unit; X, Y).</summary>
        Land,
    }

    public struct ArenaEvent
    {
        public int Tick;
        public ArenaEventType Type;
        public int Unit;
        public int Target;
        public int Amount;
        public int X;
        public int Y;

        public override string ToString()
        {
            return Tick + " " + Type + " u" + Unit + (Target >= 0 ? " → " + Target : "") + (Amount != 0 ? " " + Amount : "") + " (" + X + "," + Y + ")";
        }
    }

    /// <summary>
    /// The arena fight (plan docs/m15-arena-tasks.md, brief §3.4): integers only, no randomness, so the same units,
    /// map and intents give the same fight on every machine. Each tick: regen and recharges; every standing fighter
    /// decides (heroes from their player's intent, the rest from <see cref="ArenaAi"/>, all from the state at the start
    /// of the tick); moves in id order; overlapping bodies are pushed apart; blows and shots in id order (damage lands
    /// at once); projectiles fly; downed heroes are wound up; then the end is checked. In overtime (from
    /// arena.overtimeTicks) nobody heals or regenerates and hits grow every second, so a fight does not stall.
    /// </summary>
    public sealed class ArenaSim
    {
        /// <summary>
        /// The longest step a body takes between obstacle checks, in mils. A walk is shorter; a dash is split. Every
        /// obstacle is thicker than this past a body's edge (<see cref="ArenaCatalog"/> checks), so nothing goes through one.
        /// </summary>
        public const int MoveSubStep = 250;

        private readonly BalanceConfig _cfg;
        private readonly ArenaConfig _a;
        private readonly ArenaLayout _layout;
        private readonly List<Fighter> _fighters = new List<Fighter>();
        private readonly List<Projectile> _projectiles = new List<Projectile>();
        private readonly List<ArenaEvent> _events = new List<ArenaEvent>();
        /// <summary>Scratch for a melee blow's targets.</summary>
        private readonly List<Fighter> _hits = new List<Fighter>();
        private readonly long[] _maxHp = new long[2];
        private Intent[] _intents = new Intent[0];
        private int _nextProjectile = 1;
        private int _eventCount;

        public ArenaSim(BalanceConfig cfg, ArenaLayout layout, IList<ArenaUnit> team, IList<ArenaUnit> enemies)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            if (cfg.Arena == null || cfg.Hero == null) throw new ArgumentException("balance has no arena");
            if (layout == null) throw new ArgumentNullException("layout");
            _cfg = cfg;
            _a = cfg.Arena;
            _layout = layout;
            int n = Math.Max(team.Count, enemies.Count);
            for (int i = 0; i < n; i++)
            {
                if (i < team.Count) Add(team[i], Side.Team);
                if (i < enemies.Count) Add(enemies[i], Side.Enemy);
            }
            Ai = new ArenaAi(this);
            CheckEnd();
        }

        private ArenaSim(ArenaSim other)
        {
            _cfg = other._cfg;
            _a = other._a;
            _layout = other._layout;
            foreach (var f in other._fighters) _fighters.Add(f.Copy());
            foreach (var p in other._projectiles) _projectiles.Add(p.Copy());
            _maxHp[0] = other._maxHp[0];
            _maxHp[1] = other._maxHp[1];
            _nextProjectile = other._nextProjectile;
            _eventCount = other._eventCount;
            Tick = other.Tick;
            Result = other.Result;
            Ai = other.Ai.CopyFor(this);
        }

        public BalanceConfig Config { get { return _cfg; } }
        public ArenaConfig Arena { get { return _a; } }
        public ArenaLayout Layout { get { return _layout; } }
        internal ArenaAi Ai { get; private set; }

        public int Tick { get; private set; }
        public bool IsOver { get { return Result != null; } }
        public BattleResult Result { get; private set; }
        public bool InCountdown { get { return Tick < _a.CountdownTicks; } }
        /// <summary>Overtime (arena.overtimeTicks): no healing or regen, and hits grow every second.</summary>
        public bool InOvertime { get { return IsOvertime(Tick); } }

        private bool IsOvertime(int tick) { return _a.OvertimeTicks > 0 && tick >= _a.OvertimeTicks; }

        /// <summary>What a hit is worth at <paramref name="tick"/>, in percent: 100, plus overtimeRampPercent for each second of overtime begun.</summary>
        public int DamagePercent(int tick)
        {
            if (!IsOvertime(tick)) return 100;
            return 100 + _a.OvertimeRampPercent * ((tick - _a.OvertimeTicks) / _cfg.TicksPerSecond + 1);
        }

        public IReadOnlyList<Fighter> Fighters { get { return _fighters; } }
        public IReadOnlyList<Projectile> Projectiles { get { return _projectiles; } }
        /// <summary>Events since the start (a <see cref="Clone"/> starts with none).</summary>
        public IReadOnlyList<ArenaEvent> Events { get { return _events; } }

        /// <summary>The hero of <paramref name="player"/>, null if they have none here.</summary>
        public Fighter HeroOf(int player)
        {
            foreach (var f in _fighters) if (f.Hero && f.Owner == player) return f;
            return null;
        }

        /// <summary>From now on the AI drives this player's hero (they left, or a bot plays it).</summary>
        public void SetAi(int player, bool ai)
        {
            var hero = HeroOf(player);
            if (hero != null) hero.Ai = ai;
        }

        /// <summary>A copy that steps exactly like this one, for prediction. Its event list starts empty.</summary>
        public ArenaSim Clone()
        {
            return new ArenaSim(this);
        }

        /// <summary>Plays to the end with no player input (every hero driven by the AI).</summary>
        public BattleResult RunWithAi()
        {
            foreach (var f in _fighters) if (f.Hero) f.Ai = true;
            while (!IsOver) Step(null);
            return Result;
        }

        // ---------------------------------------------------------------- one tick

        /// <summary>One tick. <paramref name="inputs"/>[p] is player p's intent; missing ones are idle. Nothing happens once the fight is over.</summary>
        public void Step(IReadOnlyList<Intent> inputs)
        {
            if (IsOver) return;
            int tick = Tick;
            if (tick < _a.CountdownTicks)
            {
                Tick = tick + 1;
                return;
            }

            // Regen and recharges.
            var b = _cfg.Battle;
            foreach (var f in _fighters)
            {
                if (!f.Standing) continue;
                if (f.Cooldown > 0) f.Cooldown--;
                if (f.DashCooldown > 0) f.DashCooldown--;
                if (tick % b.RegenTicks == 0 && f.Stats.Regen > 0 && f.Hp < f.Stats.MaxHp && !IsOvertime(tick))
                {
                    int amount = Math.Min(f.Stats.Regen, f.Stats.MaxHp - f.Hp);
                    f.Hp += amount;
                    Emit(tick, ArenaEventType.Regen, f.Id, f.Id, amount, f.X, f.Y);
                }
            }

            // Everyone decides from the same state.
            if (_intents.Length != _fighters.Count) _intents = new Intent[_fighters.Count];
            for (int i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (!f.Standing) { _intents[i] = Intent.Idle; continue; }
                if (f.Hero && !f.Ai)
                    _intents[i] = inputs != null && f.Owner >= 0 && f.Owner < inputs.Count ? inputs[f.Owner] : Intent.Idle;
                else
                    _intents[i] = Ai.Think(f, tick);
            }

            for (int i = 0; i < _fighters.Count; i++) if (_fighters[i].Standing) Move(_fighters[i], _intents[i], tick);
            Separate();
            for (int i = 0; i < _fighters.Count; i++)
            {
                var f = _fighters[i];
                if (f.Standing && _intents[i].Attack && f.Cooldown == 0 && !f.Dashing) Use(f, _intents[i], tick);
            }
            FlyProjectiles(tick);
            Ai.AfterTick(tick);
            WindUp(tick);

            Tick = tick + 1;
            CheckEnd();
        }

        // ---------------------------------------------------------------- moving

        private void Move(Fighter f, Intent intent, int tick)
        {
            int ax = intent.AimX - f.X, ay = intent.AimY - f.Y;
            if (ax != 0 || ay != 0) Geometry.Normalize(ax, ay, 1000, out f.FaceX, out f.FaceY);

            int mx = Clamp(intent.MoveX, -1000, 1000), my = Clamp(intent.MoveY, -1000, 1000);
            if ((long)mx * mx + (long)my * my > 1000L * 1000) Geometry.Normalize(mx, my, 1000, out mx, out my);

            if (f.Hero && intent.Dash && f.DashCooldown == 0 && !f.Dashing)
            {
                int dx = mx, dy = my;
                if (dx == 0 && dy == 0) { dx = f.FaceX; dy = f.FaceY; }
                Geometry.Normalize(dx, dy, 1000, out f.DashX, out f.DashY);
                if (f.DashX != 0 || f.DashY != 0)
                {
                    f.DashLeft = _a.DashTicks;
                    f.DashCooldown = _a.DashCooldownTicks;
                    Emit(tick, ArenaEventType.Dash, f.Id, -1, 0, f.DashX, f.DashY);
                }
            }

            long vx, vy;
            if (f.Dashing)
            {
                long speed = (long)f.Speed * _a.DashSpeedPercent / 100;
                vx = f.DashX * speed / 1000;
                vy = f.DashY * speed / 1000;
                f.DashLeft--;
            }
            else
            {
                vx = (long)mx * f.Speed / 1000;
                vy = (long)my * f.Speed / 1000;
            }
            if (vx == 0 && vy == 0) return;
            // In steps of at most MoveSubStep, each pushed out of the obstacles: one long step (a dash) could land past
            // the middle of a thin wall and be pushed out on its far side.
            int steps = (int)((IntMath.Sqrt(vx * vx + vy * vy) + MoveSubStep - 1) / MoveSubStep);
            long doneX = 0, doneY = 0;
            for (int s = 1; s <= steps; s++)
            {
                long tx = vx * s / steps, ty = vy * s / steps;
                f.X += (int)(tx - doneX);
                f.Y += (int)(ty - doneY);
                doneX = tx;
                doneY = ty;
                Resolve(f);
            }
        }

        /// <summary>Pushes a fighter out of every obstacle it overlaps and back inside the arena.</summary>
        private void Resolve(Fighter f) { Fit(f.Radius, ref f.X, ref f.Y); }

        /// <summary>Moves a body of <paramref name="radius"/> at (x, y) out of every obstacle it overlaps and back inside the arena.</summary>
        internal void Fit(int radius, ref int x, ref int y)
        {
            for (int pass = 0; pass < 3; pass++)
            {
                bool clear = true;
                foreach (var o in _layout.Obstacles)
                {
                    if (o.Clear(x, y, radius)) continue;
                    clear = false;
                    Geometry.PushOut(o, radius, ref x, ref y);
                }
                x = Clamp(x, radius, _a.Width - radius);
                y = Clamp(y, radius, _a.Depth - radius);
                if (clear) break;
            }
        }

        /// <summary>Puts a fighter at (x, y), out of obstacles (Jack's landing).</summary>
        internal void Place(Fighter f, int x, int y)
        {
            f.X = x;
            f.Y = y;
            Resolve(f);
        }

        /// <summary>Overlapping bodies push each other apart, half each; a boss is not pushed by a toy. Downed heroes do not block.</summary>
        private void Separate()
        {
            for (int i = 0; i < _fighters.Count; i++)
            {
                var a = _fighters[i];
                if (!a.Standing) continue;
                for (int j = i + 1; j < _fighters.Count; j++)
                {
                    var c = _fighters[j];
                    if (!c.Standing) continue;
                    long dx = c.X - a.X, dy = c.Y - a.Y, reach = a.Radius + c.Radius;
                    long d2 = dx * dx + dy * dy;
                    if (d2 >= reach * reach) continue;
                    long len = IntMath.Sqrt(d2);
                    if (len == 0) { dx = 1; dy = 0; len = 1; }
                    long overlap = reach - len;
                    bool aHeavy = a.Boss != null && c.Boss == null, cHeavy = c.Boss != null && a.Boss == null;
                    long pushA = aHeavy ? 0 : cHeavy ? overlap : (overlap + 1) / 2;
                    long pushC = cHeavy ? 0 : aHeavy ? overlap : (overlap + 1) / 2;
                    a.X -= (int)Geometry.DivAway(dx * pushA, len);
                    a.Y -= (int)Geometry.DivAway(dy * pushA, len);
                    c.X += (int)Geometry.DivAway(dx * pushC, len);
                    c.Y += (int)Geometry.DivAway(dy * pushC, len);
                    Resolve(a);
                    Resolve(c);
                }
            }
        }

        // ---------------------------------------------------------------- tools

        private void Use(Fighter f, Intent intent, int tick)
        {
            if (f.Stats.Kind == ToolKind.Heal)
            {
                if (IsOvertime(tick)) return;
                var patient = PatientNear(f, intent.AimX, intent.AimY);
                if (patient == null) return;
                int amount = Math.Min(f.Stats.Heal, patient.Stats.MaxHp - patient.Hp);
                patient.Hp += amount;
                f.Cooldown = EffectiveInterval(f);
                Emit(tick, ArenaEventType.Heal, f.Id, patient.Id, amount, patient.X, patient.Y);
                return;
            }
            if (f.Stats.Damage <= 0) return;
            f.Cooldown = EffectiveInterval(f);
            if (f.Stats.Range <= 1) Swing(f, tick);
            else Shoot(f, tick);
        }

        /// <summary>A melee blow: up to meleeTargets nearest standing enemies in the sector before the fighter.</summary>
        private void Swing(Fighter f, int tick)
        {
            Emit(tick, ArenaEventType.Swing, f.Id, -1, 0, f.FaceX, f.FaceY);
            _hits.Clear();
            foreach (var e in _fighters)
                if (e.Standing && e.Side != f.Side && InMeleeReach(f, e)) _hits.Add(e);
            // The nearest first (ties to the lower id), at most meleeTargets of them; hits land after the choice.
            int count = Math.Min(_hits.Count, _a.MeleeTargets);
            for (int k = 0; k < count; k++)
            {
                int best = k;
                long bestD = Geometry.Dist2(f.X, f.Y, _hits[k].X, _hits[k].Y);
                for (int j = k + 1; j < _hits.Count; j++)
                {
                    long d = Geometry.Dist2(f.X, f.Y, _hits[j].X, _hits[j].Y);
                    if (d < bestD || (d == bestD && _hits[j].Id < _hits[best].Id))
                    {
                        best = j;
                        bestD = d;
                    }
                }
                var swap = _hits[k];
                _hits[k] = _hits[best];
                _hits[best] = swap;
            }
            for (int k = 0; k < count; k++)
            {
                var e = _hits[k];
                Damage(f.Id, e, f.Stats.Damage, tick);
                if (e.Standing && e.Boss == null && _a.Knockback > 0)
                {
                    long dx = e.X - f.X, dy = e.Y - f.Y;
                    if (dx == 0 && dy == 0) { dx = f.FaceX; dy = f.FaceY; }
                    int kx, ky;
                    Geometry.Normalize(dx, dy, _a.Knockback, out kx, out ky);
                    e.X += kx;
                    e.Y += ky;
                    Resolve(e);
                }
            }
        }

        /// <summary>Within melee reach of <paramref name="f"/> and inside the sector it faces.</summary>
        public bool InMeleeReach(Fighter f, Fighter e)
        {
            long dx = e.X - f.X, dy = e.Y - f.Y, reach = MeleeReach(f) + e.Radius;
            long d2 = dx * dx + dy * dy;
            if (d2 > reach * reach) return false;
            if (d2 == 0) return true;
            long dot = dx * f.FaceX + dy * f.FaceY;
            if (dot <= 0 && _a.MeleeArcCos >= 0) return false;
            long faceLen = IntMath.Sqrt((long)f.FaceX * f.FaceX + (long)f.FaceY * f.FaceY);
            long len = IntMath.Sqrt(d2);
            return dot * 1000 >= _a.MeleeArcCos * faceLen * len;
        }

        /// <summary>From the fighter's centre to how far its blow reaches (add the target's radius).</summary>
        public int MeleeReach(Fighter f) { return f.Radius + _a.MeleeReach; }

        /// <summary>How far the fighter's projectile flies.</summary>
        public int ShotRange(Fighter f) { return f.Stats.Range * _a.ProjectileRangePerCell; }

        /// <summary>From the healer's centre to a patient's centre.</summary>
        public int HealReach(Fighter f, Fighter patient) { return f.Stats.Range * _a.HealReachPerCell + f.Radius + patient.Radius; }

        private void Shoot(Fighter f, int tick)
        {
            var p = new Projectile
            {
                Id = _nextProjectile++,
                Shooter = f.Id,
                Side = f.Side,
                X = f.X,
                Y = f.Y,
                DirX = f.FaceX,
                DirY = f.FaceY,
                Speed = f.Side == Side.Team ? _a.ProjectileSpeed : _a.EnemyProjectileSpeed,
                Left = ShotRange(f),
                Damage = f.Stats.Damage,
            };
            _projectiles.Add(p);
            Emit(tick, ArenaEventType.Shoot, f.Id, p.Id, 0, p.X, p.Y);
        }

        /// <summary>The hurt standing ally (not the healer) within reach nearest to the aim point; ties to the lower id.</summary>
        private Fighter PatientNear(Fighter healer, int aimX, int aimY)
        {
            Fighter best = null;
            long bestD = long.MaxValue;
            foreach (var a in _fighters)
            {
                if (!a.Standing || a.Side != healer.Side || a == healer || a.Hp >= a.Stats.MaxHp) continue;
                long reach = HealReach(healer, a);
                if (Geometry.Dist2(healer.X, healer.Y, a.X, a.Y) > reach * reach) continue;
                long d = Geometry.Dist2(aimX, aimY, a.X, a.Y);
                if (d < bestD) { best = a; bestD = d; }
            }
            return best;
        }

        /// <summary>Drum aura (an allied Aura tool within auraRadius, itself included) and a boss's army aura.</summary>
        public int EffectiveInterval(Fighter f)
        {
            var b = _cfg.Battle;
            int interval = f.Stats.Interval;
            bool aura = false;
            int armyPercent = 0;
            long r2 = (long)_a.AuraRadius * _a.AuraRadius;
            foreach (var a in _fighters)
            {
                if (!a.Standing || a.Side != f.Side) continue;
                if (!aura && a.Stats.Kind == ToolKind.Aura && Geometry.Dist2(f.X, f.Y, a.X, a.Y) <= r2) aura = true;
                if (a.Boss != null && a.Boss.ArmyIntervalPercent > 0) armyPercent = a.Boss.ArmyIntervalPercent;
            }
            if (aura) interval = interval * b.AuraIntervalPercent / 100;
            if (armyPercent > 0) interval = interval * armyPercent / 100;
            return Math.Max(b.MinInterval, interval);
        }

        // ---------------------------------------------------------------- projectiles

        /// <summary>Projectiles fly in small steps so none passes through a body; each stops at the first enemy or obstacle.</summary>
        private void FlyProjectiles(int tick)
        {
            const int SubStep = 100;
            int maxRadius = Math.Max(_a.UnitRadius, _a.BossRadius) + _a.ProjectileRadius;
            for (int i = 0; i < _projectiles.Count; i++)
            {
                var p = _projectiles[i];
                int travel = Math.Min(p.Speed, p.Left);
                bool done = false;
                // Only fighters near this tick's flight can be hit (nobody moves while projectiles fly).
                int endX = p.X + (int)((long)p.DirX * travel / 1000), endY = p.Y + (int)((long)p.DirY * travel / 1000);
                int margin = maxRadius + 2 + travel / SubStep; // sub-steps round on their own
                int minX = Math.Min(p.X, endX) - margin, maxX = Math.Max(p.X, endX) + margin;
                int minY = Math.Min(p.Y, endY) - margin, maxY = Math.Max(p.Y, endY) + margin;
                _hits.Clear();
                foreach (var f in _fighters)
                    if (f.Side != p.Side && f.X >= minX && f.X <= maxX && f.Y >= minY && f.Y <= maxY) _hits.Add(f);
                while (travel > 0 && !done)
                {
                    int step = Math.Min(SubStep, travel);
                    p.X += (int)((long)p.DirX * step / 1000);
                    p.Y += (int)((long)p.DirY * step / 1000);
                    travel -= step;
                    p.Left -= step;
                    var victim = FirstHit(p);
                    if (victim != null)
                    {
                        Damage(p.Shooter, victim, p.Damage, tick);
                        done = true;
                    }
                    else if (Blocked(p))
                    {
                        Emit(tick, ArenaEventType.Miss, p.Shooter, p.Id, 0, p.X, p.Y);
                        done = true;
                    }
                }
                if (!done && p.Left <= 0)
                {
                    Emit(tick, ArenaEventType.Miss, p.Shooter, p.Id, 0, p.X, p.Y);
                    done = true;
                }
                if (done)
                {
                    _projectiles.RemoveAt(i);
                    i--;
                }
            }
        }

        /// <summary>The fighter of <see cref="_hits"/> (the candidates, in id order) nearest the projectile within reach.</summary>
        private Fighter FirstHit(Projectile p)
        {
            Fighter best = null;
            long bestD = long.MaxValue;
            foreach (var f in _hits)
            {
                if (!f.Standing || f.Side == p.Side || f.Dashing) continue;
                long reach = f.Radius + _a.ProjectileRadius;
                long d = Geometry.Dist2(p.X, p.Y, f.X, f.Y);
                if (d <= reach * reach && d < bestD) { best = f; bestD = d; }
            }
            return best;
        }

        private bool Blocked(Projectile p)
        {
            if (p.X < 0 || p.Y < 0 || p.X > _a.Width || p.Y > _a.Depth) return true;
            foreach (var o in _layout.Obstacles) if (!o.Clear(p.X, p.Y, _a.ProjectileRadius)) return true;
            return false;
        }

        // ---------------------------------------------------------------- damage, downed heroes

        /// <summary>Overtime grows the hit, then armor applies (at least 1 gets through); a dashing fighter takes nothing.</summary>
        internal void Damage(int source, Fighter target, int raw, int tick)
        {
            if (!target.Standing || target.Dashing) return;
            int percent = DamagePercent(tick);
            if (percent != 100) raw = (int)(((long)raw * percent + 50) / 100);
            int damage = Math.Max(1, raw - target.Stats.Armor);
            target.Hp -= damage;
            Emit(tick, ArenaEventType.Hit, source, target.Id, damage, target.X, target.Y);
            if (target.Hp > 0) return;
            target.Hp = 0;
            target.Target = -1;
            target.DashLeft = 0;
            target.RingLeft = 0;
            if (target.Hero)
            {
                target.Down = true;
                target.DownTicks = 0;
                target.WindProgress = 0;
                Emit(tick, ArenaEventType.Down, source, target.Id, 0, target.X, target.Y);
            }
            else
            {
                target.Alive = false;
                Emit(tick, ArenaEventType.Death, source, target.Id, 0, target.X, target.Y);
            }
        }

        /// <summary>
        /// A downed hero gets up after windTicks in a row with a standing hero of its side in reach holding Wind
        /// (windHpPercent of its HP), or by itself after selfWindTicks (selfWindHpPercent).
        /// </summary>
        private void WindUp(int tick)
        {
            long reach2 = (long)_a.WindReach * _a.WindReach;
            foreach (var f in _fighters)
            {
                if (!f.Alive || !f.Down) continue;
                f.DownTicks++;
                int winder = -1;
                for (int i = 0; i < _fighters.Count; i++)
                {
                    var w = _fighters[i];
                    if (w.Hero && w.Standing && w.Side == f.Side && _intents[i].Wind && Geometry.Dist2(w.X, w.Y, f.X, f.Y) <= reach2)
                    {
                        winder = w.Id;
                        break;
                    }
                }
                f.WindProgress = winder >= 0 ? f.WindProgress + 1 : 0;
                if (winder >= 0 && f.WindProgress >= _a.WindTicks) StandUp(f, _a.WindHpPercent, winder, tick);
                else if (f.DownTicks >= _a.SelfWindTicks) StandUp(f, _a.SelfWindHpPercent, -1, tick);
            }
        }

        private void StandUp(Fighter f, int percent, int winder, int tick)
        {
            f.Down = false;
            f.Hp = Math.Max(1, f.Stats.MaxHp * percent / 100);
            f.DownTicks = 0;
            f.WindProgress = 0;
            f.Cooldown = 0;
            Resolve(f);
            Emit(tick, ArenaEventType.Up, winder, f.Id, f.Hp, f.X, f.Y);
        }

        // ---------------------------------------------------------------- bookkeeping

        private void Add(ArenaUnit unit, Side side)
        {
            if (unit.Stats == null) throw new ArgumentException("An arena unit needs stats");
            if (unit.Hero && (side != Side.Team || unit.Owner < 0)) throw new ArgumentException("A hero belongs to a player of the team");
            if (unit.Hero && HeroOf(unit.Owner) != null) throw new ArgumentException("Player " + unit.Owner + " has two heroes");
            int speed = _a.SpeedScale / Math.Max(1, unit.Stats.MoveTicks);
            if (unit.Hero) speed = speed * _cfg.Hero.SpeedPercent / 100;
            var f = new Fighter
            {
                Id = _fighters.Count,
                Side = side,
                Owner = side == Side.Team ? unit.Owner : -1,
                Hero = unit.Hero,
                Stats = unit.Stats,
                Boss = unit.Boss,
                SourceId = unit.SourceId,
                Label = unit.Label,
                Radius = unit.Boss != null ? _a.BossRadius : _a.UnitRadius,
                Speed = speed,
                Hp = unit.Stats.MaxHp,
                X = unit.X,
                Y = unit.Y,
                FaceX = side == Side.Team ? 1000 : -1000,
            };
            _fighters.Add(f);
            _maxHp[(int)side] += f.Hp;
            Resolve(f);
        }

        internal void Emit(int tick, ArenaEventType type, int unit, int target, int amount, int x, int y)
        {
            _events.Add(new ArenaEvent { Tick = tick, Type = type, Unit = unit, Target = target, Amount = amount, X = x, Y = y });
            _eventCount++;
        }

        private void CheckEnd()
        {
            int team = 0, enemy = 0;
            foreach (var f in _fighters)
            {
                if (!f.Standing) continue;
                if (f.Side == Side.Team) team++;
                else enemy++;
            }
            bool timeUp = Tick >= _a.MaxTicks;
            if (team > 0 && enemy > 0 && !timeUp) return;
            int teamShare = HpPerMille(Side.Team), enemyShare = HpPerMille(Side.Enemy);
            Side winner;
            if (enemy == 0 && team > 0) winner = Side.Team;
            else if (team == 0) winner = Side.Enemy;
            else winner = teamShare > enemyShare ? Side.Team : Side.Enemy; // a draw goes to the house
            Result = new BattleResult
            {
                Winner = winner,
                Ticks = Tick,
                Timeout = team > 0 && enemy > 0,
                TeamHpPerMille = teamShare,
                EnemyHpPerMille = enemyShare,
                TeamAlive = team,
                EnemyAlive = enemy,
            };
            Result.Checksum = Checksum();
        }

        private int HpPerMille(Side side)
        {
            long max = _maxHp[(int)side];
            if (max == 0) return 0;
            long hp = 0;
            foreach (var f in _fighters) if (f.Side == side && f.Standing) hp += f.Hp;
            return (int)(hp * 1000 / max);
        }

        /// <summary>FNV-1a 64 of every fighter and projectile, the event count and the tick (and the winner once over).</summary>
        public ulong Checksum()
        {
            ulong h = Hash.Offset;
            foreach (var f in _fighters)
            {
                h = Hash.Mix(h, f.Id);
                h = Hash.Mix(h, f.Hp);
                h = Hash.Mix(h, f.X);
                h = Hash.Mix(h, f.Y);
                h = Hash.Mix(h, f.FaceX);
                h = Hash.Mix(h, f.FaceY);
                h = Hash.Mix(h, f.Cooldown);
                h = Hash.Mix(h, f.DashLeft);
                h = Hash.Mix(h, f.DashCooldown);
                h = Hash.Mix(h, f.WindProgress);
                h = Hash.Mix(h, f.DownTicks);
                h = Hash.Mix(h, f.Target);
                h = Hash.Mix(h, f.RingLeft);
                h = Hash.Mix(h, f.RingX);
                h = Hash.Mix(h, f.RingY);
                h = Hash.Mix(h, (f.Alive ? 1 : 0) | (f.Down ? 2 : 0) | (f.Ai ? 4 : 0));
            }
            h = Hash.Mix(h, _projectiles.Count);
            foreach (var p in _projectiles)
            {
                h = Hash.Mix(h, p.Id);
                h = Hash.Mix(h, p.X);
                h = Hash.Mix(h, p.Y);
                h = Hash.Mix(h, p.Left);
            }
            h = Hash.Mix(h, _eventCount);
            h = Hash.Mix(h, Tick);
            if (Result != null) h = Hash.Mix(h, (int)Result.Winner);
            return h;
        }

        private static int Clamp(int v, int min, int max) { return v < min ? min : v > max ? max : v; }
    }

    /// <summary>Integer plane geometry for the fight.</summary>
    public static class Geometry
    {
        public static long Dist2(long x1, long y1, long x2, long y2)
        {
            long dx = x2 - x1, dy = y2 - y1;
            return dx * dx + dy * dy;
        }

        /// <summary>(x, y) scaled to about <paramref name="length"/>; (0, 0) stays (0, 0).</summary>
        public static void Normalize(long x, long y, int length, out int nx, out int ny)
        {
            long len = IntMath.Sqrt(x * x + y * y);
            if (len == 0) { nx = ny = 0; return; }
            nx = (int)(x * length / len);
            ny = (int)(y * length / len);
        }

        /// <summary>a / b rounded away from zero (b &gt; 0).</summary>
        public static long DivAway(long a, long b)
        {
            return a >= 0 ? (a + b - 1) / b : -((-a + b - 1) / b);
        }

        /// <summary>
        /// Whether a circle of <paramref name="radius"/> going straight from (x1, y1) to (x2, y2) stays clear of the
        /// obstacle (touching is clear): the distance from the segment to the obstacle is at least the radius.
        /// </summary>
        public static bool SweepClear(Obstacle o, long x1, long y1, long x2, long y2, long radius)
        {
            if (o.Shape == ObstacleShape.Round) return !Near(o.X, o.Y, x1, y1, x2, y2, o.R + radius);
            long r2 = radius * radius;
            if (BoxDist2(o, x1, y1) < r2 || BoxDist2(o, x2, y2) < r2) return false;
            if (Crosses(o, x1, y1, x2, y2)) return false;
            // Neither end is near and the segment does not pass through: the nearest point of the box is a corner.
            return !Near(o.MinX, o.MinY, x1, y1, x2, y2, radius) && !Near(o.MaxX, o.MinY, x1, y1, x2, y2, radius)
                && !Near(o.MinX, o.MaxY, x1, y1, x2, y2, radius) && !Near(o.MaxX, o.MaxY, x1, y1, x2, y2, radius);
        }

        /// <summary>Whether the point (px, py) is nearer than <paramref name="reach"/> to the segment.</summary>
        public static bool Near(long px, long py, long x1, long y1, long x2, long y2, long reach)
        {
            long dx = x2 - x1, dy = y2 - y1;
            long len2 = dx * dx + dy * dy;
            long t = (px - x1) * dx + (py - y1) * dy;
            long r2 = reach * reach;
            if (len2 == 0 || t <= 0) return Dist2(px, py, x1, y1) < r2;
            if (t >= len2) return Dist2(px, py, x2, y2) < r2;
            long cross = (px - x1) * dy - (py - y1) * dx;
            return cross * cross < r2 * len2;
        }

        /// <summary>Squared distance from a point to a box obstacle (0 inside).</summary>
        public static long BoxDist2(Obstacle o, long x, long y)
        {
            long qx = Math.Max(o.MinX, Math.Min(o.MaxX, x)), qy = Math.Max(o.MinY, Math.Min(o.MaxY, y));
            return Dist2(x, y, qx, qy);
        }

        /// <summary>Whether the segment passes through the inside of a box obstacle (running along a side does not).</summary>
        private static bool Crosses(Obstacle o, long x1, long y1, long x2, long y2)
        {
            if (Math.Max(x1, x2) <= o.MinX || Math.Min(x1, x2) >= o.MaxX) return false;
            if (Math.Max(y1, y2) <= o.MinY || Math.Min(y1, y2) >= o.MaxY) return false;
            long dx = x2 - x1, dy = y2 - y1;
            int pos = 0, neg = 0;
            Tally(dx, dy, o.MinX - x1, o.MinY - y1, ref pos, ref neg);
            Tally(dx, dy, o.MaxX - x1, o.MinY - y1, ref pos, ref neg);
            Tally(dx, dy, o.MinX - x1, o.MaxY - y1, ref pos, ref neg);
            Tally(dx, dy, o.MaxX - x1, o.MaxY - y1, ref pos, ref neg);
            return pos > 0 && neg > 0;
        }

        private static void Tally(long dx, long dy, long cx, long cy, ref int pos, ref int neg)
        {
            long s = dx * cy - dy * cx;
            if (s > 0) pos++;
            else if (s < 0) neg++;
        }

        /// <summary>Moves a circle of <paramref name="radius"/> at (x, y) just out of the obstacle, along the shortest way.</summary>
        public static void PushOut(Obstacle o, int radius, ref int x, ref int y)
        {
            if (o.Shape == ObstacleShape.Round)
            {
                long dx = x - o.X, dy = y - o.Y;
                long len = IntMath.Sqrt(dx * dx + dy * dy);
                if (len == 0) { dx = 1; dy = 0; len = 1; }
                long reach = o.R + radius;
                x = o.X + (int)DivAway(dx * reach, len);
                y = o.Y + (int)DivAway(dy * reach, len);
                return;
            }
            int qx = Math.Max(o.MinX, Math.Min(o.MaxX, x)), qy = Math.Max(o.MinY, Math.Min(o.MaxY, y));
            if (qx == x && qy == y)
            {
                // The centre is inside: out through the nearest side (left, right, near, far on a tie).
                int left = x - o.MinX, right = o.MaxX - x, near = y - o.MinY, far = o.MaxY - y;
                int min = Math.Min(Math.Min(left, right), Math.Min(near, far));
                if (min == left) x = o.MinX - radius;
                else if (min == right) x = o.MaxX + radius;
                else if (min == near) y = o.MinY - radius;
                else y = o.MaxY + radius;
                return;
            }
            long ex = x - qx, ey = y - qy;
            long l = IntMath.Sqrt(ex * ex + ey * ey);
            x = qx + (int)DivAway(ex * radius, l);
            y = qy + (int)DivAway(ey * radius, l);
        }
    }
}
