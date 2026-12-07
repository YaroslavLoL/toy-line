using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using static ToyLine.Core.Tests.TestData;

namespace ToyLine.Core.Tests
{
    public class ArmyTests
    {
        private static Army Gen(int round, int players, ulong seed)
        {
            var rng = new Rng(seed);
            return ArmyGenerator.Generate(round, players, Config, Catalog, ref rng);
        }

        [Test]
        public void BudgetIsSpentExactly()
        {
            for (int players = 1; players <= 4; players++)
            {
                for (int round = 1; round <= Config.Rounds; round++)
                {
                    for (ulong seed = 1; seed <= 20; seed++)
                    {
                        var army = Gen(round, players, seed);
                        Assert.AreEqual(army.Budget, army.Spent, "round " + round + ", players " + players);
                        Assert.AreEqual(army.Spent, army.Toys.Sum(t => t.StarCost));
                    }
                }
            }
        }

        [Test]
        public void LimitsHold()
        {
            for (int players = 1; players <= 4; players++)
            {
                for (int round = 1; round <= Config.Rounds; round++)
                {
                    var army = Gen(round, players, (ulong)(round * 10 + players));
                    Assert.LessOrEqual(army.Toys.Count, Config.ToyLimitAt(round) * players);
                    Assert.IsTrue(army.Toys.All(t => t.Head.Stars <= 3 && t.Body.Stars <= 3 && t.Tool.Stars <= 3));
                    Assert.IsTrue(army.Toys.All(t => t.Head.Stars >= 1 && t.Body.Stars >= 1 && t.Tool.Stars >= 1));
                }
            }
        }

        [Test]
        public void RoundOneSoloIsAFewToysWithTheRestAsStars()
        {
            var army = Gen(1, 1, 3);
            int budget = Config.ArmyBudget(1, 1);
            Assert.AreEqual(budget, army.Budget);
            Assert.AreEqual(System.Math.Min(budget / 3, Config.ToyLimitAt(1)), army.Toys.Count, "★1 toys first, while 3 stars are left");
            Assert.AreEqual(budget, army.Toys.Sum(t => t.StarCost));
            Assert.IsNull(army.Boss);
        }

        [Test]
        public void SameSeedSameArmy()
        {
            for (ulong seed = 1; seed <= 30; seed++)
            {
                var a = Gen(9, 3, seed);
                var b = Gen(9, 3, seed);
                CollectionAssert.AreEqual(a.Toys.Select(t => t.ToString()), b.Toys.Select(t => t.ToString()));
                CollectionAssert.AreEqual(a.Units.Select(u => u.X + "," + u.Y), b.Units.Select(u => u.X + "," + u.Y));
            }
        }

        [Test]
        public void FamiliesAreBalanced()
        {
            var counts = new Dictionary<Family, int>();
            foreach (var f in Families.All) counts[f] = 0;
            for (ulong seed = 0; seed < 1000; seed++) counts[Gen(5, 1, seed).Primary]++;
            foreach (var f in Families.All) Assert.That(counts[f], Is.InRange(250, 420), f.ToString());
        }

        [Test]
        public void ArmiesLeanOnTheirFamilies()
        {
            int primaryParts = 0, parts = 0;
            for (ulong seed = 0; seed < 200; seed++)
            {
                var army = Gen(10, 2, seed);
                foreach (var t in army.Toys)
                {
                    foreach (var p in new[] { t.Head, t.Body, t.Tool })
                    {
                        parts++;
                        if (p.Def.Family == army.Primary) primaryParts++;
                    }
                }
            }
            // 70% primary + a third of the "any family" picks; secondary picks never land on the primary family.
            Assert.That(primaryParts / (double)parts, Is.InRange(0.70, 0.82));
        }

        [Test]
        public void BossRoundsBringTheBossAndASmallerEscort()
        {
            var jack = Gen(6, 2, 5);
            Assert.AreEqual("jack_in_the_box", jack.Boss.Id);
            Assert.AreEqual((Config.ArmyBudget(6, 2) * 50 + 50) / 100, jack.Budget);
            var bossUnit = jack.Units[0];
            Assert.AreEqual(ArmyGenerator.BossSourceId, bossUnit.SourceId);
            Assert.AreEqual(Config.Board.TeamColumns, bossUnit.X);
            Assert.AreEqual(3, bossUnit.Y);
            var boss = Config.BossFor(6);
            Assert.AreEqual((boss.Hp * Config.BossScalePercent(2) + 50) / 100, bossUnit.Stats.MaxHp, "boss HP × the 2-player boss scale");
            Assert.AreEqual((boss.Damage * Config.BossScalePercent(2) + 50) / 100, bossUnit.Stats.Damage, "boss damage × the 2-player boss scale");

            var general = Gen(12, 1, 5);
            Assert.AreEqual("tin_general", general.Boss.Id);
            Assert.AreEqual((Config.ArmyBudget(12, 1) * Config.BossFor(12).EscortBudgetPercent + 50) / 100, general.Budget);
            Assert.AreEqual(Config.BossFor(12).Hp, general.Units[0].Stats.MaxHp, "solo boss is unscaled");
        }

        [Test]
        public void FormationFillsTheEnemyHalfFrontFirst()
        {
            for (ulong seed = 1; seed <= 20; seed++)
            {
                var army = Gen(12, 4, seed);
                var cells = new HashSet<int>();
                foreach (var u in army.Units)
                {
                    Assert.That(u.X, Is.InRange(Config.Board.TeamColumns, Config.Board.Columns - 1));
                    Assert.That(u.Y, Is.InRange(0, Config.Board.Rows - 1));
                    Assert.IsTrue(cells.Add(u.X * 100 + u.Y), "two units on one cell");
                }
                var toys = army.Units.Where(u => u.Boss == null).ToList();
                for (int i = 1; i < toys.Count; i++)
                    Assert.LessOrEqual(ArmyGenerator.Role(toys[i - 1].Stats), ArmyGenerator.Role(toys[i].Stats), "guards and melee in front");
            }
        }

        [Test]
        public void ArmyFightsWithoutErrors()
        {
            for (ulong seed = 1; seed <= 10; seed++)
            {
                var army = Gen(12, 4, seed);
                var other = Gen(12, 4, seed + 100);
                // Mirror the other army onto the team half.
                var team = other.Units.Select(u => new BattleUnit
                {
                    Stats = u.Stats, X = Config.Board.Columns - 1 - u.X, Y = u.Y, SourceId = u.SourceId, Label = u.Label, Boss = u.Boss,
                }).ToList();
                var result = BattleSim.Run(team, army.Units, Config);
                Assert.Greater(result.Ticks, 0);
            }
        }
    }
}
