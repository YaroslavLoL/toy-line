using System;
using System.Collections.Generic;

namespace ToyLine.Core
{
    /// <summary>A bot: looks at the run and returns its next command, or null to do nothing this time.</summary>
    public interface IBuildPolicy
    {
        string Name { get; }
        Command Next(RunSession s, int player, ref Rng rng);
    }

    /// <summary>Where a part can go for one player, as the bots see it: their own frames and toys only.</summary>
    public static class BotMoves
    {
        public static bool CanMerge(PartStack at, PartStack part)
        {
            return !at.IsEmpty && at.Def.Id == part.Def.Id && at.Stars + part.Stars <= PartCatalog.MaxStars;
        }

        public static int Filled(Frame f)
        {
            return (f.Head.IsEmpty ? 0 : 1) + (f.Body.IsEmpty ? 0 : 1) + (f.Tool.IsEmpty ? 0 : 1);
        }

        public static int Stars(Frame f)
        {
            return f.Head.Stars + f.Body.Stars + f.Tool.Stars;
        }

        /// <summary>The fullest of the player's frames with this part's slot empty (lowest index on a tie); -1 if none.</summary>
        public static int FullestOpenFrame(RunSession s, int player, PartStack part, Func<Frame, bool> allow = null)
        {
            var frames = s.Players[player].Frames;
            int best = -1;
            for (int i = 0; i < frames.Length; i++)
            {
                if (!frames[i].Get(part.Def.Slot).IsEmpty) continue;
                if (allow != null && !allow(frames[i])) continue;
                if (best < 0 || Filled(frames[i]) > Filled(frames[best])) best = i;
            }
            return best;
        }

        /// <summary>A merge for this part on the player's toys (first) or frames; null if none.</summary>
        public static Command Merge(RunSession s, int player, PartStack part)
        {
            return MergeOnToy(s, player, part) ?? MergeOnFrame(s, player, part);
        }

        public static Command MergeOnToy(RunSession s, int player, PartStack part)
        {
            foreach (var toy in s.Toys)
                if (toy.Owner == player && CanMerge(toy.Parts.Get(part.Def.Slot), part)) return Command.PlaceOnToy(player, toy.ToyId);
            return null;
        }

        public static Command MergeOnFrame(RunSession s, int player, PartStack part)
        {
            var frames = s.Players[player].Frames;
            for (int i = 0; i < frames.Length; i++)
                if (CanMerge(frames[i].Get(part.Def.Slot), part)) return Command.PlaceOnFrame(player, player, i);
            return null;
        }

        /// <summary>
        /// When a full frame waits because the player is at the toy limit and it is worth more than their weakest toy,
        /// scrap that toy so the frame comes alive.
        /// </summary>
        public static Command MakeRoom(RunSession s, int player, Func<ToyBlueprint, int> value)
        {
            if (s.ToysOf(player) < s.ToyLimit) return null;
            int waiting = -1;
            foreach (var f in s.Players[player].Frames)
                if (f.IsFull) waiting = Math.Max(waiting, value(new ToyBlueprint(f.Head, f.Body, f.Tool)));
            if (waiting < 0) return null;
            Toy weakest = null;
            int weakestValue = int.MaxValue;
            foreach (var t in s.Toys)
            {
                if (t.Owner != player) continue;
                int v = value(t.Parts);
                if (v < weakestValue)
                {
                    weakest = t;
                    weakestValue = v;
                }
            }
            return weakest != null && waiting > weakestValue ? Command.ScrapToy(player, weakest.ToyId) : null;
        }
    }

    /// <summary>Grabs a random part and puts it in the first slot that fits, else merges, else scraps it.</summary>
    public sealed class RandomBot : IBuildPolicy
    {
        public string Name { get { return "Random"; } }

        public Command Next(RunSession s, int player, ref Rng rng)
        {
            var p = s.Players[player];
            if (p.Hand.IsEmpty)
                return s.Belt.Count == 0 ? null : Command.Grab(player, s.Belt[rng.Range(0, s.Belt.Count)].InstanceId);
            var frames = p.Frames;
            for (int i = 0; i < frames.Length; i++)
                if (frames[i].Get(p.Hand.Def.Slot).IsEmpty) return Command.PlaceOnFrame(player, player, i);
            return BotMoves.Merge(s, player, p.Hand) ?? Command.Scrap(player);
        }
    }

