using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("ToyLine.Core.Tests")]
[assembly: InternalsVisibleTo("ToyLine.Game.Tests")]

namespace ToyLine.Core
{
    public enum Phase
    {
        Build,
        /// <summary>The round's battle has been computed; waiting for <see cref="RunSession.ContinueAfterBattle"/>.</summary>
        Battle,
        Won,
        Lost,
    }

    public sealed class BeltPart
    {
        public int InstanceId;
        public PartDef Def;
        public int Stars;
        /// <summary>Distance from the left end, 0 … belt length.</summary>
        public int X;

        public string PartId { get { return Def.Id; } }
        public PartStack Stack { get { return new PartStack(Def, Stars); } }
    }

    /// <summary>A workbench frame: a toy being put together.</summary>
    public sealed class Frame
    {
        public PartStack Head;
        public PartStack Body;
        public PartStack Tool;

        public PartStack Get(Slot slot)
        {
            return slot == Slot.Head ? Head : slot == Slot.Body ? Body : Tool;
        }

        public void Set(Slot slot, PartStack part)
        {
            if (slot == Slot.Head) Head = part;
            else if (slot == Slot.Body) Body = part;
            else Tool = part;
        }

        public bool IsFull { get { return !Head.IsEmpty && !Body.IsEmpty && !Tool.IsEmpty; } }
        public bool IsEmpty { get { return Head.IsEmpty && Body.IsEmpty && Tool.IsEmpty; } }

        public void Clear()
        {
            Head = Body = Tool = default(PartStack);
        }
    }

    public sealed class PlayerState
    {
        public int Index;
        /// <summary>The part in hand; empty when <see cref="PartStack.IsEmpty"/>.</summary>
        public PartStack Hand;
        /// <summary>The belt instance the hand holds (0 when empty), so the game can animate it.</summary>
        public int HandInstanceId;
        public Frame[] Frames;
        public bool Ready;
        /// <summary>Left an online run (<see cref="CommandType.Leave"/>): frames frozen, toys still fight.</summary>
        public bool Left;
    }

    public sealed class Toy
    {
        public int ToyId;
        public int Owner;
        public ToyBlueprint Parts;
        public int X;
        public int Y;
    }

    /// <summary>The last battle in full, for playback.</summary>
    public sealed class BattleReport
    {
        public int Round;
        public Army Army;
        public List<BattleUnit> Team;
        public BattleResult Result;
    }

    /// <summary>One line per finished round: what the balance report and the end screen need.</summary>
    public sealed class RoundRecord
    {
        public int Round;
        public bool Won;
        public int LivesAfter;
        public int BuildTicks;
        public int BattleTicks;
        public bool Timeout;
        public int Toys;
        public int ToyStars;
        public int EnemyUnits;
        public int TeamHpPerMille;
        public int EnemyHpPerMille;
        public ulong Checksum;
        /// <summary>The team's synergy level per family (index = (int)Family).</summary>
        public int[] Synergy;
    }

    /// <summary>Where a run stands: replays stop here.</summary>
    public struct RunPoint : IEquatable<RunPoint>
    {
        public int Round;
        public Phase Phase;
        public int BuildTick;

        public RunPoint(int round, Phase phase, int buildTick)
        {
            Round = round;
            Phase = phase;
            BuildTick = buildTick;
        }

        public bool Equals(RunPoint other) { return Round == other.Round && Phase == other.Phase && BuildTick == other.BuildTick; }
        public override bool Equals(object obj) { return obj is RunPoint && Equals((RunPoint)obj); }
        public override int GetHashCode() { return (Round * 31 + (int)Phase) * 4093 + BuildTick; }
        public override string ToString() { return "round " + Round + " " + Phase + " tick " + BuildTick; }
    }

