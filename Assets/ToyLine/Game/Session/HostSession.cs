using System.Collections.Generic;
using ToyLine.Core;
using ToyLine.Core.Net;

namespace ToyLine.Game
{
    /// <summary>
    /// Hosting: the <see cref="NetHost"/> owns the lobby and the run, the <see cref="GameClock"/> ticks it 20 times a
    /// second in Build, and the local player is player 0, whose commands apply at once. The constructor starts
    /// listening: a <see cref="System.Net.Sockets.SocketException"/> means the port is taken.
    /// </summary>
    public sealed class HostSession : GameSession
    {
        private readonly GameClock _clock;

        public HostSession(GameData data, ITransport transport, string name)
            : base(data)
        {
            Transport = transport;
            Net = new NetHost(transport, data.Balance, data.Catalog, GameVersion.DataHash(data), GameVersion.Probe(data), name);
            Net.Pinged += p => { if (p.Player != LocalPlayer) Pinged(p); };
            _clock = new GameClock(() => Net.Run, Net.Tick, data.Balance.TicksPerSecond);
            var multi = transport as MultiTransport;
            var tcp = multi != null ? multi.Find<TcpTransport>() : transport as TcpTransport;
            if (tcp != null) _inviteAddress = TcpTransport.LanAddress() + ":" + tcp.LocalPort;
            NetLog.Write("hosting on " + Networks(transport) + " (protocol " + Protocol.Version + ", data "
                + GameVersion.DataHash(data).ToString("x16") + ", probe " + GameVersion.Probe(data).ToString("x16") + ")");
        }

        private readonly NetLog _log = new NetLog();

        private static string Networks(ITransport transport)
        {
            var multi = transport as MultiTransport;
            var parts = multi != null ? multi.Parts : new[] { transport };
            var names = new List<string>();
            foreach (var p in parts)
            {
                var tcp = p as TcpTransport;
                names.Add(tcp != null ? "TCP port " + tcp.LocalPort : p.GetType().Name.Replace("Transport", ""));
            }
            return string.Join(" and ", names);
        }

        private readonly string _inviteAddress;

        /// <summary>This machine's network address and the port it listens on (TCP), for friends to type.</summary>
        public override string InviteAddress { get { return _inviteAddress; } }

        public NetHost Net { get; private set; }
        public ITransport Transport { get; private set; }

        public override RunSession Run { get { return Net.Run; } }

        public override SessionState State
        {
            get
            {
                if (Net.State == HostState.Closed) return SessionState.Ended;
                return Net.State == HostState.Running ? SessionState.Run : SessionState.Lobby;
            }
        }

        public override int LocalPlayer { get { return NetHost.HostPlayer; } }
        public override bool Online { get { return true; } }
        public override string EndReason { get { return "You closed the game"; } }
        public override GameClock Clock { get { return _clock; } }
        public override float TickFraction { get { return Run != null ? (float)(_clock.Pending * Run.Config.TicksPerSecond) : 0f; } }
        public override IReadOnlyList<LobbyPlayer> Players { get { return Net.Lobby; } }

        public override void Update(float dt)
        {
            Net.Update(NowMs);
            if (Net.State == HostState.Running) _clock.Advance(dt);
            _log.Forward(Net.Log);
            if (_log.Ended(Run))
            {
                long sent = 0, received = 0;
                for (int p = 1; p < Run.PlayerCount; p++)
                {
                    var t = Net.Traffic(p);
                    sent += t.BytesSent;
                    received += t.BytesReceived;
                }
                NetLog.Write("run over at round " + Run.Round + " (" + Run.Phase + "), " + Run.PlayerCount + " players, desyncs "
                    + Net.Desyncs + ", sent " + NetLog.Kb(sent) + ", received " + NetLog.Kb(received));
            }
        }

        public override CommandResult Send(Command command) { return Net.Send(command); }

        public override void Continue() { Net.Vote(VoteKind.Continue, true); }

        public override int ContinueVotes { get { return Net.ContinueVotes.Count; } }
        public override int FastVotes { get { return Net.FastVotes.Count; } }
        public override int Voters { get { return Net.Voters; } }
        public override bool VotedContinue { get { return Contains(Net.ContinueVotes, LocalPlayer); } }
        public override bool VotedFast { get { return Contains(Net.FastVotes, LocalPlayer); } }
        public override bool Fast { get { return Net.Fast; } }
        public override void VoteFast(bool on) { Net.Vote(VoteKind.Fast, on); }
        public override IReadOnlyDictionary<int, Cursor> Cursors { get { return Net.Cursors; } }

        protected override void WriteCursor(int x, int y, string held, int stars) { Net.SendCursor(x, y, held, stars); }
        protected override void WritePing(Ping ping) { Net.SendPing(ping.Target, ping.Id, ping.X, ping.Y); }

        public override bool CanStart { get { return Net.CanStart; } }
        public override bool Ready { get { return true; } }

        public override void StartRun(ulong seed)
        {
            if (Net.CanStart) Net.StartRun(seed);
        }

        public override void BackToLobby() { Net.BackToLobby(); }

        public override void Leave() { Net.Close("host left"); }

        private static bool Contains(IReadOnlyCollection<int> set, int player)
        {
            foreach (int p in set) if (p == player) return true;
            return false;
        }
    }
}
