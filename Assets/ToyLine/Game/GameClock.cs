namespace ToyLine.Game
{
    /// <summary>
    /// Turns frame time into Core ticks: one <see cref="LocalHost.Tick"/> per <c>1 / ticksPerSecond</c> s of game time
    /// (50 ms at 20 ticks/s). It counts game time (<c>Time.deltaTime</c>), so pause (time scale 0) stops it and
    /// <see cref="ScreenRouter.GameSpeed"/> speeds it up. Outside Build nothing is counted.
    /// </summary>
    public sealed class GameClock
    {
        /// <summary>After a long hitch the backlog beyond this many ticks is dropped rather than played in one frame.</summary>
        public const int MaxTicksPerFrame = 40;

        private readonly LocalHost _host;
        private readonly double _step;
        private double _pending;

        public GameClock(LocalHost host, int ticksPerSecond)
        {
            _host = host;
            _step = 1.0 / ticksPerSecond;
        }

        /// <summary>Game time not yet turned into a tick, in seconds.</summary>
        public double Pending { get { return _pending; } }

        /// <summary>Adds <paramref name="dt"/> seconds of game time and runs the ticks it completes; returns how many.</summary>
        public int Advance(float dt)
        {
            if (_host.Run.Phase != Core.Phase.Build)
            {
                _pending = 0;
                return 0;
            }
            _pending += dt;
            int ticks = 0;
            while (_pending >= _step && _host.Run.Phase == Core.Phase.Build)
            {
                if (ticks == MaxTicksPerFrame)
                {
                    _pending = 0;
                    break;
                }
                _host.Tick();
                _pending -= _step;
                ticks++;
            }
            if (_host.Run.Phase != Core.Phase.Build) _pending = 0;
            return ticks;
        }
    }
}
