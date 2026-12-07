using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using NUnit.Framework;
using static ToyLine.Core.Tests.TestData;

namespace ToyLine.Core.Tests
{
    public class BattleTests
    {
        // Rule tests run on the frozen fixture data (TestData.RulesCatalog / RulesConfig): tuning the shipped
        // parts.json and balance.json must not change what they check.
        private static BalanceConfig Config { get { return TestData.RulesConfig; } }

        private static BalanceConfig NewConfig() { return TestData.NewRulesConfig(); }

        private static ToyBlueprint Toy(string head, string body, string tool, int headStars = 1, int bodyStars = 1, int toolStars = 1)
        {
            return TestData.RulesToy(head, body, tool, headStars, bodyStars, toolStars);
        }

        private static BattleUnit U(ToyBlueprint toy, int x, int y, int id = 0, SynergyLevels synergy = null, BalanceConfig cfg = null)
        {
            return BattleUnit.FromToy(toy, synergy ?? SynergyLevels.None, cfg ?? Config, x, y, id);
        }

        private static List<BattleUnit> L(params BattleUnit[] units) { return units.ToList(); }

        // Harmless and sturdy: a healer with no allies to heal never acts.
        private static ToyBlueprint Dummy() { return Toy("owl_head", "plush_belly", "wrench"); }

        [Test]
        public void SawKillsTinCanOnExactTick()
        {
            // Attacker: Tin head + Wood body + Saw → HP 30, damage 4, interval 10.
            // Target: Owl + Tin Can + Wrench (three families) → HP 40, armor 2, never attacks.
            // 4 − 2 = 2 per hit on ticks 0, 10, 20, … → the 20th hit, on tick 190, kills it.
            var result = BattleSim.Run(L(U(Toy("knight_helmet", "wood_block", "saw"), 5, 0)),
                                       L(U(Toy("owl_head", "tin_can", "wrench"), 6, 0)), Config);
            Assert.AreEqual(Side.Team, result.Winner);
            var attacks = result.Events.Where(e => e.Type == BattleEventType.Attack).ToList();
            Assert.AreEqual(20, attacks.Count);
            Assert.IsTrue(attacks.All(a => a.Amount == 2 && a.Unit == 0 && a.Target == 1));
            CollectionAssert.AreEqual(Enumerable.Range(0, 20).Select(i => i * 10), attacks.Select(a => a.Tick));
            var death = result.Events.Single(e => e.Type == BattleEventType.Death);
            Assert.AreEqual(190, death.Tick);
            Assert.AreEqual(1, death.Unit);
            Assert.AreEqual(191, result.Ticks);
            Assert.IsFalse(result.Timeout);
        }

        [Test]
        public void ArmorNeverTakesDamageBelowOne()
        {
            // Knight + Tin Can + Wrench: Tin toy, armor 2 + 2 = 4 against Saw damage 4.
            var result = BattleSim.Run(L(U(Toy("knight_helmet", "wood_block", "saw"), 5, 0)),
                                       L(U(Toy("knight_helmet", "tin_can", "wrench"), 6, 0)), Config);
            var first = result.Events.First(e => e.Type == BattleEventType.Attack);
            Assert.AreEqual(1, first.Amount);
        }

        [Test]
        public void UnitsWalkTowardsEachOther()
        {
            // Wood Block moves a cell every 8 ticks; two units 11 columns apart.
            var sim = new BattleSim(L(U(Toy("knight_helmet", "wood_block", "saw"), 0, 0)),
                                    L(U(Dummy(), 11, 0)), Config);
            for (int i = 0; i < 8; i++) sim.Step();
            var move = sim.Events.Single(e => e.Type == BattleEventType.Move && e.Unit == 0);
            Assert.AreEqual(7, move.Tick, "8th tick of waiting");
            Assert.AreEqual(1, move.X);
            Assert.AreEqual(0, move.Y);
        }

        [Test]
        public void GuardTauntsNearbyEnemies()
        {
            // Enemy brawler next to a plain toy, but a team Guard is 2 cells away: the brawler must take the Guard.
            var plain = U(Toy("knight_helmet", "tin_can", "saw"), 5, 0, 1);
            var guard = U(Toy("bear_head", "plush_belly", "cork_popper"), 5, 2, 2);
            var brawler = U(Toy("knight_helmet", "wood_block", "saw"), 6, 0);
            var sim = new BattleSim(L(plain, guard), L(brawler), Config);
            sim.Step();
            var b = sim.Units.Single(u => u.Side == Side.Enemy);
            var g = sim.Units.Single(u => u.SourceId == 2);
            Assert.AreEqual(g.Id, b.Target);
        }