    /// <summary>
    /// A whole run (brief §3.1–3.4). State changes only through <see cref="Apply"/>, <see cref="Tick"/> and
    /// <see cref="ContinueAfterBattle"/>, and everything random comes from streams derived from the seed and the round,
    /// so the seed, the player count and the command log reproduce the run exactly (<see cref="Replay"/>).
    /// </summary>
    public sealed partial class RunSession
    {
        public const int BeltStream = 0xBE17;
        public const int ArmyStream = 0xA2A7;

        private static readonly Slot[] SlotOrder = { Slot.Head, Slot.Body, Slot.Tool };
        private static readonly int[] StarValues = { 1, 2, 3 };

        private readonly BalanceConfig _cfg;
        private readonly PartCatalog _catalog;
        private readonly List<PartDef>[,] _parts;
        private readonly List<PlayerState> _players = new List<PlayerState>();
        private readonly List<BeltPart> _belt = new List<BeltPart>();
        private readonly List<Toy> _toys = new List<Toy>();
        private readonly List<LoggedCommand> _log = new List<LoggedCommand>();
        private readonly List<RoundRecord> _history = new List<RoundRecord>();
        private Rng _beltRng;
        private int _nextInstanceId = 1;
        private int _nextToyId = 1;
        /// <summary>The toys as they went into <see cref="LastBattle"/> (copies), so a snapshot can rebuild it.</summary>
        private List<Toy> _battleToys;

        public RunSession(ulong seed, int players, BalanceConfig cfg, PartCatalog catalog)
        {
            if (cfg == null) throw new ArgumentNullException("cfg");
            if (catalog == null) throw new ArgumentNullException("catalog");
            if (players < 1 || players > cfg.MaxPlayers) throw new ArgumentOutOfRangeException("players");
            _cfg = cfg;
            _catalog = catalog;
            Seed = seed;
            PlayerCount = players;
            Lives = cfg.Lives;

            _parts = new List<PartDef>[SlotOrder.Length, Families.Count];
            foreach (var slot in SlotOrder)
                foreach (var family in Families.All)
                    _parts[(int)slot, (int)family] = catalog.All.Where(p => p.Slot == slot && p.Family == family).ToList();

            for (int i = 0; i < players; i++)
            {
                var frames = new Frame[cfg.Build.Frames];
                for (int f = 0; f < frames.Length; f++) frames[f] = new Frame();
                _players.Add(new PlayerState { Index = i, Frames = frames });
            }
            StartRound(1);
        }

        public ulong Seed { get; private set; }
        public int PlayerCount { get; private set; }
        public BalanceConfig Config { get { return _cfg; } }
        public PartCatalog Catalog { get { return _catalog; } }

        public int Round { get; private set; }
        public Phase Phase { get; private set; }
        public int Lives { get; private set; }
        /// <summary>Ticks of the current Build phase so far.</summary>
        public int BuildTick { get; private set; }

        public IReadOnlyList<PlayerState> Players { get { return _players; } }
        /// <summary>Oldest (rightmost) part first.</summary>
        public IReadOnlyList<BeltPart> Belt { get { return _belt; } }
        public IReadOnlyList<Toy> Toys { get { return _toys; } }
        public IReadOnlyList<LoggedCommand> Log { get { return _log; } }
        public IReadOnlyList<RoundRecord> History { get { return _history; } }
        public BattleReport LastBattle { get; private set; }

        /// <summary>The part the belt brings next (the game rings for a ★3 a second before it appears).</summary>
        public PartStack Upcoming { get; private set; }

        /// <summary>How many Tick() calls go by before <see cref="Upcoming"/> appears (0: the next Tick()).</summary>
        public int TicksToNextSpawn
        {
            get
            {
                int interval = _cfg.SpawnIntervalTicks(PlayerCount);
                return (interval - BuildTick % interval) % interval;
            }
        }

        public RunPoint Point { get { return new RunPoint(Round, Phase, BuildTick); } }
        public int ToyLimit { get { return _cfg.ToyLimitAt(Round); } }
        public int TicksLeft { get { return Math.Max(0, _cfg.Build.Ticks - BuildTick); } }
        public bool IsOver { get { return Phase == Phase.Won || Phase == Phase.Lost; } }