    /// <summary>
    /// Takes the part with the most stars among those that fit (an empty slot or a merge), the one nearest the end
    /// of the belt on a tie, and finishes the fullest frame first.
    /// </summary>
    public sealed class GreedyBot : IBuildPolicy
    {
        public string Name { get { return "Greedy"; } }

        private static int Value(ToyBlueprint t) { return t.StarCost; }

        public Command Next(RunSession s, int player, ref Rng rng)
        {
            var p = s.Players[player];
            if (p.Hand.IsEmpty)
            {
                var room = BotMoves.MakeRoom(s, player, Value);
                if (room != null) return room;
                BeltPart best = null;
                foreach (var b in s.Belt)
                {
                    var part = b.Stack;
                    if (BotMoves.FullestOpenFrame(s, player, part) < 0 && BotMoves.Merge(s, player, part) == null) continue;
                    if (best == null || b.Stars > best.Stars || (b.Stars == best.Stars && b.X > best.X)) best = b;
                }
                return best == null ? null : Command.Grab(player, best.InstanceId);
            }
            int frame = BotMoves.FullestOpenFrame(s, player, p.Hand);
            if (frame >= 0) return Command.PlaceOnFrame(player, player, frame);
            return BotMoves.Merge(s, player, p.Hand) ?? Command.Scrap(player);
        }
    }

    /// <summary>
    /// Builds one family (every SynergyBot of a team picks the same one): takes its family's parts that fit, merges first,
    /// and takes another family's part only to finish a toy that keeps two parts of its family.
    /// </summary>
    public sealed class SynergyBot : IBuildPolicy
    {
        /// <summary>How many stars a toy of our family is worth over another toy when choosing which toy to scrap.</summary>
        public const int FamilyBonus = 5;

        public readonly Family Family;

        public SynergyBot(Family family)
        {
            Family = family;
        }

        public string Name { get { return "Synergy"; } }

        private int Value(ToyBlueprint t)
        {
            return t.StarCost + (t.Family == Family ? FamilyBonus : 0);
        }

        /// <summary>
        /// A frame where a part of another family still leaves room for a toy of ours: the slot is empty and the frame
        /// holds no other foreign part, so the toy ends up with at least two parts of our family.
        /// </summary>
        private bool Completes(Frame f, Slot slot)
        {
            if (!f.Get(slot).IsEmpty) return false;
            foreach (var other in new[] { Slot.Head, Slot.Body, Slot.Tool })
            {
                var part = f.Get(other);
                if (other != slot && !part.IsEmpty && part.Def.Family != Family) return false;
            }
            return true;
        }

        private int OpenFrame(RunSession s, int player, PartStack part)
        {
            if (part.Def.Family == Family) return BotMoves.FullestOpenFrame(s, player, part);
            return BotMoves.FullestOpenFrame(s, player, part, f => Completes(f, part.Def.Slot));
        }

        /// <summary>
        /// Where a part would go, best first: 0 a merge on one of our toys; 1 an open frame slot for a part of our family;
        /// 2 an open slot for another family's part that still leaves a toy of ours; 3 any open slot, only while the player
        /// is below the toy limit (a toy now beats no toy; it is replaced later); 4 a merge on a frame. -1: nowhere.
        /// </summary>
        private int Rank(RunSession s, int player, PartStack part, out Command place)
        {
            bool ours = part.Def.Family == Family;
            place = BotMoves.MergeOnToy(s, player, part);
            if (place != null) return 0;
            int frame = OpenFrame(s, player, part);
            if (frame >= 0)
            {
                place = Command.PlaceOnFrame(player, player, frame);
                return ours ? 1 : 2;
            }
            if (BelowLimit(s, player))
            {
                frame = BotMoves.FullestOpenFrame(s, player, part);
                if (frame >= 0)
                {
                    place = Command.PlaceOnFrame(player, player, frame);
                    return 3;
                }
            }
            place = BotMoves.MergeOnFrame(s, player, part);
            return place != null ? 4 : -1;
        }

