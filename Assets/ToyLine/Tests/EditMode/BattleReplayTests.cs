using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static ToyLine.Core.Tests.TestData;

namespace ToyLine.Core.Tests
{
    /// <summary>M0-T8: the battle screen plays the event log back; its final state must be the one Core computed.</summary>
    public class BattleReplayTests
    {
        private static void AssertReplays(BattleReport report, string what)
        {
            var replay = new BattleReplay(report);
            replay.PlayToEnd();
            Assert.IsTrue(replay.IsDone, what);
            Assert.AreEqual(report.Result.Events.Count, replay.EventsPlayed, what + ": events played");
            Assert.AreEqual(report.Result.Checksum, replay.Checksum(), what + ": checksum");
            var final = report.Result.Units;
            foreach (var u in replay.Units)
            {
                Assert.AreEqual(final[u.Id].Hp, u.Hp, what + ": hp of u" + u.Id);
                Assert.AreEqual(final[u.Id].Alive, u.Alive, what + ": life of u" + u.Id);
                Assert.AreEqual(final[u.Id].X, u.X, what + ": x of u" + u.Id);
                Assert.AreEqual(final[u.Id].Y, u.Y, what + ": y of u" + u.Id);
            }
        }

        [Test]
        public void BotRunsReplayToTheSameChecksum()
        {
            foreach (var kind in new[] { "random", "greedy", "synergy" })
                for (ulong seed = 1; seed <= 8; seed++)
                {
                    var s = BotRunner.Play(seed, BotRunner.Team(kind, 1, seed), seed, Config, Catalog);
                    AssertReplays(s.LastBattle, kind + " seed " + seed + " round " + s.Round);
                }
        }

        /// <summary>Every round and team size, bosses included: a generated army, mirrored onto the team half, fights another.</summary>
        [Test]
        public void MirroredArmiesReplayEveryRound()
        {
            var cfg = Config;
            for (int players = 1; players <= cfg.MaxPlayers; players++)
                for (int round = 1; round <= cfg.Rounds; round++)
                {
                    var rngA = new Rng(Rng.Derive(77, round, players));
                    var mirror = ArmyGenerator.Generate(round, players, cfg, Catalog, ref rngA);
                    var team = mirror.Units.Select(u => new BattleUnit
                    {
                        Stats = u.Stats, X = cfg.Board.Columns - 1 - u.X, Y = u.Y, SourceId = u.SourceId, Label = u.Label, Boss = u.Boss,
                    }).ToList();
                    var rngB = new Rng(Rng.Derive(78, round, players));
                    var army = ArmyGenerator.Generate(round, players, cfg, Catalog, ref rngB);
                    var report = new BattleReport { Round = round, Army = army, Team = team, Result = BattleSim.Run(team, army.Units, cfg) };
                    AssertReplays(report, "round " + round + ", " + players + " players");
                }
        }

        [Test]
        public void StartsAtTheEntryStateAndPlaysInSteps()
        {
            var s = BotRunner.Play(3, BotRunner.Team("synergy", 1, 3), 3, Config, Catalog);
            var report = s.LastBattle;
            var replay = new BattleReplay(report);

            Assert.AreEqual(0, replay.Tick);
            Assert.AreEqual(report.Team.Count + report.Army.Units.Count, replay.Units.Count);
            Assert.AreEqual(Side.Team, replay.Units[0].Side, "Ids alternate team / enemy, team first");
            Assert.AreEqual(report.Team[0].X, replay.Units[0].X);
            Assert.AreEqual(report.Army.Units[0].X, replay.Units[1].X);
            Assert.IsTrue(replay.Units.All(u => u.Alive && u.Hp == u.Stats.MaxHp));

            var seen = new List<BattleEvent>();
            int lastTick = -1;
            for (int t = 0; !replay.IsDone; t += 7)
            {
                replay.AdvanceTo(t, e =>
                {
                    Assert.Less(e.Tick, t, "Only events before the target tick");
                    Assert.GreaterOrEqual(e.Tick, lastTick, "Events come in order");
                    lastTick = e.Tick;
                    seen.Add(e);
                });
                replay.AdvanceTo(t - 3); // never goes back
                Assert.AreEqual(System.Math.Min(t, report.Result.Ticks), replay.Tick);
            }
            CollectionAssert.AreEqual(report.Result.Events, seen);
            Assert.AreEqual(report.Result.Checksum, replay.Checksum());
        }
    }
}
