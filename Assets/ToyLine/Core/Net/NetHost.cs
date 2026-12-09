using System;
using System.Collections.Generic;
using System.Linq;

namespace ToyLine.Core.Net
{
    public enum HostState
    {
        Lobby,
        Running,
        Closed,
    }

    /// <summary>
    /// The authoritative side of an online game (brief §6). It owns the lobby and the run: it checks every client's
    /// <see cref="Hello"/>, applies the commands it accepts between ticks, ticks the run when its owner calls
    /// <see cref="Tick"/> (20 times a second in Build and in the fight) and sends each tick's commands to everyone as a
    /// <see cref="Step"/>. It decides when the players leave a fight's result, compares clients' checksums and sends a
    /// <see cref="Snapshot"/> to a client that has drifted. The host's own player is player 0 and acts through <see cref="Send"/>.
    /// In a fight it queues each client's <see cref="HeroInput"/>s and applies one per player each tick, after the
    /// tick's commands: an empty queue repeats the last input without its dash, and a queue longer than
    /// <see cref="MaxQueuedInputs"/> is cut back to <see cref="KeepQueuedInputs"/> (the oldest go, their dash is kept).
    /// </summary>
    public sealed class NetHost
    {
        public const int HostPlayer = 0;
        public const int MaxQueuedInputs = 4;
        public const int KeepQueuedInputs = 2;

        private sealed class Peer
        {
            public int Id;
            public int Player = -1;
            public string Name;
            public long LastHeard;
            public long LastSent;
            public bool Welcomed { get { return Player >= 0; } }
        }

        /// <summary>One client's hero inputs in the current fight.</summary>
        private sealed class InputQueue
        {
            public readonly Queue<HeroInput> Waiting = new Queue<HeroInput>();
            /// <summary>The newest input queued (or applied); older or repeated ones are ignored.</summary>
            public int LastSeq;
            /// <summary>The last input applied: what the steps acknowledge.</summary>
            public int Acked;
            /// <summary>The intent applied last, repeated (without its dash) while nothing new has come.</summary>
            public Intent Last;
            /// <summary>An input has come in this fight (only then a dry queue counts as starved).</summary>
            public bool Started;

            public void Reset()
            {
                Waiting.Clear();
                Last = Intent.Idle;
                Started = false;
            }
        }

        private readonly ITransport _transport;
        private readonly Rules _rules;
        private readonly ulong _dataHash;
        private readonly ulong _probe;
        private readonly Dictionary<int, Peer> _peers = new Dictionary<int, Peer>();
        private readonly List<LobbyPlayer> _lobby = new List<LobbyPlayer>();
        private readonly List<int> _pendingLeaves = new List<int>();
        private readonly HashSet<int> _continueVotes = new HashSet<int>();
        private readonly Dictionary<int, KeyValuePair<ulong, ulong>> _checks = new Dictionary<int, KeyValuePair<ulong, ulong>>();
        private readonly Dictionary<int, Cursor> _cursors = new Dictionary<int, Cursor>();
        private readonly List<string> _log = new List<string>();
        private readonly List<int> _snapshotsDue = new List<int>();
        private List<Command> _stepCommands = new List<Command>();
        private InputQueue[] _inputs = new InputQueue[0];
        private long _now;
        private long _continueAt;

        public NetHost(ITransport transport, Rules rules, ulong dataHash, ulong probe, string name)
        {
            _transport = transport;
            _rules = rules;
            _dataHash = dataHash;
            _probe = probe;
            _lobby.Add(new LobbyPlayer { Index = HostPlayer, Name = string.IsNullOrEmpty(name) ? "Player 1" : name, Connected = true });
            State = HostState.Lobby;
            _transport.Listen();
        }

        public HostState State { get; private set; }
        public RunSession Run { get; private set; }
        public IReadOnlyList<LobbyPlayer> Lobby { get { return _lobby; } }

        /// <summary>Divergences seen: a client's checksum differed, or a client asked for a resync.</summary>
        public int Desyncs { get; private set; }

        /// <summary>Inputs dropped because a client's queue grew too long (a burst after a hitch).</summary>
        public int InputsDropped { get; private set; }

        /// <summary>Ticks a client's hero had no new input and repeated its last one (its inputs came late).</summary>
        public int InputsStarved { get; private set; }

        /// <summary>The last input applied for <paramref name="player"/> in this run (0: none).</summary>
        public int InputAck(int player) { return player >= 0 && player < _inputs.Length ? _inputs[player].Acked : 0; }