        /// <summary>Toys plus full frames are fewer than the limit: there is room for another toy this round.</summary>
        private static bool BelowLimit(RunSession s, int player)
        {
            int n = s.ToysOf(player);
            foreach (var f in s.Players[player].Frames)
                if (f.IsFull) n++;
            return n < s.ToyLimit;
        }

        public Command Next(RunSession s, int player, ref Rng rng)
        {
            var p = s.Players[player];
            Command place;
            if (p.Hand.IsEmpty)
            {
                var room = BotMoves.MakeRoom(s, player, Value);
                if (room != null) return room;
                BeltPart best = null;
                int bestRank = int.MaxValue;
                foreach (var b in s.Belt)
                {
                    int rank = Rank(s, player, b.Stack, out place);
                    if (rank < 0) continue;
                    if (best == null || rank < bestRank || (rank == bestRank && (b.Stars > best.Stars || (b.Stars == best.Stars && b.X > best.X))))
                    {
                        best = b;
                        bestRank = rank;
                    }
                }
                return best == null ? null : Command.Grab(player, best.InstanceId);
            }
            return Rank(s, player, p.Hand, out place) >= 0 ? place : Command.Scrap(player);
        }
    }

    /// <summary>
    /// A fixed way of steering a hero from the fight's state alone, for tests and the determinism probe: it exercises
    /// the player-input path (intents, dashes, winding up) the same way on every machine. It walks at the nearest
    /// standing enemy, strafing every other second, aims at it and attacks, dashes now and then, and holds wind-up.
    /// </summary>
    public static class ScriptedPilot
    {
        /// <summary>Intents change only this often, so the log stays small.</summary>
        public const int Every = 10;

        public static Intent Next(ArenaSim fight, int player, Intent current)
        {
            if (fight.Tick % Every != 0) return current;
            var hero = fight.HeroOf(player);
            if (hero == null || !hero.Standing) return Intent.Idle;
            Fighter target = null;
            long best = long.MaxValue;
            foreach (var f in fight.Fighters)
            {
                if (f.Side != Side.Enemy || !f.Standing) continue;
                long d = Geometry.Dist2(hero.X, hero.Y, f.X, f.Y);
                if (d < best)
                {
                    best = d;
                    target = f;
                }
            }
            if (target == null) return Intent.Idle;
            int mx, my;
            Geometry.Normalize(target.X - hero.X, target.Y - hero.Y, 1000, out mx, out my);
            if (fight.Tick / 20 % 2 == 1)
            {
                int t = mx;
                mx = -my;
                my = t;
            }
            return new Intent
            {
                MoveX = mx,
                MoveY = my,
                AimX = target.X,
                AimY = target.Y,
                Attack = true,
                Dash = fight.Tick % 70 == 0,
                Wind = true,
            };
        }
    }

    /// <summary>
    /// One bot playing one seat with <see cref="BotRunner"/>'s timing, for runs driven from outside (an online host or
    /// client). Call <see cref="Next"/> right before each tick; it returns the command to send now, or null. Its hero is
    /// on autopilot (it asks for that first), unless <paramref name="autopilot"/> is false: then whoever drives the bot
    /// steers the hero (with <see cref="ScriptedPilot"/>, say).
    /// </summary>
    public sealed class BotDriver
    {
        private readonly IBuildPolicy _bot;
        private Rng _rng;
        private int _due;
        private bool _pilotAsked;

        public BotDriver(IBuildPolicy bot, int player, ulong policySeed, bool autopilot = true)
        {
            _bot = bot;
            Player = player;
            _rng = new Rng(Rng.Derive(policySeed, player));
            _pilotAsked = !autopilot;
        }

        public int Player { get; private set; }

