using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static ToyLine.Core.Tests.TestData;

namespace ToyLine.Core.Tests
{
    public class RunSessionTests
    {
        private static RunSession New(int players = 1, ulong seed = 1, BalanceConfig cfg = null)
        {
            return new RunSession(seed, players, cfg ?? Config, Catalog);
        }

        /// <summary>Puts a chosen part on the belt and grabs it with a real Grab command.</summary>
        private static void Hold(RunSession s, int player, string id, int stars = 1)
        {
            int instance = s.PutOnBelt(id, stars);
            Assert.IsTrue(s.Apply(Command.Grab(player, instance)).Accepted, "grab " + id);
        }

        private static void Put(RunSession s, int player, string id, int stars = 1, int framePlayer = -1, int frame = 0)
        {
            Hold(s, player, id, stars);
            var r = s.Apply(Command.PlaceOnFrame(player, framePlayer < 0 ? player : framePlayer, frame));
            Assert.IsTrue(r.Accepted, "place " + id + ": " + r);
        }

        /// <summary>Fills a frame with three parts; returns the toy if it was assembled.</summary>
        private static Toy MakeToy(RunSession s, int player, string head = "knight_helmet", string body = "tin_can", string tool = "saw", int stars = 1, int frame = 0)
        {
            int before = s.Toys.Count == 0 ? 0 : s.Toys.Max(t => t.ToyId);
            Put(s, player, head, stars, -1, frame);
            Put(s, player, body, stars, -1, frame);
            Put(s, player, tool, stars, -1, frame);
            return s.Toys.FirstOrDefault(t => t.ToyId > before);
        }

        private static void Rejected(RunSession s, Command c, string reason)
        {
            ulong hash = s.StateHash();
            int log = s.Log.Count;
            var r = s.Apply(c);
            Assert.IsFalse(r.Accepted, c.ToString());
            Assert.AreEqual(reason, r.Reason, c.ToString());
            Assert.AreEqual(hash, s.StateHash(), "a rejected command changed the state");
            Assert.AreEqual(log, s.Log.Count, "a rejected command was logged");
        }

        private static void Ticks(RunSession s, int n)
        {
            for (int i = 0; i < n; i++) s.Tick();
        }

        private static void FinishBuild(RunSession s)
        {
            while (s.Phase == Phase.Build) s.Tick();
        }

        // ---------------------------------------------------------------- belt

        [Test]
        public void NewRunStartsInRoundOneBuild()
        {
            var s = New(3);
            Assert.AreEqual(1, s.Round);
            Assert.AreEqual(Phase.Build, s.Phase);
            Assert.AreEqual(3, s.Lives);
            Assert.AreEqual(0, s.BuildTick);
            Assert.AreEqual(3, s.Players.Count);
            Assert.IsTrue(s.Players.All(p => p.Frames.Length == 2 && p.Hand.IsEmpty && !p.Ready));
            Assert.AreEqual(0, s.Belt.Count);
            Assert.AreEqual(3, s.ToyLimit);
        }

        [Test]
        public void BeltSpawnsOnTheIntervalAndMoves()
        {
            var s = New(1);
            var first = s.Upcoming;
            Assert.AreEqual(0, s.TicksToNextSpawn);
            s.Tick();
            Assert.AreEqual(1, s.Belt.Count);
            Assert.AreEqual(1, s.Belt[0].InstanceId);
            Assert.AreEqual(first.Def.Id, s.Belt[0].PartId);
            Assert.AreEqual(first.Stars, s.Belt[0].Stars);
            Assert.AreEqual(0, s.Belt[0].X);
            Assert.AreEqual(23, s.TicksToNextSpawn);
            Ticks(s, 24);
            Assert.AreEqual(2, s.Belt.Count);
            Assert.AreEqual(24 * 7, s.Belt[0].X);
            Assert.AreEqual(0, s.Belt[1].X);
        }

        [Test]
        public void PartsLeaveAtTheEndOfTheBelt()
        {
            var s = New(1);
            Ticks(s, 300);
            Assert.IsNull(s.FindOnBelt(1));
            Assert.IsTrue(s.Belt.All(b => b.X < Config.Belt.Length));
            // Spawned at ticks 0, 24 … 288; the first three have travelled 1600 or more.
            Assert.AreEqual(10, s.Belt.Count);
        }

