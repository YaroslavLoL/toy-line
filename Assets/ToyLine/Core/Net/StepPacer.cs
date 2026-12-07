using System;

namespace ToyLine.Core.Net
{
    /// <summary>
    /// The client's clock for applying the host's steps: a small jitter buffer. Steps are played at the run's tick rate
    /// once <see cref="TargetBuffer"/> of them have arrived (100 ms at 20 ticks/s); when more than
    /// <see cref="CatchUpAbove"/> are waiting it plays ×<see cref="CatchUpRate"/> until it is back, when none are left it
    /// waits for the buffer to fill again. A long hitch (more than <see cref="JumpAbove"/> waiting) is skipped at once.
    /// </summary>
    public sealed class StepPacer
    {
        public const int TargetBuffer = 2;
        public const int CatchUpAbove = 6;
        public const double CatchUpRate = 1.25;
        public const int JumpAbove = 40;

        private readonly double _tick;
        private double _pending;
        private bool _waiting = true;

        public StepPacer(int ticksPerSecond)
        {
            if (ticksPerSecond < 1) throw new ArgumentOutOfRangeException("ticksPerSecond");
            _tick = 1.0 / ticksPerSecond;
        }

        /// <summary>Waiting for the buffer to fill (start of a Build, or after it ran dry).</summary>
        public bool Waiting { get { return _waiting; } }

        /// <summary>How far into the next step the clock is (0..1), for drawing the belt between ticks.</summary>
        public float Fraction { get { return _waiting ? 0f : (float)Math.Min(1.0, _pending / _tick); } }

        /// <summary>
        /// Adds <paramref name="dt"/> seconds of game time with <paramref name="buffered"/> steps waiting; returns how
        /// many to apply now (never more than are waiting).
        /// </summary>
        public int Advance(double dt, int buffered)
        {
            if (buffered <= 0)
            {
                _waiting = true;
                _pending = 0;
                return 0;
            }
            if (buffered > JumpAbove)
            {
                _waiting = false;
                _pending = 0;
                return buffered - TargetBuffer;
            }
            if (_waiting)
            {
                if (buffered < TargetBuffer) return 0;
                _waiting = false;
                _pending = 0;
            }
            _pending += dt * (buffered > CatchUpAbove ? CatchUpRate : 1.0);
            int steps = (int)Math.Floor(_pending / _tick);
            if (steps <= 0) return 0;
            if (steps >= buffered)
            {
                // Played everything there is: the next step is not here yet, start it from zero when it comes.
                steps = buffered;
                _pending = 0;
                return steps;
            }
            _pending -= steps * _tick;
            return steps;
        }

        /// <summary>A new Build or a resync: wait for the buffer again.</summary>
        public void Reset()
        {
            _waiting = true;
            _pending = 0;
        }
    }
}