        public SynergyLevels Synergy { get { return SynergyLevels.Of(_toys.Select(t => t.Parts), _cfg.Synergy); } }

        public int ToysOf(int player)
        {
            int n = 0;
            foreach (var t in _toys) if (t.Owner == player) n++;
            return n;
        }

        public Toy FindToy(int toyId)
        {
            foreach (var t in _toys) if (t.ToyId == toyId) return t;
            return null;
        }

        public Toy ToyAt(int x, int y)
        {
            foreach (var t in _toys) if (t.X == x && t.Y == y) return t;
            return null;
        }

        public BeltPart FindOnBelt(int instanceId)
        {
            foreach (var b in _belt) if (b.InstanceId == instanceId) return b;
            return null;
        }

        // ---------------------------------------------------------------- commands

        /// <summary>Applies a command; a rejected command changes nothing and is not logged.</summary>
        public CommandResult Apply(Command c)
        {
            if (c == null) throw new ArgumentNullException("c");
            var result = Execute(c);
            if (result.Accepted)
            {
                _log.Add(new LoggedCommand { Round = Round, Tick = BuildTick, Command = c.Clone() });
                Assemble();
            }
            return result;
        }

        private CommandResult Execute(Command c)
        {
            if (Phase != Phase.Build) return CommandResult.Reject("not in Build");
            if (c.Player < 0 || c.Player >= PlayerCount) return CommandResult.Reject("no such player");
            var p = _players[c.Player];
            if (p.Left) return CommandResult.Reject("player left");
            switch (c.Type)
            {
                case CommandType.Grab: return Grab(p, c);
                case CommandType.Place: return Place(p, c);
                case CommandType.Scrap:
                    if (p.Hand.IsEmpty) return CommandResult.Reject("hand is empty");
                    p.Hand = default(PartStack);
                    p.HandInstanceId = 0;
                    return CommandResult.Ok;
                case CommandType.ScrapToy:
                {
                    var toy = FindToy(c.ToyId);
                    if (toy == null) return CommandResult.Reject("no such toy");
                    if (toy.Owner != p.Index) return CommandResult.Reject("not your toy");
                    _toys.Remove(toy);
                    return CommandResult.Ok;
                }
                case CommandType.MoveToy: return MoveToy(p, c);
                case CommandType.Ready:
                    if (p.Ready == c.Ready) return CommandResult.Reject("unchanged");
                    p.Ready = c.Ready;
                    return CommandResult.Ok;
                case CommandType.Leave:
                    p.Left = true;
                    p.Hand = default(PartStack);
                    p.HandInstanceId = 0;
                    p.Ready = false;
                    return CommandResult.Ok;
                default: return CommandResult.Reject("unknown command");
            }
        }

        private CommandResult Grab(PlayerState p, Command c)
        {
            if (!p.Hand.IsEmpty) return CommandResult.Reject("hand is full");
            var part = FindOnBelt(c.InstanceId);
            if (part == null) return CommandResult.Reject("snatched");
            _belt.Remove(part);
            p.Hand = part.Stack;
            p.HandInstanceId = part.InstanceId;
            return CommandResult.Ok;
        }