        [Test]
        public void SpawnIntervalShrinksWithPlayers()
        {
            for (int players = 1; players <= 4; players++)
            {
                var s = New(players);
                Ticks(s, 200);
                int interval = Config.SpawnIntervalTicks(players);
                Assert.AreEqual((200 + interval - 1) / interval, s.Belt.Count, players + " players");
            }
        }

        private static List<string> Spawned(RunSession s, bool grabEverything)
        {
            var spawned = new List<string>();
            while (s.Phase == Phase.Build)
            {
                if (s.TicksToNextSpawn == 0) spawned.Add(s.Upcoming.ToString());
                if (grabEverything && s.Belt.Count > 0)
                {
                    s.Apply(Command.Grab(1, s.Belt[s.Belt.Count - 1].InstanceId));
                    s.Apply(Command.Scrap(1));
                }
                s.Tick();
            }
            return spawned;
        }

        [Test]
        public void BeltDoesNotDependOnWhatPlayersDo()
        {
            var calm = New(2, 7);
            var busy = New(2, 7);
            var a = Spawned(calm, false);
            var b = Spawned(busy, true);
            Assert.Greater(busy.Log.Count, 20);
            CollectionAssert.AreEqual(a, b);
            calm.ContinueAfterBattle();
            busy.ContinueAfterBattle();
            CollectionAssert.AreEqual(Spawned(calm, false), Spawned(busy, true));
        }

        [Test]
        public void BeltFollowsTheConfiguredMix()
        {
            int parts = 0, heads = 0, tools = 0, oneStar = 0, threeStar = 0;
            for (ulong seed = 0; seed < 200; seed++)
            {
                var s = New(4, seed);
                foreach (var id in Spawned(s, false))
                {
                    var def = Catalog.Get(id.Substring(0, id.IndexOf('*')));
                    parts++;
                    if (def.Slot == Slot.Head) heads++;
                    if (def.Slot == Slot.Tool) tools++;
                    if (id.EndsWith("*1")) oneStar++;
                    if (id.EndsWith("*3")) threeStar++;
                }
            }
            Assert.That(heads / (double)parts, Is.InRange(0.28, 0.32));
            Assert.That(tools / (double)parts, Is.InRange(0.38, 0.42));
            Assert.That(oneStar / (double)parts, Is.InRange(0.88, 0.92));
            Assert.AreEqual(0, threeStar, "no ★3 before round 5");
        }

        // ---------------------------------------------------------------- Grab, Place, Scrap

        [Test]
        public void GrabTakesThePartOffTheBelt()
        {
            var s = New(1);
            s.Tick();
            int id = s.Belt[0].InstanceId;
            Assert.IsTrue(s.Apply(Command.Grab(0, id)).Accepted);
            Assert.AreEqual(0, s.Belt.Count);
            Assert.IsFalse(s.Players[0].Hand.IsEmpty);
            Assert.AreEqual(id, s.Players[0].HandInstanceId);
        }

        [Test]
        public void GrabNeedsAnEmptyHandAndAPartOnTheBelt()
        {
            var s = New(1);
            Ticks(s, 25);
            Rejected(s, Command.Grab(0, 999), "snatched");
            Assert.IsTrue(s.Apply(Command.Grab(0, s.Belt[0].InstanceId)).Accepted);
            Rejected(s, Command.Grab(0, s.Belt[0].InstanceId), "hand is full");
            Rejected(s, Command.Grab(1, s.Belt[0].InstanceId), "no such player");
        }

        [Test]
        public void TwoPlayersGrabbingOnePartFirstCommandWins()
        {
            var s = New(2);
            s.Tick();
            int id = s.Belt[0].InstanceId;
            Assert.IsTrue(s.Apply(Command.Grab(1, id)).Accepted);
            Rejected(s, Command.Grab(0, id), "snatched");
            Assert.IsTrue(s.Players[0].Hand.IsEmpty);
            Assert.IsFalse(s.Players[1].Hand.IsEmpty);
        }