        [Test]
        public void GuardOutOfRangeDoesNotTaunt()
        {
            var plain = U(Toy("knight_helmet", "tin_can", "saw"), 5, 0, 1);
            var guard = U(Toy("bear_head", "plush_belly", "cork_popper"), 2, 5, 2);
            var brawler = U(Toy("knight_helmet", "wood_block", "saw"), 6, 0);
            var sim = new BattleSim(L(plain, guard), L(brawler), Config);
            sim.Step();
            var b = sim.Units.Single(u => u.Side == Side.Enemy);
            Assert.AreEqual(sim.Units.Single(u => u.SourceId == 1).Id, b.Target);
        }

        [Test]
        public void SniperShootsTheWeakest()
        {
            // Slingshot (range 4) at (5,0); a 60-HP dummy at (6,0) and a 30-HP Wood Block at (8,1).
            var sniper = U(Toy("owl_head", "wood_block", "slingshot"), 5, 0);
            var tough = U(Dummy(), 6, 0, 0);
            var weak = U(Toy("owl_head", "wood_block", "wrench"), 8, 1, 1);
            var result = BattleSim.Run(L(sniper), L(tough, weak), Config);
            var first = result.Events.First(e => e.Type == BattleEventType.Attack && e.Unit == 0);
            Assert.AreEqual(result.Units.Single(u => u.Side == Side.Enemy && u.SourceId == 1).Id, first.Target);
        }

        [Test]
        public void WrenchHealsAHurtAllyButNeverItself()
        {
            var front = U(Toy("knight_helmet", "plush_belly", "saw"), 5, 0, 1);
            var medic = U(Toy("owl_head", "plush_belly", "wrench"), 4, 1, 2); // not a Guard, so the enemy hits the front toy
            var enemy = U(Toy("knight_helmet", "wood_block", "hammer"), 6, 0);
            var result = BattleSim.Run(L(front, medic), L(enemy), Config);
            var heals = result.Events.Where(e => e.Type == BattleEventType.Heal).ToList();
            Assert.IsNotEmpty(heals);
            int medicId = result.Units.Single(u => u.SourceId == 2 && u.Side == Side.Team).Id;
            int frontId = result.Units.Single(u => u.SourceId == 1 && u.Side == Side.Team).Id;
            Assert.IsTrue(heals.All(h => h.Unit == medicId && h.Target == frontId));
            Assert.IsTrue(heals.All(h => h.Amount > 0 && h.Amount <= 6));
        }

        [Test]
        public void DrumAuraSpeedsUpNearbyAllies()
        {
            // Saw interval 10; with a Drum within 2 cells it is 8. Count the saw's hits in the first 100 ticks.
            Func<bool, int> hits = withDrum =>
            {
                var team = L(U(Toy("knight_helmet", "wood_block", "saw"), 5, 0, 1));
                if (withDrum) team.Add(U(Toy("owl_head", "plush_belly", "drum"), 3, 0, 2));
                var sim = new BattleSim(team, L(U(Toy("bear_head", "plush_belly", "wrench", 3, 3, 1), 6, 0)), Config);
                for (int t = 0; t < 100 && !sim.IsOver; t++) sim.Step();
                return sim.Events.Count(e => e.Type == BattleEventType.Attack && e.Unit == 0);
            };
            Assert.AreEqual(10, hits(false));
            Assert.AreEqual(13, hits(true), "ticks 0, 8, …, 96");
        }

        [Test]
        public void RegenRestoresHpEveryTwentyTicks()
        {
            // Plush Belly regenerates 1 HP per 20 ticks once hurt.
            var tank = U(Toy("bear_head", "plush_belly", "wrench"), 6, 0);
            var saw = U(Toy("knight_helmet", "wood_block", "saw"), 5, 0);
            var sim = new BattleSim(L(saw), L(tank), Config);
            for (int t = 0; t < 41; t++) sim.Step();
            var regens = sim.Events.Where(e => e.Type == BattleEventType.Regen).Select(e => e.Tick).ToList();
            CollectionAssert.AreEqual(new[] { 20, 40 }, regens);
        }