        private CommandResult Place(PlayerState p, Command c)
        {
            if (p.Hand.IsEmpty) return CommandResult.Reject("hand is empty");
            var hand = p.Hand;
            var slot = hand.Def.Slot;
            Frame frame = null;
            Toy toy = null;
            PartStack current;
            if (c.Target == PlaceTarget.Frame)
            {
                if (c.FramePlayer < 0 || c.FramePlayer >= PlayerCount) return CommandResult.Reject("no such player");
                if (_players[c.FramePlayer].Left) return CommandResult.Reject("player left");
                var frames = _players[c.FramePlayer].Frames;
                if (c.Frame < 0 || c.Frame >= frames.Length) return CommandResult.Reject("no such frame");
                frame = frames[c.Frame];
                current = frame.Get(slot);
            }
            else
            {
                toy = FindToy(c.ToyId);
                if (toy == null) return CommandResult.Reject("no such toy");
                current = toy.Parts.Get(slot);
            }

            PartStack result;
            if (current.IsEmpty)
            {
                result = hand;
            }
            else
            {
                if (current.Def.Id != hand.Def.Id) return CommandResult.Reject("slot taken");
                if (current.Stars + hand.Stars > PartCatalog.MaxStars) return CommandResult.Reject("too many stars");
                result = new PartStack(current.Def, current.Stars + hand.Stars);
            }

            if (frame != null) frame.Set(slot, result);
            else Set(toy.Parts, slot, result);
            p.Hand = default(PartStack);
            p.HandInstanceId = 0;
            return CommandResult.Ok;
        }

        private CommandResult MoveToy(PlayerState p, Command c)
        {
            var toy = FindToy(c.ToyId);
            if (toy == null) return CommandResult.Reject("no such toy");
            if (toy.Owner != p.Index) return CommandResult.Reject("not your toy");
            if (c.X < 0 || c.X >= _cfg.Board.TeamColumns || c.Y < 0 || c.Y >= _cfg.Board.Rows) return CommandResult.Reject("outside the team half");
            var other = ToyAt(c.X, c.Y);
            if (other == toy) return CommandResult.Reject("same cell");
            if (other != null && other.Owner != p.Index) return CommandResult.Reject("teammate's toy");
            if (other != null)
            {
                other.X = toy.X;
                other.Y = toy.Y;
            }
            toy.X = c.X;
            toy.Y = c.Y;
            return CommandResult.Ok;
        }

        private static void Set(ToyBlueprint toy, Slot slot, PartStack part)
        {
            if (slot == Slot.Head) toy.Head = part;
            else if (slot == Slot.Body) toy.Body = part;
            else toy.Tool = part;
        }

        /// <summary>
        /// Every full frame whose owner is under the toy limit becomes a toy; frames are visited player by player.
        /// A player who left keeps their frames as they are (frozen).
        /// </summary>
        private void Assemble()
        {
            int limit = ToyLimit;
            foreach (var p in _players)
            {
                if (p.Left) continue;
                foreach (var frame in p.Frames)
                {
                    if (!frame.IsFull || ToysOf(p.Index) >= limit) continue;
                    int x, y;
                    if (!FirstFreeCell(out x, out y)) return;
                    _toys.Add(new Toy
                    {
                        ToyId = _nextToyId++,
                        Owner = p.Index,
                        Parts = new ToyBlueprint(frame.Head, frame.Body, frame.Tool),
                        X = x,
                        Y = y,
                    });
                    frame.Clear();
                }
            }
        }

        /// <summary>Column 5 top to bottom, then column 4, and so on.</summary>
        private bool FirstFreeCell(out int x, out int y)
        {
            for (x = _cfg.Board.TeamColumns - 1; x >= 0; x--)
                for (y = 0; y < _cfg.Board.Rows; y++)
                    if (ToyAt(x, y) == null) return true;
            x = y = -1;
            return false;
        }

        // ---------------------------------------------------------------- time

        /// <summary>One Build tick: the belt moves, a part may appear, and the phase may end (then the battle is computed).</summary>
        public void Tick()
        {
            if (Phase != Phase.Build) throw new InvalidOperationException("Tick() outside Build: " + Phase);
            var belt = _cfg.Belt;
            for (int i = 0; i < _belt.Count; i++) _belt[i].X += belt.SpeedPerTick;
            _belt.RemoveAll(b => b.X >= belt.Length);
            if (BuildTick % _cfg.SpawnIntervalTicks(PlayerCount) == 0) Spawn();
            BuildTick++;

            bool allReady = _players.All(p => p.Ready || p.Left);
            if (BuildTick >= _cfg.Build.Ticks || (allReady && BuildTick >= _cfg.Build.ReadyMinTicks)) EndBuild();
        }

