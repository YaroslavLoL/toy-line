using System.Collections.Generic;
using NUnit.Framework;
using static ToyLine.Core.Tests.TestData;

namespace ToyLine.Core.Tests
{
    public class ToyStatsTests
    {
        // Rule tests run on the frozen fixture data (TestData.RulesCatalog / RulesConfig): tuning the shipped
        // parts.json and balance.json must not change what they check.
        private static BalanceConfig Config { get { return TestData.RulesConfig; } }

        private static BalanceConfig NewConfig() { return TestData.NewRulesConfig(); }

        private static ToyBlueprint Toy(string head, string body, string tool, int headStars = 1, int bodyStars = 1, int toolStars = 1)
        {
            return TestData.RulesToy(head, body, tool, headStars, bodyStars, toolStars);
        }

        [Test]
        public void StarsScaleRoundsHalfUp()
        {
            Assert.AreEqual(40, Stars.Scale(40, 1));
            Assert.AreEqual(60, Stars.Scale(40, 2));
            Assert.AreEqual(90, Stars.Scale(40, 3));
            Assert.AreEqual(5, Stars.Scale(5, 1));
            Assert.AreEqual(8, Stars.Scale(5, 2), "7.5 → 8");
            Assert.AreEqual(11, Stars.Scale(5, 3), "11.25 → 11");
            Assert.AreEqual(5, Stars.Scale(2, 3), "4.5 → 5");
            Assert.AreEqual(0, Stars.Scale(0, 3));
            Assert.Throws<System.ArgumentOutOfRangeException>(() => Stars.Scale(5, 4));
        }

        [Test]
        public void ToyFamilyNeedsTwoParts()
        {
            Assert.AreEqual(Family.Tin, Toy("knight_helmet", "tin_can", "saw").Family);
            Assert.IsTrue(Toy("knight_helmet", "tin_can", "saw").IsFullSet);
            Assert.AreEqual(Family.Plush, Toy("knight_helmet", "plush_belly", "cork_popper").Family);
            Assert.IsFalse(Toy("knight_helmet", "plush_belly", "cork_popper").IsFullSet);
            Assert.IsNull(Toy("knight_helmet", "plush_belly", "slingshot").Family);
            Assert.AreEqual(5, Toy("knight_helmet", "plush_belly", "slingshot", 2, 1, 2).StarCost);
        }

        [Test]
        public void TinKnightWithSaw()
        {
            // Full Tin set, no synergy: HP 40 × 1.2 = 48, armor 2 (can) + 2 (helmet) = 4.
            var s = UnitStats.From(Toy("knight_helmet", "tin_can", "saw"), SynergyLevels.None, Config);
            Assert.AreEqual(48, s.MaxHp);
            Assert.AreEqual(4, s.Armor);
            Assert.AreEqual(4, s.Damage);
            Assert.AreEqual(1, s.Range);
            Assert.AreEqual(10, s.Interval);
            Assert.AreEqual(14, s.MoveTicks);
            Assert.AreEqual(0, s.Regen);
            Assert.AreEqual(Behavior.Brawler, s.Behavior);
            Assert.AreEqual(ToolKind.Attack, s.Kind);
        }

        [Test]
        public void PlushHealerWithStarsAndSynergy()
        {
            // Bear ★2 + Belly ★1 + Wrench ★3, Plush level 1:
            // HP (60 + 15) × 1.2 = 90; heal 6 × 2.25 = 13.5 → 14; regen 1 + 1; a healer has no damage.
            var toy = Toy("bear_head", "plush_belly", "wrench", 2, 1, 3);
            var synergy = SynergyLevels.Of(new[] { toy, Toy("bear_head", "plush_belly", "cork_popper") }, Config.Synergy);
            Assert.AreEqual(1, synergy.Level(Family.Plush));
            var s = UnitStats.From(toy, synergy, Config);
            Assert.AreEqual(90, s.MaxHp);
            Assert.AreEqual(0, s.Armor);
            Assert.AreEqual(0, s.Damage);
            Assert.AreEqual(14, s.Heal);
            Assert.AreEqual(2, s.Range);
            Assert.AreEqual(2, s.Regen);
            Assert.AreEqual(Behavior.Guard, s.Behavior);
            Assert.AreEqual(ToolKind.Heal, s.Kind);
        }