        [Test]
        public void TimeoutComparesHpAndDrawGoesToTheHouse()
        {
            var cfg = NewConfig();
            cfg.Battle.MaxTicks = 300;
            var result = BattleSim.Run(L(U(Dummy(), 0, 0, 0, null, cfg)), L(U(Dummy(), 11, 5, 0, null, cfg)), cfg);
            Assert.IsTrue(result.Timeout);
            Assert.AreEqual(300, result.Ticks);
            Assert.AreEqual(1000, result.TeamHpPerMille);
            Assert.AreEqual(1000, result.EnemyHpPerMille);
            Assert.AreEqual(Side.Enemy, result.Winner, "a draw is a loss");

            // A team that hurt the enemy wins on time.
            cfg.Battle.MaxTicks = 50;
            var hurt = BattleSim.Run(L(U(Toy("knight_helmet", "wood_block", "saw"), 5, 0, 0, null, cfg)),
                                     L(U(Toy("bear_head", "plush_belly", "wrench", 3, 3, 1), 6, 0, 0, null, cfg)), cfg);
            Assert.IsTrue(hurt.Timeout);
            Assert.AreEqual(Side.Team, hurt.Winner);
        }

        [Test]
        public void JackInTheBoxJumpsNextToTheFarthestToy()
        {
            var cfg = Config;
            var jack = BattleUnit.FromBoss(cfg.BossFor(6), 1, cfg, 11, 0, 0);
            var near = Static(5, 0, 1);
            var far = Static(0, 5, 2);
            var sim = new BattleSim(L(near, far), L(jack), cfg);
            for (int t = 0; t <= 100; t++) sim.Step();
            var jump = sim.Events.Single(e => e.Type == BattleEventType.Teleport);
            Assert.AreEqual(100, jump.Tick);
            Assert.AreEqual(0, jump.X, "W, NW, SW are off the board; N is (0,4)");
            Assert.AreEqual(4, jump.Y);
            Assert.AreEqual(sim.Units.Single(u => u.SourceId == 2 && u.Side == Side.Team).Id, jump.Target);
        }

        /// <summary>A unit that never moves and never hurts anyone, to pin down geometry.</summary>
        private static BattleUnit Static(int x, int y, int id)
        {
            var stats = new UnitStats { MaxHp = 500, MoveTicks = 1000000, Kind = ToolKind.Heal, Heal = 1, Range = 1, Interval = 10, Behavior = Behavior.Brawler };
            return new BattleUnit { Stats = stats, X = x, Y = y, SourceId = id, Label = "static" };
        }

        [Test]
        public void BossHpScalesWithPlayers()
        {
            var cfg = Config;
            Assert.AreEqual(400, BattleUnit.FromBoss(cfg.BossFor(6), 1, cfg, 11, 0, 0).Stats.MaxHp);
            Assert.AreEqual(1360, BattleUnit.FromBoss(cfg.BossFor(6), 4, cfg, 11, 0, 0).Stats.MaxHp);
        }

        [Test]
        public void TinGeneralSpeedsUpItsArmy()
        {
            var cfg = Config;
            Func<bool, int> hits = withGeneral =>
            {
                var enemies = L(U(Toy("knight_helmet", "wood_block", "saw"), 6, 0, 0));
                if (withGeneral) enemies.Add(BattleUnit.FromBoss(cfg.BossFor(12), 1, cfg, 11, 5, 1));
                var sim = new BattleSim(L(U(Toy("bear_head", "plush_belly", "wrench", 3, 3, 1), 5, 0)), enemies, cfg);
                for (int t = 0; t < 100 && !sim.IsOver; t++) sim.Step();
                int sawId = sim.Units.Single(u => u.Side == Side.Enemy && u.SourceId == 0).Id;
                return sim.Events.Count(e => e.Type == BattleEventType.Attack && e.Unit == sawId);
            };
            Assert.AreEqual(10, hits(false));
            Assert.AreEqual(13, hits(true));
        }

        [Test]
        public void EmptySidesEndAtOnce()
        {
            Assert.AreEqual(Side.Enemy, BattleSim.Run(L(), L(U(Dummy(), 6, 0)), Config).Winner);
            Assert.AreEqual(Side.Team, BattleSim.Run(L(U(Dummy(), 5, 0)), L(), Config).Winner);
            Assert.AreEqual(0, BattleSim.Run(L(), L(), Config).Ticks);
        }

