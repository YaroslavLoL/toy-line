using System;
using System.Collections.Generic;

namespace ToyLine.Core
{
    /// <summary>
    /// Plays a finished battle back from its event log, tick by tick: what the battle screen shows. It starts from the
    /// units as they entered (<see cref="BattleReport.Team"/> and <see cref="Army.Units"/>, ids alternating team / enemy
    /// like <see cref="BattleSim"/>) and applies each event's effect. After the last tick its <see cref="Checksum"/>
    /// equals <see cref="BattleResult.Checksum"/>, which proves the screen showed the battle Core decided (M0-T9).
    /// </summary>
    public sealed class BattleReplay
    {
        public sealed class Unit
        {
            public int Id;
            public Side Side;
            public int SourceId;
            public string Label;
            public BossConfig Boss;
            public UnitStats Stats;
            public int Hp;
            public int X;
            public int Y;
            public bool Alive = true;
        }

        private readonly List<Unit> _units = new List<Unit>();
        private readonly IReadOnlyList<BattleEvent> _events;
        private int _next;

        public BattleReplay(BattleReport report)
        {
            Report = report;
            Result = report.Result;
            _events = report.Result.Events;
            var team = report.Team;
            var enemies = report.Army.Units;
            int n = Math.Max(team.Count, enemies.Count);
            for (int i = 0; i < n; i++)
            {
                if (i < team.Count) Add(team[i], Side.Team);
                if (i < enemies.Count) Add(enemies[i], Side.Enemy);
            }
        }

        public BattleReport Report { get; private set; }
        public BattleResult Result { get; private set; }
        public IReadOnlyList<Unit> Units { get { return _units; } }
        /// <summary>Ticks played: every event with <c>Tick &lt; Tick</c> has been applied.</summary>
        public int Tick { get; private set; }
        public int EventsPlayed { get { return _next; } }
        public bool IsDone { get { return Tick >= Result.Ticks; } }

        /// <summary>
        /// Plays up to <paramref name="tick"/> (capped at the battle's length), calling <paramref name="onEvent"/> for
        /// each event after its effect is applied. Never goes back.
        /// </summary>
        public void AdvanceTo(int tick, Action<BattleEvent> onEvent = null)
        {
            tick = Math.Min(tick, Result.Ticks);
            while (_next < _events.Count && _events[_next].Tick < tick)
            {
                var e = _events[_next++];
                Apply(e);
                if (onEvent != null) onEvent(e);
            }
            if (tick > Tick) Tick = tick;
        }

        public void PlayToEnd(Action<BattleEvent> onEvent = null) { AdvanceTo(Result.Ticks, onEvent); }

        /// <summary>Same formula as <see cref="BattleSim"/>: every unit's id, HP, cell and life, events played, ticks, winner.</summary>
        public ulong Checksum()
        {
            ulong h = 14695981039346656037UL;
            foreach (var u in _units)
            {
                h = BattleSim.Mix(h, u.Id);
                h = BattleSim.Mix(h, u.Hp);
                h = BattleSim.Mix(h, u.X);
                h = BattleSim.Mix(h, u.Y);
                h = BattleSim.Mix(h, u.Alive ? 1 : 0);
            }
            h = BattleSim.Mix(h, _next);
            h = BattleSim.Mix(h, Tick);
            h = BattleSim.Mix(h, (int)Result.Winner);
            return h;
        }

        private void Apply(BattleEvent e)
        {
            switch (e.Type)
            {
                case BattleEventType.Move:
                case BattleEventType.Teleport:
                    _units[e.Unit].X = e.X;
                    _units[e.Unit].Y = e.Y;
                    break;
                case BattleEventType.Attack:
                    _units[e.Target].Hp -= e.Amount;
                    break;
                case BattleEventType.Heal:
                case BattleEventType.Regen:
                    _units[e.Target].Hp += e.Amount;
                    break;
                case BattleEventType.Death:
                    _units[e.Unit].Alive = false;
                    _units[e.Unit].Hp = 0;
                    break;
            }
        }

        private void Add(BattleUnit unit, Side side)
        {
            _units.Add(new Unit
            {
                Id = _units.Count,
                Side = side,
                SourceId = unit.SourceId,
                Label = unit.Label,
                Boss = unit.Boss,
                Stats = unit.Stats,
                Hp = unit.Stats.MaxHp,
                X = unit.X,
                Y = unit.Y,
            });
        }
    }
}
