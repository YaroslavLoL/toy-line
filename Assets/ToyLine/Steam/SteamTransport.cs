using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Steamworks;
using ToyLine.Core.Net;

namespace ToyLine.Steam
{
    /// <summary>
    /// <see cref="ITransport"/> over Steam's relay (<c>SteamNetworkingMessages</c>): no ports and no NAT to open, peers
    /// are SteamIDs. Reliable and unreliable messages share channel 0 (reliable ones stay in order among themselves,
    /// as the protocol needs). A host accepts sessions only from members of its lobby (<paramref name="accepts"/>);
    /// a request that comes before the lobby lists the player is held for a few seconds. A client "connects" to the
    /// host's SteamID at once (the API has no connect step); if Steam cannot reach the host, the session fails and the
    /// host peer is Disconnected. Timeouts are the protocol's own (keep-alives, 10 s), like on TCP.
    /// </summary>
    public sealed class SteamTransport : ITransport
    {
        /// <summary>How long a host keeps a session request from someone not (yet) in its lobby.</summary>
        public const double HoldRequestSeconds = 5.0;

        private const int Batch = 64;
        private static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        private readonly Func<CSteamID, bool> _accepts;
        private readonly Dictionary<ulong, int> _peerOf = new Dictionary<ulong, int>();
        private readonly Dictionary<int, CSteamID> _idOf = new Dictionary<int, CSteamID>();
        private readonly Dictionary<int, TransportStats> _stats = new Dictionary<int, TransportStats>();
        private readonly Dictionary<ulong, double> _held = new Dictionary<ulong, double>();
        private readonly Queue<TransportEvent> _events = new Queue<TransportEvent>();
        private readonly IntPtr[] _batch = new IntPtr[Batch];
        private byte[] _bytes = new byte[4096];
        private bool _hosting;
        private bool _closed;
        private CSteamID _host = CSteamID.Nil;
        private int _nextPeer = 1;

        /// <param name="accepts">Host: who may connect (the lobby's members). Null for a client.</param>
        public SteamTransport(Func<CSteamID, bool> accepts)
        {
            _accepts = accepts;
            SteamMessaging.Activate(this);
        }

        public IEnumerable<int> Peers { get { return _idOf.Keys.ToList(); } }

        public void Listen()
        {
            if (_accepts == null) throw new InvalidOperationException("a client transport cannot host");
            _hosting = true;
        }

        /// <param name="address">The host's SteamID (64-bit, decimal).</param>
        public void Connect(string address)
        {
            ulong id;
            if (!ulong.TryParse(address, out id) || !new CSteamID(id).IsValid())
            {
                _events.Enqueue(new TransportEvent { Type = TransportEventType.Disconnected, Peer = Transports.HostPeer, Text = "Could not connect: not a Steam ID" });
                return;
            }
            _host = new CSteamID(id);
            Add(_host, Transports.HostPeer);
            _events.Enqueue(new TransportEvent { Type = TransportEventType.Connected, Peer = Transports.HostPeer });
        }

        public void Update(long nowMs)
        {
            if (_closed) return;
            double now = SteamMessaging.Now;
            foreach (var held in _held.ToList())
            {
                var id = new CSteamID(held.Key);
                if (_accepts(id)) Accept(id);
                if (_accepts(id) || now - held.Value > HoldRequestSeconds) _held.Remove(held.Key);
            }
            int n;
            do
            {
                n = SteamNetworkingMessages.ReceiveMessagesOnChannel(SteamMessaging.Channel, _batch, Batch);
                for (int i = 0; i < n; i++)
                {
                    var message = SteamNetworkingMessage_t.FromIntPtr(_batch[i]);
                    var from = message.m_identityPeer.GetSteamID();
                    int size = message.m_cbSize;
                    if (_bytes.Length < size) _bytes = new byte[Math.Max(size, _bytes.Length * 2)];
                    Marshal.Copy(message.m_pData, _bytes, 0, size);
                    SteamNetworkingMessage_t.Release(_batch[i]);
                    Receive(from, size);
                }
            } while (n == Batch);
        }

