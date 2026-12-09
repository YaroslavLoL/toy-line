using System.Collections.Generic;
using ToyLine.Core;
using ToyLine.Core.Net;

namespace ToyLine.Game
{
    /// <summary>M0's game: one player, a <see cref="LocalHost"/> that applies commands at once, and a <see cref="GameClock"/>.</summary>
    public sealed class SoloSession : GameSession
    {
        private readonly List<LobbyPlayer> _players;

        public SoloSession(GameData data, ulong seed) : this(data, seed, 1, null)
        {
        }

        /// <summary>
        /// Tests: a run of <paramref name="players"/> on this machine (the others are bots the test drives, named
        /// "Bot 2".. in the HUD) with other <paramref name="rules"/> (null: the game's).
        /// </summary>
        public SoloSession(GameData data, ulong seed, int players, Rules rules) : base(data)
        {
            Host = new LocalHost(new RunSession(seed, players, rules ?? data.Rules));
            _clock = new GameClock(Host, (rules ?? data.Rules).Balance.TicksPerSecond);
            _players = new List<LobbyPlayer> { new LobbyPlayer { Index = 0, Name = "You", Connected = true } };
            for (int i = 1; i < players; i++) _players.Add(new LobbyPlayer { Index = i, Name = "Bot " + (i + 1), Connected = true });
        }

        private readonly GameClock _clock;

        public LocalHost Host { get; private set; }
        public override RunSession Run { get { return Host.Run; } }
        public override SessionState State { get { return SessionState.Run; } }
        public override int LocalPlayer { get { return 0; } }
        public override GameClock Clock { get { return _clock; } }
        public override float TickFraction { get { return (float)(_clock.Pending * Run.Config.TicksPerSecond); } }
        public override IReadOnlyList<LobbyPlayer> Players { get { return _players; } }

        public override void Update(float dt) { _clock.Advance(dt); }

        public override CommandResult Send(Command command) { return Host.Send(command); }

        public override void Continue() { Host.Continue(); }
    }
}
