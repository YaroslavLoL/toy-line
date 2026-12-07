using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>M1-T8: a host on two transports at once (in the game: Steam relay and the LAN).</summary>
    public class MultiTransportTests
    {
        private long _now;

        private void Pump(ITransport host, Dictionary<ITransport, List<TransportEvent>> events, params ITransport[] ends)
        {
            for (int i = 0; i < 20; i++)
            {
                _now += 10;
                foreach (var t in new[] { host }.Concat(ends))
                {
                    t.Update(_now);
                    TransportEvent e;
                    while (t.Poll(out e))
                    {
                        List<TransportEvent> list;
                        if (!events.TryGetValue(t, out list)) events[t] = list = new List<TransportEvent>();
                        list.Add(e);
                    }
                }
            }
        }

        private static List<TransportEvent> Of(Dictionary<ITransport, List<TransportEvent>> events, ITransport t)
        {
            List<TransportEvent> list;
            return events.TryGetValue(t, out list) ? list : new List<TransportEvent>();
        }

        [Test]
        public void ClientsOfBothTransports_GetTheirOwnPeerNumbers_AndOnlyTheirOwnMessages()
        {
            var a = new LoopbackNetwork(new LinkConditions(5, 0, 0), 1);
            var b = new LoopbackNetwork(new LinkConditions(5, 0, 0), 2);
            var host = new MultiTransport(a.CreateEnd("host"), b.CreateEnd("host"));
            host.Listen();
            var ann = a.CreateEnd("ann");
            var bob = b.CreateEnd("bob");
            ann.Connect("host");
            bob.Connect("host");
            var ev = new Dictionary<ITransport, List<TransportEvent>>();
            Pump(host, ev, ann, bob);

            var joined = Of(ev, host).Where(e => e.Type == TransportEventType.Connected).Select(e => e.Peer).ToList();
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, joined, "both inner transports call their first client peer 1");
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, host.Peers.ToList());

            ann.Send(Transports.HostPeer, "from ann", true);
            bob.Send(Transports.HostPeer, "from bob", false);
            Pump(host, ev, ann, bob);
            var annPeer = Of(ev, host).Single(e => e.Text == "from ann").Peer;
            var bobPeer = Of(ev, host).Single(e => e.Text == "from bob").Peer;
            Assert.AreNotEqual(annPeer, bobPeer);

            host.Send(bobPeer, "to bob", true);
            Pump(host, ev, ann, bob);
            Assert.IsTrue(Of(ev, bob).Any(e => e.Text == "to bob"));
            Assert.IsFalse(Of(ev, ann).Any(e => e.Text == "to bob"));
            Assert.Greater(host.Stats(bobPeer).BytesSent, 0);

            // Closing one does not touch the other; a peer that is gone is forgotten.
            host.Disconnect(annPeer, "bye");
            Pump(host, ev, ann, bob);
            Assert.AreEqual(TransportEventType.Disconnected, Of(ev, ann).Last().Type);
            CollectionAssert.AreEqual(new[] { bobPeer }, host.Peers.ToList());
            host.Send(annPeer, "nobody", true);
            host.Send(bobPeer, "still here", true);
            Pump(host, ev, ann, bob);
            Assert.IsTrue(Of(ev, bob).Any(e => e.Text == "still here"));

            // A client that drops on its side reaches the host as that peer's Disconnected.
            bob.Shutdown();
            Pump(host, ev, ann, bob);
            Assert.IsTrue(Of(ev, host).Any(e => e.Type == TransportEventType.Disconnected && e.Peer == bobPeer));
            Assert.IsEmpty(host.Peers);

            // A new client gets a new number, never one already used.
            var cid = a.CreateEnd("cid");
            cid.Connect("host");
            Pump(host, ev, cid);
            Assert.AreEqual(3, Of(ev, host).Last(e => e.Type == TransportEventType.Connected).Peer);
        }

        [Test]
        public void IsOnlyForHosting()
        {
            var host = new MultiTransport(new LoopbackNetwork(LinkConditions.Perfect, 1).CreateEnd("host"));
            Assert.Throws<NotSupportedException>(() => host.Connect("host"));
            Assert.Throws<ArgumentException>(() => new MultiTransport());
            Assert.IsNotNull(host.Find<LoopbackTransport>());
            Assert.IsNull(host.Find<TcpTransport>());
        }

        [Test]
        public void AWholeRun_WithPlayersOnBothNetworks_EndsTheSameEverywhere()
        {
            // Internet friends through a relay, one more on the LAN.
            var rig = NetRig.TwoNetworks(new LinkConditions(150, 50, 5), new LinkConditions(10, 5, 0), 3);
            NetRig.Fill(rig, 4);
            rig.AddBots("synergy", 11);
            rig.Start(77);
            rig.PlayToEnd();

            Assert.AreEqual(rig.ReplayHash(), rig.Host.Run.StateHash());
            Assert.AreEqual(0, rig.Host.Desyncs, string.Join("\n", rig.Host.Log));
            foreach (var c in rig.Clients)
            {
                Assert.AreEqual(rig.Host.Run.StateHash(), c.Run.StateHash(), "player " + c.Player);
                Assert.AreEqual(0, c.Desyncs, string.Join("\n", c.Log));
            }
            Assert.That(rig.Host.Run.Log.Select(l => l.Command.Player).Distinct().Count(), Is.EqualTo(4));
        }
    }
}
