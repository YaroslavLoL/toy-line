using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    /// <summary>M1-T2: <see cref="RunSession.Snapshot"/> / <see cref="RunSession.FromSnapshot"/> and <see cref="CommandType.Leave"/>.</summary>
    public class SnapshotTests
    {
        private static BalanceConfig Config { get { return TestData.Config; } }
        private static PartCatalog Catalog { get { return TestData.Catalog; } }

        // ---------------------------------------------------------------- snapshots

        [Test]
        public void ASnapshotContinuesExactlyLikeTheOriginal()
        {
            var rng = new Rng(77);
            string[] kinds = { "random", "greedy", "synergy" };
            int buildPoints = 0, battlePoints = 0, endPoints = 0;
            for (int i = 0; i < 200; i++)
            {
                int players = 1 + i % 4;
                ulong seed = (ulong)(1000 + i);
                var full = BotRunner.Play(seed, BotRunner.Team(kinds[i % 3], players, seed), seed, Config, Catalog);
                RunPoint? point = RandomPoint(full, ref rng);
                if (point == null) endPoints++;
                else if (point.Value.Phase == Phase.Build) buildPoints++;
                else battlePoints++;
                string where = "run " + i + " (" + players + " players) at " + (point.HasValue ? point.Value.ToString() : "the end");

                int applied = AppliedAt(full.Log, point);
                var at = RunSession.Replay(seed, players, Config, Catalog, full.Log.Take(applied).ToList(), point);
                string json = at.Snapshot();
                var restored = RunSession.FromSnapshot(json, Config, Catalog);
                Assert.AreEqual(at.StateHash(), restored.StateHash(), "restored state, " + where);
                Assert.AreEqual(json, restored.Snapshot(), "snapshot → restore → snapshot, " + where);
                SameBattle(at.LastBattle, restored.LastBattle, where);
                Assert.AreEqual(0, restored.Log.Count, "a restored run logs only what comes after");

                Finish(restored, full.Log, applied);
                Assert.AreEqual(full.Phase, restored.Phase, where);
                Assert.AreEqual(full.Round, restored.Round, where);
                Assert.AreEqual(full.StateHash(), restored.StateHash(), "the rest of the run, " + where);
                SameBattle(full.LastBattle, restored.LastBattle, where);
            }
            Assert.Greater(buildPoints, 50);
            Assert.Greater(battlePoints, 20);
            Assert.Greater(endPoints, 0);
        }

        [Test]
        public void ASnapshotIsSmallEnoughToSend()
        {
            int largest = 0;
            for (int i = 0; i < 20; i++)
            {
                ulong seed = (ulong)(5000 + i);
                var full = BotRunner.Play(seed, BotRunner.Team("synergy", 4, seed), seed, Config, Catalog);
                var lastBuild = new RunPoint(full.Round, Phase.Build, full.History[full.Round - 1].BuildTicks - 1);
                var log = full.Log.Take(AppliedAt(full.Log, lastBuild)).ToList();
                largest = Math.Max(largest, RunSession.Replay(seed, 4, Config, Catalog, log, lastBuild).Snapshot().Length);
            }
            Assert.Less(largest, 32 * 1024, "a 4-player snapshot late in a run");
        }

        [Test]
        public void ABadSnapshotIsAFormatError()
        {
            var s = new RunSession(3, 2, Config, Catalog);
            for (int t = 0; t < 40; t++) s.Tick();
            string good = s.Snapshot();
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot("not json", Config, Catalog));
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(good.Replace("\"format\":1", "\"format\":99"), Config, Catalog));
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(good.Replace("\"players\":2", "\"players\":3"), Config, Catalog));
            var upcoming = s.Upcoming.Def.Id;
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(good.Replace("\"id\":\"" + upcoming + "\"", "\"id\":\"golden_saw\""), Config, Catalog));
        }

        /// <summary>A Build tick (70%) or the moment after a battle (30%), in a round the run reached; null = its end.</summary>
        private static RunPoint? RandomPoint(RunSession full, ref Rng rng)
        {
            int round = rng.Range(1, full.Round + 1);
            var record = full.History[round - 1];
            if (rng.Percent(70)) return new RunPoint(round, Phase.Build, rng.Range(0, record.BuildTicks));
            if (round < full.Round) return new RunPoint(round, Phase.Battle, record.BuildTicks);
            return null;
        }

        /// <summary>How many logged commands <see cref="RunSession.Replay"/> has applied when it stops at <paramref name="point"/>.</summary>
        private static int AppliedAt(IReadOnlyList<LoggedCommand> log, RunPoint? point)
        {
            if (point == null) return log.Count;
            var p = point.Value;
            return log.Count(c => c.Round < p.Round || (c.Round == p.Round && (p.Phase != Phase.Build || c.Tick <= p.BuildTick)));
        }

        /// <summary>Plays the rest of the log onto <paramref name="s"/>, as <see cref="RunSession.Replay"/> would.</summary>
        private static void Finish(RunSession s, IReadOnlyList<LoggedCommand> log, int next)
        {
            while (true)
            {
                if (s.Phase == Phase.Build)
                {
                    while (next < log.Count && log[next].Round == s.Round && log[next].Tick == s.BuildTick)
                    {
                        var r = s.Apply(log[next].Command);
                        Assert.IsTrue(r.Accepted, log[next].Command + " at " + s.Point + ": " + r);
                        next++;
                    }
                }
                if (s.IsOver) break;
                if (s.Phase == Phase.Build) s.Tick();
                else s.ContinueAfterBattle();
            }
            Assert.AreEqual(log.Count, next, "every command was applied");
        }

        private static void SameBattle(BattleReport expected, BattleReport actual, string where)
        {
            if (expected == null)
            {
                Assert.IsNull(actual, where);
                return;
            }
            Assert.IsNotNull(actual, where);
            Assert.AreEqual(expected.Round, actual.Round, where);
            Assert.AreEqual(expected.Team.Count, actual.Team.Count, where);
            Assert.AreEqual(expected.Army.Units.Count, actual.Army.Units.Count, where);
            Assert.AreEqual(expected.Result.Events.Count, actual.Result.Events.Count, where);
            Assert.AreEqual(expected.Result.Checksum, actual.Result.Checksum, "last battle, " + where);
        }

        // ---------------------------------------------------------------- leaving

        private static RunSession New(int players) { return new RunSession(7, players, Config, Catalog); }

        private static void Hold(RunSession s, int player, string id)
        {
            Assert.IsTrue(s.Apply(Command.Grab(player, s.PutOnBelt(id, 1))).Accepted);
        }

        private static void Ok(RunSession s, Command c)
        {
            var r = s.Apply(c);
            Assert.IsTrue(r.Accepted, c + ": " + r);
        }

        private static void Refused(RunSession s, Command c, string reason)
        {
            var r = s.Apply(c);
            Assert.IsFalse(r.Accepted, c.ToString());
            Assert.AreEqual(reason, r.Reason, c.ToString());
        }

        [Test]
        public void LeavingLosesTheHandAndTheReady()
        {
            var s = New(2);
            Hold(s, 1, "saw");
            Ok(s, Command.SetReady(1, true));
            Ok(s, Command.Leave(1));
            var p = s.Players[1];
            Assert.IsTrue(p.Left);
            Assert.IsTrue(p.Hand.IsEmpty);
            Assert.AreEqual(0, p.HandInstanceId);
            Assert.IsFalse(p.Ready);
            Assert.IsFalse(s.Players[0].Left);
        }

        [Test]
        public void ALeftPlayerSendsNothingAndTheirFramesFreeze()
        {
            var s = New(2);
            Hold(s, 1, "tin_can");
            Ok(s, Command.PlaceOnFrame(1, 1, 0));
            Ok(s, Command.Leave(1));
            Refused(s, Command.Grab(1, s.PutOnBelt("saw", 1)), "player left");
            Refused(s, Command.SetReady(1, true), "player left");
            Refused(s, Command.Leave(1), "player left");

            Hold(s, 0, "knight_helmet");
            Refused(s, Command.PlaceOnFrame(0, 1, 0), "player left");
            Refused(s, Command.PlaceOnFrame(0, 1, 1), "player left");
            Ok(s, Command.PlaceOnFrame(0, 0, 0));
            Assert.AreEqual("tin_can", s.Players[1].Frames[0].Body.Def.Id, "the frozen frame keeps its parts");
        }

        [Test]
        public void EveryoneStillThereReadyEndsTheBuild()
        {
            var s = New(3);
            Ok(s, Command.Leave(2));
            Ok(s, Command.SetReady(0, true));
            Ok(s, Command.SetReady(1, true));
            while (s.Phase == Phase.Build) s.Tick();
            Assert.AreEqual(Config.Build.ReadyMinTicks, s.History[0].BuildTicks);
        }

        [Test]
        public void TheirToysStayAndFight()
        {
            var s = New(2);
            foreach (var id in new[] { "knight_helmet", "tin_can", "saw" })
            {
                Hold(s, 1, id);
                Ok(s, Command.PlaceOnFrame(1, 1, 0));
            }
            Assert.AreEqual(1, s.ToysOf(1));
            int toyId = s.Toys[0].ToyId;
            Ok(s, Command.Leave(1));
            Assert.AreEqual(1, s.ToysOf(1), "the toy stays on the table");

            Hold(s, 0, "saw");
            Ok(s, Command.PlaceOnToy(0, toyId));
            Assert.AreEqual(2, s.FindToy(toyId).Parts.Tool.Stars, "teammates may still merge onto it");
            Refused(s, Command.MoveToy(0, toyId, 0, 0), "not your toy");

            while (s.Phase == Phase.Build) s.Tick();
            Assert.IsTrue(s.LastBattle.Team.Any(u => u.SourceId == toyId), "the left player's toy fights");
            Assert.AreEqual(2, s.PlayerCount, "enemies stay scaled for the players who started");
        }

        [Test]
        public void LeaveOnlyInBuild()
        {
            var s = New(2);
            while (s.Phase == Phase.Build) s.Tick();
            Refused(s, Command.Leave(1), "not in Build");
        }

        [Test]
        public void ALeaveIsReplayedHashedAndSnapshotted()
        {
            var s = New(2);
            for (int t = 0; t < 5; t++) s.Tick();
            ulong before = s.StateHash();
            Ok(s, Command.Leave(1));
            Assert.AreNotEqual(before, s.StateHash(), "leaving changes the state hash");
            for (int t = 0; t < 30; t++) s.Tick();

            var replay = RunSession.Replay(7, 2, Config, Catalog, s.Log, s.Point);
            Assert.AreEqual(s.StateHash(), replay.StateHash());
            Assert.IsTrue(replay.Players[1].Left);

            var restored = RunSession.FromSnapshot(s.Snapshot(), Config, Catalog);
            Assert.IsTrue(restored.Players[1].Left);
            Assert.AreEqual(s.StateHash(), restored.StateHash());
        }
    }
}
