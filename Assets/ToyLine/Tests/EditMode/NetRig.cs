using System;
using System.Collections.Generic;
using System.Linq;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>
    /// A host and its clients on a <see cref="LoopbackNetwork"/>, on a virtual clock: the network tests drive whole
    /// online games with it. Host ticks every 50 ms in Build, like the game; bots (optional) play every seat and vote
    /// Continue about two seconds into each battle.
    /// </summary>
    public sealed class NetRig
    {
        public const ulong DataHash = 0x5EED_DA7A;
        public const ulong Probe = 0x9_0BE;
        public const int TickMs = 50;

        public readonly LoopbackNetwork Network;
        public readonly LoopbackTransport HostEnd;
        public readonly NetHost Host;
        public readonly List<NetClient> Clients = new List<NetClient>();
        public readonly Dictionary<NetClient, LoopbackTransport> Ends = new Dictionary<NetClient, LoopbackTransport>();
        public readonly BalanceConfig Config;
        public readonly PartCatalog Catalog;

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
        {
            Config = cfg ?? TestData.Config;
            Catalog = TestData.Catalog;
            Network = new LoopbackNetwork(link, seed);
            HostEnd = Network.CreateEnd("host");
            Host = new NetHost(HostEnd, Config, Catalog, DataHash, Probe, "Host");
            _rng = new Rng(Rng.Derive(seed, 77));
            StepMs = 10;
            VoteAfterMs = 2000;
        }

        public long Now { get; private set; }
        public int StepMs { get; set; }

        /// <summary>Bots vote Continue this long (±500 ms) after their battle starts; 0 = they never vote.</summary>
        public int VoteAfterMs { get; set; }

        /// <summary>Called after every step of the clock.</summary>
        public event Action Stepped;

        public NetClient Join(string name, ulong dataHash = DataHash, ulong probe = Probe)
        {
            var end = Network.CreateEnd(name);
            var client = new NetClient(end, Config, Catalog, dataHash, probe, name);
            client.Connect("host");
            Clients.Add(client);
            Ends[client] = end;
            return client;
        }

        /// <summary>A lobby of <paramref name="players"/> (the host and the rest as clients), everyone ready.</summary>
        public static NetRig Lobby(int players, LinkConditions link, ulong seed = 1, BalanceConfig cfg = null)
        {
            var rig = new NetRig(link, seed, cfg);
            for (int i = 1; i < players; i++)
            {
                // One at a time, so client i is player i + 1 whatever the jitter.
                var c = rig.Join("P" + (i + 1));
                rig.RunUntil(() => c.State == ClientState.Lobby, 5000);
            }
            rig.RunUntil(() => rig.Clients.All(c => c.Lobby.Players.Count == players), 5000);
            foreach (var c in rig.Clients) c.SetLobbyReady(true);
            rig.RunUntil(() => rig.Host.CanStart, 5000);
            return rig;
        }

        /// <summary>Starts a run and lets every client receive it.</summary>
        public void Start(ulong runSeed)
        {
            Host.StartRun(runSeed);
            _lastTick = Now;
            RunUntil(() => Clients.Where(c => c.State != ClientState.Left).All(c => c.State == ClientState.Running), 5000);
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

        public void Step()
        {
            Now += StepMs;
            Host.Update(Now);
            if (Host.State == HostState.Running && Host.Run.Phase == Phase.Build)
            {
                while (Now - _lastTick >= TickMs && Host.Run.Phase == Phase.Build)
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

        /// <summary>Plays until the host's run is over, then a second more so every client has it all.</summary>
        public void PlayToEnd()
        {
            RunUntil(() => Host.Run.IsOver, (long)Config.Rounds * 120000);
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
            if (run.Phase != Phase.Battle) return;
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
            var log = r.Log.Where(l => l.Round < point.Round || (l.Round == point.Round && (point.Phase != Phase.Build || l.Tick < point.BuildTick))).ToList();
            return RunSession.Replay(r.Seed, r.PlayerCount, Config, Catalog, log, point).StateHash();
        }

        /// <summary>The host's run rebuilt from its own log: what every client must also have.</summary>
        public ulong ReplayHash()
        {
            var r = Host.Run;
            return RunSession.Replay(r.Seed, r.PlayerCount, Config, Catalog, r.Log, r.Point).StateHash();
        }
    }
}