        private void Receive(CSteamID from, int size)
        {
            int peer;
            if (!_peerOf.TryGetValue(from.m_SteamID, out peer))
            {
                // A new player: only a host takes them, and only lobby members.
                if (!_hosting || !_accepts(from)) return;
                peer = _nextPeer++;
                Add(from, peer);
                _events.Enqueue(new TransportEvent { Type = TransportEventType.Connected, Peer = peer });
            }
            string text;
            try
            {
                text = Utf8.GetString(_bytes, 0, size);
            }
            catch (ArgumentException)
            {
                return; // not our protocol
            }
            var stats = StatsOf(peer);
            stats.BytesReceived += size;
            stats.MessagesReceived++;
            _events.Enqueue(new TransportEvent { Type = TransportEventType.Message, Peer = peer, Text = text });
        }

        public void Send(int peer, string text, bool reliable)
        {
            CSteamID id;
            if (_closed || !_idOf.TryGetValue(peer, out id)) return;
            byte[] data = Utf8.GetBytes(text);
            if (data.Length > Constants.k_cbMaxSteamNetworkingSocketsMessageSizeSend)
                throw new ArgumentException("message of " + data.Length + " bytes is over " + Constants.k_cbMaxSteamNetworkingSocketsMessageSizeSend);
            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID(id);
            int flags = (reliable ? Constants.k_nSteamNetworkingSend_Reliable : Constants.k_nSteamNetworkingSend_Unreliable)
                        | Constants.k_nSteamNetworkingSend_AutoRestartBrokenSession;
            var pin = GCHandle.Alloc(data, GCHandleType.Pinned);
            try
            {
                SteamNetworkingMessages.SendMessageToUser(ref identity, pin.AddrOfPinnedObject(), (uint)data.Length, flags, SteamMessaging.Channel);
            }
            finally
            {
                pin.Free();
            }
            var stats = StatsOf(peer);
            stats.BytesSent += data.Length;
            stats.MessagesSent++;
        }

        public void Disconnect(int peer, string reason)
        {
            CSteamID id;
            if (!_idOf.TryGetValue(peer, out id)) return;
            Forget(peer, id);
            SteamMessaging.CloseLater(id);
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
            if (_closed) return;
            _closed = true;
            foreach (var id in _idOf.Values) SteamMessaging.CloseLater(id);
            _idOf.Clear();
            _peerOf.Clear();
            _held.Clear();
            SteamMessaging.Release(this);
        }

        public TransportStats Stats(int peer) { return StatsOf(peer); }

        // ---------------------------------------------------------------- from SteamMessaging's callbacks

        internal bool Knows(CSteamID id) { return !_closed && _peerOf.ContainsKey(id.m_SteamID); }

        internal void OnSessionRequest(CSteamID from)
        {
            if (_closed) return;
            if (_hosting)
            {
                if (_accepts(from)) Accept(from);
                else _held[from.m_SteamID] = SteamMessaging.Now; // joined the lobby a moment ago: check again
            }
            else if (from == _host) Accept(from);
        }

        internal void OnSessionFailed(CSteamID with, int endReason)
        {
            int peer;
            if (_closed || !_peerOf.TryGetValue(with.m_SteamID, out peer)) return;
            Forget(peer, with);
            string reason = peer == Transports.HostPeer && _host == with ? "Could not connect: Steam could not reach the host (" + endReason + ")" : "Steam session failed (" + endReason + ")";
            _events.Enqueue(new TransportEvent { Type = TransportEventType.Disconnected, Peer = peer, Text = reason });
        }

        // ---------------------------------------------------------------- inside

        private static void Accept(CSteamID id)
        {
            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID(id);
            SteamNetworkingMessages.AcceptSessionWithUser(ref identity);
        }

        private void Add(CSteamID id, int peer)
        {
            _peerOf[id.m_SteamID] = peer;
            _idOf[peer] = id;
        }

        private void Forget(int peer, CSteamID id)
        {
            _idOf.Remove(peer);
            _peerOf.Remove(id.m_SteamID);
        }

        private TransportStats StatsOf(int peer)
        {
            TransportStats s;
            if (!_stats.TryGetValue(peer, out s)) _stats[peer] = s = new TransportStats();
            return s;
        }
    }
}