        /// <summary>Inputs of <paramref name="player"/> waiting for a tick.</summary>
        public int InputsQueued(int player) { return player >= 0 && player < _inputs.Length ? _inputs[player].Waiting.Count : 0; }

        /// <summary>Notable events, one line each (desync_detected, player left…), for the log and the tests.</summary>
        public IReadOnlyList<string> Log { get { return _log; } }

        /// <summary>Raised right before each tick (Build and fight): the host's own bot (tests) acts here.</summary>
        public event Action BeforeTick;

        /// <summary>A player pinged (any player, the host included).</summary>
        public event Action<Ping> Pinged;

        /// <summary>A player left the run (or the lobby).</summary>
        public event Action<int> PlayerGone;

        /// <summary>Latest cursor of each other player.</summary>
        public IReadOnlyDictionary<int, Cursor> Cursors { get { return _cursors; } }

        public IReadOnlyCollection<int> ContinueVotes { get { return _continueVotes; } }

        /// <summary>Connected players who count in votes: everyone still here.</summary>
        public int Voters { get { return _lobby.Count(p => p.Connected); } }

        /// <summary>The run may start: two or more players, all clients ready (the host starts it by pressing Start).</summary>
        public bool CanStart
        {
            get { return State == HostState.Lobby && _lobby.Count >= 2 && _lobby.Where(p => p.Index != HostPlayer).All(p => p.Ready); }
        }

        /// <summary>Traffic with every client so far.</summary>
        public TransportStats Traffic(int player)
        {
            var peer = _peers.Values.FirstOrDefault(p => p.Player == player);
            return peer != null ? _transport.Stats(peer.Id) : new TransportStats();
        }

        // ---------------------------------------------------------------- the host's own actions

        public void StartRun(ulong seed)
        {
            if (State != HostState.Lobby) throw new InvalidOperationException("StartRun in " + State);
            if (!_lobby.All(p => p.Index == HostPlayer || p.Ready)) throw new InvalidOperationException("StartRun: not everyone is ready");
            Run = new RunSession(seed, _lobby.Count, _rules);
            State = HostState.Running;
            _stepCommands = new List<Command>();
            _pendingLeaves.Clear();
            _continueVotes.Clear();
            _checks.Clear();
            _snapshotsDue.Clear();
            _inputs = new InputQueue[_lobby.Count];
            for (int i = 0; i < _inputs.Length; i++) _inputs[i] = new InputQueue();
            foreach (var p in _lobby) p.Ready = false;
            Broadcast(new Start { Seed = seed, Players = _lobby.Count }, true);
        }

        /// <summary>A command of the host's own player, applied now and sent with the next step.</summary>
        public CommandResult Send(Command c)
        {
            if (c == null) throw new ArgumentNullException("c");
            if (State != HostState.Running) return CommandResult.Reject("no run");
            if (c.Player != HostPlayer) return CommandResult.Reject("not your player");
            if (c.Type == CommandType.Leave) return CommandResult.Reject("host only");
            return Apply(c);
        }

        public void Vote(VoteKind kind, bool on) { SetVote(HostPlayer, kind, on); }

        /// <summary>The host player's pointer on the table (see <see cref="Cursor"/> for the coordinates).</summary>
        public void SendCursor(int x, int y, string held, int stars, int bench = 0)
        {
            var cursor = new Cursor { Player = HostPlayer, Bench = bench, X = x, Y = y, Held = held, Stars = stars };
            Broadcast(cursor, false);
        }

        public void SendPing(PingTarget target, int id, int x, int y, int bench = 0)
        {
            var ping = new Ping { Player = HostPlayer, Target = target, Id = id, Bench = bench, X = x, Y = y };
            if (Pinged != null) Pinged(ping);
            Broadcast(ping, true);
        }

        /// <summary>After the end of a run: everyone back to the lobby; players who left are dropped.</summary>
        public void BackToLobby()
        {
            if (State != HostState.Running) return;
            State = HostState.Lobby;
            Broadcast(new BackToLobby(), true);
            _lobby.RemoveAll(p => !p.Connected);
            Renumber();
            foreach (var p in _lobby) p.Ready = false;
            SendLobby();
        }

        /// <summary>The host quits: everyone gets <see cref="Bye"/> ("Host left") and is disconnected.</summary>
        public void Close(string reason)
        {
            if (State == HostState.Closed) return;
            Broadcast(new Bye { Reason = reason ?? "host left" }, true);
            _transport.Shutdown();
            State = HostState.Closed;
        }

        // ---------------------------------------------------------------- time

