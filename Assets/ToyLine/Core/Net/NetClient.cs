using System;
using System.Collections.Generic;

namespace ToyLine.Core.Net
{
    public enum ClientState
    {
        /// <summary>Waiting for the host to answer the <see cref="Hello"/>.</summary>
        Connecting,
        Lobby,
        Running,
        /// <summary>The host refused us; <see cref="NetClient.Reason"/> says why ("Lobby is full").</summary>
        Rejected,
        /// <summary>The host quit, or went silent, or the connection broke.</summary>
        HostLeft,
        /// <summary>Never got through to a host, or the host sent something this client cannot use.</summary>
        Failed,
        /// <summary>We left.</summary>
        Left,
    }

    /// <summary>
    /// One player's side of an online game. Its <see cref="Run"/> changes only through what the host sends: each
    /// <see cref="Step"/> is applied (its commands, then a tick), a <see cref="Continue"/> leaves a fight's result and a
    /// <see cref="Snapshot"/> replaces the run when this client has drifted. Our own commands go to the host with
    /// <see cref="Send"/> and come back in a step if the host accepted them.
    /// Steps wait in a queue: with <see cref="AutoApply"/> they are applied as soon as they arrive (tests), otherwise
    /// the game applies them one by one at its own pace with <see cref="ApplyNext"/> (a small buffer against jitter).
    /// </summary>
    public sealed class NetClient
    {
        private readonly ITransport _transport;
        private readonly Rules _rules;
        private readonly ulong _dataHash;
        private readonly ulong _probe;
        private readonly string _name;
        private readonly Queue<NetMessage> _queue = new Queue<NetMessage>();
        private readonly Dictionary<int, Cursor> _cursors = new Dictionary<int, Cursor>();
        private readonly List<string> _log = new List<string>();
        private long _now;
        private long _lastHeard;
        private long _lastSent;
        private int _seq;
        private int _inputSeq;
        private int _steps;
        private bool _desynced;
        private bool _clockStarted;

        public NetClient(ITransport transport, Rules rules, ulong dataHash, ulong probe, string name)
        {
            _transport = transport;
            _rules = rules;
            _dataHash = dataHash;
            _probe = probe;
            _name = name;
            Player = -1;
            AutoApply = true;
            State = ClientState.Connecting;
        }

        public ClientState State { get; private set; }

        /// <summary>Why we were rejected, or why the game ended (for the screen).</summary>
        public string Reason { get; private set; }

        /// <summary>Our player index (in the lobby and in the run).</summary>
        public int Player { get; private set; }

        public LobbyState Lobby { get; private set; }
        public RunSession Run { get; private set; }

        /// <summary>The latest votes on a fight's result (null in Build and in the fight).</summary>
        public VoteState Votes { get; private set; }

        /// <summary>Apply steps as soon as they arrive. Off: the owner calls <see cref="ApplyNext"/>.</summary>
        public bool AutoApply { get; set; }

        /// <summary>The last of our <see cref="HeroInput"/>s the host has applied, as of the steps applied so far.</summary>
        public int InputAck { get; private set; }

        /// <summary>Our last <see cref="HeroInput.Seq"/> (inputs sent so far in this session).</summary>
        public int InputSeq { get { return _inputSeq; } }

        /// <summary>Steps received and not applied yet.</summary>
        public int Buffered { get { return _steps; } }

        /// <summary>Our run differed from the host's this many times (each is followed by a snapshot).</summary>
        public int Desyncs { get; private set; }

        /// <summary>Snapshots taken from the host.</summary>
        public int Resyncs { get; private set; }

        /// <summary>Waiting for a snapshot after a divergence: steps are skipped until it comes.</summary>
        public bool Desynced { get { return _desynced; } }

        public IReadOnlyList<string> Log { get { return _log; } }

        /// <summary>Latest cursor of each other player.</summary>
        public IReadOnlyDictionary<int, Cursor> Cursors { get { return _cursors; } }

        public TransportStats Traffic { get { return _transport.Stats(Transports.HostPeer); } }

