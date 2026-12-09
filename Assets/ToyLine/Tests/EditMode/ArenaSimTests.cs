using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    /// <summary>M1.5-A2: the arena fight in Core.</summary>
    public class ArenaSimTests
    {
        private static BalanceConfig Cfg { get { return TestData.Config; } }
        private static ArenaConfig A { get { return Cfg.Arena; } }

        private static ArenaLayout Open() { return new ArenaLayout { Id = "open" }; }

        private static ArenaLayout With(params Obstacle[] obstacles) { return new ArenaLayout { Id = "test", Obstacles = obstacles.ToList() }; }

        private static Obstacle Box(int x, int y, int w, int d) { return new Obstacle { Shape = ObstacleShape.Box, Look = ObstacleLook.Book, X = x, Y = y, W = w, D = d }; }

        private static ArenaUnit Hero(int owner, int x, int y, string tool = "saw", string body = "wood_block", string head = "knight_helmet")
        {
            return ArenaUnit.FromToy(TestData.Toy(head, body, tool), SynergyLevels.None, Cfg, owner, true, x, y, 100 + owner);
        }

        private static ArenaUnit Toy(int x, int y, string head, string body, string tool, int owner = 0)
        {
            return ArenaUnit.FromToy(TestData.Toy(head, body, tool), SynergyLevels.None, Cfg, owner, false, x, y, 200);
        }

        private static ArenaUnit Enemy(int x, int y, string head = "knight_helmet", string body = "tin_can", string tool = "saw")
        {
            return new ArenaUnit { Stats = UnitStats.From(TestData.Toy(head, body, tool), SynergyLevels.None, Cfg), X = x, Y = y, Label = "enemy" };
        }

        /// <summary>Stands still and never strikes: speed 0 (huge moveTicks), no damage.</summary>
        private static ArenaUnit Dummy(int x, int y, int hp = 1000, int owner = -1)
        {
            var stats = new UnitStats { MaxHp = hp, MoveTicks = 1000000, Kind = ToolKind.Attack, Range = 1, Interval = 10 };
            return new ArenaUnit { Stats = stats, X = x, Y = y, Owner = owner, Label = "dummy" };
        }

        private static ArenaSim Sim(ArenaLayout layout, IList<ArenaUnit> team, IList<ArenaUnit> enemies)
        {
            var sim = new ArenaSim(Cfg, layout, team, enemies);
            while (sim.InCountdown) sim.Step(null);
            return sim;
        }

        private static Intent Walk(int mx, int my) { return new Intent { MoveX = mx, MoveY = my, AimX = A.Width, AimY = A.Depth / 2 }; }

        private static void Steps(ArenaSim sim, int ticks, params Intent[] inputs)
        {
            for (int i = 0; i < ticks; i++) sim.Step(inputs);
        }

        private static int HeroSpeed(string body) { return A.SpeedScale / TestData.Catalog.Get(body).MoveTicks * Cfg.Hero.SpeedPercent / 100; }

        // ---------------------------------------------------------------- moving

        [Test]
        public void NobodyActsDuringTheCountdown()
        {
            var sim = new ArenaSim(Cfg, Open(), new[] { Hero(0, 2000, 4500) }, new[] { Dummy(14000, 4500) });
            for (int t = 0; t < A.CountdownTicks; t++)
            {
                Assert.IsTrue(sim.InCountdown);
                sim.Step(new[] { Walk(1000, 0) });
            }
            Assert.AreEqual(2000, sim.HeroOf(0).X);
            Assert.IsFalse(sim.InCountdown);
            sim.Step(new[] { Walk(1000, 0) });
            Assert.AreEqual(2000 + HeroSpeed("wood_block"), sim.HeroOf(0).X);
        }

        [Test]
        public void AHeroWalksAtItsBodysSpeed_DiagonalsNoFaster()
        {
            var sim = Sim(Open(), new[] { Hero(0, 2000, 4500), Hero(1, 2000, 2000, body: "tin_can") }, new[] { Dummy(14000, 8000) });
            int wood = HeroSpeed("wood_block"), tin = HeroSpeed("tin_can");
            Assert.AreEqual(187, wood, "1200 / 8 × 125%");
            Steps(sim, 20, Walk(1000, 0), Walk(1000, 1000));
            Assert.AreEqual(2000 + 20 * wood, sim.HeroOf(0).X);
            Assert.AreEqual(4500, sim.HeroOf(0).Y);
            int diagonal = 707 * tin / 1000;
            Assert.AreEqual(2000 + 20 * diagonal, sim.HeroOf(1).X);
            Assert.AreEqual(2000 + 20 * diagonal, sim.HeroOf(1).Y);
        }

        [Test]
        public void AnObstacleStopsAHero_AndTheArenaEdgeToo()
        {
            var box = Box(8000, 4500, 1000, 1000);
            var sim = Sim(With(box), new[] { Hero(0, 6000, 4500), Hero(1, 1000, 1000) }, new[] { Dummy(14000, 8000) });
            for (int t = 0; t < 100; t++)
            {
                sim.Step(new[] { Walk(1000, 0), Walk(-1000, -1000) });
                var h = sim.HeroOf(0);
                Assert.IsTrue(box.Clear(h.X, h.Y, h.Radius), "tick " + t + ": inside the box at " + h.X + "," + h.Y);
            }
            Assert.AreEqual(7500 - A.UnitRadius, sim.HeroOf(0).X, "against the box's left side");
            Assert.AreEqual(A.UnitRadius, sim.HeroOf(1).X, "against the left edge");
            Assert.AreEqual(A.UnitRadius, sim.HeroOf(1).Y, "against the near edge");
        }

        [Test]
        public void AHeroSlidesAlongAnObstacle()
        {
            var box = Box(8000, 4500, 1000, 4000);
            var sim = Sim(With(box), new[] { Hero(0, 7000, 4000) }, new[] { Dummy(14000, 8000) });
            Steps(sim, 15, Walk(707, 707));
            var h = sim.HeroOf(0);
            Assert.AreEqual(7500 - A.UnitRadius, h.X, "held against the side");
            Assert.Greater(h.Y, 4000 + 15 * 100, "still moving up along it");
        }

        [Test]
        public void OverlappingBodiesArePushedApart_ABossIsNotPushedByAToy()
        {
            var boss = Cfg.Bosses[0];
            var bossUnit = new ArenaUnit { Stats = new UnitStats { MaxHp = 999, MoveTicks = 1000000, Kind = ToolKind.Attack, Range = 1, Interval = 10 }, X = 12000, Y = 4500, Boss = boss, Label = "boss" };
            var sim = Sim(Open(), new[] { Dummy(5000, 4500, owner: 0), Dummy(5200, 4500, owner: 0), Dummy(11500, 4500, owner: 0) }, new[] { bossUnit, Dummy(14000, 8000) });
            sim.Step(null);
            // Ids alternate team and enemy: 0 and 2 are the two dummies on top of each other, 1 the boss, 4 the toy at it.
            var a = sim.Fighters[0];
            var b = sim.Fighters[2];
            Assert.AreEqual(4800, a.X, "half the overlap each");
            Assert.AreEqual(5400, b.X);
            Assert.AreEqual(12000, sim.Fighters[1].X, "the boss stays");
            Assert.AreEqual(12000 - A.BossRadius - A.UnitRadius, sim.Fighters[4].X, "the toy is pushed all the way");
        }

        // ---------------------------------------------------------------- tools

        [Test]
        public void ABlowHitsTheThreeNearestInFront_NotTheFourth_NorBehind()
        {
            var sim = Sim(Open(), new[] { Hero(0, 5000, 4500) },
                new[] { Dummy(5700, 4500), Dummy(5800, 3900), Dummy(5800, 5100), Dummy(6300, 4500), Dummy(4000, 4500) });
            var hp = sim.Fighters.Where(f => f.Side == Side.Enemy).ToDictionary(f => f.Id, f => f.Hp);
            sim.Step(new[] { new Intent { AimX = 9000, AimY = 4500, Attack = true } });
            var enemies = sim.Fighters.Where(f => f.Side == Side.Enemy).ToList();
            int saw = UnitStats.From(TestData.Toy("knight_helmet", "wood_block", "saw"), SynergyLevels.None, Cfg).Damage;
            Assert.AreEqual(hp[enemies[0].Id] - saw, enemies[0].Hp, "nearest in front");
            Assert.AreEqual(hp[enemies[1].Id] - saw, enemies[1].Hp);
            Assert.AreEqual(hp[enemies[2].Id] - saw, enemies[2].Hp);
            Assert.AreEqual(hp[enemies[3].Id], enemies[3].Hp, "the fourth in reach");
            Assert.AreEqual(hp[enemies[4].Id], enemies[4].Hp, "behind");
            Assert.AreEqual(5700 + A.Knockback, enemies[0].X, "knocked straight back");
            Assert.AreEqual(1, sim.Events.Count(e => e.Type == ArenaEventType.Swing));
            Assert.AreEqual(3, sim.Events.Count(e => e.Type == ArenaEventType.Hit));
        }

        [Test]
        public void ABlowWaitsForItsInterval_AndASwingAtNothingStillCostsIt()
        {
            var sim = Sim(Open(), new[] { Hero(0, 2000, 4500, tool: "hammer") }, new[] { Dummy(14000, 4500) });
            var hero = sim.HeroOf(0);
            sim.Step(new[] { new Intent { AimX = 9000, AimY = 4500, Attack = true } });
            Assert.AreEqual(hero.Stats.Interval, hero.Cooldown);
            Steps(sim, hero.Stats.Interval - 1, new Intent { AimX = 9000, AimY = 4500, Attack = true });
            Assert.AreEqual(1, sim.Events.Count(e => e.Type == ArenaEventType.Swing), "still recharging");
            sim.Step(new[] { new Intent { AimX = 9000, AimY = 4500, Attack = true } });
            Assert.AreEqual(2, sim.Events.Count(e => e.Type == ArenaEventType.Swing));
        }

        [Test]
        public void AShotHitsTheFirstEnemyOnItsWay()
        {
            var sim = Sim(Open(), new[] { Hero(0, 5000, 4500, tool: "slingshot") }, new[] { Dummy(7000, 4500), Dummy(8000, 4500) });
            sim.Step(new[] { new Intent { AimX = 9000, AimY = 4500, Attack = true } });
            Assert.AreEqual(1, sim.Projectiles.Count);
            Steps(sim, 10);
            Assert.AreEqual(0, sim.Projectiles.Count);
            var enemies = sim.Fighters.Where(f => f.Side == Side.Enemy).ToList();
            Assert.Less(enemies[0].Hp, 1000);
            Assert.AreEqual(1000, enemies[1].Hp);
        }

        [Test]
        public void AShotStopsAtAnObstacle_AndFliesOnlyItsRange()
        {
            var sim = Sim(With(Box(6500, 4500, 400, 2000)), new[] { Hero(0, 5000, 4500, tool: "slingshot"), Hero(1, 2000, 1000, tool: "slingshot") },
                new[] { Dummy(8000, 4500), Dummy(2000 + 4 * A.ProjectileRangePerCell + 1000, 1000) });
            sim.Step(new[] { new Intent { AimX = 9000, AimY = 4500, Attack = true }, new Intent { AimX = 15000, AimY = 1000, Attack = true } });
            Steps(sim, 20);
            Assert.AreEqual(0, sim.Projectiles.Count);
            Assert.IsTrue(sim.Fighters.Where(f => f.Side == Side.Enemy).All(f => f.Hp == 1000), "the box and the range stop them");
            Assert.AreEqual(2, sim.Events.Count(e => e.Type == ArenaEventType.Miss));
        }

        [Test]
        public void EnemyShotsAreSlowerThanTheTeams()
        {
            Assert.Less(A.EnemyProjectileSpeed, A.ProjectileSpeed);
            var sim = Sim(Open(), new[] { Dummy(2000, 4500, owner: 0) }, new[] { Enemy(2000 + 5000, 4500, "owl_head", "wood_block", "slingshot") });
            for (int t = 0; t < 40 && sim.Projectiles.Count == 0; t++) sim.Step(null);
            Assert.AreEqual(1, sim.Projectiles.Count, "the enemy shoots once in range");
            Assert.AreEqual(A.EnemyProjectileSpeed, sim.Projectiles[0].Speed);
        }

        [Test]
        public void AWrenchHealsTheHurtAllyNearestTheAim()
        {
            var sim = Sim(Open(), new[] { Hero(0, 3000, 4500, tool: "wrench"), Dummy(3800, 4500, owner: 0), Dummy(3000, 5300, owner: 0) }, new[] { Dummy(14000, 8000) });
            var near = sim.Fighters[2];
            var aimed = sim.Fighters[3];
            Assert.AreEqual(3000, aimed.X);
            sim.Damage(-1, near, 100, sim.Tick);
            sim.Damage(-1, aimed, 100, sim.Tick);
            sim.Step(new[] { new Intent { AimX = 3000, AimY = 5600, Attack = true } });
            int heal = UnitStats.From(TestData.Toy("knight_helmet", "wood_block", "wrench"), SynergyLevels.None, Cfg).Heal;
            Assert.AreEqual(900 + heal, aimed.Hp);
            Assert.AreEqual(900, near.Hp);
        }

        // ---------------------------------------------------------------- dash

        [Test]
        public void ADashIsThreeTimesAsFast_RechargesAndCannotBeHurt()
        {
            var sim = Sim(Open(), new[] { Hero(0, 3000, 4500) }, new[] { Dummy(14000, 8000) });
            var hero = sim.HeroOf(0);
            int speed = HeroSpeed("wood_block");
            var dash = new Intent { MoveX = 1000, AimX = 9000, AimY = 4500, Dash = true };
            sim.Step(new[] { dash });
            Assert.IsTrue(hero.Dashing);
            sim.Damage(-1, hero, 50, sim.Tick);
            Assert.AreEqual(hero.Stats.MaxHp, hero.Hp, "no damage while dashing");
            Steps(sim, A.DashTicks - 1, new Intent { AimX = 9000, AimY = 4500 });
            Assert.IsFalse(hero.Dashing);
            Assert.AreEqual(3000 + A.DashTicks * (speed * A.DashSpeedPercent / 100), hero.X);

            int x = hero.X;
            Steps(sim, A.DashCooldownTicks - A.DashTicks, new Intent { AimX = 9000, AimY = 4500, Dash = true });
            Assert.AreEqual(x, hero.X, "still recharging: no dash, and no walking");
            sim.Step(new[] { new Intent { AimX = 9000, AimY = 4500, Dash = true } });
            Assert.IsTrue(hero.Dashing, "standing still, a dash goes where the hero looks");
            Assert.Greater(hero.X, x);
        }

        [Test]
        public void ADashDoesNotGoThroughAThinWall()
        {
            // A ruler 400 thick: one dash step (561) from its edge would land past its middle.
            var ruler = Box(7000, 4500, 400, 3000);
            var sim = Sim(With(ruler), new[] { Hero(0, 6000, 4500) }, new[] { Dummy(14000, 8000) });
            var hero = sim.HeroOf(0);
            int stop = ruler.MinX - hero.Radius;
            sim.Step(new[] { new Intent { MoveX = 1000, AimX = 9000, AimY = 4500, Dash = true } });
            Assert.IsTrue(hero.Dashing);
            for (int t = 0; t < A.DashTicks + 5; t++)
            {
                Assert.LessOrEqual(hero.X, stop, "tick " + t + ": the hero stays on its side of the wall");
                sim.Step(new[] { new Intent { MoveX = 1000, AimX = 9000, AimY = 4500 } });
            }
            Assert.AreEqual(stop, hero.X, "it stops against the wall");
        }

        // ---------------------------------------------------------------- downed heroes

        [Test]
        public void ADownedHeroIsWoundUpByATeammateHoldingWind()
        {
            var sim = Sim(Open(), new[] { Hero(0, 3000, 4500), Hero(1, 3800, 4500) }, new[] { Dummy(14000, 8000) });
            var down = sim.HeroOf(0);
            sim.Damage(-1, down, 100000, sim.Tick);
            Assert.IsTrue(down.Down);
            Assert.IsTrue(down.Alive);
            Assert.AreEqual(0, down.Hp);

            var wind = new Intent { AimX = 3000, AimY = 4500, Wind = true };
            Steps(sim, 20, Intent.Idle, wind);
            Assert.AreEqual(20, down.WindProgress);
            sim.Step(new[] { Intent.Idle, Intent.Idle });
            Assert.AreEqual(0, down.WindProgress, "letting go starts it over");
            Steps(sim, A.WindTicks - 1, Intent.Idle, wind);
            Assert.IsTrue(down.Down);
            sim.Step(new[] { Intent.Idle, wind });
            Assert.IsFalse(down.Down);
            Assert.AreEqual(down.Stats.MaxHp * A.WindHpPercent / 100, down.Hp);
            Assert.AreEqual(1, sim.Events.Count(e => e.Type == ArenaEventType.Up && e.Unit == sim.HeroOf(1).Id));
        }

        [Test]
        public void ADownedHeroGetsUpByItself_AndEnemiesLeaveItAlone()
        {
            var sim = Sim(Open(), new[] { Hero(0, 3000, 4500), Hero(1, 3000, 1500) }, new[] { Dummy(4500, 4500) });
            var down = sim.HeroOf(0);
            sim.Damage(-1, down, 100000, sim.Tick);
            sim.Step(null);
            var enemy = sim.Fighters.First(f => f.Side == Side.Enemy);
            Assert.AreEqual(sim.HeroOf(1).Id, enemy.Target, "goes for the standing hero");
            Steps(sim, A.SelfWindTicks - 2);
            Assert.IsTrue(down.Down);
            sim.Step(null);
            Assert.IsFalse(down.Down);
            Assert.AreEqual(down.Stats.MaxHp * A.SelfWindHpPercent / 100, down.Hp);
        }

        // ---------------------------------------------------------------- bosses

        [Test]
        public void ABossHitsHarderAndLastsLongerWithMorePlayers()
        {
            var jack = Cfg.BossFor(6);
            int lastHp = 0;
            for (int p = 1; p <= Cfg.MaxPlayers; p++)
            {
                var u = ArenaUnit.FromBoss(jack, p, Cfg, 12000, 4500, ArmyGenerator.BossSourceId);
                Assert.AreEqual((jack.Hp * Cfg.BossScalePercent(p) + 50) / 100, u.Stats.MaxHp);
                Assert.AreEqual((jack.Damage * Cfg.BossScalePercent(p) + 50) / 100, u.Stats.Damage);
                Assert.Greater(u.Stats.MaxHp, lastHp);
                lastHp = u.Stats.MaxHp;
            }
        }

        [Test]
        public void TheTinGeneralSpeedsUpItsArmyWhileItStands()
        {
            var tinGeneral = Cfg.BossFor(12);
            var sim = Sim(Open(), new[] { Hero(0, 1000, 8000) },
                new[] { Enemy(14000, 6000), ArenaUnit.FromBoss(tinGeneral, 1, Cfg, 14000, 2000, ArmyGenerator.BossSourceId) });
            var saw = sim.Fighters.Single(f => f.Side == Side.Enemy && f.Boss == null);
            var general = sim.Fighters.Single(f => f.Boss != null);
            Assert.AreEqual(saw.Stats.Interval * tinGeneral.ArmyIntervalPercent / 100, sim.EffectiveInterval(saw));
            sim.Damage(-1, general, 1000000, sim.Tick);
            Assert.IsFalse(general.Standing);
            Assert.AreEqual(saw.Stats.Interval, sim.EffectiveInterval(saw));
        }

        // ---------------------------------------------------------------- the end

        [Test]
        public void TheTeamLosesWhenNobodyStands()
        {
            var sim = Sim(Open(), new[] { Hero(0, 3000, 4500), Dummy(3000, 2000, 10, owner: 0) }, new[] { Dummy(14000, 8000) });
            sim.Damage(-1, sim.Fighters[2], 100, sim.Tick);
            sim.Step(null);
            Assert.IsFalse(sim.IsOver, "the hero still stands");
            sim.Damage(-1, sim.HeroOf(0), 100000, sim.Tick);
            sim.Step(null);
            Assert.IsTrue(sim.IsOver);
            Assert.AreEqual(Side.Enemy, sim.Result.Winner);
            Assert.IsFalse(sim.Result.Timeout);
        }

        [Test]
        public void TheTeamWinsWhenEveryEnemyIsOut()
        {
            var sim = Sim(Open(), new[] { Hero(0, 5000, 4500) }, new[] { Dummy(5800, 4500, 1) });
            sim.Step(new[] { new Intent { AimX = 9000, AimY = 4500, Attack = true } });
            Assert.IsTrue(sim.IsOver);
            Assert.AreEqual(Side.Team, sim.Result.Winner);
            Assert.AreEqual(1, sim.Events.Count(e => e.Type == ArenaEventType.Death));
            Assert.IsFalse(sim.Fighters[1].Alive);
        }

        [Test]
        public void ATimeoutWithEqualShares_GoesToTheHouse()
        {
            var sim = Sim(Open(), new[] { Hero(0, 2000, 4500) }, new[] { Dummy(14000, 4500) });
            while (!sim.IsOver) sim.Step(null);
            Assert.AreEqual(A.MaxTicks, sim.Result.Ticks);
            Assert.IsTrue(sim.Result.Timeout);
            Assert.AreEqual(Side.Enemy, sim.Result.Winner);
        }

        [Test]
        public void RegenWorksInTheArena()
        {
            var sim = Sim(Open(), new[] { Hero(0, 2000, 4500, body: "plush_belly") }, new[] { Dummy(14000, 4500) });
            var hero = sim.HeroOf(0);
            sim.Damage(-1, hero, 50, sim.Tick);
            int hp = hero.Hp;
            while (sim.Tick % Cfg.Battle.RegenTicks != 0) sim.Step(null);
            sim.Step(null);
            Assert.AreEqual(hp + hero.Stats.Regen, hero.Hp);
        }

        [Test]
        public void InOvertimeNobodyHealsOrRegenerates_AndHitsGrowEverySecond()
        {
            Assert.That(A.OvertimeTicks, Is.InRange(A.CountdownTicks + 1, A.MaxTicks - 1), "the shipped balance has overtime");
            var sim = Sim(Open(), new[] { Hero(0, 3000, 4500, "wrench", "plush_belly", "bear_head"), Dummy(3800, 4500, owner: 0) }, new[] { Dummy(14000, 8000) });
            var hero = sim.HeroOf(0);
            var ally = sim.Fighters[2];
            Assert.AreEqual(0, hero.Stats.Armor);
            int tps = Cfg.TicksPerSecond, ramp = A.OvertimeRampPercent;
            Assert.AreEqual(100, sim.DamagePercent(A.OvertimeTicks - 1));
            Assert.AreEqual(100 + ramp, sim.DamagePercent(A.OvertimeTicks), "the first second of overtime counts");
            Assert.AreEqual(100 + ramp, sim.DamagePercent(A.OvertimeTicks + tps - 1));
            Assert.AreEqual(100 + 2 * ramp, sim.DamagePercent(A.OvertimeTicks + tps));

            while (sim.Tick < A.OvertimeTicks) sim.Step(null);
            Assert.IsTrue(sim.InOvertime);
            Assert.IsFalse(sim.IsOver);
            sim.Damage(-1, hero, 50, sim.Tick);
            Assert.AreEqual(hero.Stats.MaxHp - (50 * (100 + ramp) + 50) / 100, hero.Hp, "a hit grows");
            sim.Damage(-1, ally, 100, sim.Tick);
            int heroHp = hero.Hp, allyHp = ally.Hp;
            for (int t = 0; t < 2 * Cfg.Battle.RegenTicks; t++) sim.Step(new[] { new Intent { AimX = ally.X, AimY = ally.Y, Attack = true } });
            Assert.AreEqual(heroHp, hero.Hp, "no regen");
            Assert.AreEqual(allyHp, ally.Hp, "no healing");
            Assert.IsFalse(sim.Events.Any(e => e.Type == ArenaEventType.Heal || e.Type == ArenaEventType.Regen));
        }

        // ---------------------------------------------------------------- determinism

        /// <summary>Two heroes walking in circles and striking at the nearest enemy, three helpers, an army of six, a map with obstacles.</summary>
        private static ArenaSim Battle()
        {
            var team = new List<ArenaUnit>
            {
                Hero(0, 2000, 3000, "slingshot", "wood_block", "owl_head"),
                Hero(1, 2000, 6000, "hammer", "tin_can", "bear_head"),
                Toy(1500, 1500, "knight_helmet", "plush_belly", "saw"),
                Toy(1500, 4500, "owl_head", "wood_block", "cork_popper", 1),
                Toy(1500, 7500, "bear_head", "plush_belly", "wrench", 1),
            };
            var enemies = new List<ArenaUnit>();
            string[] tools = { "saw", "hammer", "slingshot", "drum", "cork_popper", "wrench" };
            for (int i = 0; i < tools.Length; i++) enemies.Add(Enemy(14000 + (i % 2) * 1000, 1500 + i * 1200, "knight_helmet", i % 2 == 0 ? "tin_can" : "plush_belly", tools[i]));
            return new ArenaSim(Cfg, TestData.Arenas.Get("library"), team, enemies);
        }

        private static Intent[] Script(ArenaSim sim)
        {
            var inputs = new Intent[2];
            for (int p = 0; p < 2; p++)
            {
                var hero = sim.HeroOf(p);
                var target = sim.Fighters.Where(f => f.Standing && f.Side == Side.Enemy).OrderBy(f => Geometry.Dist2(hero.X, hero.Y, f.X, f.Y)).ThenBy(f => f.Id).FirstOrDefault();
                int phase = (sim.Tick / 15 + p * 2) % 4;
                inputs[p] = new Intent
                {
                    MoveX = phase == 0 ? 1000 : phase == 2 ? -400 : 0,
                    MoveY = phase == 1 ? 1000 : phase == 3 ? -1000 : 0,
                    AimX = target != null ? target.X : 0,
                    AimY = target != null ? target.Y : 0,
                    Attack = sim.Tick % 3 != 0,
                    Dash = sim.Tick % 97 == 0,
                    Wind = true,
                };
            }
            return inputs;
        }

        [Test]
        public void TheSameIntentsGiveTheSameFight_AndACloneStepsTheSame()
        {
            var a = Battle();
            var b = Battle();
            ArenaSim clone = null;
            while (!a.IsOver)
            {
                var inputs = Script(a);
                a.Step(inputs);
                b.Step(Script(b));
                if (clone != null) clone.Step(inputs);
                Assert.AreEqual(a.Checksum(), b.Checksum(), "tick " + a.Tick);
                if (clone != null) Assert.AreEqual(a.Checksum(), clone.Checksum(), "clone at tick " + a.Tick);
                if (a.Tick == 300) clone = a.Clone();
            }
            Assert.IsTrue(b.IsOver);
            Assert.IsTrue(clone.IsOver);
            Assert.AreEqual(a.Result.Checksum, b.Result.Checksum);
            Assert.Greater(a.Events.Count(e => e.Type == ArenaEventType.Hit), 20, "they did fight");
            Assert.Greater(a.Events.Count(e => e.Type == ArenaEventType.Dash), 0);
        }

        [Test]
        public void ACloneDoesNotTouchTheOriginal()
        {
            var a = Battle();
            Steps(a, 200, Script(a));
            ulong before = a.Checksum();
            var clone = a.Clone();
            for (int i = 0; i < 100; i++) clone.Step(Script(clone));
            Assert.AreEqual(before, a.Checksum());
            Assert.AreNotEqual(before, clone.Checksum());
        }

        [Test]
        public void AnAiOnlyFightEnds()
        {
            var result = Battle().RunWithAi();
            Assert.IsNotNull(result);
            Assert.LessOrEqual(result.Ticks, A.MaxTicks);
        }
    }
}