        /// <summary>Receives and handles messages, notices silent peers, keeps links alive, and leaves a fight's result once the grace time is up.</summary>
        public void Update(long nowMs)
        {
            _now = nowMs;
            if (State == HostState.Closed) return;
            _transport.Update(nowMs);
            TransportEvent e;
            while (_transport.Poll(out e)) Handle(e);

            foreach (var peer in _peers.Values.ToList())
            {
                if (_now - peer.LastHeard > NetTiming.TimeoutMs)
                {
                    _transport.Disconnect(peer.Id, "timeout");
                    Gone(peer, "timeout");
                }
                else if (peer.Welcomed && _now - peer.LastSent >= NetTiming.KeepAliveMs)
                {
                    SendTo(peer, new KeepAlive(), true);
                }
            }

            if (State == HostState.Running && Run.Phase == Phase.Result && _now >= _continueAt) Continue("grace time");
        }

        /// <summary>
        /// One tick of Build or the fight: leaves held back during a result go in, the host's bot acts, the run ticks,
        /// everyone gets the step.
        /// </summary>
        public void Tick()
        {
            if (State != HostState.Running || (Run.Phase != Phase.Build && Run.Phase != Phase.Battle)) return;
            foreach (int player in _pendingLeaves) Apply(Command.Leave(player));
            _pendingLeaves.Clear();
            if (BeforeTick != null) BeforeTick();

            var phase = Run.Phase;
            var step = new Step { Round = Run.Round, Phase = phase, Tick = Run.PhaseTick, Commands = _stepCommands.Count > 0 ? _stepCommands : null };
            _stepCommands = new List<Command>();
            if (phase == Phase.Battle) ApplyInputs(step);
            Run.Tick();
            bool ended = Run.Phase != phase;
            if (ended || Run.PhaseTick % NetTiming.HashEveryTicks == 0) step.HashAfter = Run.StateHash();
            Broadcast(step, true);
            if (ended && phase == Phase.Battle) FightEnded();

            // Snapshots asked for mid-tick go out now that the run matches the steps sent.
            foreach (int id in _snapshotsDue)
            {
                Peer peer;
                if (_peers.TryGetValue(id, out peer)) SendTo(peer, new Snapshot { State = Run.Snapshot() }, true);
            }
            _snapshotsDue.Clear();
        }

        /// <summary>
        /// Each client's next input (or its last one again, without the dash) as a Steer, after the tick's commands.
        /// The queues are emptied when a fight ends (and a run starts); inputs come only during a fight, so a fight's
        /// first tick finds only its own.
        /// </summary>
        private void ApplyInputs(Step step)
        {
            for (int p = 0; p < _inputs.Length; p++)
            {
                if (p == HostPlayer || Run.Players[p].Left) continue;
                var q = _inputs[p];
                Intent intent;
                if (q.Waiting.Count > 0)
                {
                    var input = q.Waiting.Dequeue();
                    q.Acked = input.Seq;
                    intent = input.ToIntent();
                }
                else
                {
                    if (q.Started) InputsStarved++;
                    intent = q.Last;
                    intent.Dash = false;
                }
                q.Last = intent;
                if (intent.Equals(Run.IntentOf(p)) || !Run.Apply(Command.Steer(p, intent)).Accepted) continue;
                if (step.Inputs == null) step.Inputs = new List<StepInput>();
                step.Inputs.Add(StepInput.Of(p, intent));
            }
            step.Acks = _inputs.Select(q => q.Acked).ToList();
        }

        private void FightEnded()
        {
            foreach (var q in _inputs) q.Reset();
            _checks[Run.Round] = new KeyValuePair<ulong, ulong>(Run.Fight.Result.Checksum, Run.StateHash());
            _continueVotes.Clear();
            _continueAt = _now + NetTiming.ContinueGraceMs;
            SendVotes();
        }

        private void Continue(string why)
        {
            int round = Run.Round;
            Run.ContinueAfterBattle();
            _continueVotes.Clear();
            Broadcast(new Continue { Round = round }, true);
            if (why != "votes") _log.Add("continue round " + round + " after " + why);
        }

        // ---------------------------------------------------------------- messages