        /// <summary>Raised right before a step is applied (the run is still at the step's tick): a test bot acts here.</summary>
        public event Action BeforeStep;

        /// <summary>The host's answer to our command number <c>seq</c>.</summary>
        public event Action<int, CommandResult> Answered;

        public event Action<Ping> Pinged;

        /// <summary>Another player left the run.</summary>
        public event Action<int> PlayerGone;

        /// <summary>A step was applied (its commands are in the run, and it ticked).</summary>
        public event Action<Step> StepApplied;

        /// <summary>The run was replaced or started over (a new run, a snapshot): what was predicted is void.</summary>
        public event Action RunReplaced;

        // ---------------------------------------------------------------- our actions

        public void Connect(string address)
        {
            State = ClientState.Connecting;
            _clockStarted = false;
            _transport.Connect(address);
        }

        /// <summary>Sends a command of our player; returns its number (see <see cref="Answered"/>), or -1 outside a run.</summary>
        public int Send(Command c)
        {
            if (c == null) throw new ArgumentNullException("c");
            if (State != ClientState.Running) return -1;
            int seq = ++_seq;
            Write(new Cmd { Seq = seq, Command = c }, true);
            return seq;
        }

        /// <summary>
        /// Our hero's intent for one tick of a fight (call once per tick of our own clock). Returns its
        /// <see cref="HeroInput.Seq"/>, or -1 outside a run.
        /// </summary>
        public int SendInput(Intent intent)
        {
            if (State != ClientState.Running) return -1;
            int seq = ++_inputSeq;
            Write(HeroInput.Of(seq, intent), true);
            return seq;
        }

        public void SetLobbyReady(bool ready)
        {
            if (State == ClientState.Lobby) Write(new LobbyReady { Ready = ready }, true);
        }

        public void Vote(VoteKind kind, bool on)
        {
            if (State == ClientState.Running) Write(new Vote { Kind = kind, On = on }, true);
        }

        /// <summary>Our pointer on the table (see <see cref="Cursor"/> for the coordinates).</summary>
        public void SendCursor(int x, int y, string held, int stars, int bench = 0)
        {
            if (State == ClientState.Running) Write(new Cursor { Player = Player, Bench = bench, X = x, Y = y, Held = held, Stars = stars }, false);
        }

        public void SendPing(PingTarget target, int id, int x, int y, int bench = 0)
        {
            if (State != ClientState.Running) return;
            var ping = new Ping { Player = Player, Target = target, Id = id, Bench = bench, X = x, Y = y };
            if (Pinged != null) Pinged(ping);
            Write(ping, true);
        }

        /// <summary>We quit: the host hears <see cref="Bye"/> and lets our player leave the run.</summary>
        public void Leave()
        {
            if (State == ClientState.Lobby || State == ClientState.Running || State == ClientState.Connecting)
            {
                Write(new Bye { Reason = "left" }, true);
                _transport.Disconnect(Transports.HostPeer, "left");
            }
            _transport.Shutdown();
            State = ClientState.Left;
        }

        // ---------------------------------------------------------------- time

        public void Update(long nowMs)
        {
            _now = nowMs;
            if (Finished) return;
            if (!_clockStarted)
            {
                _clockStarted = true;
                _lastHeard = nowMs;
                _lastSent = nowMs;
            }
            _transport.Update(nowMs);
            TransportEvent e;
            while (!Finished && _transport.Poll(out e)) Handle(e);
            if (Finished) return;

            if (_now - _lastHeard > NetTiming.TimeoutMs)
            {
                _transport.Disconnect(Transports.HostPeer, "timeout");
                if (State == ClientState.Connecting) End(ClientState.Failed, "Could not reach the host");
                else End(ClientState.HostLeft, "Host is not responding");
                return;
            }
            if ((State == ClientState.Lobby || State == ClientState.Running) && _now - _lastSent >= NetTiming.KeepAliveMs) Write(new KeepAlive(), true);

            if (AutoApply) ApplyAll();
            else ApplyControl();
        }

