using System;
using System.Collections.Generic;
using System.Text;

namespace ToyLine.Core.Net
{
    /// <summary>How the simulated network behaves: one-way delay of <see cref="LatencyMs"/> ± <see cref="JitterMs"/> (uniform),
    /// and <see cref="UnreliableLossPercent"/> of unreliable messages lost. Reliable messages are delayed but never lost or reordered.</summary>
    public struct LinkConditions
    {
        public int LatencyMs;
        public int JitterMs;
        public int UnreliableLossPercent;

        public static LinkConditions Perfect { get { return new LinkConditions(); } }

        public LinkConditions(int latencyMs, int jitterMs, int unreliableLossPercent)
        {
            LatencyMs = latencyMs;
            JitterMs = jitterMs;
            UnreliableLossPercent = unreliableLossPercent;
        }
    }

    /// <summary>
    /// Several <see cref="LoopbackTransport"/> ends in one process, joined by a simulated network on the owner's clock:
    /// delay, jitter and loss from a seeded <see cref="Rng"/>, so the same seed and the same calls deliver the same way.
    /// </summary>
    public sealed class LoopbackNetwork
    {
        private sealed class Packet
        {
            public long DeliverAt;
            public long Order;
            public LoopbackTransport To;
            public int ToPeer;
            public TransportEventType Type;
            public string Text;
            public LoopbackTransport From;
        }

        private readonly Dictionary<string, LoopbackTransport> _hosts = new Dictionary<string, LoopbackTransport>();
        private readonly List<Packet> _inFlight = new List<Packet>();
        private readonly HashSet<LoopbackTransport> _isolated = new HashSet<LoopbackTransport>();
        private Rng _rng;
        private long _order;
        private long _now;

        public LoopbackNetwork(LinkConditions conditions, ulong seed)
        {
            Conditions = conditions;
            _rng = new Rng(seed);
        }

        public LinkConditions Conditions { get; set; }
        public long Now { get { return _now; } }
        public int InFlight { get { return _inFlight.Count; } }

        public LoopbackTransport CreateEnd(string name)
        {
            return new LoopbackTransport(this, name);
        }

        /// <summary>
        /// Everything to and from <paramref name="end"/> is silently dropped from now on, as if its machine froze or
        /// its cable was pulled: no event tells anyone. Timeouts must notice.
        /// </summary>
        public void Isolate(LoopbackTransport end)
        {
            _isolated.Add(end);
            _inFlight.RemoveAll(p => p.To == end || p.From == end);
        }

        internal void Listen(string address, LoopbackTransport host)
        {
            if (_hosts.ContainsKey(address)) throw new InvalidOperationException("address in use: " + address);
            _hosts.Add(address, host);
        }

        internal void StopListening(LoopbackTransport host)
        {
            var gone = new List<string>();
            foreach (var kv in _hosts) if (kv.Value == host) gone.Add(kv.Key);
            foreach (var a in gone) _hosts.Remove(a);
        }

        internal void Connect(LoopbackTransport client, string address)
        {
            LoopbackTransport host;
            if (!_hosts.TryGetValue(address, out host))
            {
                Schedule(null, client, Transports.HostPeer, TransportEventType.Disconnected, "no host at " + address, Delay());
                return;
            }
            int hostSidePeer = host.NewPeer(client, Transports.HostPeer);
            client.AddPeer(Transports.HostPeer, host, hostSidePeer);
            long at = Delay();
            Schedule(client, host, hostSidePeer, TransportEventType.Connected, null, at);
            Schedule(host, client, Transports.HostPeer, TransportEventType.Connected, null, at);
        }

        internal void Send(LoopbackTransport from, LoopbackTransport to, int toPeer, string text, bool reliable, ref long lastReliable)
        {
            if (reliable)
            {
                long at = Math.Max(Delay(), lastReliable);
                lastReliable = at;
                Schedule(from, to, toPeer, TransportEventType.Message, text, at);
            }
            else
            {
                if (Conditions.UnreliableLossPercent > 0 && _rng.Percent(Conditions.UnreliableLossPercent)) return;
                Schedule(from, to, toPeer, TransportEventType.Message, text, Delay());
            }
        }

        /// <summary>The other side learns of a close after the reliable messages already on their way.</summary>
        internal void Close(LoopbackTransport from, LoopbackTransport to, int toPeer, string reason, long lastReliable)
        {
            Schedule(from, to, toPeer, TransportEventType.Disconnected, reason, Math.Max(Delay(), lastReliable));
        }

        /// <summary>Moves every packet due by <paramref name="nowMs"/> into its end's inbox, in delivery order.</summary>
        internal void Pump(long nowMs)
        {
            if (nowMs > _now) _now = nowMs;
            if (_inFlight.Count == 0) return;
            List<Packet> due = null;
            for (int i = _inFlight.Count - 1; i >= 0; i--)
            {
                var p = _inFlight[i];
                if (p.DeliverAt > _now) continue;
                if (due == null) due = new List<Packet>();
                due.Add(p);
                _inFlight.RemoveAt(i);
            }
            if (due == null) return;
            due.Sort((a, b) => a.DeliverAt != b.DeliverAt ? a.DeliverAt.CompareTo(b.DeliverAt) : a.Order.CompareTo(b.Order));
            foreach (var p in due) p.To.Deliver(p.ToPeer, p.Type, p.Text);
        }