        private void Handle(TransportEvent e)
        {
            Peer peer;
            switch (e.Type)
            {
                case TransportEventType.Connected:
                    _peers[e.Peer] = new Peer { Id = e.Peer, LastHeard = _now, LastSent = _now };
                    return;
                case TransportEventType.Disconnected:
                    if (_peers.TryGetValue(e.Peer, out peer)) Gone(peer, e.Text ?? "disconnected");
                    return;
            }
            if (!_peers.TryGetValue(e.Peer, out peer)) return;
            peer.LastHeard = _now;
            NetMessage m;
            string error;
            if (!Wire.TryRead(e.Text, out m, out error))
            {
                _log.Add("bad message from peer " + peer.Id + ": " + error);
                return;
            }

            var hello = m as Hello;
            if (hello != null)
            {
                Welcome(peer, hello);
                return;
            }
            if (!peer.Welcomed) return;

            if (m is LobbyReady)
            {
                if (State != HostState.Lobby) return;
                _lobby[peer.Player].Ready = ((LobbyReady)m).Ready;
                SendLobby();
            }
            else if (m is HeroInput) OnInput(peer, (HeroInput)m);
            else if (m is Cmd) OnCommand(peer, (Cmd)m);
            else if (m is Vote) SetVote(peer.Player, ((Vote)m).Kind, ((Vote)m).On);
            else if (m is Checksum) OnChecksum(peer, (Checksum)m);
            else if (m is ResyncRequest)
            {
                var r = (ResyncRequest)m;
                Desyncs++;
                _log.Add("desync_detected player " + peer.Player + " round " + r.Round + " " + r.Phase + " tick " + r.Tick + " (client)");
                SendSnapshot(peer);
            }
            else if (m is Cursor)
            {
                var c = (Cursor)m;
                c.Player = peer.Player;
                _cursors[peer.Player] = c;
                Broadcast(c, false, peer);
            }
            else if (m is Ping)
            {
                var p = (Ping)m;
                p.Player = peer.Player;
                if (Pinged != null) Pinged(p);
                Broadcast(p, true, peer);
            }
            else if (m is Bye)
            {
                _transport.Disconnect(peer.Id, "bye");
                Gone(peer, "left");
            }
        }

        private void Welcome(Peer peer, Hello hello)
        {
            if (peer.Welcomed) return;
            string refusal = null;
            if (hello.Version != Protocol.Version) refusal = Refusals.Version + " (protocol " + hello.Version + ", host " + Protocol.Version + ")";
            else if (hello.DataHash != _dataHash) refusal = Refusals.Version + " (game data differs from the host's)";
            else if (hello.Probe != _probe) refusal = Refusals.Simulates;
            else if (State != HostState.Lobby) refusal = Refusals.Started;
            else if (_lobby.Count >= _rules.Balance.MaxPlayers) refusal = Refusals.Full;
            if (refusal != null)
            {
                SendTo(peer, new Reject { Reason = refusal }, true);
                _transport.Disconnect(peer.Id, "rejected");
                _peers.Remove(peer.Id);
                _log.Add("rejected peer " + peer.Id + ": " + refusal);
                return;
            }
            peer.Player = _lobby.Count;
            peer.Name = string.IsNullOrEmpty(hello.Name) ? "Player " + (peer.Player + 1) : hello.Name;
            _lobby.Add(new LobbyPlayer { Index = peer.Player, Name = peer.Name, Connected = true });
            SendTo(peer, new Welcome { Player = peer.Player, Lobby = LobbyFor(peer.Player) }, true);
            SendLobby();
        }

        private void OnCommand(Peer peer, Cmd cmd)
        {
            CommandResult result;
            if (State != HostState.Running) result = CommandResult.Reject("no run");
            else if (cmd.Command == null) result = CommandResult.Reject("no command");
            else if (cmd.Command.Player != peer.Player) result = CommandResult.Reject("not your player");
            else if (cmd.Command.Type == CommandType.Leave) result = CommandResult.Reject("host only");
            else result = Apply(cmd.Command);
            SendTo(peer, new CmdResult { Seq = cmd.Seq, Accepted = result.Accepted, Reason = result.Reason }, true);
        }

        /// <summary>Queued for the ticks to come; ignored outside a fight, from a player who left, or if already seen.</summary>
        private void OnInput(Peer peer, HeroInput input)
        {
            if (State != HostState.Running || Run.Phase != Phase.Battle || peer.Player >= _inputs.Length || Run.Players[peer.Player].Left) return;
            var q = _inputs[peer.Player];
            if (input.Seq <= q.LastSeq) return;
            q.LastSeq = input.Seq;
            q.Started = true;
            q.Waiting.Enqueue(input);
            if (q.Waiting.Count <= MaxQueuedInputs) return;
            // A burst after a hitch: catch up instead of lagging behind for the rest of the fight. A dash pressed in
            // the inputs dropped still happens.
            int dash = 0;
            while (q.Waiting.Count > KeepQueuedInputs)
            {
                dash |= q.Waiting.Dequeue().B & InputButtons.Dash;
                InputsDropped++;
            }
            q.Waiting.Peek().B |= dash;
        }

