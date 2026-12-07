using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Sockets;
using System.Text;

namespace ToyLine.Core.Net
{
    /// <summary>
    /// <see cref="ITransport"/> over TCP, for LAN and development play (Steam replaces it for internet play). No
    /// threads: sockets are non-blocking and <see cref="Update"/> accepts, sends and receives. A message travels as a
    /// frame: its UTF-8 length in 4 bytes (big-endian), then the UTF-8 text. Both channels use the same stream, so an
    /// "unreliable" message is delivered too. A peer is gone when its socket closes or nothing arrives for
    /// <see cref="TimeoutMs"/> (the host sends a step 20 times a second and both sides keep alive, so silence is a
    /// broken link).
    /// </summary>
    public sealed class TcpTransport : ITransport
    {
        public const int DefaultPort = 7777;

        /// <summary>A longer frame is a broken or foreign peer (a 4-player snapshot is ~30 KB).</summary>
        public const int MaxMessageBytes = 1 << 20;

        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);
        private static readonly UTF8Encoding Utf8Strict = new UTF8Encoding(false, true);

        private sealed class Conn
        {
            public int Peer;
            public Socket Socket;
            /// <summary>A client's connect in progress.</summary>
            public IAsyncResult Connecting;
            public long Started = -1;
            public long LastHeard = -1;
            public byte[] In = new byte[16 * 1024];
            public int InCount;
            public byte[] Out = new byte[16 * 1024];
            public int OutStart;
            public int OutCount;
        }

        /// <summary>A socket we closed: its last bytes go out, then we wait for the other side to close too.</summary>
        private sealed class Closing
        {
            public Socket Socket;
            public long Since = -1;
        }

        private readonly int _port;
        private readonly Dictionary<int, Conn> _conns = new Dictionary<int, Conn>();
        private readonly Dictionary<int, TransportStats> _stats = new Dictionary<int, TransportStats>();
        private readonly List<Closing> _closing = new List<Closing>();
        private readonly Queue<TransportEvent> _events = new Queue<TransportEvent>();
        private readonly byte[] _drain = new byte[4096];
        private Socket _listener;
        private int _nextPeer = 1;
        private long _now;

        /// <param name="port">Host: the port to listen on (0 = any free port, see <see cref="LocalPort"/>).</param>
        public TcpTransport(int port = DefaultPort)
        {
            _port = port;
            TimeoutMs = NetTiming.TimeoutMs;
        }

        public int TimeoutMs { get; set; }

        /// <summary>The port the host listens on (after <see cref="Listen"/>).</summary>
        public int LocalPort
        {
            get { return _listener != null ? ((System.Net.IPEndPoint)_listener.LocalEndPoint).Port : 0; }
        }

        public IEnumerable<int> Peers
        {
            get { return _conns.Values.Where(c => c.Connecting == null).Select(c => c.Peer).ToList(); }
        }

        /// <summary>"host:port", or "host" for <see cref="DefaultPort"/>. False with a reason for the player if it is not an address.</summary>
        public static bool TryParseAddress(string address, out string host, out int port, out string error)
        {
            host = null;
            port = DefaultPort;
            error = null;
            var text = (address ?? "").Trim();
            if (text.Length == 0)
            {
                error = "Enter the host's address";
                return false;
            }
            int colon = text.LastIndexOf(':');
            if (colon >= 0)
            {
                if (!int.TryParse(text.Substring(colon + 1), out port) || port < 1 || port > 65535)
                {
                    error = "Port must be a number from 1 to 65535";
                    return false;
                }
                text = text.Substring(0, colon);
            }
            if (text.Length == 0 || text.Contains(":") || text.Contains(" "))
            {
                error = "Address must look like 192.168.1.20:7777";
                return false;
            }
            host = text;
            return true;
        }

        // ---------------------------------------------------------------- ITransport

        public void Listen()
        {
            if (_listener != null) return;
            Socket s;
            try
            {
                s = Bind(false);
            }
            catch (SocketException e)
            {
                // A host restarted right away finds its port held by the last game's closed connections (TIME_WAIT);
                // address reuse lets it bind then. It is not set up front: on Linux and macOS .NET and Mono also turn
                // on SO_REUSEPORT with it, which would let a second host listen on a live host's port and split the
                // connections between them. So it is used only when nothing answers on the port. Windows binds over
                // closed connections without it, and there the option would allow the sharing.
                if (e.SocketErrorCode != SocketError.AddressAlreadyInUse || _port == 0 || Environment.OSVersion.Platform == PlatformID.Win32NT || SomeoneListens(_port)) throw;
                s = Bind(true);
            }
            s.Blocking = false;
            _listener = s;
        }

