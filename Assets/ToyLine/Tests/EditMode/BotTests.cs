using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static ToyLine.Core.Tests.TestData;

namespace ToyLine.Core.Tests
{
    public class BotTests
    {
        private static RunSession New(int players = 1, ulong seed = 1)
        {
            return new RunSession(seed, players, Config, Catalog);
        }

        private static void Hold(RunSession s, int player, string id, int stars = 1)
        {
            Assert.IsTrue(s.Apply(Command.Grab(player, s.PutOnBelt(id, stars))).Accepted);
        }

        private static void Put(RunSession s, int player, string id, int frame, int stars = 1)
        {
            Hold(s, player, id, stars);
            Assert.IsTrue(s.Apply(Command.PlaceOnFrame(player, player, frame)).Accepted);
        }

        private static Command Next(IBuildPolicy bot, RunSession s, int player = 0)
        {
            var rng = new Rng(9);
            return bot.Next(s, player, ref rng);
        }

        private static void Same(Command expected, Command actual)
        {
            Assert.IsNotNull(actual);
            Assert.AreEqual(expected.ToString(), actual.ToString());
        }

        // ---------------------------------------------------------------- RandomBot

        [Test]
        public void RandomBotPutsThePartInTheFirstSlotThatFitsThenMergesThenScraps()
        {
            var s = New();
            var bot = new RandomBot();
            Hold(s, 0, "saw");
            Same(Command.PlaceOnFrame(0, 0, 0), Next(bot, s));
            s.Apply(Command.PlaceOnFrame(0, 0, 0));
            Hold(s, 0, "hammer");
            Same(Command.PlaceOnFrame(0, 0, 1), Next(bot, s));
            s.Apply(Command.PlaceOnFrame(0, 0, 1));
            Hold(s, 0, "saw", 2);
            Same(Command.PlaceOnFrame(0, 0, 0), Next(bot, s));
            s.Apply(Command.PlaceOnFrame(0, 0, 0));
            Hold(s, 0, "saw");
            Same(Command.Scrap(0), Next(bot, s));
        }

        [Test]
        public void RandomBotWaitsForAnEmptyBelt()
        {
            Assert.IsNull(Next(new RandomBot(), New()));
        }

        // ---------------------------------------------------------------- GreedyBot

        [Test]
        public void GreedyBotTakesTheMostStarsThenTheOneNearestTheEnd()
        {
            var s = New();
            s.Tick();
            int older = s.PutOnBelt("hammer", 3);
            for (int i = 0; i < 5; i++) s.Tick();
            int newer = s.PutOnBelt("saw", 3);
            Same(Command.Grab(0, older), Next(new GreedyBot(), s));
            Assert.IsTrue(s.Apply(Command.Grab(0, older)).Accepted);
            s.Apply(Command.Scrap(0));
            Same(Command.Grab(0, newer), Next(new GreedyBot(), s));
        }

        [Test]
        public void GreedyBotFinishesTheFullestFrame()
        {
            var s = New();
            Put(s, 0, "bear_head", 0);
            Put(s, 0, "knight_helmet", 1);
            Put(s, 0, "tin_can", 1);
            Hold(s, 0, "saw");
            Same(Command.PlaceOnFrame(0, 0, 1), Next(new GreedyBot(), s));
        }

        [Test]
        public void GreedyBotIgnoresPartsThatFitNowhere()
        {
            var s = New();
            Put(s, 0, "saw", 0, 3);
            Put(s, 0, "hammer", 1, 3);
            s.PutOnBelt("saw", 1);
            Assert.IsNull(Next(new GreedyBot(), s), "both tool slots are taken and ★3 cannot merge");
        }

        [Test]
        public void GreedyBotScrapsItsWeakestToyForABetterWaitingFrame()
        {
            var s = New();
            var weak = new List<int>();
            for (int i = 0; i < 3; i++)
            {
                Put(s, 0, "knight_helmet", 0);
                Put(s, 0, "tin_can", 0);
                Put(s, 0, "saw", 0, i == 0 ? 1 : 3);
            }
            int weakest = s.Toys.OrderBy(t => t.Parts.StarCost).First().ToyId;
            Put(s, 0, "bear_head", 0, 2);
            Put(s, 0, "plush_belly", 0, 2);
            Put(s, 0, "wrench", 0, 2);
            Assert.IsTrue(s.Players[0].Frames[0].IsFull);
            Same(Command.ScrapToy(0, weakest), Next(new GreedyBot(), s));
        }

        // ---------------------------------------------------------------- SynergyBot

        [Test]
        public void SynergyBotPrefersItsFamilyOverStars()
        {
            var s = New();
            int plush = s.PutOnBelt("bear_head", 3);
            int tin = s.PutOnBelt("tin_can", 1);
            Same(Command.Grab(0, tin), Next(new SynergyBot(Family.Tin), s));
            Assert.AreNotEqual(plush, tin);
        }