        private CommandResult Apply(Command c)
        {
            var result = Run.Apply(c);
            if (result.Accepted) _stepCommands.Add(c.Clone());
            return result;
        }

        private void OnChecksum(Peer peer, Checksum c)
        {
            KeyValuePair<ulong, ulong> mine;
            if (State != HostState.Running || !_checks.TryGetValue(c.Round, out mine)) return;
            if (mine.Key == c.Battle && mine.Value == c.State) return;
            Desyncs++;
            _log.Add("desync_detected player " + peer.Player + " round " + c.Round + " (checksum)");
            SendSnapshot(peer);
        }

        /// <summary>
        /// The client continues from the host's run as it is after the steps sent so far. Commands applied since the last
        /// step are not in those steps yet (they go out with the next one), so then the snapshot waits for that step.
        /// </summary>
        private void SendSnapshot(Peer peer)
        {
            if (State != HostState.Running) return;
            if (_stepCommands.Count > 0)
            {
                if (!_snapshotsDue.Contains(peer.Id)) _snapshotsDue.Add(peer.Id);
                return;
            }
            SendTo(peer, new Snapshot { State = Run.Snapshot() }, true);
        }

        private void SetVote(int player, VoteKind kind, bool on)
        {
            if (State != HostState.Running || Run.Phase != Phase.Result || kind != VoteKind.Continue) return;
            bool changed = on ? _continueVotes.Add(player) : _continueVotes.Remove(player);
            if (!changed) return;
            SendVotes();
            CheckContinue();
        }

        private void CheckContinue()
        {
            if (State != HostState.Running || Run.Phase != Phase.Result) return;
            if (_lobby.Where(p => p.Connected).All(p => _continueVotes.Contains(p.Index))) Continue("votes");
        }

        private void SendVotes()
        {
            Broadcast(new VoteState
            {
                Round = Run.Round,
                Continue = _continueVotes.OrderBy(v => v).ToList(),
                Voters = Voters,
            }, true);
        }

        private void Gone(Peer peer, string reason)
        {
            _peers.Remove(peer.Id);
            if (!peer.Welcomed) return;
            int player = peer.Player;
            if (State == HostState.Lobby)
            {
                _lobby.RemoveAt(player);
                Renumber();
                SendLobby();
                _log.Add("player " + player + " left the lobby (" + reason + ")");
                if (PlayerGone != null) PlayerGone(player);
                return;
            }
            if (State != HostState.Running) return;
            _lobby[player].Connected = false;
            _lobby[player].Ready = false;
            if (player < _inputs.Length) _inputs[player].Reset();
            _log.Add("player " + player + " left round " + Run.Round + " (" + reason + ")");
            if (!Run.IsOver)
            {
                if (Run.Phase == Phase.Build || Run.Phase == Phase.Battle) Apply(Command.Leave(player));
                else _pendingLeaves.Add(player);
            }
            _continueVotes.Remove(player);
            _cursors.Remove(player);
            Broadcast(new PlayerLeft { Player = player }, true);
            if (PlayerGone != null) PlayerGone(player);
            if (Run.Phase == Phase.Result)
            {
                SendVotes();
                CheckContinue();
            }
        }

        /// <summary>Lobby indices close up (only in the lobby; in a run they are the run's player numbers).</summary>
        private void Renumber()
        {
            for (int i = 0; i < _lobby.Count; i++) _lobby[i].Index = i;
            int next = HostPlayer + 1;
            foreach (var p in _peers.Values.Where(p => p.Welcomed).OrderBy(p => p.Player).ToList()) p.Player = next++;
        }

        private LobbyState LobbyFor(int you)
        {
            return new LobbyState
            {
                You = you,
                Players = _lobby.Select(p => new LobbyPlayer { Index = p.Index, Name = p.Name, Ready = p.Ready, Connected = p.Connected }).ToList(),
            };
        }

        private void SendLobby()
        {
            foreach (var peer in _peers.Values)
                if (peer.Welcomed) SendTo(peer, LobbyFor(peer.Player), true);
        }

        private void SendTo(Peer peer, NetMessage m, bool reliable)
        {
            _transport.Send(peer.Id, Wire.Write(m), reliable);
            peer.LastSent = _now;
        }

        private void Broadcast(NetMessage m, bool reliable, Peer except = null)
        {
            string text = null;
            foreach (var peer in _peers.Values)
            {
                if (!peer.Welcomed || peer == except) continue;
                if (text == null) text = Wire.Write(m);
                _transport.Send(peer.Id, text, reliable);
                peer.LastSent = _now;
            }
        }
    }
}
