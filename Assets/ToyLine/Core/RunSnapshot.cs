using System;
using System.Collections.Generic;
using System.Linq;

namespace ToyLine.Core
{
    /// <summary>
    /// A run's whole state as plain data (<see cref="RunSession.Snapshot"/>). The host sends it to a client whose state
    /// has diverged, and the client continues from it. Everything that defines what happens next is here; the round's
    /// fight travels as who the AI drove at its start and the commands applied in it, and is simulated again on arrival.
    /// </summary>
    public sealed class RunSnapshot
    {
        /// <summary>Bump when the fields change: an old snapshot is refused rather than misread.</summary>
        public const int CurrentFormat = 2;

        public int Format;
        public ulong Seed;
        public int Players;
        public int Round;
        public Phase Phase;
        public int Lives;
        public int BuildTick;
        public int NextInstanceId;
        public int NextToyId;
        public ulong BeltRngState;
        public ulong BeltRngIncrement;
        public PartSnap Upcoming;
        public List<BeltSnap> Belt;
        public List<PlayerSnap> PlayerStates;
        public List<ToySnap> Toys;
        public List<RoundRecord> History;
        /// <summary>Whose hero the AI drove when the round's fight started (null in Build: no fight).</summary>
        public List<bool> FightAi;
        /// <summary>The fight's ticks so far.</summary>
        public int FightTick;
        /// <summary>The commands applied during the fight, in order.</summary>
        public List<LoggedCommand> FightLog;
    }

    /// <summary>A part and its stars; null in a snapshot means an empty slot or hand.</summary>
    public sealed class PartSnap
    {
        public string Id;
        public int Stars;
    }

    public sealed class BeltSnap
    {
        public int InstanceId;
        public string Id;
        public int Stars;
        public int X;
    }

    public sealed class PlayerSnap
    {
        public PartSnap Hand;
        public int HandInstanceId;
        public bool Ready;
        public bool Left;
        public bool Autopilot;
        /// <summary>Each frame as [head, body, tool].</summary>
        public List<PartSnap[]> Frames;
    }

    public sealed class ToySnap
    {
        public int ToyId;
        public int Owner;
        public PartSnap Head;
        public PartSnap Body;
        public PartSnap Tool;
    }

    public sealed partial class RunSession
    {
        /// <summary>
        /// The whole state as JSON. The command log is not included (a full run's log is hundreds of KB with 4 players):
        /// a run restored with <see cref="FromSnapshot"/> logs only what comes after.
        /// </summary>
        public string Snapshot()
        {
            var snap = new RunSnapshot
            {
                Format = RunSnapshot.CurrentFormat,
                Seed = Seed,
                Players = PlayerCount,
                Round = Round,
                Phase = Phase,
                Lives = Lives,
                BuildTick = BuildTick,
                NextInstanceId = _nextInstanceId,
                NextToyId = _nextToyId,
                BeltRngState = _beltRng.State,
                BeltRngIncrement = _beltRng.Increment,
                Upcoming = Snap(Upcoming),
                Belt = _belt.Select(b => new BeltSnap { InstanceId = b.InstanceId, Id = b.Def.Id, Stars = b.Stars, X = b.X }).ToList(),
                PlayerStates = _players.Select(p => new PlayerSnap
                {
                    Hand = Snap(p.Hand),
                    HandInstanceId = p.HandInstanceId,
                    Ready = p.Ready,
                    Left = p.Left,
                    Autopilot = p.Autopilot,
                    Frames = p.Frames.Select(f => new[] { Snap(f.Head), Snap(f.Body), Snap(f.Tool) }).ToList(),
                }).ToList(),
                Toys = _toys.Select(Snap).ToList(),
                History = _history.ToList(),
                FightAi = Fight != null ? _fightAi.ToList() : null,
                FightTick = Fight != null ? Fight.Tick : 0,
                FightLog = Fight != null ? _fightLog.Select(c => new LoggedCommand { Round = c.Round, Phase = c.Phase, Tick = c.Tick, Command = c.Command.Clone() }).ToList() : null,
            };
            return Json.Serialize(snap);
        }

