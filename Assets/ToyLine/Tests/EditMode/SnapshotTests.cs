using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    /// <summary>M1-T2 / M1.5-A4: <see cref="RunSession.Snapshot"/> / <see cref="RunSession.FromSnapshot"/> and <see cref="CommandType.Leave"/>.</summary>
    public class SnapshotTests
    {
        private static BalanceConfig Config { get { return TestData.Config; } }
        private static Rules Rules { get { return TestData.Rules; } }

        // ---------------------------------------------------------------- snapshots

        [Test]
        public void ASnapshotContinuesExactlyLikeTheOriginal()
        {
            var rng = new Rng(77);
            string[] kinds = { "random", "greedy", "synergy" };
            int buildPoints = 0, fightPoints = 0, resultPoints = 0, endPoints = 0;
            for (int i = 0; i < 40; i++)
            {
                int players = 1 + i % 4;
                ulong seed = (ulong)(1000 + i);
                var scripted = new bool[players];
                scripted[0] = i % 2 == 0; // intents in the log
                int rejected;
                var full = BotRunner.Play(seed, BotRunner.Team(kinds[i % 3], players, seed), seed, Rules, out rejected, scripted);
                // Every eighth run from its very end; the rest at a random point.
                RunPoint? point = i % 8 == 7 ? null : RandomPoint(full, ref rng);
                if (point == null) endPoints++;
                else if (point.Value.Phase == Phase.Build) buildPoints++;
                else if (point.Value.Phase == Phase.Battle) fightPoints++;
                else resultPoints++;
                string where = "run " + i + " (" + players + " players) at " + (point.HasValue ? point.Value.ToString() : "the end");

                int applied = AppliedAt(full.Log, point);
                var at = RunSession.Replay(seed, players, Rules, full.Log.Take(applied).ToList(), point);
                string json = at.Snapshot();
                var restored = RunSession.FromSnapshot(json, Rules);
                Assert.AreEqual(at.StateHash(), restored.StateHash(), "restored state, " + where);
                Assert.AreEqual(json, restored.Snapshot(), "snapshot → restore → snapshot, " + where);
                SameFight(at, restored, where);
                Assert.AreEqual(0, restored.Log.Count, "a restored run logs only what comes after");

                Finish(restored, full.Log, applied);
                Assert.AreEqual(full.Phase, restored.Phase, where);
                Assert.AreEqual(full.Round, restored.Round, where);
                Assert.AreEqual(full.StateHash(), restored.StateHash(), "the rest of the run, " + where);
                SameFight(full, restored, where);
            }
            Assert.Greater(buildPoints, 8);
            Assert.Greater(fightPoints, 5);
            Assert.Greater(resultPoints, 0);
            Assert.Greater(endPoints, 0);
        }

        [Test]
        public void ASnapshotIsSmallEnoughToSend()
        {
            int largestBuild = 0, largestFight = 0;
            for (int i = 0; i < 6; i++)
            {
                ulong seed = (ulong)(5000 + i);
                int rejected;
                var full = BotRunner.Play(seed, BotRunner.Team("synergy", 4, seed), seed, Rules, out rejected, new[] { true, false, false, false });
                var record = full.History[full.Round - 1];
                var lastBuild = new RunPoint(full.Round, Phase.Build, record.BuildTicks - 1);
                var log = full.Log.Take(AppliedAt(full.Log, lastBuild)).ToList();
                largestBuild = Math.Max(largestBuild, RunSession.Replay(seed, 4, Rules, log, lastBuild).Snapshot().Length);
                var lateFight = new RunPoint(full.Round, Phase.Battle, record.BattleTicks - 1);
                log = full.Log.Take(AppliedAt(full.Log, lateFight)).ToList();
                largestFight = Math.Max(largestFight, RunSession.Replay(seed, 4, Rules, log, lateFight).Snapshot().Length);
            }
            Assert.Less(largestBuild, 32 * 1024, "a 4-player snapshot late in a run");
            Assert.Less(largestFight, 96 * 1024, "the same at the end of a fight with one scripted hero");
        }

        [Test]
        public void ABadSnapshotIsAFormatError()
        {
            var s = new RunSession(3, 2, Rules);
            for (int t = 0; t < 40; t++) s.Tick();
            string good = s.Snapshot();
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot("not json", Rules));
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(good.Replace("\"format\":2", "\"format\":99"), Rules));
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(good.Replace("\"players\":2", "\"players\":3"), Rules));
            var upcoming = s.Upcoming.Def.Id;
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(good.Replace("\"id\":\"" + upcoming + "\"", "\"id\":\"golden_saw\""), Rules));

            while (s.Phase == Phase.Build) s.Tick();
            for (int t = 0; t < 70; t++) s.Tick();
            string fight = s.Snapshot();
            Assert.AreEqual(s.StateHash(), RunSession.FromSnapshot(fight, Rules).StateHash());
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(fight.Replace("\"fightTick\":70", "\"fightTick\":5000"), Rules), "a fight that ends before its tick");
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(fight.Replace("\"phase\":\"Battle\"", "\"phase\":\"Result\""), Rules), "a fight still on in Result");
            Assert.Throws<FormatException>(() => RunSession.FromSnapshot(good.Replace("\"fightAi\":null", "\"fightAi\":[false,false]"), Rules), "a fight in Build");
        }

        /// <summary>A Build tick (50%), a fight tick (35%) or a fight's result, in a round the run reached; null = its end.</summary>
        private static RunPoint? RandomPoint(RunSession full, ref Rng rng)
        {
            int round = rng.Range(1, full.Round + 1);
            var record = full.History[round - 1];
            int roll = rng.Range(0, 100);
            if (roll < 50) return new RunPoint(round, Phase.Build, rng.Range(0, record.BuildTicks));
            if (roll < 85) return new RunPoint(round, Phase.Battle, rng.Range(0, record.BattleTicks));
            if (round < full.Round) return new RunPoint(round, Phase.Result, 0);
            return null;
        }

        /// <summary>How many logged commands <see cref="RunSession.Replay"/> has applied when it stops at <paramref name="point"/>.</summary>
        internal static int AppliedAt(IReadOnlyList<LoggedCommand> log, RunPoint? point)
        {
            if (point == null) return log.Count;
            var p = point.Value;
            return log.Count(c => c.Round < p.Round || (c.Round == p.Round && (c.Phase < p.Phase || (c.Phase == p.Phase && c.Tick <= p.Tick))));
        }

        /// <summary>Plays the rest of the log onto <paramref name="s"/>, as <see cref="RunSession.Replay"/> would.</summary>
        private static void Finish(RunSession s, IReadOnlyList<LoggedCommand> log, int next)
        {
            while (true)
            {
                while (next < log.Count && log[next].Round == s.Round && log[next].Phase == s.Phase && log[next].Tick == s.PhaseTick)
                {
                    var r = s.Apply(log[next].Command);
                    Assert.IsTrue(r.Accepted, log[next].Command + " at " + s.Point + ": " + r);
                    next++;
                }
                if (s.IsOver) break;
                if (s.Phase == Phase.Result) s.ContinueAfterBattle();
                else s.Tick();
            }
            Assert.AreEqual(log.Count, next, "every command was applied");
        }

        private static void SameFight(RunSession expected, RunSession actual, string where)
        {
            if (expected.Fight == null)
            {
                Assert.IsNull(actual.Fight, where);
                return;
            }
            Assert.IsNotNull(actual.Fight, where);
            Assert.AreEqual(expected.Fight.Tick, actual.Fight.Tick, where);
            Assert.AreEqual(expected.Fight.Fighters.Count, actual.Fight.Fighters.Count, where);
            Assert.AreEqual(expected.Army.Units.Count, actual.Army.Units.Count, where);
            Assert.AreEqual(expected.Fight.Events.Count, actual.Fight.Events.Count, "the whole fight is played again, " + where);
            Assert.AreEqual(expected.Fight.Checksum(), actual.Fight.Checksum(), "fight, " + where);
            for (int p = 0; p < expected.PlayerCount; p++) Assert.AreEqual(expected.IntentOf(p), actual.IntentOf(p), where);
        }

        // ---------------------------------------------------------------- leaving

        private static RunSession New(int players) { return new RunSession(7, players, Rules); }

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
            Assert.AreEqual(Phase.Battle, s.Phase);
            Assert.AreEqual(Config.Build.ReadyMinTicks, s.BuildTick);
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

            while (s.Phase == Phase.Build) s.Tick();
            var hero = s.Fight.Fighters.Single(f => f.Side == Side.Team && f.SourceId == toyId);
            Assert.IsTrue(hero.Hero, "the left player's toy fights, as their hero");
            Assert.IsTrue(hero.Ai, "and the AI drives it");
            Assert.AreEqual(2, s.PlayerCount, "enemies stay scaled for the players who started");
        }

        [Test]
        public void LeaveInBuildOrAFight_TheAiTakesTheHeroAtOnce()
        {
            var s = New(2);
            while (s.Phase == Phase.Build) s.Tick();
            for (int t = 0; t < 70; t++) s.Tick();
            Ok(s, Command.Steer(1, new Intent { MoveX = 1000 }));
            Assert.IsFalse(s.Fight.HeroOf(1).Ai);
            Ok(s, Command.Leave(1));
            Assert.IsTrue(s.Fight.HeroOf(1).Ai);
            Assert.AreEqual(Intent.Idle, s.IntentOf(1));
            Refused(s, Command.Steer(1, new Intent { MoveX = -1000 }), "player left");
            while (s.Phase == Phase.Battle) s.Tick();
            if (s.Phase == Phase.Result) Refused(s, Command.Leave(0), "not in Build or a fight");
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

            var replay = RunSession.Replay(7, 2, Rules, s.Log, s.Point);
            Assert.AreEqual(s.StateHash(), replay.StateHash());
            Assert.IsTrue(replay.Players[1].Left);

            var restored = RunSession.FromSnapshot(s.Snapshot(), Rules);
            Assert.IsTrue(restored.Players[1].Left);
            Assert.AreEqual(s.StateHash(), restored.StateHash());
        }
    }
}
