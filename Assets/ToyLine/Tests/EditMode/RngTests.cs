using System.Collections.Generic;
using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    public class RngTests
    {
        [Test]
        public void SameSeedGivesSameSequence()
        {
            var a = new Rng(12345);
            var b = new Rng(12345);
            for (int i = 0; i < 1000; i++) Assert.AreEqual(a.NextUInt(), b.NextUInt());
        }

        [Test]
        public void DifferentSeedsDiverge()
        {
            var a = new Rng(1);
            var b = new Rng(2);
            int same = 0;
            for (int i = 0; i < 1000; i++) if (a.NextUInt() == b.NextUInt()) same++;
            Assert.Less(same, 5);
        }

        [Test]
        public void RangesStayInBounds()
        {
            var rng = new Rng(7);
            for (int i = 0; i < 100000; i++)
            {
                int n = rng.Range(-3, 4);
                Assert.IsTrue(n >= -3 && n < 4);
            }
            Assert.AreEqual(5, rng.Range(5, 5));
        }

        [Test]
        public void PercentMatchesProbability()
        {
            var rng = new Rng(3);
            int hits = 0;
            const int n = 100000;
            for (int i = 0; i < n; i++) if (rng.Percent(30)) hits++;
            Assert.AreEqual(0.30, hits / (double)n, 0.01);
        }

        [Test]
        public void WeightedMatchesWeights()
        {
            var rng = new Rng(99);
            var items = new List<int> { 0, 1, 2, 3 };
            var weights = new[] { 60, 28, 10, 2 };
            var counts = new int[4];
            const int n = 100000;
            for (int i = 0; i < n; i++) counts[rng.Weighted(items, x => weights[x])]++;
            for (int i = 0; i < 4; i++) Assert.AreEqual(weights[i] / 100.0, counts[i] / (double)n, 0.01, "bucket " + i);
        }

        [Test]
        public void WeightedNeverPicksZeroWeight()
        {
            var rng = new Rng(5);
            var items = new List<int> { 0, 1, 2 };
            for (int i = 0; i < 10000; i++) Assert.AreNotEqual(1, rng.Weighted(items, x => x == 1 ? 0 : 1));
        }

        [Test]
        public void DeriveIsStableAndKeySensitive()
        {
            Assert.AreEqual(Rng.Derive(42, 1, 2), Rng.Derive(42, 1, 2));
            Assert.AreNotEqual(Rng.Derive(42, 1, 2), Rng.Derive(42, 2, 1));
            Assert.AreNotEqual(Rng.Derive(42, 1), Rng.Derive(43, 1));
            // Golden values (same generator as Blind Lot): changing them changes every belt, army and battle.
            Assert.AreEqual(GoldenDerive42_1_2, Rng.Derive(42, 1, 2));
            Assert.AreEqual(GoldenFirstUInt7, new Rng(7).NextUInt());
        }

        internal const ulong GoldenDerive42_1_2 = 1179306159760349486UL;
        internal const uint GoldenFirstUInt7 = 957067436U;
    }
}