        /// <summary>A run that continues exactly where the snapshotted one was. Throws <see cref="FormatException"/> on a bad snapshot.</summary>
        public static RunSession FromSnapshot(string json, Rules rules)
        {
            RunSnapshot snap;
            try
            {
                snap = Json.Deserialize<RunSnapshot>(json);
            }
            catch (Newtonsoft.Json.JsonException e)
            {
                throw new FormatException("bad run snapshot: " + e.Message, e);
            }
            if (snap == null) throw new FormatException("empty run snapshot");
            if (snap.Format != RunSnapshot.CurrentFormat) throw new FormatException("run snapshot format " + snap.Format + ", expected " + RunSnapshot.CurrentFormat);
            if (snap.PlayerStates == null || snap.PlayerStates.Count != snap.Players) throw new FormatException("run snapshot: players do not match");

            if (snap.Players < 1 || snap.Players > rules.Balance.MaxPlayers) throw new FormatException("run snapshot: bad player count");
            var s = new RunSession(snap.Seed, snap.Players, rules);
            s.Round = snap.Round;
            s.Phase = snap.Phase;
            s.Lives = snap.Lives;
            s.BuildTick = snap.BuildTick;
            s._nextInstanceId = snap.NextInstanceId;
            s._nextToyId = snap.NextToyId;
            s._beltRng = Rng.FromState(snap.BeltRngState, snap.BeltRngIncrement);
            s.Upcoming = s.Part(snap.Upcoming);

            s._belt.Clear();
            foreach (var b in snap.Belt ?? new List<BeltSnap>())
                s._belt.Add(new BeltPart { InstanceId = b.InstanceId, Def = s.Def(b.Id), Stars = b.Stars, X = b.X });

            for (int i = 0; i < snap.Players; i++)
            {
                var from = snap.PlayerStates[i];
                var p = s._players[i];
                p.Hand = s.Part(from.Hand);
                p.HandInstanceId = from.HandInstanceId;
                p.Ready = from.Ready;
                p.Left = from.Left;
                p.Autopilot = from.Autopilot;
                if (from.Frames == null || from.Frames.Count != p.Frames.Length) throw new FormatException("run snapshot: frames do not match");
                for (int f = 0; f < p.Frames.Length; f++)
                {
                    var slots = from.Frames[f];
                    if (slots == null || slots.Length != 3) throw new FormatException("run snapshot: a frame needs [head, body, tool]");
                    p.Frames[f].Head = s.Part(slots[0]);
                    p.Frames[f].Body = s.Part(slots[1]);
                    p.Frames[f].Tool = s.Part(slots[2]);
                }
            }

            s._toys.Clear();
            foreach (var t in snap.Toys ?? new List<ToySnap>()) s._toys.Add(s.ToyFrom(t));
            s._history.Clear();
            s._history.AddRange(snap.History ?? new List<RoundRecord>());
            s._log.Clear();

            s.Fight = null;
            s.Army = null;
            s._fightAi = null;
            s._fightLog.Clear();
            for (int i = 0; i < s._intents.Length; i++) s._intents[i] = Intent.Idle;
            bool fighting = s.Phase != Phase.Build;
            if (fighting != (snap.FightAi != null)) throw new FormatException("run snapshot: the fight does not match the phase");
            if (fighting) s.RebuildFight(snap.FightAi, snap.FightTick, snap.FightLog ?? new List<LoggedCommand>());
            return s;
        }

        /// <summary>Starts the round's fight again and plays it to <paramref name="tick"/> with the commands of <paramref name="log"/>.</summary>
        private void RebuildFight(List<bool> ai, int tick, List<LoggedCommand> log)
        {
            if (ai.Count != PlayerCount) throw new FormatException("run snapshot: fight players do not match");
            _fightAi = ai.ToArray();
            StartFight();
            int i = 0;
            while (true)
            {
                while (i < log.Count && log[i].Tick == Fight.Tick)
                {
                    var c = log[i].Command;
                    bool fightCommand = c != null && (c.Type == CommandType.Intent || c.Type == CommandType.Leave || c.Type == CommandType.Autopilot);
                    if (!fightCommand || c.Player < 0 || c.Player >= PlayerCount || (c.Type == CommandType.Intent && !c.Intent.HasValue))
                        throw new FormatException("run snapshot: bad fight command " + c);
                    Steer(c);
                    _fightLog.Add(log[i]);
                    i++;
                }
                if (Fight.Tick >= tick || Fight.IsOver) break;
                Fight.Step(_intents);
            }
            if (i != log.Count || Fight.Tick != tick) throw new FormatException("run snapshot: the fight log does not fit tick " + tick);
            if ((Phase == Phase.Battle) == Fight.IsOver) throw new FormatException("run snapshot: the fight " + (Fight.IsOver ? "is over" : "is not over") + " in " + Phase);
        }

        private static PartSnap Snap(PartStack part)
        {
            return part.IsEmpty ? null : new PartSnap { Id = part.Def.Id, Stars = part.Stars };
        }

        private static ToySnap Snap(Toy t)
        {
            return new ToySnap { ToyId = t.ToyId, Owner = t.Owner, Head = Snap(t.Parts.Head), Body = Snap(t.Parts.Body), Tool = Snap(t.Parts.Tool) };
        }

        private PartDef Def(string id)
        {
            try
            {
                return _catalog.Get(id);
            }
            catch (KeyNotFoundException)
            {
                throw new FormatException("run snapshot: unknown part " + id);
            }
        }

        private PartStack Part(PartSnap part)
        {
            return part == null ? default(PartStack) : new PartStack(Def(part.Id), part.Stars);
        }

        private Toy ToyFrom(ToySnap t)
        {
            try
            {
                if (t.Owner < 0 || t.Owner >= PlayerCount) throw new FormatException("run snapshot: toy " + t.ToyId + " has no owner");
                return new Toy { ToyId = t.ToyId, Owner = t.Owner, Parts = new ToyBlueprint(Part(t.Head), Part(t.Body), Part(t.Tool)) };
            }
            catch (ArgumentException e)
            {
                throw new FormatException("run snapshot: bad toy " + t.ToyId + " (" + e.Message + ")");
            }
        }
    }
}