        /// <summary>After the battle has been shown: the next round's Build starts.</summary>
        public void ContinueAfterBattle()
        {
            if (Phase != Phase.Battle) throw new InvalidOperationException("ContinueAfterBattle() in " + Phase);
            StartRound(Round + 1);
        }

        private void StartRound(int round)
        {
            Round = round;
            Phase = Phase.Build;
            BuildTick = 0;
            _beltRng = new Rng(Rng.Derive(Seed, round, BeltStream));
            RollUpcoming();
            Assemble(); // the toy limit may have grown
        }

        private void Spawn()
        {
            _belt.Add(new BeltPart { InstanceId = _nextInstanceId++, Def = Upcoming.Def, Stars = Upcoming.Stars, X = 0 });
            RollUpcoming();
        }

        private void RollUpcoming()
        {
            var weights = _cfg.Belt.SlotWeights;
            int slot = _beltRng.Weighted(new[] { 0, 1, 2 }, i => weights[i]);
            int family = _beltRng.Range(0, Families.Count);
            var options = _parts[slot, family];
            var def = options[_beltRng.Range(0, options.Count)];
            var starWeights = _cfg.StarWeightsAt(Round);
            int stars = _beltRng.Weighted(StarValues, s => starWeights[s - 1]);
            Upcoming = new PartStack(def, stars);
        }

        private void EndBuild()
        {
            foreach (var p in _players)
            {
                p.Hand = default(PartStack);
                p.HandInstanceId = 0;
                p.Ready = false;
            }
            _belt.Clear();

            var toys = _toys.OrderBy(t => t.ToyId).ToList();
            _battleToys = toys.Select(CopyToy).ToList();
            LastBattle = Battle(Round, toys);
            var result = LastBattle.Result;
            var army = LastBattle.Army;
            var synergy = SynergyLevels.Of(toys.Select(t => t.Parts), _cfg.Synergy);

            bool won = result.TeamWon;
            if (!won) Lives--;
            _history.Add(new RoundRecord
            {
                Round = Round,
                Won = won,
                LivesAfter = Lives,
                BuildTicks = BuildTick,
                BattleTicks = result.Ticks,
                Timeout = result.Timeout,
                Toys = toys.Count,
                ToyStars = toys.Sum(t => t.Parts.StarCost),
                EnemyUnits = army.Units.Count,
                TeamHpPerMille = result.TeamHpPerMille,
                EnemyHpPerMille = result.EnemyHpPerMille,
                Checksum = result.Checksum,
                Synergy = Families.All.Select(f => synergy.Level(f)).ToArray(),
            });

            if (Lives <= 0) Phase = Phase.Lost;
            else if (Round >= _cfg.Rounds) Phase = won ? Phase.Won : Phase.Lost;
            else Phase = Phase.Battle;
        }

        /// <summary>The battle of <paramref name="round"/> for these toys (ordered by id): army from the seed, then the simulation.</summary>
        private BattleReport Battle(int round, List<Toy> toys)
        {
            var synergy = SynergyLevels.Of(toys.Select(t => t.Parts), _cfg.Synergy);
            var team = toys.Select(t => BattleUnit.FromToy(t.Parts, synergy, _cfg, t.X, t.Y, t.ToyId)).ToList();
            var rng = new Rng(Rng.Derive(Seed, round, ArmyStream));
            var army = ArmyGenerator.Generate(round, PlayerCount, _cfg, _catalog, ref rng);
            var result = BattleSim.Run(team, army.Units, _cfg);
            return new BattleReport { Round = round, Army = army, Team = team, Result = result };
        }

        private static Toy CopyToy(Toy t)
        {
            return new Toy { ToyId = t.ToyId, Owner = t.Owner, Parts = new ToyBlueprint(t.Parts.Head, t.Parts.Body, t.Parts.Tool), X = t.X, Y = t.Y };
        }

        // ---------------------------------------------------------------- replay and hashing

