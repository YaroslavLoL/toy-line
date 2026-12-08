using System;
using System.Collections.Generic;
using System.Linq;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>
    /// A host and its clients on a <see cref="LoopbackNetwork"/>, on a virtual clock: the network tests drive whole
    /// online games with it. Host ticks every 50 ms in Build and in the fight, like the game; bots (optional) play every
    /// seat (their heroes on autopilot) and vote Continue about two seconds after each fight ends.
    /// </summary>
    public sealed class NetRig
    {
        public const ulong DataHash = 0x5EED_DA7A;
        public const ulong Probe = 0x9_0BE;
        public const int TickMs = 50;

        /// <summary>The simulated network (null when the rig runs on real TCP sockets).</summary>
        public readonly LoopbackNetwork Network;
        /// <summary>A second network the host also listens on (<see cref="TwoNetworks"/>), or null.</summary>
        public readonly LoopbackNetwork SecondNetwork;
        public readonly ITransport HostEnd;
        public readonly string HostAddress;
        public readonly NetHost Host;
        public readonly List<NetClient> Clients = new List<NetClient>();
        public readonly Dictionary<NetClient, ITransport> Ends = new Dictionary<NetClient, ITransport>();
        public readonly BalanceConfig Config;
        public readonly PartCatalog Catalog;
        public readonly Rules Rules;

        private readonly Dictionary<object, BotDriver> _bots = new Dictionary<object, BotDriver>();
        private readonly Dictionary<object, Voter> _voters = new Dictionary<object, Voter>();
        private readonly Rng _rng;
        private long _lastTick;

        private sealed class Voter
        {
            public int Round = -1;
            public long Due;
            public bool Voted;
        }

        public NetRig(LinkConditions link, ulong seed = 1, BalanceConfig cfg = null)
            : this(new LoopbackNetwork(link, seed), null, seed, cfg)
        {
        }

        /// <summary>
        /// A host listening on two networks at once behind a <see cref="MultiTransport"/> (in the game: Steam and the
        /// LAN); clients join them in turn.
        /// </summary>
        public static NetRig TwoNetworks(LinkConditions first, LinkConditions second, ulong seed = 1, BalanceConfig cfg = null)
        {
            return new NetRig(new LoopbackNetwork(first, seed), new LoopbackNetwork(second, seed + 1), seed, cfg);
        }

        /// <summary>A rig on real sockets: the host listens on a free port of 127.0.0.1. Close it with <see cref="Shutdown"/>.</summary>
        public static NetRig Tcp(ulong seed = 1, BalanceConfig cfg = null)
        {
            return new NetRig(null, null, seed, cfg);
        }

        private NetRig(LoopbackNetwork network, LoopbackNetwork second, ulong seed, BalanceConfig cfg)
        {
            Config = cfg ?? TestData.Config;
            Catalog = TestData.Catalog;
            Rules = TestData.RulesWith(Config);
            Network = network;
            SecondNetwork = second;
            if (second != null)
            {
                HostEnd = new MultiTransport(network.CreateEnd("host"), second.CreateEnd("host"));
                HostAddress = "host";
            }
            else if (network != null)
            {
                HostEnd = network.CreateEnd("host");
                HostAddress = "host";
            }
            else HostEnd = new TcpTransport(0);
            Host = new NetHost(HostEnd, Rules, DataHash, Probe, "Host");
            if (network == null) HostAddress = "127.0.0.1:" + ((TcpTransport)HostEnd).LocalPort;
            _rng = new Rng(Rng.Derive(seed, 77));
            StepMs = 10;
            VoteAfterMs = 2000;
        }

        public long Now { get; private set; }
        public int StepMs { get; set; }

        /// <summary>Bots vote Continue this long (±500 ms) after their fight ends; 0 = they never vote.</summary>
        public int VoteAfterMs { get; set; }

        /// <summary>Called after every step of the clock.</summary>
        public event Action Stepped;

        public NetClient Join(string name, ulong dataHash = DataHash, ulong probe = Probe)
        {
            var network = SecondNetwork != null && Clients.Count % 2 == 1 ? SecondNetwork : Network;
            ITransport end = network != null ? (ITransport)network.CreateEnd(name) : new TcpTransport();
            var client = new NetClient(end, Rules, dataHash, probe, name);
            client.Connect(HostAddress);
            Clients.Add(client);
            Ends[client] = end;
            return client;
        }

        /// <summary>A lobby of <paramref name="players"/> (the host and the rest as clients), everyone ready.</summary>
        public static NetRig Lobby(int players, LinkConditions link, ulong seed = 1, BalanceConfig cfg = null)
        {
            return Fill(new NetRig(link, seed, cfg), players);
        }

        public static NetRig Fill(NetRig rig, int players)
        {
            for (int i = 1; i < players; i++)
            {
                // One at a time, so client i is player i + 1 whatever the jitter.
                var c = rig.Join("P" + (i + 1));
                rig.WaitFor(() => c.State == ClientState.Lobby);
            }
            rig.WaitFor(() => rig.Clients.All(c => c.Lobby.Players.Count == players));
            foreach (var c in rig.Clients) c.SetLobbyReady(true);
            rig.WaitFor(() => rig.Host.CanStart);
            return rig;
        }

        /// <summary>Everyone leaves and the host closes (frees the sockets of a TCP rig).</summary>
        public void Shutdown()
        {
            foreach (var c in Clients) if (c.State == ClientState.Lobby || c.State == ClientState.Running) c.Leave();
            Host.Close(null);
        }

        /// <summary>Starts a run and lets every client receive it.</summary>
        public void Start(ulong runSeed)
        {
            Host.StartRun(runSeed);
            _lastTick = Now;
            WaitFor(() => Clients.Where(c => c.State != ClientState.Left).All(c => c.State == ClientState.Running));
        }

        /// <summary>Puts a bot of <paramref name="kind"/> on every seat, the host's included.</summary>
        public void AddBots(string kind, ulong policySeed)
        {
            var team = BotRunner.Team(kind, Host.Lobby.Count, policySeed);
            var hostBot = new BotDriver(team[0], NetHost.HostPlayer, policySeed);
            _bots[Host] = hostBot;
            Host.BeforeTick += () =>
            {
                var c = hostBot.Next(Host.Run);
                if (c != null) Host.Send(c);
            };
            foreach (var client in Clients)
            {
                var me = client;
                var bot = new BotDriver(team[me.Player], me.Player, policySeed);
                _bots[me] = bot;
                me.BeforeStep += () =>
                {
                    var c = bot.Next(me.Run);
                    if (c != null) me.Send(c);
                };
            }
        }

        /// <summary>
        /// On TCP the rig's clock runs at most this many times faster than real time, so a socket always gets real
        /// time to deliver: the 10 s timeout is still 50 real ms.
        /// </summary>
        public const int MaxTcpSpeed = 200;

        private System.Diagnostics.Stopwatch _real;

        public void Step()
        {
            if (Network == null)
            {
                if (_real == null) _real = System.Diagnostics.Stopwatch.StartNew();
                while (Now / MaxTcpSpeed > _real.ElapsedMilliseconds) System.Threading.Thread.Sleep(1);
            }
            Now += StepMs;
            Host.Update(Now);
            if (Host.State == HostState.Running && Ticking(Host.Run.Phase))
            {
                while (Now - _lastTick >= TickMs && Ticking(Host.Run.Phase))
                {
                    _lastTick += TickMs;
                    Host.Tick();
                }
            }
            else _lastTick = Now;
            foreach (var c in Clients) c.Update(Now);
            if (VoteAfterMs > 0) Votes();
            if (Stepped != null) Stepped();
        }

        private static bool Ticking(Phase phase)
        {
            return phase == Phase.Build || phase == Phase.Battle;
        }

        public void Run(int ms)
        {
            long end = Now + ms;
            while (Now < end) Step();
        }

        /// <summary>Steps until <paramref name="done"/>; fails after <paramref name="limitMs"/> of virtual time.</summary>
        public void RunUntil(Func<bool> done, long limitMs)
        {
            long end = Now + limitMs;
            while (!done())
            {
                if (Now >= end) throw new TimeoutException("not done after " + limitMs + " ms (at " + Now + " ms)");
                Step();
            }
        }

        /// <summary>
        /// Waits for something the network has to do. On the loopback network that takes virtual time (up to 5 s).
        /// On TCP a connect completes on the operating system's time, not the rig's, so the rig updates everyone
        /// without moving its clock (no ticks, no timeouts) for up to 5 real seconds.
        /// </summary>
        public void WaitFor(Func<bool> done)
        {
            if (Network != null)
            {
                RunUntil(done, 5000);
                return;
            }
            var real = System.Diagnostics.Stopwatch.StartNew();
            while (!done())
            {
                if (real.ElapsedMilliseconds > 5000) throw new TimeoutException("not done after 5 s of real time");
                Host.Update(Now);
                foreach (var c in Clients) c.Update(Now);
                System.Threading.Thread.Sleep(1);
            }
        }

        /// <summary>Plays until the host's run is over, then a second more so every client has it all.</summary>
        public void PlayToEnd()
        {
            RunUntil(() => Host.Run.IsOver, (long)Config.Rounds * 200000);
            Run(1000);
        }

        private void Votes()
        {
            if (Host.State == HostState.Running) Vote(Host, Host.Run, () => Host.Vote(VoteKind.Continue, true));
            foreach (var c in Clients)
            {
                var me = c;
                if (me.State == ClientState.Running) Vote(me, me.Run, () => me.Vote(VoteKind.Continue, true));
            }
        }

        private void Vote(object who, RunSession run, Action vote)
        {
            Voter v;
            if (!_voters.TryGetValue(who, out v)) _voters[who] = v = new Voter();
            if (run.Phase != Phase.Result) return;
            if (v.Round != run.Round)
            {
                v.Round = run.Round;
                v.Voted = false;
                v.Due = Now + VoteAfterMs + _rng.Range(-500, 501);
            }
            if (!v.Voted && Now >= v.Due)
            {
                v.Voted = true;
                vote();
            }
        }

        /// <summary>
        /// The host's log replayed up to <paramref name="point"/>, where a client may be: the commands logged at that
        /// very tick (or later) are not in the client's run yet, they come with the step for that tick.
        /// </summary>
        public ulong ReplayHashAt(RunPoint point)
        {
            var r = Host.Run;
            var log = r.Log.Where(l => l.Round < point.Round || (l.Round == point.Round && (l.Phase < point.Phase || (l.Phase == point.Phase && l.Tick < point.Tick)))).ToList();
            return RunSession.Replay(r.Seed, r.PlayerCount, Rules, log, point).StateHash();
        }

        /// <summary>The host's run rebuilt from its own log: what every client must also have.</summary>
        public ulong ReplayHash()
        {
            var r = Host.Run;
            return RunSession.Replay(r.Seed, r.PlayerCount, Rules, r.Log, r.Point).StateHash();
        }
    }
}
