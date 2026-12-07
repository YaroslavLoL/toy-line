using System.Collections.Generic;

namespace ToyLine.Core.Net
{
    public enum TransportEventType
    {
        /// <summary>A peer is connected (host: a client joined; client: the host accepted).</summary>
        Connected,
        Message,
        /// <summary>A peer is gone: it closed, it timed out, or it could not be reached.</summary>
        Disconnected,
    }

    public struct TransportEvent
    {
        public TransportEventType Type;
        public int Peer;
        /// <summary>The message (Message) or the reason (Disconnected).</summary>
        public string Text;

        public override string ToString() { return Type + " peer " + Peer + (Text != null ? ": " + Text : ""); }
    }

    public sealed class TransportStats
    {
        public long BytesSent;
        public long BytesReceived;
        public long MessagesSent;
        public long MessagesReceived;
    }

    /// <summary>
    /// Moves text messages between the host and its clients. No threads and no clock of its own: the owner calls
    /// <see cref="Update"/> with the current time (a frame's time in the game, a virtual clock in tests), and reads
    /// what arrived with <see cref="Poll"/>. On a client the host is peer <see cref="HostPeer"/>; on the host each
    /// client gets its own peer number when it connects.
    /// </summary>
    public interface ITransport
    {
        /// <summary>Host: start accepting clients.</summary>
        void Listen();

        /// <summary>Client: connect to a host; <see cref="TransportEventType.Connected"/> or <see cref="TransportEventType.Disconnected"/> follows.</summary>
        void Connect(string address);

        /// <summary>Sends and receives what is due at <paramref name="nowMs"/> (milliseconds, any origin, never decreasing).</summary>
        void Update(long nowMs);

        /// <summary>
        /// Reliable: arrives once, in the order sent on this peer's reliable channel. Unreliable: may be lost or
        /// arrive out of order (cursors, pings). Sending to an unknown or disconnected peer does nothing.
        /// </summary>
        void Send(int peer, string text, bool reliable);

        /// <summary>Closes one peer. The other side gets <see cref="TransportEventType.Disconnected"/>; this side does not.</summary>
        void Disconnect(int peer, string reason);

        /// <summary>Takes the next event, oldest first.</summary>
        bool Poll(out TransportEvent e);

        /// <summary>Closes everything (and stops listening).</summary>
        void Shutdown();

        /// <summary>Traffic with one peer so far (UTF-8 bytes of the messages, without transport framing).</summary>
        TransportStats Stats(int peer);

        IEnumerable<int> Peers { get; }
    }

    public static class Transports
    {
        /// <summary>The host's peer number on a client.</summary>
        public const int HostPeer = 0;
    }
}