        /// <summary>Applies queued messages up to and including the next step. False if no step was waiting.</summary>
        public bool ApplyNext()
        {
            ApplyControl();
            if (_queue.Count == 0) return false;
            var step = (Step)_queue.Dequeue();
            _steps--;
            ApplyStep(step);
            ApplyControl();
            return true;
        }

        public void ApplyAll()
        {
            while (ApplyNext())
            {
            }
        }

        private bool Finished
        {
            get { return State == ClientState.Rejected || State == ClientState.HostLeft || State == ClientState.Failed || State == ClientState.Left; }
        }

        /// <summary>Everything at the head of the queue that is not a step (a step waits for its turn).</summary>
        private void ApplyControl()
        {
            while (_queue.Count > 0 && !(_queue.Peek() is Step) && !Finished) Apply(_queue.Dequeue());
        }

        // ---------------------------------------------------------------- messages

        private void Handle(TransportEvent e)
        {
            switch (e.Type)
            {
                case TransportEventType.Connected:
                    _lastHeard = _now;
                    Write(new Hello { Version = Protocol.Version, DataHash = _dataHash, Probe = _probe, Name = _name }, true);
                    return;
                case TransportEventType.Disconnected:
                    if (State == ClientState.Connecting) End(ClientState.Failed, "Could not reach the host");
                    else End(ClientState.HostLeft, "Connection to the host was lost");
                    return;
            }
            _lastHeard = _now;
            NetMessage m;
            string error;
            if (!Wire.TryRead(e.Text, out m, out error))
            {
                _log.Add("bad message from the host: " + error);
                return;
            }

            if (m is Welcome)
            {
                var w = (Welcome)m;
                Player = w.Player;
                Lobby = w.Lobby;
                State = ClientState.Lobby;
            }
            else if (m is Reject)
            {
                _transport.Disconnect(Transports.HostPeer, "rejected");
                End(ClientState.Rejected, ((Reject)m).Reason);
            }
            else if (m is Bye)
            {
                _transport.Disconnect(Transports.HostPeer, "bye");
                End(ClientState.HostLeft, "Host left");
            }
            else if (m is Step)
            {
                _queue.Enqueue(m);
                _steps++;
            }
            else if (m is Start || m is Continue || m is Snapshot || m is BackToLobby || m is LobbyState) _queue.Enqueue(m);
            else if (m is CmdResult)
            {
                var r = (CmdResult)m;
                if (Answered != null) Answered(r.Seq, r.Accepted ? CommandResult.Ok : CommandResult.Reject(r.Reason));
            }
            else if (m is VoteState) Votes = (VoteState)m;
            else if (m is PlayerLeft)
            {
                int player = ((PlayerLeft)m).Player;
                if (Lobby != null && Lobby.Players != null)
                    foreach (var p in Lobby.Players)
                        if (p.Index == player) p.Connected = false;
                _cursors.Remove(player);
                if (PlayerGone != null) PlayerGone(player);
            }
            else if (m is Cursor)
            {
                var c = (Cursor)m;
                _cursors[c.Player] = c;
            }
            else if (m is Ping)
            {
                if (Pinged != null) Pinged((Ping)m);
            }
        }

        /// <summary>The ordered messages, in the order the host sent them.</summary>
        private void Apply(NetMessage m)
        {
            if (m is LobbyState)
            {
                Lobby = (LobbyState)m;
                Player = Lobby.You;
            }
            else if (m is Start)
            {
                var s = (Start)m;
                Run = new RunSession(s.Seed, s.Players, _rules);
                State = ClientState.Running;
                InputAck = 0;
                Votes = null;
                _desynced = false;
                _cursors.Clear();
                if (RunReplaced != null) RunReplaced();
            }
            else if (m is BackToLobby)
            {
                State = ClientState.Lobby;
                Votes = null;
                _desynced = false;
            }
            else if (m is Continue) ApplyContinue((Continue)m);
            else if (m is Snapshot) ApplySnapshot((Snapshot)m);
        }