        private Socket Bind(bool reuseAddress)
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            try
            {
                if (reuseAddress) s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                s.Bind(new System.Net.IPEndPoint(System.Net.IPAddress.Any, _port));
                s.Listen(8);
                return s;
            }
            catch (SocketException)
            {
                s.Close();
                throw;
            }
        }

        /// <summary>A program accepts connections on this port of this machine (a connect to 127.0.0.1 succeeds).</summary>
        private static bool SomeoneListens(int port)
        {
            using (var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp))
            {
                try
                {
                    probe.Connect(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, port));
                    return true;
                }
                catch (SocketException)
                {
                    return false;
                }
            }
        }

        /// <summary>
        /// This machine's address on its network, for friends to type (the interface of the default route; no packet
        /// is sent). "127.0.0.1" when there is no network.
        /// </summary>
        public static string LanAddress()
        {
            try
            {
                using (var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp))
                {
                    s.Connect(new System.Net.IPEndPoint(System.Net.IPAddress.Parse("8.8.8.8"), 53));
                    var local = ((System.Net.IPEndPoint)s.LocalEndPoint).Address;
                    if (!local.Equals(System.Net.IPAddress.Any)) return local.ToString();
                }
            }
            catch (SocketException)
            {
            }
            return "127.0.0.1";
        }

        public void Connect(string address)
        {
            string host, error;
            int port;
            if (!TryParseAddress(address, out host, out port, out error))
            {
                Event(TransportEventType.Disconnected, Transports.HostPeer, error);
                return;
            }
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
            s.NoDelay = true;
            IAsyncResult pending;
            try
            {
                pending = s.BeginConnect(host, port, null, null);
            }
            catch (Exception e)
            {
                s.Close();
                Event(TransportEventType.Disconnected, Transports.HostPeer, "Could not connect: " + e.Message);
                return;
            }
            _conns[Transports.HostPeer] = new Conn { Peer = Transports.HostPeer, Socket = s, Connecting = pending };
        }

        public void Update(long nowMs)
        {
            _now = nowMs;
            Accept();
            foreach (var c in _conns.Values.ToList()) Pump(c);
            for (int i = _closing.Count - 1; i >= 0; i--)
                if (Linger(_closing[i])) _closing.RemoveAt(i);
        }

        public void Send(int peer, string text, bool reliable)
        {
            Conn c;
            if (!_conns.TryGetValue(peer, out c)) return;
            int length = Utf8.GetByteCount(text);
            if (length > MaxMessageBytes) throw new ArgumentException("message of " + length + " bytes is over " + MaxMessageBytes);
            Reserve(c, 4 + length);
            int at = c.OutStart + c.OutCount;
            c.Out[at] = (byte)(length >> 24);
            c.Out[at + 1] = (byte)(length >> 16);
            c.Out[at + 2] = (byte)(length >> 8);
            c.Out[at + 3] = (byte)length;
            Utf8.GetBytes(text, 0, text.Length, c.Out, at + 4);
            c.OutCount += 4 + length;
            var stats = StatsOf(peer);
            stats.BytesSent += length;
            stats.MessagesSent++;
            if (c.Connecting == null) Flush(c);
        }

        public void Disconnect(int peer, string reason)
        {
            Conn c;
            if (!_conns.TryGetValue(peer, out c)) return;
            _conns.Remove(peer);
            Close(c);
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
            if (_listener != null)
            {
                _listener.Close();
                _listener = null;
            }
            foreach (var c in _conns.Values.ToList()) Close(c);
            _conns.Clear();
        }

        public TransportStats Stats(int peer)
        {
            return StatsOf(peer);
        }

        // ---------------------------------------------------------------- sockets

        private void Accept()
        {
            if (_listener == null) return;
            while (true)
            {
                Socket s;
                try
                {
                    if (!_listener.Poll(0, SelectMode.SelectRead)) return;
                    s = _listener.Accept();
                }
                catch (SocketException)
                {
                    return;
                }
                s.Blocking = false;
                s.NoDelay = true;
                int peer = _nextPeer++;
                _conns[peer] = new Conn { Peer = peer, Socket = s, Started = _now, LastHeard = _now };
                Event(TransportEventType.Connected, peer, null);
            }
        }

        private void Pump(Conn c)
        {
            if (c.Started < 0) c.Started = _now;
            if (c.LastHeard < 0) c.LastHeard = _now;
            if (c.Connecting != null)
            {
                if (!c.Connecting.IsCompleted)
                {
                    if (_now - c.Started > TimeoutMs) Drop(c, "Could not connect: the host did not answer");
                    return;
                }
                try
                {
                    c.Socket.EndConnect(c.Connecting);
                }
                catch (Exception e)
                {
                    Drop(c, "Could not connect: " + (e is SocketException ? ((SocketException)e).SocketErrorCode.ToString() : e.Message));
                    return;
                }
                c.Connecting = null;
                c.Socket.Blocking = false;
                c.LastHeard = _now;
                Event(TransportEventType.Connected, c.Peer, null);
            }
            if (!Flush(c) || !Receive(c)) return;
            if (_now - c.LastHeard > TimeoutMs) Drop(c, "timeout");
        }

        /// <summary>Sends what the socket takes now. False if the connection broke.</summary>
        private bool Flush(Conn c)
        {
            while (c.OutCount > 0)
            {
                SocketError err;
                int n;
                try
                {
                    n = c.Socket.Send(c.Out, c.OutStart, c.OutCount, SocketFlags.None, out err);
                }
                catch (ObjectDisposedException)
                {
                    err = SocketError.Shutdown;
                    n = 0;
                }
                if (err == SocketError.WouldBlock) return true;
                if (err != SocketError.Success)
                {
                    Drop(c, "Connection lost (" + err + ")");
                    return false;
                }
                c.OutStart += n;
                c.OutCount -= n;
            }
            c.OutStart = 0;
            return true;
        }

        /// <summary>Reads what has arrived and queues whole messages. False if the connection ended.</summary>
        private bool Receive(Conn c)
        {
            while (true)
            {
                if (c.InCount == c.In.Length) Array.Resize(ref c.In, c.In.Length * 2);
                SocketError err;
                int n;
                try
                {
                    n = c.Socket.Receive(c.In, c.InCount, c.In.Length - c.InCount, SocketFlags.None, out err);
                }
                catch (ObjectDisposedException)
                {
                    err = SocketError.Shutdown;
                    n = 0;
                }
                if (err == SocketError.WouldBlock) return true;
                if (err != SocketError.Success)
                {
                    Drop(c, "Connection lost (" + err + ")");
                    return false;
                }
                if (n == 0)
                {
                    Drop(c, "closed");
                    return false;
                }
                c.LastHeard = _now;
                c.InCount += n;
                if (!Frames(c)) return false;
            }
        }

        private bool Frames(Conn c)
        {
            int pos = 0;
            while (c.InCount - pos >= 4)
            {
                int length = (c.In[pos] << 24) | (c.In[pos + 1] << 16) | (c.In[pos + 2] << 8) | c.In[pos + 3];
                if (length < 0 || length > MaxMessageBytes)
                {
                    Drop(c, "bad frame (" + length + " bytes)");
                    return false;
                }
                if (c.InCount - pos - 4 < length) break;
                string text;
                try
                {
                    text = Utf8Strict.GetString(c.In, pos + 4, length);
                }
                catch (ArgumentException)
                {
                    Drop(c, "bad frame (not UTF-8)");
                    return false;
                }
                var stats = StatsOf(c.Peer);
                stats.BytesReceived += length;
                stats.MessagesReceived++;
                Event(TransportEventType.Message, c.Peer, text);
                pos += 4 + length;
            }
            if (pos > 0)
            {
                Buffer.BlockCopy(c.In, pos, c.In, 0, c.InCount - pos);
                c.InCount -= pos;
            }
            return true;
        }

        private static void Reserve(Conn c, int bytes)
        {
            if (c.OutStart > 0 && c.OutStart + c.OutCount + bytes > c.Out.Length)
            {
                Buffer.BlockCopy(c.Out, c.OutStart, c.Out, 0, c.OutCount);
                c.OutStart = 0;
            }
            int need = c.OutCount + bytes;
            if (need <= c.Out.Length) return;
            int size = c.Out.Length;
            while (size < need) size *= 2;
            Array.Resize(ref c.Out, size);
        }

        /// <summary>The other side went away or broke the protocol: close now and tell the owner.</summary>
        private void Drop(Conn c, string reason)
        {
            _conns.Remove(c.Peer);
            try
            {
                c.Socket.Close();
            }
            catch (SocketException)
            {
            }
            Event(TransportEventType.Disconnected, c.Peer, reason);
        }

        /// <summary>
        /// We close: what is still queued goes out (waiting up to half a second), then FIN. The socket stays open,
        /// reading and dropping, until the other side closes too, so a late packet from it cannot reset the
        /// connection before our last messages (a Bye, a Reject) are read.
        /// </summary>
        private void Close(Conn c)
        {
            if (c.Connecting != null)
            {
                c.Socket.Close();
                return;
            }
            try
            {
                if (c.OutCount > 0)
                {
                    c.Socket.Blocking = true;
                    c.Socket.SendTimeout = 500;
                    c.Socket.Send(c.Out, c.OutStart, c.OutCount, SocketFlags.None);
                    c.Socket.Blocking = false;
                }
                c.Socket.Shutdown(SocketShutdown.Send);
                _closing.Add(new Closing { Socket = c.Socket });
            }
            catch (SocketException)
            {
                c.Socket.Close();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        /// <summary>True when the closing socket is done (the other side closed, or 2 s passed).</summary>
        private bool Linger(Closing c)
        {
            if (c.Since < 0) c.Since = _now;
            bool done = _now - c.Since > 2000;
            try
            {
                while (!done)
                {
                    SocketError err;
                    int n = c.Socket.Receive(_drain, 0, _drain.Length, SocketFlags.None, out err);
                    if (err == SocketError.WouldBlock) break;
                    if (err != SocketError.Success || n == 0) done = true;
                }
            }
            catch (ObjectDisposedException)
            {
                return true;
            }
            if (done) c.Socket.Close();
            return done;
        }

        private TransportStats StatsOf(int peer)
        {
            TransportStats s;
            if (!_stats.TryGetValue(peer, out s)) _stats[peer] = s = new TransportStats();
            return s;
        }

        private void Event(TransportEventType type, int peer, string text)
        {
            _events.Enqueue(new TransportEvent { Type = type, Peer = peer, Text = text });
        }
    }
}