        private long Delay()
        {
            var c = Conditions;
            int jitter = c.JitterMs > 0 ? _rng.Range(-c.JitterMs, c.JitterMs + 1) : 0;
            return _now + Math.Max(0, c.LatencyMs + jitter);
        }

        private void Schedule(LoopbackTransport from, LoopbackTransport to, int toPeer, TransportEventType type, string text, long at)
        {
            if (_isolated.Contains(to) || (from != null && _isolated.Contains(from))) return;
            _inFlight.Add(new Packet { DeliverAt = at, Order = _order++, From = from, To = to, ToPeer = toPeer, Type = type, Text = text });
        }
    }

    /// <summary>One end of a <see cref="LoopbackNetwork"/>: a host (<see cref="Listen"/>) or a client (<see cref="Connect"/>).</summary>
    public sealed class LoopbackTransport : ITransport
    {
        private sealed class Link
        {
            public LoopbackTransport Remote;
            public int RemotePeer;
            public long LastReliable;
            /// <summary>Connected and not closed.</summary>
            public bool Open;
            /// <summary>Closed (by either side); nothing more is delivered on it.</summary>
            public bool Closed;
            public readonly TransportStats Stats = new TransportStats();
        }

        private readonly LoopbackNetwork _network;
        private readonly Dictionary<int, Link> _links = new Dictionary<int, Link>();
        private readonly Queue<TransportEvent> _events = new Queue<TransportEvent>();
        private int _nextPeer = 1;

        internal LoopbackTransport(LoopbackNetwork network, string name)
        {
            _network = network;
            Name = name;
        }

        /// <summary>The address clients connect to when this end listens.</summary>
        public string Name { get; private set; }

        public IEnumerable<int> Peers
        {
            get
            {
                foreach (var kv in _links) if (kv.Value.Open) yield return kv.Key;
            }
        }

        public void Listen() { _network.Listen(Name, this); }

        public void Connect(string address) { _network.Connect(this, address); }

        public void Update(long nowMs) { _network.Pump(nowMs); }

        public void Send(int peer, string text, bool reliable)
        {
            Link link;
            if (text == null || !_links.TryGetValue(peer, out link) || !link.Open) return;
            link.Stats.MessagesSent++;
            link.Stats.BytesSent += Encoding.UTF8.GetByteCount(text);
            _network.Send(this, link.Remote, link.RemotePeer, text, reliable, ref link.LastReliable);
        }

        public void Disconnect(int peer, string reason)
        {
            Link link;
            if (!_links.TryGetValue(peer, out link) || link.Closed) return;
            link.Open = false;
            link.Closed = true;
            _network.Close(this, link.Remote, link.RemotePeer, reason ?? "closed", link.LastReliable);
        }

        public bool Poll(out TransportEvent e)
        {
            if (_events.Count > 0)
            {
                e = _events.Dequeue();
                return true;
            }
            e = default(TransportEvent);
            return false;
        }

        public void Shutdown()
        {
            foreach (var peer in new List<int>(_links.Keys)) Disconnect(peer, "shutdown");
            _network.StopListening(this);
        }

        public TransportStats Stats(int peer)
        {
            Link link;
            return _links.TryGetValue(peer, out link) ? link.Stats : new TransportStats();
        }

        internal int NewPeer(LoopbackTransport remote, int remotePeer)
        {
            int peer = _nextPeer++;
            _links[peer] = new Link { Remote = remote, RemotePeer = remotePeer };
            return peer;
        }

        internal void AddPeer(int peer, LoopbackTransport remote, int remotePeer)
        {
            _links[peer] = new Link { Remote = remote, RemotePeer = remotePeer };
        }

        internal void Deliver(int peer, TransportEventType type, string text)
        {
            Link link;
            _links.TryGetValue(peer, out link);
            switch (type)
            {
                case TransportEventType.Connected:
                    if (link == null || link.Closed) return;
                    link.Open = true;
                    break;
                case TransportEventType.Message:
                    if (link == null || !link.Open) return; // closed here first: late messages are dropped
                    link.Stats.MessagesReceived++;
                    link.Stats.BytesReceived += Encoding.UTF8.GetByteCount(text);
                    break;
                case TransportEventType.Disconnected:
                    if (link != null)
                    {
                        if (link.Closed) return; // this side closed it first and already knows
                        link.Open = false;
                        link.Closed = true;
                    }
                    break;
            }
            _events.Enqueue(new TransportEvent { Type = type, Peer = peer, Text = text });
        }
    }
}