        private void ApplyStep(Step step)
        {
            if (_desynced || State != ClientState.Running || Run == null) return;
            var phase = Run.Phase;
            if ((phase != Phase.Build && phase != Phase.Battle) || phase != step.Phase || Run.Round != step.Round || Run.PhaseTick != step.Tick)
            {
                Desync("step for round " + step.Round + " " + step.Phase + " tick " + step.Tick + " at " + Run.Point);
                return;
            }
            if (BeforeStep != null) BeforeStep();
            if (step.Commands != null)
            {
                foreach (var c in step.Commands)
                {
                    var r = Run.Apply(c);
                    if (!r.Accepted)
                    {
                        Desync("host's " + c + " was " + r.Reason + " here at " + Run.Point);
                        return;
                    }
                }
            }
            if (step.Inputs != null)
            {
                foreach (var input in step.Inputs)
                {
                    var c = Command.Steer(input.P, input.ToIntent());
                    var r = Run.Apply(c);
                    if (!r.Accepted)
                    {
                        Desync("host's " + c + " was " + r.Reason + " here at " + Run.Point);
                        return;
                    }
                }
            }
            if (step.Acks != null && Player >= 0 && Player < step.Acks.Count) InputAck = step.Acks[Player];
            Run.Tick();
            if (StepApplied != null) StepApplied(step);
            if (step.HashAfter.HasValue && step.HashAfter.Value != Run.StateHash())
            {
                Desync("state hash differs after round " + step.Round + " " + step.Phase + " tick " + step.Tick);
                return;
            }
            if (phase == Phase.Battle && Run.Phase != Phase.Battle)
            {
                if (Run.Phase == Phase.Result) Votes = NoVotesYet();
                Write(new Checksum { Round = Run.Round, Battle = Run.Fight.Result.Checksum, State = Run.StateHash() }, true);
            }
        }

        /// <summary>
        /// The result before the host's <see cref="VoteState"/> arrives: nobody has voted yet, and everyone still in the
        /// run may (the host counts its connected players; a player who leaves is out of both counts).
        /// </summary>
        private VoteState NoVotesYet()
        {
            int voters = 0;
            foreach (var p in Run.Players) if (!p.Left) voters++;
            return new VoteState { Round = Run.Round, Continue = new List<int>(), Voters = voters };
        }

        private void ApplyContinue(Continue c)
        {
            if (_desynced || State != ClientState.Running || Run == null) return;
            if (Run.Phase != Phase.Result || Run.Round != c.Round)
            {
                Desync("continue after round " + c.Round + " at " + Run.Point);
                return;
            }
            Run.ContinueAfterBattle();
            Votes = null;
        }

        private void ApplySnapshot(Snapshot s)
        {
            if (State != ClientState.Running) return;
            try
            {
                Run = RunSession.FromSnapshot(s.State, _rules);
            }
            catch (FormatException ex)
            {
                _log.Add("unusable snapshot: " + ex.Message);
                _transport.Disconnect(Transports.HostPeer, "bad snapshot");
                End(ClientState.Failed, "Lost sync with the host");
                return;
            }
            _desynced = false;
            Resyncs++;
            if (RunReplaced != null) RunReplaced();
            Votes = Run.Phase == Phase.Result ? NoVotesYet() : null;
            _log.Add("resynced at " + Run.Point);
        }

        private void Desync(string what)
        {
            Desyncs++;
            _log.Add("desync_detected " + what);
            if (_desynced) return;
            _desynced = true;
            Write(new ResyncRequest { Round = Run.Round, Phase = Run.Phase, Tick = Run.PhaseTick }, true);
        }

        private void End(ClientState state, string reason)
        {
            State = state;
            Reason = reason;
            _queue.Clear();
            _steps = 0;
            _log.Add(state + ": " + reason);
        }

        private void Write(NetMessage m, bool reliable)
        {
            _transport.Send(Transports.HostPeer, Wire.Write(m), reliable);
            _lastSent = _now;
        }
    }
}