        [Test]
        public void PlaceFillsAnEmptySlot()
        {
            var s = New(1);
            Hold(s, 0, "saw");
            Assert.IsTrue(s.Apply(Command.PlaceOnFrame(0, 0, 1)).Accepted);
            Assert.AreEqual("saw*1", s.Players[0].Frames[1].Tool.ToString());
            Assert.IsTrue(s.Players[0].Hand.IsEmpty);
            Assert.AreEqual(0, s.Players[0].HandInstanceId);
        }

        [Test]
        public void SamePartMergesStarsUpToThree()
        {
            var s = New(1);
            Put(s, 0, "hammer");
            Put(s, 0, "hammer", 2);
            Assert.AreEqual("hammer*3", s.Players[0].Frames[0].Tool.ToString());
            Hold(s, 0, "hammer");
            Rejected(s, Command.PlaceOnFrame(0, 0, 0), "too many stars");
            Assert.AreEqual("hammer*1", s.Players[0].Hand.ToString(), "the part stays in hand");
        }

        [Test]
        public void AnotherPartInTheSlotIsRejected()
        {
            var s = New(1);
            Put(s, 0, "hammer");
            Hold(s, 0, "saw");
            Rejected(s, Command.PlaceOnFrame(0, 0, 0), "slot taken");
            Rejected(s, Command.PlaceOnFrame(0, 1, 0), "no such player");
            Rejected(s, Command.PlaceOnFrame(0, 0, 2), "no such frame");
            Rejected(s, Command.PlaceOnToy(0, 42), "no such toy");
        }

        [Test]
        public void PlaceNeedsAPartInHand()
        {
            var s = New(1);
            Rejected(s, Command.PlaceOnFrame(0, 0, 0), "hand is empty");
        }

        [Test]
        public void PartDroppedOnATeammatesFrameIsInstalled()
        {
            var s = New(2);
            Put(s, 0, "bear_head", 1, framePlayer: 1, frame: 1);
            Assert.AreEqual("bear_head*1", s.Players[1].Frames[1].Head.ToString());
            Put(s, 0, "plush_belly", 1, framePlayer: 1, frame: 1);
            Put(s, 0, "wrench", 1, framePlayer: 1, frame: 1);
            Assert.AreEqual(1, s.Toys.Count);
            Assert.AreEqual(1, s.Toys[0].Owner, "the frame's owner gets the toy");
        }

        [Test]
        public void PlaceOnAToyMergesStars()
        {
            var s = New(2);
            var toy = MakeToy(s, 0);
            Hold(s, 1, "saw", 2);
            Assert.IsTrue(s.Apply(Command.PlaceOnToy(1, toy.ToyId)).Accepted, "a teammate may upgrade my toy");
            Assert.AreEqual(3, toy.Parts.Tool.Stars);
            Hold(s, 1, "hammer");
            Rejected(s, Command.PlaceOnToy(1, toy.ToyId), "slot taken");
            Hold(s, 0, "saw");
            Rejected(s, Command.PlaceOnToy(0, toy.ToyId), "too many stars");
        }

        [Test]
        public void ScrapEmptiesTheHand()
        {
            var s = New(1);
            Rejected(s, Command.Scrap(0), "hand is empty");
            Hold(s, 0, "drum");
            Assert.IsTrue(s.Apply(Command.Scrap(0)).Accepted);
            Assert.IsTrue(s.Players[0].Hand.IsEmpty);
        }

        // ---------------------------------------------------------------- toys

        [Test]
        public void FullFrameBecomesAToyInTheFirstFreeCell()
        {
            var s = New(1);
            var a = MakeToy(s, 0);
            Assert.AreEqual(1, a.ToyId);
            Assert.AreEqual(5, a.X);
            Assert.AreEqual(0, a.Y);
            Assert.IsTrue(s.Players[0].Frames[0].IsEmpty);
            var b = MakeToy(s, 0, frame: 1);
            Assert.AreEqual(2, b.ToyId);
            Assert.AreEqual(5, b.X);
            Assert.AreEqual(1, b.Y);
            Assert.AreEqual("knight_helmet*1+tin_can*1+saw*1", a.Parts.ToString());
        }

