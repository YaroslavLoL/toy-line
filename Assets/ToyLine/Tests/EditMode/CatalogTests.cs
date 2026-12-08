using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    public class CatalogTests
    {
        [Test]
        public void ShippedPartsLoad()
        {
            var cat = TestData.Catalog;
            Assert.AreEqual(12, cat.All.Count);
            foreach (var family in Families.All)
            {
                Assert.AreEqual(1, cat.All.Count(p => p.Family == family && p.Slot == Slot.Head), family + " heads");
                Assert.AreEqual(1, cat.All.Count(p => p.Family == family && p.Slot == Slot.Body), family + " bodies");
                Assert.AreEqual(2, cat.All.Count(p => p.Family == family && p.Slot == Slot.Tool), family + " tools");
            }
            Assert.AreEqual("saw", cat.Get("saw").SpriteId, "spriteId defaults to id");
            Assert.AreEqual(Behavior.Guard, cat.Get("bear_head").Behavior);
            Assert.AreEqual(ToolKind.Aura, cat.Get("drum").Kind);
        }

        [Test]
        public void ShippedBalanceLoads()
        {
            var cfg = TestData.Config;
            Assert.AreEqual(12, cfg.Rounds);
            Assert.AreEqual(3, cfg.ToyLimitAt(1));
            Assert.AreEqual(3, cfg.ToyLimitAt(3));
            Assert.AreEqual(4, cfg.ToyLimitAt(4));
            Assert.AreEqual(6, cfg.ToyLimitAt(12));
            CollectionAssert.AreEqual(new[] { 60, 35, 5 }, cfg.StarWeightsAt(8));
            Assert.AreEqual(10, cfg.SpawnIntervalTicks(4));
            Assert.AreEqual(10, cfg.ArmyBudget(1, 1));
            Assert.AreEqual(65, cfg.ArmyBudget(12, 1));
            Assert.AreEqual(280, cfg.ArmyBudget(12, 4), "65 × 4.3 = 279.5");
            Assert.AreEqual("jack_in_the_box", cfg.BossFor(6).Id);
            Assert.AreEqual("tin_general", cfg.BossFor(12).Id);
            Assert.IsNull(cfg.BossFor(5));
        }

        [Test]
        public void UnknownPartThrows()
        {
            Assert.Throws<KeyNotFoundException>(() => TestData.Catalog.Get("laser"));
        }

        private static List<PartDef> ValidSet()
        {
            var list = new List<PartDef>();
            foreach (var f in Families.All)
            {
                list.Add(new PartDef { Id = f + "_h", Name = "H", Family = f, Slot = Slot.Head, Behavior = Behavior.Brawler });
                list.Add(new PartDef { Id = f + "_b", Name = "B", Family = f, Slot = Slot.Body, Hp = 10, MoveTicks = 10 });
                list.Add(new PartDef { Id = f + "_t", Name = "T", Family = f, Slot = Slot.Tool, Kind = ToolKind.Attack, Damage = 1, Range = 1, Interval = 10 });
            }
            return list;
        }

        [Test]
        public void ValidSetHasNoErrors()
        {
            CollectionAssert.IsEmpty(PartCatalog.Validate(ValidSet()));
        }

        [Test]
        public void DuplicateIdIsReported()
        {
            var parts = ValidSet();
            parts[1].Id = parts[0].Id;
            StringAssert.Contains("duplicate id", string.Join("; ", PartCatalog.Validate(parts)));
        }

        [Test]
        public void HeadWithoutBehaviorIsReported()
        {
            var parts = ValidSet();
            parts[0].Behavior = Behavior.None;
            StringAssert.Contains("needs a behavior", string.Join("; ", PartCatalog.Validate(parts)));
        }

        [Test]
        public void BodyWithToolFieldsIsReported()
        {
            var parts = ValidSet();
            parts[1].Damage = 3;
            StringAssert.Contains("a body may only set", string.Join("; ", PartCatalog.Validate(parts)));
        }

        [Test]
        public void HealToolWithDamageIsReported()
        {
            var parts = ValidSet();
            parts[2].Kind = ToolKind.Heal;
            parts[2].Heal = 5;
            StringAssert.Contains("a heal tool needs heal > 0 and no damage", string.Join("; ", PartCatalog.Validate(parts)));
        }

        [Test]
        public void FamilyWithoutToolIsReported()
        {
            var parts = ValidSet().Where(p => !(p.Family == Family.Wood && p.Slot == Slot.Tool)).ToList();
            CollectionAssert.Contains(PartCatalog.Validate(parts), "Wood has no Tool");
        }

        [Test]
        public void UnknownJsonFieldIsRejected()
        {
            Assert.Throws<Newtonsoft.Json.JsonSerializationException>(() =>
                PartCatalog.FromJson("{\"parts\":[{\"id\":\"x\",\"name\":\"X\",\"slot\":\"Head\",\"behavior\":\"Brawler\",\"speed\":3}]}"));
        }

        [Test]
        public void BrokenCatalogThrowsFormatException()
        {
            var ex = Assert.Throws<FormatException>(() =>
                PartCatalog.FromJson("{\"parts\":[{\"id\":\"x\",\"name\":\"X\",\"family\":\"Tin\",\"slot\":\"Head\"}]}"));
            StringAssert.Contains("needs a behavior", ex.Message);
        }

        [Test]
        public void BalanceValidationListsProblems()
        {
            var cfg = TestData.NewConfig();
            cfg.Belt.SpawnIntervalTicks = new[] { 24, 16 };
            cfg.ToyLimit[0].FromRound = 2;
            var errors = cfg.Validate();
            CollectionAssert.Contains(errors, "belt.spawnIntervalTicks needs one entry per player count");
            CollectionAssert.Contains(errors, "toyLimit must start at round 1");
        }
    }
}
