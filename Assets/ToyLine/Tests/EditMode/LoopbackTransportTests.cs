using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>M1-T3: <see cref="LoopbackNetwork"/> delivers like a real network, on a virtual clock.</summary>
    public class LoopbackTransportTests
    {
        private LoopbackNetwork _net;
        private LoopbackTransport _host;
        private long _now;

        private void Start(LinkConditions conditions, ulong seed = 1)
        {
            _net = new LoopbackNetwork(conditions, seed);
            _host = _net.CreateEnd("host");
            _host.Listen();
            _now = 0;
        }

        private LoopbackTransport Join(string name)
        {
            var client = _net.CreateEnd(name);
            client.Connect("host");
            return client;
        }

        /// <summary>Advances the clock by <paramref name="ms"/> in 1 ms steps, updating every end.</summary>
        private void Run(int ms, params ITransport[] ends)
        {
            for (int i = 0; i < ms; i++)
            {
                _now++;
                _host.Update(_now);
                foreach (var e in ends) e.Update(_now);
            }
        }

        private static List<TransportEvent> Drain(ITransport t)
        {
            var list = new List<TransportEvent>();
            TransportEvent e;
            while (t.Poll(out e)) list.Add(e);
            return list;
        }

        private int Connect(LoopbackTransport client)
        {
            Run(1000, client);
            var hostEvents = Drain(_host);
            var clientEvents = Drain(client);
            Assert.AreEqual(1, hostEvents.Count(e => e.Type == TransportEventType.Connected));
            Assert.AreEqual(TransportEventType.Connected, clientEvents.Single().Type);
            Assert.AreEqual(Transports.HostPeer, clientEvents.Single().Peer);
            return hostEvents.Single(e => e.Type == TransportEventType.Connected).Peer;
        }

        [Test]
        public void ClientsGetTheirOwnPeerNumbers()
        {
            Start(new LinkConditions(30, 10, 0));
            var a = Join("a");
            var b = Join("b");
            Run(500, a, b);
            var connected = Drain(_host).Where(e => e.Type == TransportEventType.Connected).Select(e => e.Peer).ToList();
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, connected);
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, _host.Peers.ToList());
            CollectionAssert.AreEqual(new[] { Transports.HostPeer }, a.Peers.ToList());
        }

        [Test]
        public void ReliableMessagesArriveOnceAndInOrderDespiteJitter()
        {
            Start(new LinkConditions(150, 50, 25));
            var client = Join("c");
            int peer = Connect(client);
            for (int i = 0; i < 1000; i++)
            {
                client.Send(Transports.HostPeer, "up " + i, true);
                _host.Send(peer, "down " + i, true);
                if (i % 10 == 0) Run(7, client);
            }
            Run(1000, client);
            CollectionAssert.AreEqual(Enumerable.Range(0, 1000).Select(i => "up " + i).ToList(), Drain(_host).Select(e => e.Text).ToList());
            CollectionAssert.AreEqual(Enumerable.Range(0, 1000).Select(i => "down " + i).ToList(), Drain(client).Select(e => e.Text).ToList());
        }

        [Test]
        public void UnreliableMessagesAreLostAndReordered()
        {
            Start(new LinkConditions(150, 50, 5));
            var client = Join("c");
            Connect(client);
            for (int i = 0; i < 10000; i++)
            {
                client.Send(Transports.HostPeer, i.ToString(), false);
                Run(1, client);
            }
            Run(1000, client);
            var got = Drain(_host).Select(e => int.Parse(e.Text)).ToList();
            double lost = 1.0 - got.Count / 10000.0;
            Assert.That(lost, Is.InRange(0.04, 0.06), "about 5% lost");
            Assert.AreEqual(got.Count, got.Distinct().Count(), "never duplicated");
            int outOfOrder = 0;
            for (int i = 1; i < got.Count; i++) if (got[i] < got[i - 1]) outOfOrder++;
            Assert.Greater(outOfOrder, 100, "jitter reorders unreliable messages");
        }

        [Test]
        public void DelayStaysWithinLatencyAndJitter()
        {
            Start(new LinkConditions(150, 50, 0));
            var client = Join("c");
            Connect(client);
            long sentAt = _now;
            client.Send(Transports.HostPeer, "ping", false);
            int waited = 0;
            TransportEvent e;
            while (!_host.Poll(out e))
            {
                Run(1, client);
                waited++;
                Assert.LessOrEqual(waited, 200);
            }
            Assert.GreaterOrEqual(_now - sentAt, 100);
        }

        [Test]
        public void ClosingReachesTheOtherSideAfterWhatWasSent()
        {
            Start(new LinkConditions(80, 20, 0));
            var client = Join("c");
            int peer = Connect(client);
            client.Send(Transports.HostPeer, "last words", true);
            client.Disconnect(Transports.HostPeer, "quit");
            client.Send(Transports.HostPeer, "too late", true);
            Run(500, client);
            var events = Drain(_host);
            Assert.AreEqual(2, events.Count);
            Assert.AreEqual("last words", events[0].Text);
            Assert.AreEqual(TransportEventType.Disconnected, events[1].Type);
            Assert.AreEqual(peer, events[1].Peer);
            Assert.AreEqual("quit", events[1].Text);
            Assert.IsEmpty(Drain(client), "the side that closed gets no event");
            Assert.IsEmpty(_host.Peers);

            var other = Join("d");
            int otherPeer = Connect(other);
            _host.Disconnect(otherPeer, "kicked");
            Run(500, other);
            var gone = Drain(other).Single();
            Assert.AreEqual(TransportEventType.Disconnected, gone.Type);
            Assert.AreEqual(Transports.HostPeer, gone.Peer);
            Assert.AreEqual("kicked", gone.Text);
        }

        [Test]
        public void ConnectingToNobodyFails()
        {
            Start(new LinkConditions(50, 0, 0));
            var client = _net.CreateEnd("c");
            client.Connect("nowhere");
            Run(200, client);
            var e = Drain(client).Single();
            Assert.AreEqual(TransportEventType.Disconnected, e.Type);
            StringAssert.Contains("nowhere", e.Text);
        }

        [Test]
        public void AnIsolatedEndIsSilent()
        {
            Start(new LinkConditions(50, 0, 0));
            var client = Join("c");
            int peer = Connect(client);
            _net.Isolate(client);
            client.Send(Transports.HostPeer, "lost", true);
            _host.Send(peer, "lost too", true);
            client.Disconnect(Transports.HostPeer, "nobody hears this");
            Run(1000, client);
            Assert.IsEmpty(Drain(_host), "no message and no disconnect: only a timeout can tell");
            Assert.IsEmpty(Drain(client));
        }

        [Test]
        public void TrafficIsCountedInUtf8Bytes()
        {
            Start(LinkConditions.Perfect);
            var client = Join("c");
            int peer = Connect(client);
            client.Send(Transports.HostPeer, "abc", true);
            client.Send(Transports.HostPeer, "Ярик", false);
            Run(10, client);
            var up = client.Stats(Transports.HostPeer);
            Assert.AreEqual(2, up.MessagesSent);
            Assert.AreEqual(3 + 8, up.BytesSent);
            var down = _host.Stats(peer);
            Assert.AreEqual(2, down.MessagesReceived);
            Assert.AreEqual(11, down.BytesReceived);
        }

        [Test]
        public void TheSameSeedDeliversTheSameWay()
        {
            CollectionAssert.AreEqual(Scenario(5), Scenario(5));
            CollectionAssert.AreNotEqual(Scenario(5), Scenario(6));
        }

        private List<string> Scenario(ulong seed)
        {
            Start(new LinkConditions(120, 60, 10), seed);
            var a = Join("a");
            var b = Join("b");
            var log = new List<string>();
            for (int t = 0; t < 3000; t++)
            {
                if (t % 3 == 0) a.Send(Transports.HostPeer, "a" + t, t % 2 == 0);
                if (t % 5 == 0) b.Send(Transports.HostPeer, "b" + t, false);
                Run(1, a, b);
                TransportEvent e;
                while (_host.Poll(out e)) log.Add(_now + " " + e);
            }
            return log;
        }
    }
}
