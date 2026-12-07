using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>M1-T6: the client's step pacing and its predicted hand.</summary>
    public class ClientPredictionTests
    {
        private const double Tick = 0.05;

        // ---------------------------------------------------------------- StepPacer

        [Test]
        public void Pacer_WaitsForTwoStepsThenPlaysAtTheTickRate()
        {
            var pacer = new StepPacer(20);
            Assert.AreEqual(0, pacer.Advance(0.5, 1), "one step is not a buffer yet");
            Assert.IsTrue(pacer.Waiting);
            Assert.AreEqual(0, pacer.Advance(0.01, 2), "starts with the second, from zero");
            Assert.IsFalse(pacer.Waiting);
            Assert.AreEqual(0, pacer.Advance(0.03, 2));
            Assert.That(pacer.Fraction, Is.EqualTo(0.8f).Within(0.001f));
            Assert.AreEqual(1, pacer.Advance(0.02, 2));
            int played = 0;
            for (int i = 0; i < 100; i++) played += pacer.Advance(0.01, 3);
            Assert.AreEqual(20, played, "1 s = 20 steps");
        }

        [Test]
        public void Pacer_CatchesUpAboveSixAndWaitsWhenEmpty()
        {
            var pacer = new StepPacer(20);
            pacer.Advance(0, 2);
            double played = 0;
            for (int i = 0; i < 100; i++) played += pacer.Advance(0.01, 10);
            Assert.AreEqual(25, played, "×1.25 while more than 6 wait");

            Assert.AreEqual(3, pacer.Advance(1.0, 3), "never more than are there");
            Assert.AreEqual(0, pacer.Advance(1.0, 0));
            Assert.IsTrue(pacer.Waiting);
            Assert.AreEqual(0, pacer.Advance(1.0, 1));
        }

        [Test]
        public void Pacer_JumpsOverALongHitch()
        {
            var pacer = new StepPacer(20);
            Assert.AreEqual(60 - StepPacer.TargetBuffer, pacer.Advance(0.01, 60));
        }

        // ---------------------------------------------------------------- HandPrediction

        private static RunSession RunWithBelt(int parts)
        {
            var run = new RunSession(42, 2, TestData.Config, TestData.Catalog);
            while (run.Belt.Count < parts) run.Tick();
            return run;
        }

        [Test]
        public void Hand_GrabShowsThePartAtOnceAndHidesItOnTheBelt()
        {
            var run = RunWithBelt(2);
            var pred = new HandPrediction();
            var part = run.Belt[0];
            var grab = Command.Grab(1, part.InstanceId);
            Assert.IsNull(pred.Check(run, 1, grab));
            pred.Sent(1, grab, run);

            Assert.AreEqual(part.Stack, pred.Hand(run, 1));
            Assert.IsTrue(pred.Takes(part.InstanceId));
            Assert.AreEqual("hand is full", pred.Check(run, 1, Command.Grab(1, run.Belt[1].InstanceId)).Value.Reason);
            Assert.IsNull(pred.Check(run, 1, Command.PlaceOnFrame(1, 1, 0)));

            pred.Answered(1, CommandResult.Ok);
            Assert.AreEqual(part.Stack, pred.Hand(run, 1), "accepted, not in a step yet");
            Assert.IsTrue(run.Apply(grab).Accepted);
            pred.Applied(grab, 1);
            Assert.AreEqual(0, pred.Count);
            Assert.AreEqual(part.Stack, pred.Hand(run, 1));
            Assert.IsFalse(pred.Takes(part.InstanceId));
        }

        [Test]
        public void Hand_ASnatchedGrabRollsBack()
        {
            var run = RunWithBelt(1);
            var pred = new HandPrediction();
            var snatched = new List<Command>();
            var refused = new List<CommandResult>();
            pred.Snatched += c => snatched.Add(c);
            pred.Refused += (c, r) => refused.Add(r);
            int id = run.Belt[0].InstanceId;
            pred.Sent(7, Command.Grab(1, id), run);
            pred.Sent(8, Command.PlaceOnFrame(1, 1, 0), run);
            Assert.IsTrue(pred.Hand(run, 1).IsEmpty, "placed (as far as we know)");

            pred.Answered(7, CommandResult.Reject("snatched"));
            pred.Answered(8, CommandResult.Reject("hand is empty"));
            Assert.AreEqual(id, snatched.Single().InstanceId);
            Assert.AreEqual(new[] { "snatched", "hand is empty" }, refused.Select(r => r.Reason).ToArray());
            Assert.AreEqual(0, pred.Count);
            Assert.IsTrue(pred.Hand(run, 1).IsEmpty);
            Assert.IsFalse(pred.Takes(id));
        }

        [Test]
        public void Hand_ARefusedPlaceGivesThePartBack()
        {
            var run = RunWithBelt(1);
            var part = run.Belt[0];
            Assert.IsTrue(run.Apply(Command.Grab(1, part.InstanceId)).Accepted);
            var pred = new HandPrediction();
            pred.Sent(1, Command.PlaceOnFrame(1, 0, 0), run);
            Assert.IsTrue(pred.Hand(run, 1).IsEmpty);
            pred.Answered(1, CommandResult.Reject("slot taken"));
            Assert.AreEqual(part.Stack, pred.Hand(run, 1));
        }

        [Test]
        public void Hand_OverTheNetwork_TwoClientsGrabTheSamePart()
        {
            var rig = NetRig.Lobby(3, new LinkConditions(60, 0, 0));
            rig.Start(77);
            rig.RunUntil(() => rig.Clients.All(c => c.Run.Belt.Count > 0), 10000);
            var preds = new Dictionary<NetClient, HandPrediction>();
            var snatched = new List<int>();
            foreach (var c in rig.Clients)
            {
                var me = c;
                var pred = new HandPrediction();
                preds[me] = pred;
                me.Answered += (seq, r) => pred.Answered(seq, r);
                me.StepApplied += step => { if (step.Commands != null) foreach (var cmd in step.Commands) pred.Applied(cmd, me.Player); };
                pred.Snatched += cmd => snatched.Add(me.Player);
            }
            int id = rig.Clients[0].Run.Belt.Last().InstanceId;
            foreach (var c in rig.Clients)
            {
                var grab = Command.Grab(c.Player, id);
                Assert.IsNull(preds[c].Check(c.Run, c.Player, grab));
                preds[c].Sent(c.Send(grab), grab, c.Run);
                Assert.IsFalse(preds[c].Hand(c.Run, c.Player).IsEmpty, "both see it in hand at once");
            }
            rig.Run(1000);

            var winner = rig.Clients.Single(c => !c.Run.Players[c.Player].Hand.IsEmpty);
            var loser = rig.Clients.Single(c => c != winner);
            Assert.AreEqual(new[] { loser.Player }, snatched.ToArray());
            Assert.AreEqual(0, preds[winner].Count);
            Assert.AreEqual(0, preds[loser].Count);
            Assert.IsFalse(preds[winner].Hand(winner.Run, winner.Player).IsEmpty);
            Assert.IsTrue(preds[loser].Hand(loser.Run, loser.Player).IsEmpty);
            Assert.AreEqual(winner.Run.Players[winner.Player].Hand, loser.Run.Players[winner.Player].Hand, "the loser sees the winner holding it");
        }
    }
}
