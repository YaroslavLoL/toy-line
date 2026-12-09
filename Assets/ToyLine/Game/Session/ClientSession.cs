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
        private readonly HeroPrediction _heroes = new HeroPrediction();

        public ClientSession(GameData data, ITransport transport, string name, string address) : base(data)
        {
            Transport = transport;
            Net = new NetClient(transport, data.Rules, GameVersion.DataHash(data), GameVersion.Probe(data), name);
            Net.AutoApply = false;
            Net.Answered += _prediction.Answered;
            Net.StepApplied += OnStep;
            Net.RunReplaced += () =>
            {
                _prediction.Clear();
                _pacer.Reset();
                _heroes.Clear();
                _guessFight = null;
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
            if (!GameClock.Ticks(Run.Phase))
            {
                _pacer.Reset();
                return;
            }
            int steps = _pacer.Advance(dt, Net.Buffered);
            for (int i = 0; i < steps && Net.ApplyNext(); i++)
            {
            }
            Inputs(dt);
        }

        private void OnStep(Step step)
        {
            _heroes.Acked(Net.InputAck);
            if (step.Commands == null) return;
            foreach (var c in step.Commands) _prediction.Applied(c, LocalPlayer);
        }

        // ---------------------------------------------------------------- the hero

        private ArenaSim _inputFight;
        private Intent _steer;
        private bool _steering;
        private bool _idleSent = true;
        private float _inputClock;
        private int _inputsSent;

        /// <summary>
        /// The keys go to the host as a <see cref="HeroInput"/> once a tick of our own clock (game time, like the
        /// host's), whatever changed: the host applies one a tick. When the player stops steering (the hero is down,
        /// the fight is over) one idle input lets go of the keys, as the host repeats the last input it has.
        /// </summary>
        public override void Steer(Intent intent)
        {
            _steer = intent;
            _steering = true;
        }

        public override void NotSteering() { _steering = false; }

        public override int InputTick { get { return _inputsSent; } }

        /// <summary>Hero inputs sent this fight and not applied by the host yet.</summary>
        public int InputsPending { get { return _heroes.Pending; } }

        private void Inputs(float dt)
        {
            var run = Run;
            var fight = run.Phase == Phase.Battle ? run.Fight : null;
            if (fight != _inputFight)
            {
                _inputFight = fight;
                _heroes.Clear();
                _guessFight = null;
                _inputClock = 0f;
                _steering = false;
                _idleSent = true;
            }
            if (fight == null || fight.IsOver) return;
            // A long frame sends two at most: a burst would only overflow the host's queue.
            _inputClock = System.Math.Min(_inputClock + dt * run.Config.TicksPerSecond, 2f);
            while (_inputClock >= 1f)
            {
                _inputClock -= 1f;
                if (_steering) SendInput(_steer);
                else if (!_idleSent) SendInput(Intent.Idle);
            }
        }

        private void SendInput(Intent intent)
        {
            int seq = Net.SendInput(intent);
            if (seq < 0) return;
            _inputsSent++;
            _idleSent = intent.Equals(Intent.Idle);
            _heroes.Sent(seq, intent);
        }

        private ArenaSim _guessFight;
        private int _guessTick = -1;
        private int _guessSent = -1;
        private int _guessPending = -1;
        private Intent _guessNext;
        private Fighter _guessNow;
        private Fighter _guessAhead;

        /// <summary>
        /// The own hero with the inputs on their way played on a copy of the confirmed fight
        /// (<see cref="HeroPrediction"/>), and one input of the keys held now; worked out again only when a step, an
        /// input or the keys change.
        /// </summary>
        public override bool PredictHero(out Fighter now, out Fighter ahead, out float k)
        {
            now = ahead = null;
            k = 0f;
            var run = Run;
            if (!_steering || run == null || Net.State != ClientState.Running) return false;
            var fight = run.Fight;
            if (fight == null || run.Phase != Phase.Battle || fight.IsOver) return false;
            if (_guessFight != fight || _guessTick != fight.Tick || _guessSent != _inputsSent || _guessPending != _heroes.Pending || !_guessNext.Equals(_steer))
            {
                _guessFight = fight;
                _guessTick = fight.Tick;
                _guessSent = _inputsSent;
                _guessPending = _heroes.Pending;
                _guessNext = _steer;
                if (!_heroes.Predict(run, LocalPlayer, _steer, out _guessNow, out _guessAhead)) _guessNow = _guessAhead = null;
            }
            if (_guessNow == null) return false;
            now = _guessNow;
            ahead = _guessAhead;
            k = System.Math.Max(0f, System.Math.Min(1f, _inputClock));
            return true;
        }

        public override CommandResult Send(Command command)
        {
            if (Net.State != ClientState.Running || !GameClock.Ticks(Run.Phase)) return CommandResult.Reject("not in Build or a fight");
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
        public override int Voters { get { return Votes != null && Votes.Voters > 0 ? Votes.Voters : Players.Count; } }
        public override bool VotedContinue { get { return Votes != null && Votes.Continue != null && Votes.Continue.Contains(LocalPlayer); } }
        public override IReadOnlyDictionary<int, Cursor> Cursors { get { return Net.Cursors; } }

        protected override void WriteCursor(TablePoint at, string held, int stars) { Net.SendCursor(at.X, at.Y, held, stars, at.Bench); }
        protected override void WritePing(Ping ping) { Net.SendPing(ping.Target, ping.Id, ping.X, ping.Y, ping.Bench); }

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
