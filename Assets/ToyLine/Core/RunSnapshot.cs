using System;
using System.Collections.Generic;
using System.Linq;

namespace ToyLine.Core
{
    /// <summary>
    /// A run's whole state as plain data (<see cref="RunSession.Snapshot"/>). The host sends it to a client whose state
    /// has diverged, and the client continues from it. Everything that defines what happens next is here; the last
    /// battle travels as the toys that fought it and is simulated again on arrival.
    /// </summary>
    public sealed class RunSnapshot
    {
        /// <summary>Bump when the fields change: an old snapshot is refused rather than misread.</summary>
        public const int CurrentFormat = 1;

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
        /// <summary>Round of <see cref="RunSession.LastBattle"/>, 0 when there is none yet.</summary>
        public int BattleRound;
        /// <summary>The toys as they went into the last battle (null when there is none yet).</summary>
        public List<ToySnap> BattleToys;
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
        public int X;
        public int Y;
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
                    Frames = p.Frames.Select(f => new[] { Snap(f.Head), Snap(f.Body), Snap(f.Tool) }).ToList(),
                }).ToList(),
                Toys = _toys.Select(Snap).ToList(),
                History = _history.ToList(),
                BattleRound = LastBattle != null ? LastBattle.Round : 0,
                BattleToys = _battleToys != null ? _battleToys.Select(Snap).ToList() : null,
            };
            return Json.Serialize(snap);
        }

        /// <summary>A run that continues exactly where the snapshotted one was. Throws <see cref="FormatException"/> on a bad snapshot.</summary>
        public static RunSession FromSnapshot(string json, BalanceConfig cfg, PartCatalog catalog)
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

            var s = new RunSession(snap.Seed, snap.Players, cfg, catalog);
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

            if (snap.BattleToys != null)
            {
                s._battleToys = snap.BattleToys.Select(s.ToyFrom).ToList();
                s.LastBattle = s.Battle(snap.BattleRound, s._battleToys);
            }
            else
            {
                s._battleToys = null;
                s.LastBattle = null;
            }
            return s;
        }

        private static PartSnap Snap(PartStack part)
        {
            return part.IsEmpty ? null : new PartSnap { Id = part.Def.Id, Stars = part.Stars };
        }

        private static ToySnap Snap(Toy t)
        {
            return new ToySnap { ToyId = t.ToyId, Owner = t.Owner, Head = Snap(t.Parts.Head), Body = Snap(t.Parts.Body), Tool = Snap(t.Parts.Tool), X = t.X, Y = t.Y };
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
                return new Toy { ToyId = t.ToyId, Owner = t.Owner, Parts = new ToyBlueprint(Part(t.Head), Part(t.Body), Part(t.Tool)), X = t.X, Y = t.Y };
            }
            catch (ArgumentException e)
            {
                throw new FormatException("run snapshot: bad toy " + t.ToyId + " (" + e.Message + ")");
            }
        }
    }
}
