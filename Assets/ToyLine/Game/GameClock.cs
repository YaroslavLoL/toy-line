namespace ToyLine.Game
{
    /// <summary>
    /// Turns frame time into Core ticks: one host tick (<see cref="LocalHost.Tick"/>, <see cref="Core.Net.NetHost.Tick"/>) per <c>1 / ticksPerSecond</c> s of game time
    /// (50 ms at 20 ticks/s). It counts game time (<c>Time.deltaTime</c>), so pause (time scale 0) stops it and
    /// <see cref="ScreenRouter.GameSpeed"/> speeds it up. Only Build and the fight tick; in the result nothing is counted.
    /// </summary>
    public sealed class GameClock
    {
        /// <summary>After a long hitch the backlog beyond this many ticks is dropped rather than played in one frame.</summary>
        public const int MaxTicksPerFrame = 40;

        private readonly System.Func<Core.RunSession> _run;
        private readonly System.Action _tick;
        private readonly double _step;
        private double _pending;

        public GameClock(LocalHost host, int ticksPerSecond) : this(() => host.Run, host.Tick, ticksPerSecond)
        {
        }

        /// <summary>Any host: <paramref name="run"/> gives the run to watch, <paramref name="tick"/> ticks it (the online host's ticks also send a step).</summary>
        public GameClock(System.Func<Core.RunSession> run, System.Action tick, int ticksPerSecond)
        {
            _run = run;
            _tick = tick;
            _step = 1.0 / ticksPerSecond;
        }

        /// <summary>The phases that run on ticks: Build and the fight.</summary>
        public static bool Ticks(Core.Phase phase)
        {
            return phase == Core.Phase.Build || phase == Core.Phase.Battle;
        }

        /// <summary>Game time not yet turned into a tick, in seconds.</summary>
        public double Pending { get { return _pending; } }

        /// <summary>Adds <paramref name="dt"/> seconds of game time and runs the ticks it completes; returns how many.</summary>
        public int Advance(float dt)
        {
            var run = _run();
            if (run == null || !Ticks(run.Phase))
            {
                _pending = 0;
                return 0;
            }
            _pending += dt;
            int ticks = 0;
            while (_pending >= _step && Ticks(run.Phase))
            {
                if (ticks == MaxTicksPerFrame)
                {
                    _pending = 0;
                    break;
                }
                _tick();
                _pending -= _step;
                ticks++;
            }
            if (!Ticks(run.Phase)) _pending = 0;
            return ticks;
        }
    }
}
