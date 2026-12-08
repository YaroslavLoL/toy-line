namespace ToyLine.Core
{
    public enum Side { Team, Enemy }

    /// <summary>How a fight ended (<see cref="ArenaSim.Result"/>).</summary>
    public sealed class BattleResult
    {
        public Side Winner;
        /// <summary>Ticks simulated, the countdown included (the last one is <c>Ticks − 1</c>).</summary>
        public int Ticks;
        public bool Timeout;
        /// <summary>Remaining HP in per mille of the side's total maximum HP.</summary>
        public int TeamHpPerMille;
        public int EnemyHpPerMille;
        public int TeamAlive;
        public int EnemyAlive;
        public ulong Checksum;

        public bool TeamWon { get { return Winner == Side.Team; } }
    }

    /// <summary>FNV-1a 64 over 32-bit values: the checksums of fights and runs.</summary>
    public static class Hash
    {
        public const ulong Offset = 14695981039346656037UL;

        public static ulong Mix(ulong h, int value)
        {
            unchecked
            {
                uint v = (uint)value;
                for (int i = 0; i < 4; i++)
                {
                    h ^= (byte)(v >> (8 * i));
                    h *= 1099511628211UL;
                }
                return h;
            }
        }

        public static ulong Mix(ulong h, ulong value)
        {
            return Mix(Mix(h, (int)value), (int)(value >> 32));
        }
    }
}