        [Test]
        public void ToyLimitHoldsAndAFullFrameWaits()
        {
            var s = New(1);
            MakeToy(s, 0);
            MakeToy(s, 0);
            var third = MakeToy(s, 0);
            Assert.IsNotNull(third);
            Assert.IsNull(MakeToy(s, 0), "over the limit");
            Assert.IsTrue(s.Players[0].Frames[0].IsFull);
            Assert.AreEqual(3, s.Toys.Count);
            Assert.IsTrue(s.Apply(Command.ScrapToy(0, third.ToyId)).Accepted);
            Assert.AreEqual(3, s.Toys.Count, "the waiting frame came alive");
            Assert.IsTrue(s.Players[0].Frames[0].IsEmpty);
            Assert.AreEqual(4, s.Toys.Max(t => t.ToyId));
        }

        [Test]
        public void ToyLimitIsPerPlayer()
        {
            var s = New(2);
            for (int i = 0; i < 3; i++) MakeToy(s, 0);
            Assert.IsNotNull(MakeToy(s, 1));
            Assert.AreEqual(4, s.Toys.Count);
        }

        [Test]
        public void WaitingFrameComesAliveWhenTheLimitGrows()
        {
            var cfg = NewConfig();
            cfg.ToyLimit = new List<ByRound<int>> { new ByRound<int> { FromRound = 1, Value = 1 }, new ByRound<int> { FromRound = 2, Value = 2 } };
            var s = New(1, 1, cfg);
            MakeToy(s, 0, "bear_head", "plush_belly", "hammer", 3);
            Assert.IsNull(MakeToy(s, 0, frame: 1));
            FinishBuild(s);
            Assert.AreEqual(Phase.Battle, s.Phase);
            s.ContinueAfterBattle();
            Assert.AreEqual(2, s.Round);
            Assert.AreEqual(2, s.Toys.Count);
            Assert.IsTrue(s.Players[0].Frames[1].IsEmpty);
        }

        [Test]
        public void ScrapToyOnlyForYourOwnToy()
        {
            var s = New(2);
            var toy = MakeToy(s, 0);
            Rejected(s, Command.ScrapToy(1, toy.ToyId), "not your toy");
            Rejected(s, Command.ScrapToy(0, 99), "no such toy");
            Assert.IsTrue(s.Apply(Command.ScrapToy(0, toy.ToyId)).Accepted);
            Assert.AreEqual(0, s.Toys.Count);
        }

        [Test]
        public void MoveToyToAFreeCellOrSwapWithYourOwn()
        {
            var s = New(2);
            var a = MakeToy(s, 0);
            var b = MakeToy(s, 0);
            var c = MakeToy(s, 1);
            Assert.IsTrue(s.Apply(Command.MoveToy(0, a.ToyId, 0, 5)).Accepted);
            Assert.AreEqual(0, a.X);
            Assert.AreEqual(5, a.Y);
            Assert.IsTrue(s.Apply(Command.MoveToy(0, a.ToyId, b.X, b.Y)).Accepted);
            Assert.AreEqual(5, a.X);
            Assert.AreEqual(1, a.Y);
            Assert.AreEqual(0, b.X);
            Assert.AreEqual(5, b.Y);
            Rejected(s, Command.MoveToy(0, a.ToyId, c.X, c.Y), "teammate's toy");
            Rejected(s, Command.MoveToy(1, a.ToyId, 0, 0), "not your toy");
            Rejected(s, Command.MoveToy(0, a.ToyId, 6, 0), "outside the team half");
            Rejected(s, Command.MoveToy(0, a.ToyId, 0, 6), "outside the team half");
            Rejected(s, Command.MoveToy(0, a.ToyId, a.X, a.Y), "same cell");
            Rejected(s, Command.MoveToy(0, 99, 0, 0), "no such toy");
        }

        // ---------------------------------------------------------------- phases

