using System;
using System.Collections.Generic;

namespace ToyLine.Core
{
    /// <summary>
    /// Deterministic PCG32 generator (copied from Blind Lot). A struct: pass it by <c>ref</c>, never copy it by accident.
    /// Integer-only on purpose: the belt, the armies and the battle must be bit-identical on every machine in an online
    /// game, so Core has no float helpers. Never use System.Random or UnityEngine.Random in Core.
    /// </summary>
    public struct Rng
    {
        private const ulong Multiplier = 6364136223846793005UL;
        private ulong _state;
        private ulong _inc;

        public Rng(ulong seed)
        {
            _state = 0UL;
            _inc = (SplitMix64(seed) << 1) | 1UL;
            NextUInt();
            _state += seed;
            NextUInt();
        }

        /// <summary>The generator's internal state, so a run snapshot can store it (<see cref="FromState"/>).</summary>
        public ulong State { get { return _state; } }
        public ulong Increment { get { return _inc; } }

        /// <summary>A generator that continues exactly where the one with this <see cref="State"/> and <see cref="Increment"/> was.</summary>
        public static Rng FromState(ulong state, ulong increment)
        {
            var rng = new Rng();
            rng._state = state;
            rng._inc = increment;
            return rng;
        }

        public uint NextUInt()
        {
            ulong old = _state;
            _state = unchecked(old * Multiplier + _inc);
            uint xorShifted = (uint)(((old >> 18) ^ old) >> 27);
            int rot = (int)(old >> 59);
            return (xorShifted >> rot) | (xorShifted << ((-rot) & 31));
        }

        /// <summary>Uniform int in [minInclusive, maxExclusive). Unbiased (rejection sampling).</summary>
        public int Range(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            uint bound = (uint)(maxExclusive - minInclusive);
            uint threshold = unchecked((uint)(-(int)bound)) % bound;
            while (true)
            {
                uint r = NextUInt();
                if (r >= threshold) return minInclusive + (int)(r % bound);
            }
        }

        /// <summary>True with probability <paramref name="percent"/> / 100.</summary>
        public bool Percent(int percent)
        {
            return Range(0, 100) < percent;
        }

        /// <summary>Picks an element with probability proportional to its integer weight. Zero-weight elements are never picked.</summary>
        public T Weighted<T>(IReadOnlyList<T> items, Func<T, int> weight)
        {
            if (items == null || items.Count == 0) throw new ArgumentException("Empty list", nameof(items));
            long total = 0;
            for (int i = 0; i < items.Count; i++) total += Math.Max(0, weight(items[i]));
            if (total <= 0) throw new ArgumentException("All weights are zero", nameof(weight));
            if (total > int.MaxValue) throw new ArgumentException("Weights too large", nameof(weight));
            int r = Range(0, (int)total);
            int acc = 0;
            for (int i = 0; i < items.Count; i++)
            {
                int w = Math.Max(0, weight(items[i]));
                if (w <= 0) continue;
                acc += w;
                if (r < acc) return items[i];
            }
            throw new InvalidOperationException("Unreachable");
        }

        public void Shuffle<T>(IList<T> list)
        {
            for (int i = list.Count - 1; i > 0; i--)
            {
                int j = Range(0, i + 1);
                T tmp = list[i];
                list[i] = list[j];
                list[j] = tmp;
            }
        }

        /// <summary>Derives an independent child seed, e.g. Derive(runSeed, round, 0xBE17).</summary>
        public static ulong Derive(ulong seed, params int[] keys)
        {
            ulong h = SplitMix64(seed);
            if (keys != null)
            {
                for (int i = 0; i < keys.Length; i++)
                {
                    h = SplitMix64(h ^ unchecked((ulong)(uint)keys[i] * 0x9E3779B97F4A7C15UL + (ulong)i));
                }
            }
            return h;
        }

        public static ulong SplitMix64(ulong x)
        {
            unchecked
            {
                ulong z = x + 0x9E3779B97F4A7C15UL;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return z ^ (z >> 31);
            }
        }
    }
}
