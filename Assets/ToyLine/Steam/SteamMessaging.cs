using System.Collections.Generic;
using Steamworks;
using UnityEngine;

namespace ToyLine.Steam
{
    /// <summary>
    /// The process-wide side of Steam's message API: Steam has one incoming queue and one set of session callbacks for
    /// the whole game, so one <see cref="SteamTransport"/> is active at a time and gets them. Sessions a transport is
    /// done with are closed two seconds later, so a last Bye or Reject still goes out. With no game on, what arrives
    /// is dropped.
    /// </summary>
    internal static class SteamMessaging
    {
        public const int Channel = 0;
        public const double CloseAfterSeconds = 2.0;

        private struct Closing
        {
            public CSteamID Id;
            public double At;
        }

        private static readonly List<Closing> ToClose = new List<Closing>();
        private static readonly System.IntPtr[] Drain = new System.IntPtr[32];
        private static Callback<SteamNetworkingMessagesSessionRequest_t> _onRequest;
        private static Callback<SteamNetworkingMessagesSessionFailed_t> _onFailed;
        private static SteamTransport _active;

        public static double Now { get { return Time.realtimeSinceStartupAsDouble; } }

        public static void Init()
        {
            _onRequest = Callback<SteamNetworkingMessagesSessionRequest_t>.Create(r =>
            {
                if (_active != null) _active.OnSessionRequest(r.m_identityRemote.GetSteamID());
            });
            _onFailed = Callback<SteamNetworkingMessagesSessionFailed_t>.Create(f =>
            {
                if (_active != null) _active.OnSessionFailed(f.m_info.m_identityRemote.GetSteamID(), f.m_info.m_eEndReason);
            });
        }

        public static void Shutdown()
        {
            if (_active != null) _active.Shutdown();
            foreach (var c in ToClose) Close(c.Id);
            ToClose.Clear();
            if (_onRequest != null) _onRequest.Dispose();
            if (_onFailed != null) _onFailed.Dispose();
            _onRequest = null;
            _onFailed = null;
        }

        /// <summary>A new transport takes over; the one before (if any) is shut down.</summary>
        public static void Activate(SteamTransport transport)
        {
            if (_active != null && _active != transport) _active.Shutdown();
            _active = transport;
        }

        public static void Release(SteamTransport transport)
        {
            if (_active == transport) _active = null;
        }

        public static void CloseLater(CSteamID id)
        {
            ToClose.Add(new Closing { Id = id, At = Now + CloseAfterSeconds });
        }

        /// <summary>Once a frame (the platform's Update).</summary>
        public static void Update()
        {
            double now = Now;
            for (int i = ToClose.Count - 1; i >= 0; i--)
            {
                if (ToClose[i].At > now) continue;
                // Not if a newer game talks to the same player again.
                if (_active == null || !_active.Knows(ToClose[i].Id)) Close(ToClose[i].Id);
                ToClose.RemoveAt(i);
            }
            if (_active != null) return;
            int n;
            do
            {
                n = SteamNetworkingMessages.ReceiveMessagesOnChannel(Channel, Drain, Drain.Length);
                for (int i = 0; i < n; i++) SteamNetworkingMessage_t.Release(Drain[i]);
            } while (n == Drain.Length);
        }

        private static void Close(CSteamID id)
        {
            var identity = new SteamNetworkingIdentity();
            identity.SetSteamID(id);
            SteamNetworkingMessages.CloseSessionWithUser(ref identity);
        }
    }
}
