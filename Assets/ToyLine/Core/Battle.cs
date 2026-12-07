using System;
using System.Collections.Generic;

namespace ToyLine.Core
{
    public enum Side { Team, Enemy }

    /// <summary>One fighter as it enters the battle: numbers, starting cell and where it came from.</summary>
    public sealed class BattleUnit
    {
        public UnitStats Stats;
        public int X;
        public int Y;
        /// <summary>ToyId of a team toy, the generation index of an enemy.</summary>
        public int SourceId;
        public string Label;
        /// <summary>Set for a boss; null for a toy.</summary>
        public BossConfig Boss;

        public static BattleUnit FromToy(ToyBlueprint toy, SynergyLevels synergy, BalanceConfig cfg, int x, int y, int sourceId)
        {
            return new BattleUnit { Stats = UnitStats.From(toy, synergy, cfg), X = x, Y = y, SourceId = sourceId, Label = toy.ToString() };
        }

        public static BattleUnit FromBoss(BossConfig boss, int players, BalanceConfig cfg, int x, int y, int sourceId)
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
            return new BattleUnit { Stats = stats, X = x, Y = y, SourceId = sourceId, Label = boss.Id, Boss = boss };
        }
    }

    /// <summary>A unit during the battle. Read-only for the game; only <see cref="BattleSim"/> changes it.</summary>
    public sealed class UnitState
    {
        public int Id;
        public Side Side;
        public UnitStats Stats;
        public BossConfig Boss;
        public int SourceId;
        public string Label;
        public int Hp;
        public int X;
        public int Y;
        public int Cooldown;
        public int MoveCounter;
        /// <summary>Unit id of the current enemy target, −1 for none.</summary>
        public int Target = -1;
        public bool Alive = true;
    }

    public enum BattleEventType { Move, Attack, Heal, Regen, Death, Teleport }

    /// <summary>What the battle player animates. <c>Unit</c> acts; <c>Target</c> receives (−1 when unused).</summary>
    public struct BattleEvent
    {
        public int Tick;
        public BattleEventType Type;
        public int Unit;
        public int Target;
        public int Amount;
        public int X;
        public int Y;

        public override string ToString()
        {
            return Tick + " " + Type + " u" + Unit + (Target >= 0 ? " → u" + Target : "") + (Amount != 0 ? " " + Amount : "") +
                   (Type == BattleEventType.Move || Type == BattleEventType.Teleport ? " (" + X + "," + Y + ")" : "");
        }
    }

    public sealed class BattleResult
    {
        public Side Winner;
        /// <summary>Ticks simulated (the last one is <c>Ticks − 1</c>).</summary>
        public int Ticks;
        public bool Timeout;
        /// <summary>Remaining HP in per mille of the side's total maximum HP.</summary>
        public int TeamHpPerMille;
        public int EnemyHpPerMille;
        public int TeamAlive;
        public int EnemyAlive;
        public ulong Checksum;
        public List<BattleEvent> Events;
        public List<UnitState> Units;

        public bool TeamWon { get { return Winner == Side.Team; } }
    }

    /// <summary>
    /// The auto-battle of brief §3.4. Integers only, no randomness: the same input gives the same events and checksum on
    /// every machine, which is what lets M1 send only commands over the network.
    /// Units act one after another in unit-id order (ids alternate team / enemy); damage lands at once and a unit that
    /// drops to 0 HP is out immediately.
    /// </summary>
    public sealed class BattleSim
    {
        private static readonly int[] JumpDx = { -1, -1, -1, 0, 0, 1, 1, 1 }; // W, NW, SW, N, S, E, NE, SE
        private static readonly int[] JumpDy = { 0, -1, 1, -1, 1, 0, -1, 1 };

        private readonly BalanceConfig _cfg;
        private readonly List<UnitState> _units = new List<UnitState>();
        private readonly List<BattleEvent> _events = new List<BattleEvent>();
        private readonly int[] _cells;
        private readonly int _cols;
        private readonly int _rows;
        private readonly long[] _maxHp = new long[2];
        private readonly int[] _alive = new int[2];

        public int Tick { get; private set; }
        public bool IsOver { get { return Result != null; } }
        public BattleResult Result { get; private set; }
        public IReadOnlyList<UnitState> Units { get { return _units; } }
        public IReadOnlyList<BattleEvent> Events { get { return _events; } }

        public BattleSim(IList<BattleUnit> team, IList<BattleUnit> enemies, BalanceConfig cfg)
        {
            _cfg = cfg;
            _cols = cfg.Board.Columns;
            _rows = cfg.Board.Rows;
            _cells = new int[_cols * _rows];
            int n = Math.Max(team.Count, enemies.Count);
            for (int i = 0; i < n; i++)
            {
                if (i < team.Count) Add(team[i], Side.Team);
                if (i < enemies.Count) Add(enemies[i], Side.Enemy);
            }
            CheckEnd(false);
        }

        public static BattleResult Run(IList<BattleUnit> team, IList<BattleUnit> enemies, BalanceConfig cfg)
        {
            return new BattleSim(team, enemies, cfg).Run();
        }

        /// <summary>Plays to the end.</summary>
        public BattleResult Run()
        {
            while (!IsOver) Step();
            return Result;
        }

        /// <summary>Simulates one tick (50 ms). Does nothing once the battle is over.</summary>
        public void Step()
        {
            if (IsOver) return;
            int tick = Tick;
            for (int i = 0; i < _units.Count; i++)
            {
                var u = _units[i];
                if (!u.Alive) continue;
                if (_alive[(int)Opponent(u.Side)] == 0) break;
                Act(u, tick);
            }
            Tick = tick + 1;
            CheckEnd(Tick >= _cfg.Battle.MaxTicks);
        }

        // ------------------------------------------------------------------ one unit's turn

        private void Act(UnitState u, int tick)
        {
            var b = _cfg.Battle;
            if (tick > 0 && tick % b.RegenTicks == 0 && u.Stats.Regen > 0 && u.Hp < u.Stats.MaxHp)
            {
                int amount = Math.Min(u.Stats.Regen, u.Stats.MaxHp - u.Hp);
                u.Hp += amount;
                Emit(tick, BattleEventType.Regen, u.Id, u.Id, amount, u.X, u.Y);
            }
            if (u.Cooldown > 0) u.Cooldown--;

            if (u.Boss != null && u.Boss.JumpEveryTicks > 0 && tick > 0 && tick % u.Boss.JumpEveryTicks == 0) Jump(u, tick);

            if (u.Target < 0 || !_units[u.Target].Alive || tick % b.RetargetTicks == 0) u.Target = ChooseTarget(u);
            if (u.Target < 0) return;
            var target = _units[u.Target];

            if (Distance(u, target) > u.Stats.Range)
            {
                Move(u, target, tick);
                return;
            }
            u.MoveCounter = 0;
            if (u.Cooldown > 0) return;

            if (u.Stats.Kind == ToolKind.Heal)
            {
                var patient = Patient(u);
                if (patient == null) return;
                int amount = Math.Min(u.Stats.Heal, patient.Stats.MaxHp - patient.Hp);
                patient.Hp += amount;
                u.Cooldown = EffectiveInterval(u);
                Emit(tick, BattleEventType.Heal, u.Id, patient.Id, amount, patient.X, patient.Y);
                return;
            }
            if (u.Stats.Damage <= 0) return;

            int damage = Math.Max(1, u.Stats.Damage - target.Stats.Armor);
            target.Hp -= damage;
            u.Cooldown = EffectiveInterval(u);
            Emit(tick, BattleEventType.Attack, u.Id, target.Id, damage, target.X, target.Y);
            if (target.Hp <= 0) Kill(target, tick);
        }

        /// <summary>
        /// A living enemy Guard within guardRadius overrides everything (nearest Guard). Otherwise Brawler and Guard take
        /// the nearest enemy, Sniper the enemy with the lowest HP (then the nearest). Ties go to the lower unit id.
        /// </summary>
        private int ChooseTarget(UnitState u)
        {
            var side = Opponent(u.Side);
            int best = -1, bestKey1 = int.MaxValue, bestKey2 = int.MaxValue;
            for (int i = 0; i < _units.Count; i++)
            {
                var e = _units[i];
                if (!e.Alive || e.Side != side || e.Stats.Behavior != Behavior.Guard) continue;
                int d = Distance(u, e);
                if (d <= _cfg.Battle.GuardRadius && d < bestKey1)
                {
                    best = i;
                    bestKey1 = d;
                }
            }
            if (best >= 0) return best;

            bool sniper = u.Stats.Behavior == Behavior.Sniper;
            for (int i = 0; i < _units.Count; i++)
            {
                var e = _units[i];
                if (!e.Alive || e.Side != side) continue;
                int d = Distance(u, e);
                int key1 = sniper ? e.Hp : d;
                int key2 = sniper ? d : 0;
                if (key1 < bestKey1 || (key1 == bestKey1 && key2 < bestKey2))
                {
                    best = i;
                    bestKey1 = key1;
                    bestKey2 = key2;
                }
            }
            return best;
        }

        /// <summary>The ally (not the healer itself) with the lowest HP share within range that is hurt; null if none.</summary>
        private UnitState Patient(UnitState healer)
        {
            UnitState best = null;
            long bestShare = long.MaxValue;
            for (int i = 0; i < _units.Count; i++)
            {
                var a = _units[i];
                if (!a.Alive || a.Side != healer.Side || a == healer || a.Hp >= a.Stats.MaxHp) continue;
                if (Distance(healer, a) > healer.Stats.Range) continue;
                long share = (long)a.Hp * 1000 / a.Stats.MaxHp;
                if (share < bestShare)
                {
                    best = a;
                    bestShare = share;
                }
            }
            return best;
        }

        /// <summary>Drum aura (an allied Aura tool within auraRadius, itself included) and a boss's army aura.</summary>
        private int EffectiveInterval(UnitState u)
        {
            var b = _cfg.Battle;
            int interval = u.Stats.Interval;
            bool aura = false;
            int armyPercent = 0;
            for (int i = 0; i < _units.Count; i++)
            {
                var a = _units[i];
                if (!a.Alive || a.Side != u.Side) continue;
                if (!aura && a.Stats.Kind == ToolKind.Aura && Distance(u, a) <= b.AuraRadius) aura = true;
                if (a.Boss != null && a.Boss.ArmyIntervalPercent > 0) armyPercent = a.Boss.ArmyIntervalPercent;
            }
            if (aura) interval = interval * b.AuraIntervalPercent / 100;
            if (armyPercent > 0) interval = interval * armyPercent / 100;
            return Math.Max(b.MinInterval, interval);
        }

        /// <summary>
        /// One cell every moveTicks. Takes the free neighbour with the smallest (Chebyshev, Manhattan) distance to the
        /// target, horizontal before diagonal before vertical; stays if no neighbour is closer than where it stands.
        /// </summary>
        private void Move(UnitState u, UnitState target, int tick)
        {
            u.MoveCounter++;
            if (u.MoveCounter < u.Stats.MoveTicks) return;
            int curC = Chebyshev(u.X, u.Y, target.X, target.Y);
            int curM = Math.Abs(u.X - target.X) + Math.Abs(u.Y - target.Y);
            int bestX = -1, bestY = -1, bestC = curC, bestM = curM, bestKind = int.MaxValue;
            for (int dx = -1; dx <= 1; dx++)
            {
                for (int dy = -1; dy <= 1; dy++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int x = u.X + dx, y = u.Y + dy;
                    if (!InBounds(x, y) || _cells[y * _cols + x] != 0) continue;
                    int c = Chebyshev(x, y, target.X, target.Y);
                    int m = Math.Abs(x - target.X) + Math.Abs(y - target.Y);
                    int kind = dy == 0 ? 0 : dx == 0 ? 2 : 1;
                    bool better = c < bestC || (c == bestC && (m < bestM || (m == bestM && kind < bestKind)));
                    if (better && (c < curC || (c == curC && m < curM)))
                    {
                        bestX = x;
                        bestY = y;
                        bestC = c;
                        bestM = m;
                        bestKind = kind;
                    }
                }
            }
            if (bestX < 0) return;
            Place(u, bestX, bestY);
            u.MoveCounter = 0;
            Emit(tick, BattleEventType.Move, u.Id, -1, 0, bestX, bestY);
        }

        /// <summary>Jack-in-the-Box: lands on the first free neighbour (W, NW, SW, N, S, E, NE, SE) of the farthest enemy.</summary>
        private void Jump(UnitState u, int tick)
        {
            UnitState far = null;
            int farD = -1;
            for (int i = 0; i < _units.Count; i++)
            {
                var e = _units[i];
                if (!e.Alive || e.Side == u.Side) continue;
                int d = Distance(u, e);
                if (d > farD)
                {
                    far = e;
                    farD = d;
                }
            }
            if (far == null) return;
            for (int k = 0; k < JumpDx.Length; k++)
            {
                int x = far.X + JumpDx[k], y = far.Y + JumpDy[k];
                if (!InBounds(x, y) || _cells[y * _cols + x] != 0) continue;
                Place(u, x, y);
                u.Target = far.Id;
                u.MoveCounter = 0;
                Emit(tick, BattleEventType.Teleport, u.Id, far.Id, 0, x, y);
                return;
            }
        }

        // ------------------------------------------------------------------ bookkeeping

        private void Add(BattleUnit unit, Side side)
        {
            if (unit.Stats == null) throw new ArgumentException("A battle unit needs stats");
            if (!InBounds(unit.X, unit.Y)) throw new ArgumentException("Unit " + unit.Label + " is off the board at " + unit.X + "," + unit.Y);
            if (_cells[unit.Y * _cols + unit.X] != 0) throw new ArgumentException("Two units on " + unit.X + "," + unit.Y);
            var s = new UnitState
            {
                Id = _units.Count,
                Side = side,
                Stats = unit.Stats,
                Boss = unit.Boss,
                SourceId = unit.SourceId,
                Label = unit.Label,
                Hp = unit.Stats.MaxHp,
                X = unit.X,
                Y = unit.Y,
            };
            _units.Add(s);
            _cells[s.Y * _cols + s.X] = s.Id + 1;
            _maxHp[(int)side] += s.Hp;
            _alive[(int)side]++;
        }

        private void Place(UnitState u, int x, int y)
        {
            _cells[u.Y * _cols + u.X] = 0;
            u.X = x;
            u.Y = y;
            _cells[y * _cols + x] = u.Id + 1;
        }

        private void Kill(UnitState u, int tick)
        {
            u.Alive = false;
            u.Hp = 0;
            _cells[u.Y * _cols + u.X] = 0;
            _alive[(int)u.Side]--;
            Emit(tick, BattleEventType.Death, u.Id, -1, 0, u.X, u.Y);
        }

        private void Emit(int tick, BattleEventType type, int unit, int target, int amount, int x, int y)
        {
            _events.Add(new BattleEvent { Tick = tick, Type = type, Unit = unit, Target = target, Amount = amount, X = x, Y = y });
        }

        private void CheckEnd(bool timeUp)
        {
            int team = _alive[(int)Side.Team], enemy = _alive[(int)Side.Enemy];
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
                Events = _events,
                Units = _units,
            };
            Result.Checksum = Checksum();
        }

        private int HpPerMille(Side side)
        {
            long max = _maxHp[(int)side];
            if (max == 0) return 0;
            long hp = 0;
            foreach (var u in _units) if (u.Side == side && u.Alive) hp += u.Hp;
            return (int)(hp * 1000 / max);
        }

        /// <summary>FNV-1a 64 of every unit's final id, HP and cell, the event count, the tick count and the winner.</summary>
        private ulong Checksum()
        {
            ulong h = 14695981039346656037UL;
            foreach (var u in _units)
            {
                h = Mix(h, u.Id);
                h = Mix(h, u.Hp);
                h = Mix(h, u.X);
                h = Mix(h, u.Y);
                h = Mix(h, u.Alive ? 1 : 0);
            }
            h = Mix(h, _events.Count);
            h = Mix(h, Tick);
            h = Mix(h, (int)Result.Winner);
            return h;
        }

        public static ulong Mix(ulong h, int value)
        {
            unchecked
            {
                uint v = (uint)value;
                for (int i = 0; i < 4; i++)
                {
                    h ^= (byte)(v >> (8 * i));
                    h *= 1099511628211UL;
                }
                return h;
            }
        }

        private static Side Opponent(Side side) { return side == Side.Team ? Side.Enemy : Side.Team; }

        private bool InBounds(int x, int y) { return x >= 0 && y >= 0 && x < _cols && y < _rows; }

        private static int Distance(UnitState a, UnitState b) { return Chebyshev(a.X, a.Y, b.X, b.Y); }

        public static int Chebyshev(int x1, int y1, int x2, int y2) { return Math.Max(Math.Abs(x1 - x2), Math.Abs(y1 - y2)); }
    }
}