        public Command Next(RunSession s)
        {
            if (!_pilotAsked && !s.Players[Player].Autopilot && (s.Phase == Phase.Build || s.Phase == Phase.Battle))
            {
                _pilotAsked = true;
                return Command.SetAutopilot(Player, true);
            }
            if (s.Phase != Phase.Build) return null;
            if (s.BuildTick == 0) _due = BotRunner.Delay(ref _rng);
            if (s.BuildTick < _due) return null;
            var c = _bot.Next(s, Player, ref _rng);
            _due = s.BuildTick + BotRunner.Delay(ref _rng);
            return c;
        }
    }

    /// <summary>Plays a whole run with one bot per player.</summary>
    public static class BotRunner
    {
        /// <summary>Reaction delay between a bot's actions, in ticks (inclusive): 0.6–1.2 s.</summary>
        public const int MinDelayTicks = 12;
        public const int MaxDelayTicks = 24;

        /// <summary>
        /// Each bot has its own random stream (<c>Derive(policySeed, player)</c>) for its delays and choices; bots that are
        /// due in the same tick act in player order. In fights the AI drives every hero (autopilot), except the players
        /// marked in <paramref name="scripted"/>, whose heroes follow <see cref="ScriptedPilot"/>. Returns the finished
        /// run; <paramref name="rejected"/> counts commands the run refused (a bot bug if not zero).
        /// </summary>
        public static RunSession Play(ulong seed, IReadOnlyList<IBuildPolicy> bots, ulong policySeed, Rules rules, out int rejected, bool[] scripted = null)
        {
            int players = bots.Count;
            var s = new RunSession(seed, players, rules);
            var rngs = new Rng[players];
            var due = new int[players];
            for (int i = 0; i < players; i++) rngs[i] = new Rng(Rng.Derive(policySeed, i));
            rejected = 0;
            for (int i = 0; i < players; i++)
                if (scripted == null || !scripted[i]) s.Apply(Command.SetAutopilot(i, true));
            while (!s.IsOver)
            {
                if (s.Phase == Phase.Result)
                {
                    s.ContinueAfterBattle();
                    continue;
                }
                if (s.Phase == Phase.Battle)
                {
                    for (int i = 0; i < players; i++)
                    {
                        if (scripted == null || !scripted[i]) continue;
                        var intent = ScriptedPilot.Next(s.Fight, i, s.IntentOf(i));
                        if (!intent.Equals(s.IntentOf(i)) && !s.Apply(Command.Steer(i, intent)).Accepted) rejected++;
                    }
                    s.Tick();
                    continue;
                }
                if (s.BuildTick == 0)
                    for (int i = 0; i < players; i++) due[i] = Delay(ref rngs[i]);
                for (int i = 0; i < players; i++)
                {
                    if (s.BuildTick < due[i]) continue;
                    var c = bots[i].Next(s, i, ref rngs[i]);
                    if (c != null && !s.Apply(c).Accepted) rejected++;
                    due[i] = s.BuildTick + Delay(ref rngs[i]);
                }
                s.Tick();
            }
            return s;
        }

        public static RunSession Play(ulong seed, IReadOnlyList<IBuildPolicy> bots, ulong policySeed, Rules rules)
        {
            int rejected;
            return Play(seed, bots, policySeed, rules, out rejected);
        }

        internal static int Delay(ref Rng rng)
        {
            return rng.Range(MinDelayTicks, MaxDelayTicks + 1);
        }

        /// <summary>A team of one kind of bot: "random", "greedy" or "synergy" (family = seed % 3 unless given).</summary>
        public static IBuildPolicy[] Team(string kind, int players, ulong seed, Family? family = null)
        {
            var bots = new IBuildPolicy[players];
            var f = family ?? Families.All[(int)(seed % (ulong)Families.Count)];
            for (int i = 0; i < players; i++)
            {
                switch (kind.ToLowerInvariant())
                {
                    case "random": bots[i] = new RandomBot(); break;
                    case "greedy": bots[i] = new GreedyBot(); break;
                    case "synergy": bots[i] = new SynergyBot(f); break;
                    default: throw new ArgumentException("unknown bot: " + kind);
                }
            }
            return bots;
        }
    }
}
