using System;
using System.Collections.Generic;
using System.Linq;

namespace ToyLine.Core.Net
{
    /// <summary>
    /// A host listening on several transports at once, seen by <see cref="NetHost"/> as one: in the game the Steam
    /// relay (friends over the internet) and TCP (the LAN, and Multiplayer Play Mode on one machine). Each client gets
    /// its own peer number here, whichever transport it came through. Host side only.
    /// </summary>
    public sealed class MultiTransport : ITransport
    {
        private readonly ITransport[] _parts;
        private readonly Dictionary<KeyValuePair<int, int>, int> _outer = new Dictionary<KeyValuePair<int, int>, int>();
        private readonly Dictionary<int, KeyValuePair<int, int>> _inner = new Dictionary<int, KeyValuePair<int, int>>();
        private readonly Queue<TransportEvent> _events = new Queue<TransportEvent>();
        private int _nextPeer = 1;

        public MultiTransport(params ITransport[] parts)
        {
            if (parts == null || parts.Length == 0 || parts.Any(p => p == null)) throw new ArgumentException("parts");
            _parts = parts;
        }

        public IReadOnlyList<ITransport> Parts { get { return _parts; } }

        /// <summary>The first part of type <typeparamref name="T"/>, or null.</summary>
        public T Find<T>() where T : class, ITransport
        {
            foreach (var p in _parts)
            {
                var t = p as T;
                if (t != null) return t;
            }
            return null;
        }

        public IEnumerable<int> Peers { get { return _inner.Keys.ToList(); } }

        public void Listen()
        {
            foreach (var p in _parts) p.Listen();
        }

        public void Connect(string address)
        {
            throw new NotSupportedException("MultiTransport only hosts; a client connects through one transport");
        }

        public void Update(long nowMs)
        {
            for (int i = 0; i < _parts.Length; i++)
            {
                _parts[i].Update(nowMs);
                TransportEvent e;
                while (_parts[i].Poll(out e))
                {
                    var key = new KeyValuePair<int, int>(i, e.Peer);
                    int outer;
                    if (e.Type == TransportEventType.Connected)
                    {
                        outer = _nextPeer++;
                        _outer[key] = outer;
                        _inner[outer] = key;
                    }
                    else if (!_outer.TryGetValue(key, out outer)) continue;
                    if (e.Type == TransportEventType.Disconnected) Forget(outer);
                    _events.Enqueue(new TransportEvent { Type = e.Type, Peer = outer, Text = e.Text });
                }
            }
        }

        public void Send(int peer, string text, bool reliable)
        {
            KeyValuePair<int, int> key;
            if (_inner.TryGetValue(peer, out key)) _parts[key.Key].Send(key.Value, text, reliable);
        }

        public void Disconnect(int peer, string reason)
        {
            KeyValuePair<int, int> key;
            if (!_inner.TryGetValue(peer, out key)) return;
            Forget(peer);
            _parts[key.Key].Disconnect(key.Value, reason);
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
            foreach (var p in _parts) p.Shutdown();
            _outer.Clear();
            _inner.Clear();
        }

        public TransportStats Stats(int peer)
        {
            KeyValuePair<int, int> key;
            return _inner.TryGetValue(peer, out key) ? _parts[key.Key].Stats(key.Value) : new TransportStats();
        }

        private void Forget(int outer)
        {
            KeyValuePair<int, int> key;
            if (!_inner.TryGetValue(outer, out key)) return;
            _inner.Remove(outer);
            _outer.Remove(key);
        }
    }
}
