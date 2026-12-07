using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using NUnit.Framework;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>M1-T5: <see cref="TcpTransport"/> on 127.0.0.1, and whole online games over it.</summary>
    public class TcpTransportTests
    {
        private readonly List<TcpTransport> _open = new List<TcpTransport>();
        private Stopwatch _clock;

        [SetUp]
        public void SetUp()
        {
            _clock = Stopwatch.StartNew();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var t in _open) t.Shutdown();
            _open.Clear();
        }

        private long Now { get { return _clock.ElapsedMilliseconds; } }

        private TcpTransport Host()
        {
            var t = new TcpTransport(0);
            t.Listen();
            _open.Add(t);
            return t;
        }

        private TcpTransport Client(TcpTransport host)
        {
            var t = new TcpTransport();
            _open.Add(t);
            t.Connect("127.0.0.1:" + host.LocalPort);
            return t;
        }

        /// <summary>Updates every end until <paramref name="done"/> (real time, at most 5 s), collecting their events.</summary>
        private void PumpUntil(Func<bool> done, Dictionary<TcpTransport, List<TransportEvent>> events, params TcpTransport[] ends)
        {
            var deadline = Now + 5000;
            while (!done())
            {
                if (Now > deadline) Assert.Fail("timed out");
                foreach (var t in ends)
                {
                    t.Update(Now);
                    TransportEvent e;
                    while (t.Poll(out e))
                    {
                        List<TransportEvent> list;
                        if (!events.TryGetValue(t, out list)) events[t] = list = new List<TransportEvent>();
                        list.Add(e);
                    }
                }
                System.Threading.Thread.Sleep(1);
            }
        }

        private static List<TransportEvent> Of(Dictionary<TcpTransport, List<TransportEvent>> events, TcpTransport t)
        {
            List<TransportEvent> list;
            return events.TryGetValue(t, out list) ? list : new List<TransportEvent>();
        }

        private int Connected(TcpTransport host, TcpTransport client, Dictionary<TcpTransport, List<TransportEvent>> ev)
        {
            PumpUntil(() => Of(ev, host).Any(e => e.Type == TransportEventType.Connected) && Of(ev, client).Any(e => e.Type == TransportEventType.Connected), ev, host, client);
            Assert.AreEqual(Transports.HostPeer, Of(ev, client).Single().Peer);
            return Of(ev, host).Single(e => e.Type == TransportEventType.Connected).Peer;
        }

        [Test]
        public void MessagesArriveWholeAndInOrder_BothWays()
        {
            var host = Host();
            var client = Client(host);
            var ev = new Dictionary<TcpTransport, List<TransportEvent>>();
            int peer = Connected(host, client, ev);
            Assert.AreEqual(new[] { peer }, host.Peers.ToArray());

            var sent = new List<string>();
            for (int i = 0; i < 300; i++) sent.Add("{\"t\":\"Step\",\"buildTick\":" + i + "}");
            sent.Insert(150, "Заводна армія ★★★ " + new string('x', 200000));
            foreach (var s in sent) client.Send(Transports.HostPeer, s, AlternateChannel(s));
            foreach (var s in sent) host.Send(peer, s, true);
            PumpUntil(() => Of(ev, host).Count(e => e.Type == TransportEventType.Message) == sent.Count && Of(ev, client).Count(e => e.Type == TransportEventType.Message) == sent.Count, ev, host, client);

            CollectionAssert.AreEqual(sent, Of(ev, host).Where(e => e.Type == TransportEventType.Message).Select(e => e.Text).ToList());
            CollectionAssert.AreEqual(sent, Of(ev, client).Where(e => e.Type == TransportEventType.Message).Select(e => e.Text).ToList());
            long bytes = sent.Sum(s => (long)Encoding.UTF8.GetByteCount(s));
            Assert.AreEqual(bytes, client.Stats(Transports.HostPeer).BytesSent, "UTF-8 bytes of the messages, without frames");
            Assert.AreEqual(bytes, host.Stats(peer).BytesReceived);
            Assert.AreEqual(sent.Count, host.Stats(peer).MessagesReceived);
        }

        /// <summary>Both channels go over the one stream: mixing them changes nothing.</summary>
        private static bool AlternateChannel(string s) { return s.Length % 2 == 0; }

        [Test]
        public void ClientClosing_ReachesTheHostAsDisconnected_AfterItsLastMessage()
        {
            var host = Host();
            var client = Client(host);
            var ev = new Dictionary<TcpTransport, List<TransportEvent>>();
            int peer = Connected(host, client, ev);
            client.Send(Transports.HostPeer, "bye", true);
            client.Disconnect(Transports.HostPeer, "left");
            PumpUntil(() => Of(ev, host).Any(e => e.Type == TransportEventType.Disconnected), ev, host, client);
            var hostEvents = Of(ev, host).Skip(1).ToList();
            Assert.AreEqual("bye", hostEvents[0].Text);
            Assert.AreEqual(TransportEventType.Disconnected, hostEvents[1].Type);
            Assert.AreEqual(peer, hostEvents[1].Peer);
            Assert.AreEqual(1, Of(ev, client).Count, "the closing side gets no event");
            CollectionAssert.IsEmpty(host.Peers);
        }

        [Test]
        public void HostClosing_TheClientReadsTheLastMessageThenDisconnected()
        {
            var host = Host();
            var client = Client(host);
            var ev = new Dictionary<TcpTransport, List<TransportEvent>>();
            int peer = Connected(host, client, ev);
            host.Send(peer, "{\"t\":\"Bye\"}", true);
            host.Shutdown();
            PumpUntil(() => Of(ev, client).Any(e => e.Type == TransportEventType.Disconnected), ev, host, client);
            Assert.AreEqual(new[] { TransportEventType.Connected, TransportEventType.Message, TransportEventType.Disconnected }, Of(ev, client).Select(e => e.Type).ToArray());
        }

        [Test]
        public void NoHostOnThePort_ConnectFails()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            var client = new TcpTransport();
            _open.Add(client);
            client.Connect("127.0.0.1:" + port);
            var ev = new Dictionary<TcpTransport, List<TransportEvent>>();
            PumpUntil(() => Of(ev, client).Any(), ev, client);
            var e = Of(ev, client).Single();
            Assert.AreEqual(TransportEventType.Disconnected, e.Type);
            StringAssert.StartsWith("Could not connect", e.Text);
        }

        [Test]
        public void ASecondHostOnTheSamePort_FailsToListen_AndTheFirstStillWorks()
        {
            var host = Host();
            var second = new TcpTransport(host.LocalPort);
            _open.Add(second);
            var e = Assert.Throws<SocketException>(second.Listen);
            Assert.AreEqual(SocketError.AddressAlreadyInUse, e.SocketErrorCode);
            Assert.AreEqual(0, second.LocalPort, "nothing left open");

            // Every connection still reaches the first host (none is handed to a second listener).
            var ev = new Dictionary<TcpTransport, List<TransportEvent>>();
            for (int i = 0; i < 6; i++)
            {
                var client = Client(host);
                PumpUntil(() => Of(ev, client).Any(x => x.Type == TransportEventType.Connected), ev, host, client);
                client.Send(Transports.HostPeer, "hi " + i, true);
                PumpUntil(() => Of(ev, host).Any(x => x.Type == TransportEventType.Message && x.Text == "hi " + i), ev, host, client);
            }
        }

        [Test]
        public void AHostCanListenAgainRightAfterClosingItsConnections()
        {
            var host = Host();
            int port = host.LocalPort;
            var client = Client(host);
            var ev = new Dictionary<TcpTransport, List<TransportEvent>>();
            Connected(host, client, ev);
            host.Shutdown(); // the host closes first: its side of the connection waits in TIME_WAIT on the port
            PumpUntil(() => Of(ev, client).Any(x => x.Type == TransportEventType.Disconnected), ev, client);

            var again = new TcpTransport(port);
            _open.Add(again);
            again.Listen();
            Assert.AreEqual(port, again.LocalPort);
            var next = Client(again);
            PumpUntil(() => Of(ev, next).Any(x => x.Type == TransportEventType.Connected), ev, again, next);
        }

        [Test]
        public void LanAddress_IsAnIPv4AddressAClientCanType()
        {
            string address = TcpTransport.LanAddress();
            IPAddress ip;
            Assert.IsTrue(IPAddress.TryParse(address, out ip), address);
            Assert.AreEqual(AddressFamily.InterNetwork, ip.AddressFamily);
            string host, error;
            int port;
            Assert.IsTrue(TcpTransport.TryParseAddress(address + ":" + TcpTransport.DefaultPort, out host, out port, out error), error);
            Assert.AreEqual(address, host);
        }

        [Test]
        public void Silence_TimesOut()
        {
            var host = Host();
            var client = Client(host);
            var ev = new Dictionary<TcpTransport, List<TransportEvent>>();
            int peer = Connected(host, client, ev);
            host.Update(Now + NetTiming.TimeoutMs - 100);
            TransportEvent e;
            Assert.IsFalse(host.Poll(out e));
            host.Update(Now + NetTiming.TimeoutMs + 100);
            Assert.IsTrue(host.Poll(out e));
            Assert.AreEqual(TransportEventType.Disconnected, e.Type);
            Assert.AreEqual(peer, e.Peer);
            Assert.AreEqual("timeout", e.Text);
        }

        [Test]
        public void AForeignPeerSendingGarbage_IsDropped()
        {
            var host = Host();
            var ev = new Dictionary<TcpTransport, List<TransportEvent>>();
            using (var raw = new TcpClient())
            {
                raw.Connect(IPAddress.Loopback, host.LocalPort);
                raw.GetStream().Write(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\n\r\n"), 0, 18);
                PumpUntil(() => Of(ev, host).Any(x => x.Type == TransportEventType.Disconnected), ev, host);
            }
            StringAssert.StartsWith("bad frame", Of(ev, host).Last().Text);
        }

        [TestCase("192.168.1.20:7777", "192.168.1.20", 7777)]
        [TestCase("localhost", "localhost", TcpTransport.DefaultPort)]
        [TestCase(" my-pc.local:9000 ", "my-pc.local", 9000)]
        public void Address_Parses(string text, string host, int port)
        {
            string h, error;
            int p;
            Assert.IsTrue(TcpTransport.TryParseAddress(text, out h, out p, out error), error);
            Assert.AreEqual(host, h);
            Assert.AreEqual(port, p);
        }

        [TestCase("")]
        [TestCase(":7777")]
        [TestCase("host:")]
        [TestCase("host:70000")]
        [TestCase("host:abc")]
        [TestCase("my host")]
        public void Address_RefusesWithAReason(string text)
        {
            string h, error;
            int p;
            Assert.IsFalse(TcpTransport.TryParseAddress(text, out h, out p, out error));
            Assert.IsNotEmpty(error);
            var client = new TcpTransport();
            client.Connect(text);
            TransportEvent e;
            Assert.IsTrue(client.Poll(out e));
            Assert.AreEqual(TransportEventType.Disconnected, e.Type);
            Assert.AreEqual(error, e.Text);
        }

        // ---------------------------------------------------------------- whole games

        [Test]
        public void HostAndThreeClients_PlayAWholeRunToTheSameState()
        {
            var rig = NetRig.Fill(NetRig.Tcp(4), 4);
            try
            {
                rig.AddBots("synergy", 8);
                rig.Start(808);
                rig.PlayToEnd();
                ulong hash = rig.Host.Run.StateHash();
                Assert.AreEqual(rig.ReplayHash(), hash);
                foreach (var c in rig.Clients)
                {
                    Assert.AreEqual(ClientState.Running, c.State, c.Reason);
                    Assert.AreEqual(hash, c.Run.StateHash(), "player " + c.Player);
                    Assert.AreEqual(0, c.Desyncs, string.Join("\n", c.Log));
                }
                Assert.AreEqual(0, rig.Host.Desyncs);
                Assert.That(rig.Host.Run.Log.Select(l => l.Command.Player).Distinct().Count(), Is.EqualTo(4));

                rig.Host.Close(null);
                rig.Run(500);
                Assert.IsTrue(rig.Clients.All(c => c.State == ClientState.HostLeft && c.Reason == "Host left"));
            }
            finally
            {
                rig.Shutdown();
            }
        }

        [Test]
        public void AClientWhoseConnectionCloses_LeavesTheRun()
        {
            var rig = NetRig.Fill(NetRig.Tcp(5), 3);
            try
            {
                rig.Start(909);
                rig.Run(2000);
                var lost = rig.Clients[0];
                // No Bye: the socket just closes, as when the game is killed.
                rig.Ends[lost].Shutdown();
                rig.RunUntil(() => rig.Host.Run.Players[lost.Player].Left, 2000);
                Assert.That(rig.Host.Log.Any(l => l.Contains("player " + lost.Player + " left")));
                rig.Run(500);
                Assert.IsTrue(rig.Clients[1].Run.Players[lost.Player].Left);
            }
            finally
            {
                rig.Shutdown();
            }
        }
    }
}