        /// <summary>
        /// Rebuilds a run from its seed, player count and command log, up to <paramref name="until"/>
        /// (or the end of the run). Throws if a logged command is rejected or left over: the log does not belong to this seed.
        /// </summary>
        public static RunSession Replay(ulong seed, int players, BalanceConfig cfg, PartCatalog catalog, IReadOnlyList<LoggedCommand> log, RunPoint? until = null)
        {
            var s = new RunSession(seed, players, cfg, catalog);
            int i = 0;
            while (true)
            {
                if (s.Phase == Phase.Build)
                {
                    while (i < log.Count && log[i].Round == s.Round && log[i].Tick == s.BuildTick)
                    {
                        var r = s.Apply(log[i].Command);
                        if (!r.Accepted) throw new InvalidOperationException("Replay: " + log[i].Command + " at " + s.Point + " was " + r);
                        i++;
                    }
                }
                if ((until.HasValue && s.Point.Equals(until.Value)) || s.IsOver) break;
                if (s.Phase == Phase.Build) s.Tick();
                else s.ContinueAfterBattle();
            }
            if (i != log.Count) throw new InvalidOperationException("Replay: " + (log.Count - i) + " commands left at " + s.Point);
            return s;
        }

        /// <summary>FNV-1a over everything that defines the run's state.</summary>
        public ulong StateHash()
        {
            ulong h = 14695981039346656037UL;
            h = BattleSim.Mix(h, Round);
            h = BattleSim.Mix(h, (int)Phase);
            h = BattleSim.Mix(h, Lives);
            h = BattleSim.Mix(h, BuildTick);
            h = BattleSim.Mix(h, _nextInstanceId);
            h = BattleSim.Mix(h, _nextToyId);
            h = Mix(h, Upcoming);
            h = BattleSim.Mix(h, _belt.Count);
            foreach (var b in _belt)
            {
                h = BattleSim.Mix(h, b.InstanceId);
                h = Mix(h, b.Stack);
                h = BattleSim.Mix(h, b.X);
            }
            foreach (var p in _players)
            {
                h = Mix(h, p.Hand);
                h = BattleSim.Mix(h, p.HandInstanceId);
                h = BattleSim.Mix(h, p.Ready ? 1 : 0);
                h = BattleSim.Mix(h, p.Left ? 1 : 0);
                foreach (var f in p.Frames)
                {
                    h = Mix(h, f.Head);
                    h = Mix(h, f.Body);
                    h = Mix(h, f.Tool);
                }
            }
            h = BattleSim.Mix(h, _toys.Count);
            foreach (var t in _toys)
            {
                h = BattleSim.Mix(h, t.ToyId);
                h = BattleSim.Mix(h, t.Owner);
                h = Mix(h, t.Parts.Head);
                h = Mix(h, t.Parts.Body);
                h = Mix(h, t.Parts.Tool);
                h = BattleSim.Mix(h, t.X);
                h = BattleSim.Mix(h, t.Y);
            }
            foreach (var r in _history)
            {
                h = BattleSim.Mix(h, r.Won ? 1 : 0);
                h = BattleSim.Mix(h, (int)r.Checksum);
                h = BattleSim.Mix(h, (int)(r.Checksum >> 32));
            }
            return h;
        }

        private static ulong Mix(ulong h, PartStack part)
        {
            if (part.IsEmpty) return BattleSim.Mix(h, -1);
            foreach (char ch in part.Def.Id) h = BattleSim.Mix(h, ch);
            return BattleSim.Mix(h, part.Stars);
        }

        // ---------------------------------------------------------------- test support

        /// <summary>Tests only: puts a chosen part on the belt (left end), as if the belt had brought it.</summary>
        internal int PutOnBelt(string partId, int stars)
        {
            var part = new BeltPart { InstanceId = _nextInstanceId++, Def = _catalog.Get(partId), Stars = stars, X = 0 };
            _belt.Add(part);
            return part.InstanceId;
        }
    }
}
