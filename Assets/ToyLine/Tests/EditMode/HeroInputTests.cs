using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>
    /// M1.5-A6: a client steers its hero online. Its <see cref="HeroInput"/>s wait in the host's queue and go in one a
    /// tick, in order (an empty queue repeats the last without its dash, a burst is cut back), the steps carry the
    /// changes and say which input was applied last, and <see cref="HeroPrediction"/> shows the hero where the host
    /// will put it.
    /// </summary>
    public class HeroInputTests
    {
        /// <summary>Two players in round 1's fight: the host's hero on autopilot, the client's steered by the test.</summary>
        private static NetRig InAFight(LinkConditions link, ulong seed = 41)
        {
            var rig = NetRig.Lobby(2, link, seed);
            rig.VoteAfterMs = 0;
            rig.Start(seed);
            var c = rig.Clients[0];
            Assert.IsTrue(rig.Host.Send(Command.SetAutopilot(NetHost.HostPlayer, true)).Accepted);
            Assert.IsTrue(rig.Host.Send(Command.SetReady(NetHost.HostPlayer, true)).Accepted);
            c.Send(Command.SetReady(c.Player, true));
            rig.RunUntil(() => c.Run.Phase == Phase.Battle && rig.Host.Run.Phase == Phase.Battle, 60000);
            return rig;
        }

        private static Intent Move(int x, bool dash = false)
        {
            return new Intent { MoveX = x, AimX = 8000, AimY = 4500, Dash = dash };
        }

        /// <summary>The intents the host applied to <paramref name="player"/>'s hero in the current fight, with their ticks.</summary>
        private static List<LoggedCommand> Steers(NetRig rig, int player)
        {
            var run = rig.Host.Run;
            return run.Log.Where(l => l.Round == run.Round && l.Phase == Phase.Battle && l.Command.Type == CommandType.Intent && l.Command.Player == player).ToList();
        }

        private static void AssertSameRun(NetRig rig)
        {
            rig.Run(1000);
            foreach (var c in rig.Clients) Assert.AreEqual(rig.ReplayHashAt(c.Run.Point), c.Run.StateHash(), "player " + c.Player);
            Assert.AreEqual(0, rig.Host.Desyncs, string.Join("\n", rig.Host.Log));
        }

        [Test]
        public void InputsGoInOneATick_InOrder_AndTheStepsSayHowFar()
        {
            var rig = InAFight(LinkConditions.Perfect);
            var c = rig.Clients[0];
            int me = c.Player;
            int first = c.SendInput(Move(100));
            c.SendInput(Move(200));
            int last = c.SendInput(Move(300));
            Assert.AreEqual(first + 2, last, "Seq counts the inputs");

            rig.RunUntil(() => rig.Host.InputAck(me) == last, 2000);
            var steers = Steers(rig, me);
            CollectionAssert.AreEqual(new[] { 100, 200, 300 }, steers.Select(l => l.Command.Intent.Value.MoveX), "one a tick, in order");
            Assert.AreEqual(steers[0].Tick + 1, steers[1].Tick);
            Assert.AreEqual(steers[1].Tick + 1, steers[2].Tick);

            rig.Run(500);
            Assert.AreEqual(3, Steers(rig, me).Count, "nothing new: the last input is repeated, and that is no change");
            Assert.AreEqual(last, c.InputAck, "the client knows its last input is in");
            Assert.AreEqual(300, c.Run.IntentOf(me).MoveX, "the steps carried the changes");
            AssertSameRun(rig);
        }

        [Test]
        public void ADashIsOneTick_TheRepeatedInputHasNone()
        {
            var rig = InAFight(LinkConditions.Perfect);
            var c = rig.Clients[0];
            int me = c.Player;
            int starved = rig.Host.InputsStarved;
            int seq = c.SendInput(Move(-1000, dash: true));
            rig.RunUntil(() => rig.Host.InputAck(me) == seq, 2000);
            rig.Run(200);
            var steers = Steers(rig, me);
            Assert.AreEqual(2, steers.Count, string.Join(", ", steers.Select(l => l.Tick + ": " + l.Command)));
            Assert.IsTrue(steers[0].Command.Intent.Value.Dash);
            Assert.AreEqual(Move(-1000), steers[1].Command.Intent.Value, "the next tick walks on without the dash");
            Assert.AreEqual(steers[0].Tick + 1, steers[1].Tick);
            Assert.That(rig.Host.InputsStarved, Is.GreaterThan(starved), "no input came for those ticks");
            AssertSameRun(rig);
        }

        [Test]
        public void ABurstIsCutBackToTheNewest_ADashInTheDroppedStillHappens()
        {
            var rig = InAFight(LinkConditions.Perfect);
            var c = rig.Clients[0];
            int me = c.Player;
            int last = 0;
            for (int i = 1; i <= 6; i++) last = c.SendInput(Move(100 * i, dash: i == 2));
            rig.RunUntil(() => rig.Host.InputAck(me) == last, 2000);

            // All six came between two ticks: the fifth made five waiting, so the three oldest went (keeping two).
            Assert.AreEqual(3, rig.Host.InputsDropped);
            var steers = Steers(rig, me);
            CollectionAssert.AreEqual(new[] { 400, 500, 600 }, steers.Select(l => l.Command.Intent.Value.MoveX));
            Assert.IsTrue(steers[0].Command.Intent.Value.Dash, "the dash of input 2 went with input 4");
            Assert.IsFalse(steers[1].Command.Intent.Value.Dash);
            AssertSameRun(rig);
        }

        [Test]
        public void InputsOutsideAFight_AreIgnored()
        {
            var rig = NetRig.Lobby(2, LinkConditions.Perfect);
            rig.Start(3);
            var c = rig.Clients[0];
            c.SendInput(Move(1000));
            rig.Run(300);
            Assert.AreEqual(Phase.Build, rig.Host.Run.Phase);
            Assert.AreEqual(0, rig.Host.InputAck(c.Player));
            Assert.AreEqual(0, rig.Host.InputsQueued(c.Player));
            Assert.IsFalse(rig.Host.Run.Log.Any(l => l.Command.Type == CommandType.Intent));
        }

        // ---------------------------------------------------------------- prediction

        /// <summary>A run of two players in its first fight, the countdown over.</summary>
        private static RunSession FightingRun()
        {
            var run = new RunSession(11, 2, TestData.Rules);
            run.Apply(Command.SetReady(0, true));
            run.Apply(Command.SetReady(1, true));
            while (run.Phase == Phase.Build) run.Tick();
            while (run.Fight.InCountdown) run.Tick();
            return run;
        }

        [Test]
        public void ThePredictionPlaysThePendingInputs_ThenWhatTheKeysSayNow()
        {
            var run = FightingRun();
            var hero = run.Fight.HeroOf(0);
            int x = hero.X, y = hero.Y, tick = run.Fight.Tick;
            var p = new HeroPrediction();
            for (int seq = 1; seq <= 3; seq++) p.Sent(seq, Move(-1000));
            Fighter now, ahead;
            Assert.IsTrue(p.Predict(run, 0, Move(-1000), out now, out ahead));
            Assert.AreEqual(x - 3 * hero.Speed, now.X, "three inputs on their way: three ticks of walking left");
            Assert.AreEqual(y, now.Y);
            Assert.AreEqual(x - 4 * hero.Speed, ahead.X, "and the keys held now, one tick more");
            Assert.AreEqual(x, hero.X, "the run itself does not move");
            Assert.AreEqual(tick, run.Fight.Tick);

            Assert.IsTrue(p.Predict(run, 0, new Intent { MoveY = 1000 }, out now, out ahead));
            Assert.AreEqual(x - 3 * hero.Speed, ahead.X, "a new key shows at once, before any input carries it");
            Assert.AreEqual(y + hero.Speed, ahead.Y);

            p.Acked(2);
            Assert.AreEqual(1, p.Pending, "the host has applied the first two");
            for (int seq = 4; seq <= 30; seq++) p.Sent(seq, Move(-1000));
            Assert.IsTrue(p.Predict(run, 0, Intent.Idle, out now, out ahead));
            Assert.AreEqual(x - HeroPrediction.MaxTicks * hero.Speed, now.X, "never more than MaxTicks ahead");

            p.Clear();
            Assert.IsTrue(p.Predict(run, 0, Intent.Idle, out now, out ahead));
            Assert.AreEqual(x, now.X);
            Assert.IsFalse(p.Predict(run, 5, Intent.Idle, out now, out ahead), "no such hero");
        }

        [Test]
        public void OverALaggyLink_ThePredictionIsWhereTheHostPutsTheHero()
        {
            // 150 ms each way and no jitter: the client's inputs reach the host one a tick, so it never repeats one,
            // and what the client predicts must be exactly what the host computes once it has applied them.
            var rig = InAFight(new LinkConditions(150, 0, 0), 43);
            var c = rig.Clients[0];
            int me = c.Player;
            var p = new HeroPrediction();
            long next = rig.Now;
            int sent = 0, checkSeq = 0, checks = 0;
            Fighter predicted = null;
            rig.Stepped += () =>
            {
                if (c.Run.Phase != Phase.Battle) return;
                p.Acked(c.InputAck);
                while (rig.Now >= next)
                {
                    next += NetRig.TickMs;
                    // A zigzag: left for 8 inputs, up for 8, with a dash now and then.
                    int k = sent++;
                    var intent = (k / 8) % 2 == 0 ? Move(-1000, k % 23 == 0) : new Intent { MoveY = 1000, AimX = 8000, AimY = 4500 };
                    p.Sent(c.SendInput(intent), intent);
                }
                if (checkSeq == 0 && c.Run.Fight.Tick > c.Run.Fight.Arena.CountdownTicks + checks * 17 + 10)
                {
                    Fighter ahead;
                    Assert.IsTrue(p.Predict(c.Run, me, Intent.Idle, out predicted, out ahead));
                    Assert.That(p.Pending, Is.InRange(1, HeroPrediction.MaxTicks), "inputs on their way");
                    checkSeq = c.InputSeq;
                }
                if (checkSeq > 0 && rig.Host.InputAck(me) >= checkSeq)
                {
                    Assert.AreEqual(checkSeq, rig.Host.InputAck(me), "every input went in, none dropped");
                    var actual = rig.Host.Run.Fight.HeroOf(me);
                    Assert.AreEqual(actual.X, predicted.X, "check " + checks + ": x");
                    Assert.AreEqual(actual.Y, predicted.Y, "check " + checks + ": y");
                    Assert.AreEqual(actual.DashLeft, predicted.DashLeft);
                    checkSeq = 0;
                    checks++;
                }
            };
            rig.RunUntil(() => checks >= 5, 20000);
            Assert.AreEqual(0, rig.Host.InputsStarved, "no tick without a new input after the first");
            AssertSameRun(rig);
        }
    }
}
