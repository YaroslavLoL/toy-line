using System;
using ToyLine.Core;

namespace ToyLine.Game
{
    /// <summary>
    /// Where the screens send what the player does. Screens know only this interface: in M0 a <see cref="LocalHost"/>
    /// applies it to the run at once, in M1 a network host takes its place and the answer arrives later.
    /// </summary>
    public interface ICommandSink
    {
        /// <summary>The local player's index in the run (0 in solo).</summary>
        int LocalPlayer { get; }

        /// <summary>A build action (grab, place, scrap, ready) or the hero's steering in a fight. A rejected command changes nothing.</summary>
        CommandResult Send(Command command);

        /// <summary>The player has seen the fight's result and wants the next round.</summary>
        void Continue();
    }

    /// <summary>
    /// Solo host: owns the <see cref="RunSession"/>, applies the local player's commands to it, and ticks it for the
    /// <see cref="GameClock"/>.
    /// </summary>
    public sealed class LocalHost : ICommandSink
    {
        public LocalHost(RunSession run) { Run = run; }

        public RunSession Run { get; private set; }
        public int LocalPlayer { get { return 0; } }

        public CommandResult Send(Command command) { return Run.Apply(command); }

        public void Continue()
        {
            if (Run.Phase == Phase.Result) Run.ContinueAfterBattle();
        }

        /// <summary>
        /// Raised in Build and in the fight right before each Core tick: the moment a bot's or (in M1) a remote
        /// player's commands go in, as in <see cref="BotRunner"/>. PlayMode tests drive the player with a bot from here.
        /// </summary>
        public event Action BeforeTick;

        /// <summary>One Core tick; does nothing outside Build and the fight.</summary>
        public void Tick()
        {
            if (!GameClock.Ticks(Run.Phase)) return;
            if (BeforeTick != null) BeforeTick();
            if (GameClock.Ticks(Run.Phase)) Run.Tick();
        }
    }
}
