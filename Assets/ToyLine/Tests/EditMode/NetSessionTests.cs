using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>M1-T4: an online game over <see cref="LoopbackNetwork"/>: host, clients, lobby, steps, votes, resync, leaving.</summary>
    public class NetSessionTests
    {
        private static readonly LinkConditions Lan = new LinkConditions(40, 15, 2);

        /// <summary>The host's run is its log replayed, and every client's run is the same log replayed up to where that client is.</summary>
        private static void AssertSameRun(NetRig rig)
        {
            Assert.AreEqual(rig.ReplayHash(), rig.Host.Run.StateHash(), "host's run differs from its own log replayed");
            foreach (var c in rig.Clients.Where(c => c.State == ClientState.Running))
            {
                Assert.AreEqual(0, c.Buffered, c.Player + ": steps left");
                Assert.AreEqual(rig.ReplayHashAt(c.Run.Point), c.Run.StateHash(), "player " + c.Player + " at " + c.Run.Point + " differs from the host");
            }
        }

        // ---------------------------------------------------------------- whole runs

        [Test]
        public void WholeRun_EveryClientEndsWithTheHostsRun([Values(2, 3, 4)] int players)
        {
            var rig = NetRig.Lobby(players, Lan, (ulong)players);
            rig.AddBots("synergy", 7);
            rig.Start(1000 + (ulong)players);
            rig.PlayToEnd();

            AssertSameRun(rig);
            Assert.AreEqual(0, rig.Host.Desyncs, string.Join("\n", rig.Host.Log));
            foreach (var c in rig.Clients)
            {
                Assert.AreEqual(rig.Host.Run.Point, c.Run.Point, "the run is over for everyone");
                Assert.AreEqual(rig.Host.Run.StateHash(), c.Run.StateHash());
                Assert.AreEqual(0, c.Desyncs, string.Join("\n", c.Log));
                Assert.AreEqual(0, c.Resyncs);
                Assert.AreEqual(rig.Host.Run.History.Count, c.Run.History.Count);
            }
            Assert.That(rig.Host.Run.Log.Count, Is.GreaterThan(50), "bots on every seat played");
            Assert.That(rig.Host.Run.Log.Select(l => l.Command.Player).Distinct().Count(), Is.EqualTo(players));
        }

        [Test]
        public void ClientsSeeTheSameTickAsTheHostWithinTheLatency()
        {
            var rig = NetRig.Lobby(3, new LinkConditions(100, 0, 0));
            rig.Start(5);
            rig.Run(3000);
            int behind = rig.Host.Run.BuildTick - rig.Clients[0].Run.BuildTick;
            Assert.That(behind, Is.InRange(1, 3), "100 ms = 2 ticks");
            Assert.AreEqual(0, rig.Clients[0].Buffered, "AutoApply");
        }

        // ---------------------------------------------------------------- handshake and lobby

        [Test]
        public void Lobby_JoinOrderGivesIndicesNamesAndReady()
        {
            var rig = new NetRig(Lan);
            var a = rig.Join("Ann");
            rig.RunUntil(() => a.State == ClientState.Lobby, 2000);
            var b = rig.Join("Bob");
            rig.RunUntil(() => b.State == ClientState.Lobby, 2000);
            rig.Run(500);
            Assert.AreEqual(new[] { "Host", "Ann", "Bob" }, rig.Host.Lobby.Select(p => p.Name).ToArray());
            Assert.AreEqual(1, a.Player);
            Assert.AreEqual(2, b.Player);
            Assert.AreEqual(2, b.Lobby.You);
            Assert.AreEqual(3, a.Lobby.Players.Count);
            Assert.IsFalse(rig.Host.CanStart);

            a.SetLobbyReady(true);
            rig.Run(500);
            Assert.IsFalse(rig.Host.CanStart, "Bob is not ready");
            Assert.IsTrue(b.Lobby.Players[1].Ready, "Bob sees Ann ready");
            b.SetLobbyReady(true);
            rig.Run(500);
            Assert.IsTrue(rig.Host.CanStart);
            b.SetLobbyReady(false);
            rig.Run(500);
            Assert.IsFalse(rig.Host.CanStart);
            Assert.Throws<System.InvalidOperationException>(() => rig.Host.StartRun(1));
        }

        [Test]
        public void Lobby_IndicesCloseUpWhenSomeoneLeaves()
        {
            var rig = NetRig.Lobby(4, Lan);
            var leaving = rig.Clients[0];
            leaving.Leave();
            rig.Run(1000);
            Assert.AreEqual(3, rig.Host.Lobby.Count);
            Assert.AreEqual(new[] { "Host", "P3", "P4" }, rig.Host.Lobby.Select(p => p.Name).ToArray());
            Assert.AreEqual(new[] { 0, 1, 2 }, rig.Host.Lobby.Select(p => p.Index).ToArray());
            Assert.AreEqual(1, rig.Clients[1].Player);
            Assert.AreEqual(2, rig.Clients[2].Player);
            Assert.AreEqual(ClientState.Left, leaving.State);

            rig.Clients[1].SetLobbyReady(true);
            rig.Clients[2].SetLobbyReady(true);
            rig.Run(500);
            rig.Start(9);
            Assert.AreEqual(3, rig.Clients[2].Run.PlayerCount);
        }

        [Test]
        public void Handshake_RejectsAnotherDataHashOrProbe()
        {
            var rig = new NetRig(Lan);
            var data = rig.Join("Data", dataHash: NetRig.DataHash + 1);
            var probe = rig.Join("Probe", probe: NetRig.Probe + 1);
            rig.Run(1000);
            Assert.AreEqual(ClientState.Rejected, data.State);
            StringAssert.StartsWith("Different game version", data.Reason);
            Assert.AreEqual(ClientState.Rejected, probe.State);
            StringAssert.Contains("simulates differently", probe.Reason);
            Assert.AreEqual(1, rig.Host.Lobby.Count);
        }

        [Test]
        public void Handshake_RejectsAnotherProtocolVersion()
        {
            var rig = new NetRig(Lan);
            var raw = new RawPeer(rig);
            raw.Send(new Hello { Version = Protocol.Version + 1, DataHash = NetRig.DataHash, Probe = NetRig.Probe, Name = "Old" });
            rig.Run(500);
            var reject = raw.Received.OfType<Reject>().Single();
            StringAssert.StartsWith("Different game version", reject.Reason);
            Assert.IsTrue(raw.Disconnected);
        }

        [Test]
        public void Handshake_RejectsAFullLobbyAndARunningGame()
        {
            var rig = NetRig.Lobby(TestData.Config.MaxPlayers, Lan);
            var fifth = rig.Join("Late");
            rig.Run(1000);
            Assert.AreEqual(ClientState.Rejected, fifth.State);
            Assert.AreEqual("Lobby is full", fifth.Reason);

            var small = NetRig.Lobby(2, Lan);
            small.Start(3);
            var late = small.Join("Late");
            small.Run(1000);
            Assert.AreEqual(ClientState.Rejected, late.State);
            Assert.AreEqual("Run already started", late.Reason);
            Assert.AreEqual(2, small.Host.Run.PlayerCount);
        }

        [Test]
        public void Host_RefusesOtherPlayersCommandsAndLeave()
        {
            var rig = NetRig.Lobby(2, Lan);
            var raw = new RawPeer(rig);
            raw.Send(new Hello { Version = Protocol.Version, DataHash = NetRig.DataHash, Probe = NetRig.Probe, Name = "Raw" });
            rig.Run(500);
            raw.Send(new Cmd { Seq = 1, Command = Command.Scrap(2) });
            rig.Run(500);
            Assert.AreEqual("no run", raw.Received.OfType<CmdResult>().Single(r => r.Seq == 1).Reason);

            raw.Send(new LobbyReady { Ready = true });
            rig.Run(500);
            rig.Start(4);
            raw.Send(new Cmd { Seq = 2, Command = Command.Scrap(1) });
            raw.Send(new Cmd { Seq = 3, Command = Command.Leave(2) });
            raw.Send(new Cmd { Seq = 4, Command = Command.SetReady(2, true) });
            raw.SendText("{\"t\":\"nonsense\"}");
            rig.Run(500);
            var results = raw.Received.OfType<CmdResult>().ToDictionary(r => r.Seq);
            Assert.AreEqual("not your player", results[2].Reason);
            Assert.AreEqual("host only", results[3].Reason);
            Assert.IsTrue(results[4].Accepted);
            Assert.IsTrue(rig.Host.Run.Players[2].Ready);
            Assert.IsTrue(rig.Clients[0].Run.Players[2].Ready, "an accepted command reaches everyone in a step");
            Assert.That(rig.Host.Log.Any(l => l.StartsWith("bad message")));
            Assert.AreEqual(HostState.Running, rig.Host.State);
        }

        // ---------------------------------------------------------------- votes

        [Test]
        public void Votes_ContinueWhenEveryoneVoted()
        {
            var rig = NetRig.Lobby(3, Lan);
            rig.VoteAfterMs = 0;
            rig.Start(11);
            rig.RunUntil(() => rig.Clients.All(c => c.Run.Phase == Phase.Battle), 60000);
            var a = rig.Clients[0];
            var b = rig.Clients[1];
            a.Vote(VoteKind.Continue, true);
            rig.Run(500);
            Assert.IsNull(b.Votes, "no votes during the fight");

            rig.RunUntil(() => rig.Clients.All(c => c.Run.Phase == Phase.Result), FightMs(rig) + 1000);
            Assert.AreEqual(3, b.Votes.Voters);
            a.Vote(VoteKind.Continue, true);
            rig.Host.Vote(VoteKind.Continue, true);
            rig.Run(500);
            Assert.AreEqual(Phase.Result, rig.Host.Run.Phase, "B has not voted");
            Assert.AreEqual(new[] { 0, 1 }, b.Votes.Continue.ToArray());

            b.Vote(VoteKind.Continue, true);
            rig.Run(500);
            Assert.AreEqual(2, rig.Host.Run.Round);
            Assert.AreEqual(Phase.Build, rig.Host.Run.Phase);
            Assert.IsTrue(rig.Clients.All(c => c.Run.Round == 2 && c.Run.Phase == Phase.Build && c.Votes == null));
        }

        /// <summary>The longest a fight can take (its time limit counts the countdown).</summary>
        private static long FightMs(NetRig rig)
        {
            return (long)rig.Config.Arena.MaxTicks * 1000 / rig.Config.TicksPerSecond;
        }

        [Test]
        public void Votes_TheHostMovesOnAfterTheFightPlusGraceTime()
        {
            var rig = NetRig.Lobby(2, Lan);
            rig.VoteAfterMs = 0;
            rig.Start(12);
            rig.RunUntil(() => rig.Host.Run.Phase == Phase.Result, 60000 + FightMs(rig));
            long due = rig.Now + NetTiming.ContinueGraceMs;
            rig.RunUntil(() => rig.Host.Run.Phase != Phase.Result, NetTiming.ContinueGraceMs + 1000);
            Assert.That(rig.Now, Is.InRange(due, due + rig.StepMs));
            Assert.That(rig.Host.Log.Any(l => l.StartsWith("continue round 1 after grace time")));
        }

        // ---------------------------------------------------------------- desync and resync

        [Test]
        public void Desync_TheClientAsksForASnapshotAndCarriesOnFromIt()
        {
            var rig = NetRig.Lobby(3, Lan);
            rig.AddBots("greedy", 3);
            rig.Start(21);
            rig.Run(4000);
            var victim = rig.Clients[1];
            // Something only this client did: its run is no longer the host's.
            Assert.IsTrue(victim.Run.Apply(Command.SetReady(victim.Player, true)).Accepted);
            rig.RunUntil(() => victim.Resyncs == 1, 3000);

            Assert.That(victim.Desyncs, Is.GreaterThanOrEqualTo(1));
            Assert.That(victim.Log.Any(l => l.StartsWith("desync_detected")));
            Assert.That(rig.Host.Log.Any(l => l.StartsWith("desync_detected player " + victim.Player)));
            Assert.AreEqual(1, rig.Host.Desyncs);

            rig.PlayToEnd();
            AssertSameRun(rig);
            Assert.AreEqual(1, victim.Resyncs);
            Assert.AreEqual(0, rig.Clients[0].Desyncs, "the other client never drifted");
        }

        [Test]
        public void Desync_TheHostAnswersAWrongChecksumWithASnapshot()
        {
            var rig = NetRig.Lobby(2, Lan);
            var raw = new RawPeer(rig);
            raw.Send(new Hello { Version = Protocol.Version, DataHash = NetRig.DataHash, Probe = NetRig.Probe });
            rig.Run(500);
            raw.Send(new LobbyReady { Ready = true });
            rig.Run(500);
            rig.Start(31);
            rig.RunUntil(() => rig.Host.Run.Phase == Phase.Result, 60000 + FightMs(rig));
            raw.Send(new Checksum { Round = 1, Battle = rig.Host.Run.Fight.Result.Checksum, State = rig.Host.Run.StateHash() });
            rig.Run(500);
            Assert.AreEqual(0, rig.Host.Desyncs, "a matching checksum is fine");
            raw.Send(new Checksum { Round = 1, Battle = 1, State = 2 });
            rig.Run(500);
            Assert.AreEqual(1, rig.Host.Desyncs);
            var snap = raw.Received.OfType<Snapshot>().Single();
            Assert.AreEqual(rig.Host.Run.StateHash(), RunSession.FromSnapshot(snap.State, rig.Rules).StateHash());
        }

        [Test]
        public void Desync_ASnapshotAskedForBetweenTicksWaitsForTheNextStep()
        {
            var rig = NetRig.Lobby(2, LinkConditions.Perfect);
            var raw = new RawPeer(rig);
            raw.Send(new Hello { Version = Protocol.Version, DataHash = NetRig.DataHash, Probe = NetRig.Probe });
            rig.Run(100);
            raw.Send(new LobbyReady { Ready = true });
            rig.Run(100);
            rig.Start(41);
            rig.RunUntil(() => rig.Host.Run.Belt.Count > 0 && rig.Now % NetRig.TickMs == 20, 10000);
            // A command and a resync request land between two ticks: the snapshot must not contain the command
            // before the step that carries it.
            raw.Send(new Cmd { Seq = 1, Command = Command.Grab(2, rig.Host.Run.Belt[0].InstanceId) });
            raw.Send(new ResyncRequest { Round = 1, Phase = Phase.Build, Tick = 0 });
            rig.Run(100);
            var messages = raw.Received.Where(m => m is Step || m is Snapshot).ToList();
            int snapAt = messages.FindIndex(m => m is Snapshot);
            Assert.That(snapAt, Is.GreaterThan(0));
            var before = (Step)messages[snapAt - 1];
            Assert.IsNotNull(before.Commands, "the step before the snapshot carries the grab");
            Assert.AreEqual(CommandType.Grab, before.Commands.Single().Type);
            var restored = RunSession.FromSnapshot(((Snapshot)messages[snapAt]).State, rig.Rules);
            Assert.AreEqual(before.Tick + 1, restored.BuildTick);
            Assert.AreEqual(before.HashAfter ?? restored.StateHash(), restored.StateHash());
        }

        // ---------------------------------------------------------------- leaving

        [Test]
        public void Leave_InBuild_ThePlayerLeavesTheRunAndTheRestPlayOn()
        {
            var rig = NetRig.Lobby(3, Lan);
            rig.AddBots("random", 5);
            rig.Start(51);
            var gone = new List<int>();
            rig.Clients[0].PlayerGone += p => gone.Add(p);
            rig.Run(5000);
            var leaver = rig.Clients[1];
            int player = leaver.Player;
            leaver.Leave();
            rig.Run(1000);

            Assert.IsTrue(rig.Host.Run.Players[player].Left);
            Assert.IsTrue(rig.Clients[0].Run.Players[player].Left);
            Assert.AreEqual(new[] { player }, gone.ToArray());
            Assert.IsFalse(rig.Host.Lobby[player].Connected);
            Assert.AreEqual(2, rig.Host.Voters);
            Assert.That(rig.Host.Run.Log.Any(l => l.Command.Type == CommandType.Leave && l.Command.Player == player));

            rig.PlayToEnd();
            AssertSameRun(rig);
            Assert.AreEqual(0, rig.Host.Desyncs);

            rig.Host.BackToLobby();
            rig.Run(1000);
            Assert.AreEqual(2, rig.Host.Lobby.Count, "players who left are dropped back in the lobby");
            Assert.AreEqual(ClientState.Lobby, rig.Clients[0].State);
        }

        [Test]
        public void Leave_InAFight_TheAiTakesTheHeroAtOnce()
        {
            var rig = NetRig.Lobby(3, Lan);
            rig.VoteAfterMs = 0;
            rig.Start(61);
            rig.RunUntil(() => rig.Clients.All(c => c.Run.Phase == Phase.Battle && c.Run.Fight.Tick > 0), 60000);
            var leaver = rig.Clients[1];
            int player = leaver.Player;
            leaver.Leave();
            rig.Run(500);
            Assert.AreEqual(Phase.Battle, rig.Host.Run.Phase);
            Assert.IsTrue(rig.Host.Run.Players[player].Left, "applied in the fight");
            Assert.IsTrue(rig.Clients[0].Run.Players[player].Left);
            Assert.IsTrue(rig.Host.Run.Fight.HeroOf(player).Ai, "the AI took the hero");
            AssertSameRun(rig);
        }

        [Test]
        public void Leave_InTheResult_TheLeaveGoesInAtTheNextBuildAndVotesDoNotWaitForThem()
        {
            var rig = NetRig.Lobby(3, Lan);
            rig.VoteAfterMs = 0;
            rig.Start(62);
            rig.RunUntil(() => rig.Clients.All(c => c.Run.Phase == Phase.Result), 60000 + FightMs(rig));
            var leaver = rig.Clients[1];
            int player = leaver.Player;
            rig.Host.Vote(VoteKind.Continue, true);
            rig.Clients[0].Vote(VoteKind.Continue, true);
            rig.Run(500);
            Assert.AreEqual(Phase.Result, rig.Host.Run.Phase);

            leaver.Leave();
            rig.Run(500);
            Assert.AreEqual(2, rig.Host.Run.Round, "the two left voted: no one else to wait for");
            Assert.IsTrue(rig.Host.Run.Players[player].Left, "applied at the first tick of the next Build");
            Assert.IsTrue(rig.Clients[0].Run.Players[player].Left);
            AssertSameRun(rig);
        }

        [Test]
        public void Leave_ASilentClientTimesOut()
        {
            var rig = NetRig.Lobby(3, Lan);
            rig.Start(71);
            rig.Run(2000);
            var frozen = rig.Clients[0];
            int player = frozen.Player;
            rig.Network.Isolate((LoopbackTransport)rig.Ends[frozen]);
            rig.Run(NetTiming.TimeoutMs - 1000);
            Assert.IsFalse(rig.Host.Run.Players[player].Left, "not yet");
            rig.Run(2000);
            Assert.IsTrue(rig.Host.Run.Players[player].Left);
            Assert.That(rig.Host.Log.Any(l => l.Contains("(timeout)")));
            Assert.AreEqual(ClientState.HostLeft, frozen.State, "and the frozen one gives up on the host");
            Assert.AreEqual("Host is not responding", frozen.Reason);
            Assert.IsTrue(rig.Clients[1].Run.Players[player].Left);
        }

        [Test]
        public void Leave_QuietLinksStayUpOnKeepAlives()
        {
            var rig = NetRig.Lobby(2, Lan);
            rig.Run(3 * NetTiming.TimeoutMs);
            Assert.AreEqual(ClientState.Lobby, rig.Clients[0].State);
            Assert.AreEqual(2, rig.Host.Lobby.Count);
        }

        [Test]
        public void HostLeaves_ClientsSeeHostLeft()
        {
            var rig = NetRig.Lobby(3, Lan);
            rig.Start(81);
            rig.Run(2000);
            rig.Host.Close(null);
            rig.Run(1000);
            Assert.IsTrue(rig.Clients.All(c => c.State == ClientState.HostLeft && c.Reason == "Host left"));
        }

        [Test]
        public void HostFreezes_ClientsTimeOut()
        {
            var rig = NetRig.Lobby(2, Lan);
            rig.Start(82);
            rig.Run(2000);
            rig.Network.Isolate((LoopbackTransport)rig.HostEnd);
            rig.Run(NetTiming.TimeoutMs + 1000);
            Assert.AreEqual(ClientState.HostLeft, rig.Clients[0].State);
            Assert.AreEqual("Host is not responding", rig.Clients[0].Reason);
        }

        [Test]
        public void Join_NoHostAtTheAddressFails()
        {
            var rig = new NetRig(Lan);
            var end = rig.Network.CreateEnd("lost");
            var c = new NetClient(end, rig.Rules, NetRig.DataHash, NetRig.Probe, "Lost");
            c.Connect("nowhere");
            for (int t = 10; t < 2000; t += 10) c.Update(t);
            Assert.AreEqual(ClientState.Failed, c.State);
        }

        // ---------------------------------------------------------------- cosmetics

        [Test]
        public void CursorsAndPingsReachTheOthers()
        {
            var rig = NetRig.Lobby(3, LinkConditions.Perfect);
            rig.Start(91);
            var pings = new List<Ping>();
            rig.Clients[1].Pinged += p => pings.Add(p);
            rig.Clients[0].SendCursor(100, 200, "gear-head", 2);
            rig.Clients[0].SendPing(PingTarget.Cell, 0, 300, 400);
            rig.Host.SendCursor(5, 6, null, 0);
            rig.Run(200);
            var cursor = rig.Clients[1].Cursors[1];
            Assert.AreEqual(100, cursor.X);
            Assert.AreEqual("gear-head", cursor.Held);
            Assert.AreEqual(5, rig.Clients[1].Cursors[0].X);
            Assert.AreEqual(1, rig.Host.Cursors[1].Player);
            Assert.AreEqual(1, pings.Single().Player);
            Assert.AreEqual(PingTarget.Cell, pings.Single().Target);
            Assert.IsFalse(rig.Clients[0].Cursors.ContainsKey(1), "not echoed to its sender");
        }
    }

    /// <summary>A bare client end that speaks the protocol by hand, for what a well-behaved <see cref="NetClient"/> never sends.</summary>
    public sealed class RawPeer
    {
        private readonly NetRig _rig;
        private readonly LoopbackTransport _end;
        private long _lastSent;

        public RawPeer(NetRig rig)
        {
            _rig = rig;
            _end = rig.Network.CreateEnd("raw");
            _end.Connect("host");
            rig.Stepped += Pump;
            rig.Run(200);
        }

        public readonly List<NetMessage> Received = new List<NetMessage>();
        public bool Disconnected { get; private set; }

        public void Send(NetMessage m) { SendText(Wire.Write(m)); }
        public void SendText(string text)
        {
            _end.Send(Transports.HostPeer, text, true);
            _lastSent = _rig.Now;
        }

        private void Pump()
        {
            if (!Disconnected && _rig.Now - _lastSent >= NetTiming.KeepAliveMs) Send(new KeepAlive());
            TransportEvent e;
            while (_end.Poll(out e))
            {
                if (e.Type == TransportEventType.Message) Received.Add(Wire.Read(e.Text));
                else if (e.Type == TransportEventType.Disconnected) Disconnected = true;
            }
        }
    }
}