        [Test]
        public void OverlappingUnitsAreRejected()
        {
            Assert.Throws<ArgumentException>(() => new BattleSim(L(U(Dummy(), 5, 0), U(Dummy(), 5, 0, 1)), L(), Config));
            Assert.Throws<ArgumentException>(() => new BattleSim(L(U(Dummy(), 12, 0)), L(), Config));
        }

        // ------------------------------------------------------------------ determinism and speed

        /// <summary>Random full-board fights from the 12 shipped parts with random stars.</summary>
        public static (List<BattleUnit> team, List<BattleUnit> enemies) RandomFight(ulong seed, int perSide)
        {
            var rng = new Rng(seed);
            var cat = Catalog;
            var heads = cat.Of(Slot.Head).ToList();
            var bodies = cat.Of(Slot.Body).ToList();
            var tools = cat.Of(Slot.Tool).ToList();
            Func<ToyBlueprint> toy = () => new ToyBlueprint(
                new PartStack(heads[rng.Range(0, heads.Count)], rng.Range(1, 4)),
                new PartStack(bodies[rng.Range(0, bodies.Count)], rng.Range(1, 4)),
                new PartStack(tools[rng.Range(0, tools.Count)], rng.Range(1, 4)));
            var teamToys = Enumerable.Range(0, perSide).Select(_ => toy()).ToList();
            var enemyToys = Enumerable.Range(0, perSide).Select(_ => toy()).ToList();
            var teamSyn = SynergyLevels.Of(teamToys, Config.Synergy);
            var enemySyn = SynergyLevels.Of(enemyToys, Config.Synergy);
            var team = new List<BattleUnit>();
            var enemies = new List<BattleUnit>();
            for (int i = 0; i < perSide; i++)
            {
                team.Add(BattleUnit.FromToy(teamToys[i], teamSyn, Config, 5 - i / 6, i % 6, i));
                enemies.Add(BattleUnit.FromToy(enemyToys[i], enemySyn, Config, 6 + i / 6, i % 6, i));
            }
            return (team, enemies);
        }

        [Test]
        public void SameInputSameBattle()
        {
            for (ulong seed = 1; seed <= 50; seed++)
            {
                var a = RandomFight(seed, 12);
                var b = RandomFight(seed, 12);
                var ra = BattleSim.Run(a.team, a.enemies, Config);
                var rb = BattleSim.Run(b.team, b.enemies, Config);
                Assert.AreEqual(ra.Checksum, rb.Checksum, "seed " + seed);
                Assert.AreEqual(ra.Events.Count, rb.Events.Count);
                CollectionAssert.AreEqual(ra.Events.Select(e => e.ToString()), rb.Events.Select(e => e.ToString()));
            }
        }

        [Test]
        public void StepByStepEqualsRun()
        {
            var a = RandomFight(7, 18);
            var b = RandomFight(7, 18);
            var whole = BattleSim.Run(a.team, a.enemies, Config);
            var sim = new BattleSim(b.team, b.enemies, Config);
            while (!sim.IsOver) sim.Step();
            Assert.AreEqual(whole.Checksum, sim.Result.Checksum);
        }

        [Test]
        public void DifferentFightsDifferentChecksums()
        {
            var seen = new HashSet<ulong>();
            for (ulong seed = 1; seed <= 30; seed++)
            {
                var f = RandomFight(seed, 6);
                seen.Add(BattleSim.Run(f.team, f.enemies, Config).Checksum);
            }
            Assert.Greater(seen.Count, 25);
        }

        [Test]
        public void FullBoardBattleIsFast()
        {
            // Brief §9: < 2 ms in Release. Debug builds and Unity's Mono are slower, so the test allows 20 ms;
            // `dotnet run -c Release --project dotnet/ToyLine.Cli -- bench` reports the real number.
            var times = new List<double>();
            for (int i = 0; i < 30; i++)
            {
                var f = RandomFight((ulong)(1000 + i), 24);
                var sw = Stopwatch.StartNew();
                BattleSim.Run(f.team, f.enemies, Config);
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();
            Assert.Less(times[times.Count / 2], 20.0);
        }
    }
}