        [Test]
        public void BuildEndsAfterItsTicks()
        {
            var s = New(1);
            Ticks(s, Config.Build.Ticks - 1);
            Assert.AreEqual(Phase.Build, s.Phase);
            Hold(s, 0, "saw");
            s.Tick();
            Assert.AreNotEqual(Phase.Build, s.Phase);
            Assert.IsTrue(s.Players[0].Hand.IsEmpty, "a part left in hand is lost");
            Assert.AreEqual(0, s.Belt.Count);
            Assert.AreEqual(1, s.History.Count);
            Assert.AreEqual(Config.Build.Ticks, s.History[0].BuildTicks);
            Assert.IsNotNull(s.LastBattle);
            Assert.AreEqual(1, s.LastBattle.Round);
        }

        [Test]
        public void AllReadyEndsBuildButNotTooEarly()
        {
            var s = New(2);
            Assert.IsTrue(s.Apply(Command.SetReady(0, true)).Accepted);
            Rejected(s, Command.SetReady(0, true), "unchanged");
            Assert.IsTrue(s.Apply(Command.SetReady(1, true)).Accepted);
            Ticks(s, Config.Build.ReadyMinTicks - 1);
            Assert.AreEqual(Phase.Build, s.Phase);
            s.Tick();
            Assert.AreEqual(Phase.Battle, s.Phase);
            Assert.AreEqual(Config.Build.ReadyMinTicks, s.History[0].BuildTicks);
            Assert.IsTrue(s.Players.All(p => !p.Ready), "Ready resets for the next round");
        }

        [Test]
        public void OnePlayerNotReadyKeepsBuilding()
        {
            var s = New(2);
            s.Apply(Command.SetReady(0, true));
            Ticks(s, 400);
            Assert.AreEqual(Phase.Build, s.Phase);
            Assert.IsTrue(s.Apply(Command.SetReady(0, false)).Accepted);
        }

        [Test]
        public void LostBattleCostsALifeAndThreeLosesTheRun()
        {
            var s = New(1);
            FinishBuild(s);
            Assert.AreEqual(Phase.Battle, s.Phase);
            Assert.IsFalse(s.History[0].Won, "no toys");
            Assert.AreEqual(2, s.Lives);
            Rejected(s, Command.SetReady(0, true), "not in Build");
            Assert.Throws<System.InvalidOperationException>(() => s.Tick());
            s.ContinueAfterBattle();
            FinishBuild(s);
            s.ContinueAfterBattle();
            FinishBuild(s);
            Assert.AreEqual(Phase.Lost, s.Phase);
            Assert.AreEqual(0, s.Lives);
            Assert.AreEqual(3, s.Round);
            Assert.Throws<System.InvalidOperationException>(() => s.ContinueAfterBattle());
        }

        [Test]
        public void StrongToysWinAndTheLastRoundEndsTheRun()
        {
            var cfg = NewConfig();
            cfg.Rounds = 2;
            var s = New(1, 3, cfg);
            for (int i = 0; i < 3; i++) MakeToy(s, 0, "bear_head", "plush_belly", "hammer", 3);
            FinishBuild(s);
            Assert.IsTrue(s.History[0].Won);
            Assert.AreEqual(3, s.Lives);
            Assert.AreEqual(Phase.Battle, s.Phase);
            s.ContinueAfterBattle();
            Assert.AreEqual(3, s.Toys.Count, "toys stay between rounds");
            FinishBuild(s);
            Assert.AreEqual(Phase.Won, s.Phase);
            Assert.AreEqual(3 * 9, s.History[1].ToyStars);
        }

        [Test]
        public void LosingTheLastRoundLosesTheRun()
        {
            var cfg = NewConfig();
            cfg.Rounds = 1;
            var s = New(1, 3, cfg);
            FinishBuild(s);
            Assert.AreEqual(Phase.Lost, s.Phase);
            Assert.AreEqual(2, s.Lives);
        }

        [Test]
        public void TheLogHoldsAcceptedCommandsWithTheirTicks()
        {
            var s = New(1);
            Ticks(s, 5);
            int id = s.Belt[0].InstanceId;
            s.Apply(Command.Scrap(0));
            s.Apply(Command.Grab(0, id));
            s.Tick();
            s.Apply(Command.PlaceOnFrame(0, 0, 0));
            Assert.AreEqual(2, s.Log.Count);
            Assert.AreEqual(CommandType.Grab, s.Log[0].Command.Type);
            Assert.AreEqual(5, s.Log[0].Tick);
            Assert.AreEqual(1, s.Log[0].Round);
            Assert.AreEqual(6, s.Log[1].Tick);
        }