        [Test]
        public void WoodSniperWithLevelTwo()
        {
            // Owl + Wood Block ★2 + Slingshot, Wood level 2 (4 Wood toys): HP 45 × 1.2 = 54,
            // damage 6 + 1 = 7, interval 24 × 0.7 = 16.8 → 16.
            var toy = Toy("owl_head", "wood_block", "slingshot", 1, 2, 1);
            var team = new List<ToyBlueprint> { toy };
            for (int i = 0; i < 3; i++) team.Add(Toy("owl_head", "wood_block", "drum"));
            var synergy = SynergyLevels.Of(team, Config.Synergy);
            Assert.AreEqual(2, synergy.Level(Family.Wood));
            Assert.AreEqual(4, synergy.Count(Family.Wood));
            var s = UnitStats.From(toy, synergy, Config);
            Assert.AreEqual(54, s.MaxHp);
            Assert.AreEqual(7, s.Damage);
            Assert.AreEqual(4, s.Range);
            Assert.AreEqual(16, s.Interval);
            Assert.AreEqual(8, s.MoveTicks);
            Assert.AreEqual(Behavior.Sniper, s.Behavior);
        }

        [Test]
        public void TinSynergyAddsArmorOnlyToTinToys()
        {
            var tin1 = Toy("knight_helmet", "tin_can", "hammer");
            var tin2 = Toy("bear_head", "tin_can", "saw");
            var plush = Toy("bear_head", "plush_belly", "saw");
            var synergy = SynergyLevels.Of(new[] { tin1, tin2, plush }, Config.Synergy);
            Assert.AreEqual(1, synergy.Level(Family.Tin));
            Assert.AreEqual(0, synergy.Level(Family.Plush));
            Assert.AreEqual(4 + 2, UnitStats.From(tin1, synergy, Config).Armor);
            Assert.AreEqual(2 + 2, UnitStats.From(tin2, synergy, Config).Armor);
            Assert.AreEqual(0, UnitStats.From(plush, synergy, Config).Armor);
        }

        [Test]
        public void MixedToyDoesNotCountForSynergy()
        {
            var tin = Toy("knight_helmet", "tin_can", "saw");
            var mixed = Toy("knight_helmet", "plush_belly", "slingshot");
            var synergy = SynergyLevels.Of(new[] { tin, mixed }, Config.Synergy);
            Assert.AreEqual(1, synergy.Count(Family.Tin));
            Assert.AreEqual(0, synergy.Level(Family.Tin));
        }

        [Test]
        public void SynergyLevelsFollowThresholds()
        {
            var team = new List<ToyBlueprint>();
            int[] expected = { 0, 0, 1, 1, 2, 2, 3, 3 };
            for (int n = 0; n < expected.Length; n++)
            {
                Assert.AreEqual(expected[n], SynergyLevels.Of(team, Config.Synergy).Level(Family.Tin), n + " toys");
                team.Add(Toy("knight_helmet", "tin_can", "saw"));
            }
        }

        [Test]
        public void IntervalNeverBelowMinimum()
        {
            var cfg = NewConfig();
            cfg.Synergy.WoodIntervalPercent = new[] { 99, 99, 99 };
            var toy = Toy("owl_head", "wood_block", "drum");
            var synergy = SynergyLevels.Of(new[] { toy, toy }, cfg.Synergy);
            Assert.AreEqual(cfg.Battle.MinInterval, UnitStats.From(toy, synergy, cfg).Interval);
        }
    }
}
