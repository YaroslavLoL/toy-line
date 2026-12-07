using System.Collections.Generic;
using ToyLine.Core;
using ToyLine.Core.Net;

namespace ToyLine.Game
{
    /// <summary>
    /// Joined to a host: the <see cref="NetClient"/>'s run changes only through the host's steps, which a
    /// <see cref="StepPacer"/> applies 20 times a second from a small buffer. What the player does goes to the host;
    /// <see cref="HandPrediction"/> shows a grab or a drop at once and takes it back if the host refuses.
    /// </summary>
    public sealed class ClientSession : GameSession
    {
        private readonly StepPacer _pacer;
        private readonly HandPrediction _prediction = new HandPrediction();

        public ClientSession(GameData data, ITransport transport, string name, string address) : base(data)
        {
            Transport = transport;
            Net = new NetClient(transport, data.Balance, data.Catalog, GameVersion.DataHash(data), GameVersion.Probe(data), name);
            Net.AutoApply = false;
            Net.Answered += _prediction.Answered;
            Net.StepApplied += OnStep;
            Net.RunReplaced += () =>
            {
                _prediction.Clear();
                _pacer.Reset();
            };
            Net.Pinged += p => { if (p.Player != LocalPlayer) Pinged(p); };
            // The host's answers come later than the click: the screen shows them when they arrive.
            _prediction.Refused += (c, r) => { if (r.Reason != "snatched") Feedback(HandFeedback.Refused); };
            _prediction.Snatched += c => Feedback(HandFeedback.Snatched);
            _pacer = new StepPacer(data.Balance.TicksPerSecond);
            Address = address;
            NetLog.Write("joining " + address + " (protocol " + Protocol.Version + ", data "
                + GameVersion.DataHash(data).ToString("x16") + ", probe " + GameVersion.Probe(data).ToString("x16") + ")");
            Net.Connect(address);
        }

        private bool _joined;
        private readonly NetLog _log = new NetLog();

        /// <summary>The address typed to join (for "Connecting to …" and errors).</summary>
        public string Address { get; private set; }

        public NetClient Net { get; private set; }
        public ITransport Transport { get; private set; }
        public HandPrediction Prediction { get { return _prediction; } }
        public StepPacer Pacer { get { return _pacer; } }

        public override RunSession Run { get { return Net.Run; } }

        public override SessionState State
        {
            get
            {
                switch (Net.State)
                {
                    case ClientState.Running: return SessionState.Run;
                    case ClientState.Connecting: return SessionState.Connecting;
                    case ClientState.Lobby: return SessionState.Lobby;
                    default: return SessionState.Ended;
                }
            }
        }

        public override string EndReason
        {
            get
            {
                switch (Net.State)
                {
                    case ClientState.HostLeft: return Net.Reason == "Host left" ? "The host ended the game." : Net.Reason;
                    default: return Net.Reason;
                }
            }
        }

        public override bool HostLeft { get { return Net.State == ClientState.HostLeft; } }

        public override string JoinError
        {
            get
            {
                if (_joined || (Net.State != ClientState.Rejected && Net.State != ClientState.Failed)) return null;
                return JoinErrors.Describe(Net.State, Net.Reason, Address);
            }
        }

        public override int LocalPlayer { get { return Net.Player; } }
        public override bool Online { get { return true; } }
        public override bool IsHost { get { return false; } }
        public override float TickFraction { get { return _pacer.Fraction; } }

        public override IReadOnlyList<LobbyPlayer> Players
        {
            get { return Net.Lobby != null ? (IReadOnlyList<LobbyPlayer>)Net.Lobby.Players : new List<LobbyPlayer>(); }
        }

        public override void Update(float dt)
        {
            Net.Update(NowMs);
            if (Net.State == ClientState.Lobby || Net.State == ClientState.Running) _joined = true;
            _log.Forward(Net.Log);
            if (_log.Ended(Run))
            {
                var t = Net.Traffic;
                NetLog.Write("run over at round " + Run.Round + " (" + Run.Phase + "), " + Run.PlayerCount + " players, desyncs "
                    + Net.Desyncs + ", resyncs " + Net.Resyncs + ", sent " + NetLog.Kb(t.BytesSent) + ", received " + NetLog.Kb(t.BytesReceived));
            }
            if (Net.State != ClientState.Running || Run == null) return;
            if (Run.Phase != Phase.Build)
            {
                _pacer.Reset();
                return;
            }
            int steps = _pacer.Advance(dt, Net.Buffered);
            for (int i = 0; i < steps && Net.ApplyNext(); i++)
            {
            }
        }

        private void OnStep(Step step)
        {
            if (step.Commands == null) return;
            foreach (var c in step.Commands) _prediction.Applied(c, LocalPlayer);
        }

        public override CommandResult Send(Command command)
        {
            if (Net.State != ClientState.Running || Run.Phase != Phase.Build) return CommandResult.Reject("not in Build");
            var local = _prediction.Check(Run, LocalPlayer, command);
            if (local.HasValue) return local.Value;
            int seq = Net.Send(command);
            if (seq < 0) return CommandResult.Reject("not connected");
            _prediction.Sent(seq, command, Run);
            return CommandResult.Ok;
        }

        public override PartStack Hand { get { return _prediction.Hand(Run, LocalPlayer); } }
        public override bool Takes(int instanceId) { return _prediction.Takes(instanceId); }

        public override void Continue() { Net.Vote(VoteKind.Continue, true); }

        private VoteState Votes { get { return Net.Votes; } }
        public override int ContinueVotes { get { return Votes != null && Votes.Continue != null ? Votes.Continue.Count : 0; } }
        public override int FastVotes { get { return Votes != null && Votes.Fast != null ? Votes.Fast.Count : 0; } }
        public override int Voters { get { return Votes != null && Votes.Voters > 0 ? Votes.Voters : Players.Count; } }
        public override bool VotedContinue { get { return Votes != null && Votes.Continue != null && Votes.Continue.Contains(LocalPlayer); } }
        public override bool VotedFast { get { return Votes != null && Votes.Fast != null && Votes.Fast.Contains(LocalPlayer); } }
        public override bool Fast { get { return Net.Fast; } }
        public override void VoteFast(bool on) { Net.Vote(VoteKind.Fast, on); }
        public override IReadOnlyDictionary<int, Cursor> Cursors { get { return Net.Cursors; } }

        protected override void WriteCursor(int x, int y, string held, int stars) { Net.SendCursor(x, y, held, stars); }
        protected override void WritePing(Ping ping) { Net.SendPing(ping.Target, ping.Id, ping.X, ping.Y); }

        public override bool Ready
        {
            get
            {
                foreach (var p in Players) if (p.Index == LocalPlayer) return p.Ready;
                return false;
            }
        }

        public override void SetReady(bool ready) { Net.SetLobbyReady(ready); }

        public override void Leave()
        {
            if (Net.State != ClientState.Left) Net.Leave();
        }
    }
}