        [Test]
        public void CommandsRoundTripThroughJson()
        {
            var commands = new[]
            {
                Command.Grab(1, 17), Command.PlaceOnFrame(0, 1, 1), Command.PlaceOnToy(2, 5), Command.Scrap(3),
                Command.ScrapToy(0, 4), Command.MoveToy(1, 3, 2, 4), Command.SetReady(0, true),
            };
            foreach (var c in commands)
            {
                var back = Json.Deserialize<Command>(Json.Serialize(c));
                Assert.AreEqual(c.ToString(), back.ToString());
            }
        }

        // ---------------------------------------------------------------- replay

        /// <summary>A player who does random things, many of them pointless or invalid.</summary>
        private static void Chaos(RunSession s, ref Rng rng)
        {
            for (int player = 0; player < s.PlayerCount; player++)
            {
                if (!rng.Percent(25)) continue;
                var p = s.Players[player];
                int roll = rng.Range(0, 100);
                if (roll < 3)
                {
                    s.Apply(Command.SetReady(player, !p.Ready));
                }
                else if (roll < 8 && s.Toys.Count > 0)
                {
                    var toy = s.Toys[rng.Range(0, s.Toys.Count)];
                    s.Apply(Command.MoveToy(player, toy.ToyId, rng.Range(0, 7), rng.Range(0, 6)));
                }
                else if (roll < 9 && s.Toys.Count > 0)
                {
                    s.Apply(Command.ScrapToy(player, s.Toys[rng.Range(0, s.Toys.Count)].ToyId));
                }
                else if (p.Hand.IsEmpty)
                {
                    if (s.Belt.Count > 0) s.Apply(Command.Grab(player, s.Belt[rng.Range(0, s.Belt.Count)].InstanceId + rng.Range(0, 2)));
                }
                else if (roll < 75)
                {
                    s.Apply(Command.PlaceOnFrame(player, rng.Range(0, s.PlayerCount), rng.Range(0, 2)));
                }
                else if (roll < 90 && s.Toys.Count > 0)
                {
                    s.Apply(Command.PlaceOnToy(player, s.Toys[rng.Range(0, s.Toys.Count)].ToyId));
                }
                else
                {
                    s.Apply(Command.Scrap(player));
                }
            }
        }

        [Test]
        public void ReplayOfOneHundredRandomRunsGivesTheSameState()
        {
            int toys = 0;
            for (ulong seed = 1; seed <= 100; seed++)
            {
                var rng = new Rng(seed * 7919);
                int players = rng.Range(1, 5);
                var s = New(players, seed);
                // Half the runs stop somewhere in the middle, the rest run to the end.
                int stopAfter = seed % 2 == 0 ? rng.Range(1, 3000) : int.MaxValue;
                int steps = 0;
                while (!s.IsOver && steps++ < stopAfter)
                {
                    if (s.Phase == Phase.Battle)
                    {
                        s.ContinueAfterBattle();
                        continue;
                    }
                    Chaos(s, ref rng);
                    s.Tick();
                }
                toys += s.Toys.Count;
                var replay = RunSession.Replay(seed, players, Config, Catalog, s.Log, s.Point);
                Assert.AreEqual(s.Point, replay.Point, "seed " + seed);
                Assert.AreEqual(s.StateHash(), replay.StateHash(), "seed " + seed);
                Assert.AreEqual(s.Log.Count, replay.Log.Count);
            }
            Assert.Greater(toys, 50, "random play should build some toys");
        }

        [Test]
        public void ReplayRejectsALogThatDoesNotFit()
        {
            var log = new List<LoggedCommand> { new LoggedCommand { Round = 1, Tick = 3, Command = Command.Scrap(0) } };
            Assert.Throws<System.InvalidOperationException>(() => RunSession.Replay(1, 1, Config, Catalog, log));
        }

        [Test]
        public void DifferentSeedsGiveDifferentBelts()
        {
            var a = New(1, 1);
            var b = New(1, 2);
            CollectionAssert.AreNotEqual(Spawned(a, false), Spawned(b, false));
        }
    }
}
