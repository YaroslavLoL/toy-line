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
        /// <summary>The round's fight is on: <see cref="RunSession.Tick"/> steps it, players steer their heroes.</summary>
        Battle,
        /// <summary>The fight is over; waiting for <see cref="RunSession.ContinueAfterBattle"/>.</summary>
        Result,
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
        /// <summary>Left an online run (<see cref="CommandType.Leave"/>): frames frozen, toys still fight, the AI drives the hero.</summary>
        public bool Left;
        /// <summary>The AI drives this player's hero in fights (<see cref="CommandType.Autopilot"/>).</summary>
        public bool Autopilot;
    }

    /// <summary>A finished toy on the table. Where it stands follows from the toys (<see cref="RunSession.Lineup"/>).</summary>
    public sealed class Toy
    {
        public int ToyId;
        public int Owner;
        public ToyBlueprint Parts;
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

    /// <summary>Where a run stands: replays stop here. <see cref="Tick"/> counts ticks of the phase (0 in Result).</summary>
    public struct RunPoint : IEquatable<RunPoint>
    {
        public int Round;
        public Phase Phase;
        public int Tick;

        public RunPoint(int round, Phase phase, int tick)
        {
            Round = round;
            Phase = phase;
            Tick = tick;
        }

        public bool Equals(RunPoint other) { return Round == other.Round && Phase == other.Phase && Tick == other.Tick; }
        public override bool Equals(object obj) { return obj is RunPoint && Equals((RunPoint)obj); }
        public override int GetHashCode() { return (Round * 31 + (int)Phase) * 4093 + Tick; }
        public override string ToString() { return "round " + Round + " " + Phase + " tick " + Tick; }
    }

    /// <summary>
    /// A whole run (brief §3.1–3.4). State changes only through <see cref="Apply"/>, <see cref="Tick"/> and
    /// <see cref="ContinueAfterBattle"/>, and everything random comes from streams derived from the seed and the round,
    /// so the seed, the player count and the command log reproduce the run exactly (<see cref="Replay"/>). Each round is
    /// Build (the belt, frames, toys), then a fight on the arena (<see cref="Fight"/>, stepped by the same Tick() and
    /// steered by <see cref="CommandType.Intent"/> commands), then Result until the players continue.
    /// </summary>
    public sealed partial class RunSession
    {
        public const int BeltStream = 0xBE17;
        public const int ArmyStream = 0xA2A7;

        private static readonly Slot[] SlotOrder = { Slot.Head, Slot.Body, Slot.Tool };
        private static readonly int[] StarValues = { 1, 2, 3 };

        private readonly Rules _rules;
        private readonly BalanceConfig _cfg;
        private readonly PartCatalog _catalog;
        private readonly List<PartDef>[,] _parts;
        private readonly List<PlayerState> _players = new List<PlayerState>();
        private readonly List<BeltPart> _belt = new List<BeltPart>();
        private readonly List<Toy> _toys = new List<Toy>();
        private readonly List<LoggedCommand> _log = new List<LoggedCommand>();
        private readonly List<RoundRecord> _history = new List<RoundRecord>();
        /// <summary>Each player's intent in the current fight (held until their next Intent command).</summary>
        private readonly Intent[] _intents;
        /// <summary>The commands applied during the current fight, so a snapshot can rebuild it.</summary>
        private readonly List<LoggedCommand> _fightLog = new List<LoggedCommand>();
        /// <summary>Whose hero the AI drove when the current fight started.</summary>
        private bool[] _fightAi;
        private Rng _beltRng;
        private int _nextInstanceId = 1;
        private int _nextToyId = 1;

        public RunSession(ulong seed, int players, Rules rules)
        {
            if (rules == null) throw new ArgumentNullException("rules");
            var cfg = rules.Balance;
            if (players < 1 || players > cfg.MaxPlayers) throw new ArgumentOutOfRangeException("players");
            _rules = rules;
            _cfg = cfg;
            _catalog = rules.Parts;
            Seed = seed;
            PlayerCount = players;
            Lives = cfg.Lives;
            _intents = new Intent[players];

            _parts = new List<PartDef>[SlotOrder.Length, Families.Count];
            foreach (var slot in SlotOrder)
                foreach (var family in Families.All)
                    _parts[(int)slot, (int)family] = _catalog.All.Where(p => p.Slot == slot && p.Family == family).ToList();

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
        public Rules Rules { get { return _rules; } }
        public BalanceConfig Config { get { return _cfg; } }
        public PartCatalog Catalog { get { return _catalog; } }

        public int Round { get; private set; }
        public Phase Phase { get; private set; }
        public int Lives { get; private set; }
        /// <summary>Ticks of the current (or last) Build phase so far.</summary>
        public int BuildTick { get; private set; }

        public IReadOnlyList<PlayerState> Players { get { return _players; } }
        /// <summary>Oldest (rightmost) part first.</summary>
        public IReadOnlyList<BeltPart> Belt { get { return _belt; } }
        /// <summary>By toy id (oldest first).</summary>
        public IReadOnlyList<Toy> Toys { get { return _toys; } }
        public IReadOnlyList<LoggedCommand> Log { get { return _log; } }
        public IReadOnlyList<RoundRecord> History { get { return _history; } }

        /// <summary>The round's fight from the end of Build until the next round starts (to the end of the run after the last one); null in Build.</summary>
        public ArenaSim Fight { get; private set; }
        /// <summary>The army of <see cref="Fight"/>.</summary>
        public Army Army { get; private set; }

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

        /// <summary>Ticks of the current phase: the Build tick, the fight tick in Battle, 0 otherwise.</summary>
        public int PhaseTick
        {
            get { return Phase == Phase.Build ? BuildTick : Phase == Phase.Battle ? Fight.Tick : 0; }
        }

        public RunPoint Point { get { return new RunPoint(Round, Phase, PhaseTick); } }
        public int ToyLimit { get { return _cfg.ToyLimitAt(Round); } }
        public int TicksLeft { get { return Math.Max(0, _cfg.Build.Ticks - BuildTick); } }
        public bool IsOver { get { return Phase == Phase.Won || Phase == Phase.Lost; } }

        public SynergyLevels Synergy { get { return SynergyLevels.Of(_toys.Select(t => t.Parts), _cfg.Synergy); } }

        /// <summary>The player's intent in the current fight.</summary>
        public Intent IntentOf(int player) { return _intents[player]; }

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

        /// <summary>The player's hero: their oldest toy, null if they have none (they fight as the bare key).</summary>
        public Toy HeroOf(int player)
        {
            Toy hero = null;
            foreach (var t in _toys)
                if (t.Owner == player && (hero == null || t.ToyId < hero.ToyId)) hero = t;
            return hero;
        }

        /// <summary>Where everyone stands when the fight starts: heroes (player order), then helpers (<see cref="Formation.Lineup"/>).</summary>
        public List<TeamSpot> Lineup()
        {
            return Formation.Lineup(_cfg.Arena, PlayerCount, _toys);
        }

        /// <summary>
        /// This round's map, known from the seed before the fight (the table shows its obstacles in Build): one of the
        /// boss maps on a boss round, else one of the others.
        /// </summary>
        public ArenaLayout Map
        {
            get
            {
                if (_mapRound != Round || _map == null)
                {
                    _map = _rules.Arenas.For(Seed, Round, _cfg.BossFor(Round) != null);
                    _mapRound = Round;
                }
                return _map;
            }
        }

        private ArenaLayout _map;
        private int _mapRound = -1;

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
                var logged = new LoggedCommand { Round = Round, Phase = Phase, Tick = PhaseTick, Command = c.Clone() };
                _log.Add(logged);
                if (Phase == Phase.Battle) _fightLog.Add(logged);
                if (Phase == Phase.Build) Assemble();
            }
            return result;
        }

        private CommandResult Execute(Command c)
        {
            if (IsOver) return CommandResult.Reject("the run is over");
            if (c.Player < 0 || c.Player >= PlayerCount) return CommandResult.Reject("no such player");
            var p = _players[c.Player];
            if (p.Left) return CommandResult.Reject("player left");
            switch (c.Type)
            {
                case CommandType.Leave:
                    if (Phase != Phase.Build && Phase != Phase.Battle) return CommandResult.Reject("not in Build or a fight");
                    p.Left = true;
                    p.Hand = default(PartStack);
                    p.HandInstanceId = 0;
                    p.Ready = false;
                    if (Phase == Phase.Battle) Steer(c);
                    return CommandResult.Ok;
                case CommandType.Autopilot:
                    if (Phase != Phase.Build && Phase != Phase.Battle) return CommandResult.Reject("not in Build or a fight");
                    if (p.Autopilot == c.On) return CommandResult.Reject("unchanged");
                    p.Autopilot = c.On;
                    if (Phase == Phase.Battle) Steer(c);
                    return CommandResult.Ok;
                case CommandType.Intent:
                    if (Phase != Phase.Battle) return CommandResult.Reject("not in a fight");
                    if (!c.Intent.HasValue) return CommandResult.Reject("no intent");
                    if (_intents[c.Player].Equals(c.Intent.Value)) return CommandResult.Reject("unchanged");
                    Steer(c);
                    return CommandResult.Ok;
            }
            if (Phase != Phase.Build) return CommandResult.Reject("not in Build");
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
                case CommandType.Ready:
                    if (p.Ready == c.Ready) return CommandResult.Reject("unchanged");
                    p.Ready = c.Ready;
                    return CommandResult.Ok;
                default: return CommandResult.Reject("unknown command");
            }
        }

        /// <summary>What an accepted fight command does to the fight (also used to rebuild a fight from a snapshot).</summary>
        private void Steer(Command c)
        {
            switch (c.Type)
            {
                case CommandType.Leave:
                    _intents[c.Player] = Intent.Idle;
                    Fight.SetAi(c.Player, true);
                    break;
                case CommandType.Autopilot:
                    Fight.SetAi(c.Player, c.On);
                    break;
                case CommandType.Intent:
                    _intents[c.Player] = c.Intent.Value;
                    break;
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

        /// <summary>
        /// The hand's part into its slot of a frame or a toy: an empty slot takes it; the same part merges its stars; another
        /// part of that slot on the player's own frame or toy is swapped out into the hand.
        /// </summary>
        private CommandResult Place(PlayerState p, Command c)
        {
            if (p.Hand.IsEmpty) return CommandResult.Reject("hand is empty");
            var hand = p.Hand;
            var slot = hand.Def.Slot;
            Frame frame = null;
            Toy toy = null;
            PartStack current;
            bool own;
            if (c.Target == PlaceTarget.Frame)
            {
                if (c.FramePlayer < 0 || c.FramePlayer >= PlayerCount) return CommandResult.Reject("no such player");
                if (_players[c.FramePlayer].Left) return CommandResult.Reject("player left");
                var frames = _players[c.FramePlayer].Frames;
                if (c.Frame < 0 || c.Frame >= frames.Length) return CommandResult.Reject("no such frame");
                frame = frames[c.Frame];
                current = frame.Get(slot);
                own = c.FramePlayer == p.Index;
            }
            else
            {
                toy = FindToy(c.ToyId);
                if (toy == null) return CommandResult.Reject("no such toy");
                current = toy.Parts.Get(slot);
                own = toy.Owner == p.Index;
            }

            PartStack result, swapped = default(PartStack);
            if (current.IsEmpty)
            {
                result = hand;
            }
            else if (current.Def.Id == hand.Def.Id)
            {
                if (current.Stars + hand.Stars > PartCatalog.MaxStars) return CommandResult.Reject("too many stars");
                result = new PartStack(current.Def, current.Stars + hand.Stars);
            }
            else
            {
                if (!own) return CommandResult.Reject("slot taken");
                result = hand;
                swapped = current;
            }

            if (frame != null) frame.Set(slot, result);
            else Set(toy.Parts, slot, result);
            p.Hand = swapped;
            p.HandInstanceId = swapped.IsEmpty ? 0 : _nextInstanceId++;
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
                    _toys.Add(new Toy
                    {
                        ToyId = _nextToyId++,
                        Owner = p.Index,
                        Parts = new ToyBlueprint(frame.Head, frame.Body, frame.Tool),
                    });
                    frame.Clear();
                }
            }
        }

        // ---------------------------------------------------------------- time

        /// <summary>
        /// One tick. In Build the belt moves, a part may appear, and the phase may end (then the fight starts); in a fight
        /// the fight steps with every player's intent, and may end (then Result, or the end of the run).
        /// </summary>
        public void Tick()
        {
            if (Phase == Phase.Battle)
            {
                Fight.Step(_intents);
                if (Fight.IsOver) EndFight();
                return;
            }
            if (Phase != Phase.Build) throw new InvalidOperationException("Tick() in " + Phase);
            var belt = _cfg.Belt;
            for (int i = 0; i < _belt.Count; i++) _belt[i].X += belt.SpeedPerTick;
            _belt.RemoveAll(b => b.X >= belt.Length);
            if (BuildTick % _cfg.SpawnIntervalTicks(PlayerCount) == 0) Spawn();
            BuildTick++;

            bool allReady = _players.All(p => p.Ready || p.Left);
            if (BuildTick >= _cfg.Build.Ticks || (allReady && BuildTick >= _cfg.Build.ReadyMinTicks)) EndBuild();
        }

        /// <summary>After the fight's result has been shown: the next round's Build starts.</summary>
        public void ContinueAfterBattle()
        {
            if (Phase != Phase.Result) throw new InvalidOperationException("ContinueAfterBattle() in " + Phase);
            StartRound(Round + 1);
        }

        private void StartRound(int round)
        {
            Round = round;
            Phase = Phase.Build;
            BuildTick = 0;
            Fight = null;
            Army = null;
            _fightAi = null;
            _fightLog.Clear();
            for (int i = 0; i < _intents.Length; i++) _intents[i] = Intent.Idle;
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
            for (int i = 0; i < _intents.Length; i++) _intents[i] = Intent.Idle;
            _fightLog.Clear();
            _fightAi = _players.Select(p => p.Left || p.Autopilot).ToArray();
            Phase = Phase.Battle;
            StartFight();
            if (Fight.IsOver) EndFight();
        }

        /// <summary>The fight of this round for the toys on the table: the army from the seed, the map from the seed, heroes driven as <see cref="_fightAi"/> says.</summary>
        private void StartFight()
        {
            var rng = new Rng(Rng.Derive(Seed, Round, ArmyStream));
            Army = ArmyGenerator.Generate(Round, PlayerCount, _cfg, _catalog, ref rng);
            var map = Map;
            var synergy = Synergy;
            var team = new List<ArenaUnit>();
            foreach (var spot in Lineup())
            {
                team.Add(spot.Toy != null
                    ? ArenaUnit.FromToy(spot.Toy.Parts, synergy, _cfg, spot.Player, spot.Hero, spot.X, spot.Y, spot.Toy.ToyId)
                    : ArenaUnit.Bare(_cfg, spot.Player, spot.X, spot.Y));
            }
            Fight = new ArenaSim(_cfg, map, team, Army.Units);
            for (int i = 0; i < PlayerCount; i++) Fight.SetAi(i, _fightAi[i]);
        }

        private void EndFight()
        {
            var result = Fight.Result;
            bool won = result.TeamWon;
            if (!won) Lives--;
            var synergy = Synergy;
            _history.Add(new RoundRecord
            {
                Round = Round,
                Won = won,
                LivesAfter = Lives,
                BuildTicks = BuildTick,
                BattleTicks = result.Ticks,
                Timeout = result.Timeout,
                Toys = _toys.Count,
                ToyStars = _toys.Sum(t => t.Parts.StarCost),
                EnemyUnits = Army.Units.Count,
                TeamHpPerMille = result.TeamHpPerMille,
                EnemyHpPerMille = result.EnemyHpPerMille,
                Checksum = result.Checksum,
                Synergy = Families.All.Select(f => synergy.Level(f)).ToArray(),
            });

            if (Lives <= 0) Phase = Phase.Lost;
            else if (Round >= _cfg.Rounds) Phase = won ? Phase.Won : Phase.Lost;
            else Phase = Phase.Result;
        }

        // ---------------------------------------------------------------- replay and hashing

        /// <summary>
        /// Rebuilds a run from its seed, player count and command log, up to <paramref name="until"/>
        /// (or the end of the run). Throws if a logged command is rejected or left over: the log does not belong to this seed.
        /// </summary>
        public static RunSession Replay(ulong seed, int players, Rules rules, IReadOnlyList<LoggedCommand> log, RunPoint? until = null)
        {
            var s = new RunSession(seed, players, rules);
            int i = 0;
            while (true)
            {
                while (i < log.Count && log[i].Round == s.Round && log[i].Phase == s.Phase && log[i].Tick == s.PhaseTick)
                {
                    var r = s.Apply(log[i].Command);
                    if (!r.Accepted) throw new InvalidOperationException("Replay: " + log[i].Command + " at " + s.Point + " was " + r);
                    i++;
                }
                if ((until.HasValue && s.Point.Equals(until.Value)) || s.IsOver) break;
                if (s.Phase == Phase.Result) s.ContinueAfterBattle();
                else s.Tick();
            }
            if (i != log.Count) throw new InvalidOperationException("Replay: " + (log.Count - i) + " commands left at " + s.Point);
            return s;
        }

        /// <summary>FNV-1a over everything that defines the run's state, the fight included.</summary>
        public ulong StateHash()
        {
            ulong h = Hash.Offset;
            h = Hash.Mix(h, Round);
            h = Hash.Mix(h, (int)Phase);
            h = Hash.Mix(h, Lives);
            h = Hash.Mix(h, BuildTick);
            h = Hash.Mix(h, _nextInstanceId);
            h = Hash.Mix(h, _nextToyId);
            h = Mix(h, Upcoming);
            h = Hash.Mix(h, _belt.Count);
            foreach (var b in _belt)
            {
                h = Hash.Mix(h, b.InstanceId);
                h = Mix(h, b.Stack);
                h = Hash.Mix(h, b.X);
            }
            for (int i = 0; i < _players.Count; i++)
            {
                var p = _players[i];
                h = Mix(h, p.Hand);
                h = Hash.Mix(h, p.HandInstanceId);
                h = Hash.Mix(h, (p.Ready ? 1 : 0) | (p.Left ? 2 : 0) | (p.Autopilot ? 4 : 0));
                foreach (var f in p.Frames)
                {
                    h = Mix(h, f.Head);
                    h = Mix(h, f.Body);
                    h = Mix(h, f.Tool);
                }
                var intent = _intents[i];
                h = Hash.Mix(h, intent.MoveX);
                h = Hash.Mix(h, intent.MoveY);
                h = Hash.Mix(h, intent.AimX);
                h = Hash.Mix(h, intent.AimY);
                h = Hash.Mix(h, (intent.Attack ? 1 : 0) | (intent.Dash ? 2 : 0) | (intent.Wind ? 4 : 0));
            }
            h = Hash.Mix(h, _toys.Count);
            foreach (var t in _toys)
            {
                h = Hash.Mix(h, t.ToyId);
                h = Hash.Mix(h, t.Owner);
                h = Mix(h, t.Parts.Head);
                h = Mix(h, t.Parts.Body);
                h = Mix(h, t.Parts.Tool);
            }
            foreach (var r in _history)
            {
                h = Hash.Mix(h, r.Won ? 1 : 0);
                h = Hash.Mix(h, r.Checksum);
            }
            if (Fight != null) h = Hash.Mix(h, Fight.Checksum());
            return h;
        }

        private static ulong Mix(ulong h, PartStack part)
        {
            if (part.IsEmpty) return Hash.Mix(h, -1);
            foreach (char ch in part.Def.Id) h = Hash.Mix(h, (int)ch);
            return Hash.Mix(h, part.Stars);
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