        [Test]
        public void SynergyBotMergesOntoItsToysFirst()
        {
            var s = New();
            Put(s, 0, "knight_helmet", 0);
            Put(s, 0, "tin_can", 0);
            Put(s, 0, "saw", 0);
            Assert.AreEqual(1, s.Toys.Count);
            s.PutOnBelt("hammer", 2);
            int saw = s.PutOnBelt("saw", 1);
            Same(Command.Grab(0, saw), Next(new SynergyBot(Family.Tin), s));
            s.Apply(Command.Grab(0, saw));
            Same(Command.PlaceOnToy(0, s.Toys[0].ToyId), Next(new SynergyBot(Family.Tin), s));
        }

        private static RunSession AtTheLimitWithTinToys()
        {
            var s = New();
            for (int i = 0; i < 3; i++)
            {
                Put(s, 0, "knight_helmet", 0, 3);
                Put(s, 0, "tin_can", 0, 3);
                Put(s, 0, "saw", 0, 3);
            }
            Assert.AreEqual(3, s.Toys.Count);
            return s;
        }

        [Test]
        public void SynergyBotAtTheLimitSkipsAnotherFamilyThatWouldSpoilItsToys()
        {
            var s = AtTheLimitWithTinToys();
            Put(s, 0, "bear_head", 0);
            Put(s, 0, "plush_belly", 0);
            Put(s, 0, "bear_head", 1);
            s.PutOnBelt("wrench", 2);
            Assert.IsNull(Next(new SynergyBot(Family.Tin), s), "either frame would end up with two Plush parts");
        }

        [Test]
        public void SynergyBotAtTheLimitTakesAnotherFamilyToFinishAToyOfItsOwn()
        {
            var s = AtTheLimitWithTinToys();
            Put(s, 0, "knight_helmet", 0);
            Put(s, 0, "tin_can", 0);
            Put(s, 0, "bear_head", 1);
            int wrench = s.PutOnBelt("wrench", 2);
            var bot = new SynergyBot(Family.Tin);
            Same(Command.Grab(0, wrench), Next(bot, s));
            s.Apply(Command.Grab(0, wrench));
            Same(Command.PlaceOnFrame(0, 0, 0), Next(bot, s));
        }

        [Test]
        public void SynergyBotMovesItsGuardToTheFront()
        {
            var s = New();
            Put(s, 0, "bear_head", 0);
            Put(s, 0, "plush_belly", 0);
            Put(s, 0, "cork_popper", 0);
            var guard = s.Toys[0];
            Assert.IsTrue(s.Apply(Command.MoveToy(0, guard.ToyId, 2, 3)).Accepted);
            Same(Command.MoveToy(0, guard.ToyId, Config.Board.TeamColumns - 1, 0), Next(new SynergyBot(Family.Plush), s));
        }

        // ---------------------------------------------------------------- runner

        [Test]
        public void BotsPlayWholeRunsWithoutRejectedCommands()
        {
            foreach (var kind in new[] { "random", "greedy", "synergy" })
            {
                for (int players = 1; players <= 4; players++)
                {
                    for (ulong seed = 1; seed <= 3; seed++)
                    {
                        int rejected;
                        var s = BotRunner.Play(seed, BotRunner.Team(kind, players, seed), seed + 100, Config, Catalog, out rejected);
                        Assert.IsTrue(s.IsOver, kind);
                        Assert.AreEqual(0, rejected, kind + " " + players + "p seed " + seed);
                        Assert.Greater(s.Log.Count, 0);
                    }
                }
            }
        }

        [Test]
        public void BotsReactNoFasterThanTheirDelay()
        {
            var s = BotRunner.Play(5, BotRunner.Team("greedy", 2, 5), 7, Config, Catalog);
            foreach (var group in s.Log.GroupBy(l => l.Round.ToString() + "/" + l.Command.Player))
            {
                var ticks = group.Select(l => l.Tick).ToList();
                for (int i = 1; i < ticks.Count; i++)
                    Assert.GreaterOrEqual(ticks[i] - ticks[i - 1], BotRunner.MinDelayTicks);
            }
        }

        [Test]
        public void SynergyTeamsShareOneFamily()
        {
            var team = BotRunner.Team("synergy", 4, 7);
            Assert.IsTrue(team.All(b => ((SynergyBot)b).Family == Families.All[7 % 3]));
            Assert.IsTrue(BotRunner.Team("synergy", 2, 7, Family.Wood).All(b => ((SynergyBot)b).Family == Family.Wood));
        }

        [Test]
        public void BotRunsAreDeterministicAndReplayable()
        {
            for (ulong seed = 1; seed <= 100; seed++)
            {
                int players = (int)(seed % 4) + 1;
                var a = BotRunner.Play(seed, BotRunner.Team("synergy", players, seed), seed * 31, Config, Catalog);
                var b = BotRunner.Play(seed, BotRunner.Team("synergy", players, seed), seed * 31, Config, Catalog);
                var replay = RunSession.Replay(seed, players, Config, Catalog, a.Log);
                Assert.AreEqual(a.StateHash(), b.StateHash(), "seed " + seed);
                Assert.AreEqual(a.StateHash(), replay.StateHash(), "replay, seed " + seed);
            }
        }
    }
}
