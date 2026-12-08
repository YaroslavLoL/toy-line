using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    /// <summary>M1.5-A3: the arena AI (ways round obstacles, targets by head, healers, bot heroes) and the bosses.</summary>
    public class ArenaAiTests
    {
        private static BalanceConfig Cfg { get { return TestData.Config; } }
        private static ArenaConfig A { get { return Cfg.Arena; } }

        private static ArenaLayout Open() { return new ArenaLayout { Id = "open" }; }

        private static ArenaLayout With(params Obstacle[] obstacles) { return new ArenaLayout { Id = "test", Obstacles = obstacles.ToList() }; }

        private static Obstacle Box(int x, int y, int w, int d) { return new Obstacle { Shape = ObstacleShape.Box, Look = ObstacleLook.Book, X = x, Y = y, W = w, D = d }; }

        private static Obstacle Cup(int x, int y, int r) { return new Obstacle { Shape = ObstacleShape.Round, Look = ObstacleLook.Cup, X = x, Y = y, R = r }; }

        private static UnitStats Stats(int hp, int damage = 0, int range = 1, int moveTicks = 1000000, Behavior behavior = Behavior.Brawler, ToolKind kind = ToolKind.Attack)
        {
            return new UnitStats { MaxHp = hp, Damage = damage, Range = range, Interval = 10, MoveTicks = moveTicks, Kind = kind, Behavior = behavior };
        }

        /// <summary>Stands still and never strikes.</summary>
        private static ArenaUnit Post(int x, int y, int hp = 100000, Behavior behavior = Behavior.Brawler)
        {
            return new ArenaUnit { Stats = Stats(hp, behavior: behavior), X = x, Y = y, Owner = 0, Label = "post" };
        }

        /// <summary>Walks at 150 mils a tick and strikes for 1 (or shoots, with a range above 1).</summary>
        private static ArenaUnit Walker(int x, int y, int range = 1, Behavior behavior = Behavior.Brawler, BossConfig boss = null)
        {
            return new ArenaUnit { Stats = Stats(100000, 1, range, 8, behavior), X = x, Y = y, Label = "walker", Boss = boss };
        }

        private static ArenaUnit Hero(int owner, int x, int y, string head = "knight_helmet", string body = "wood_block", string tool = "saw")
        {
            return ArenaUnit.FromToy(TestData.Toy(head, body, tool), SynergyLevels.None, Cfg, owner, true, x, y, 100 + owner);
        }

        private static BossConfig Boss(int jumpEvery = 0)
        {
            return new BossConfig { Id = "test_boss", Name = "Test", Round = 6, Behavior = Behavior.Brawler, JumpEveryTicks = jumpEvery };
        }

        private static ArenaSim Sim(ArenaLayout layout, IList<ArenaUnit> team, IList<ArenaUnit> enemies)
        {
            var sim = new ArenaSim(Cfg, layout, team, enemies);
            while (sim.InCountdown) sim.Step(null);
            return sim;
        }

        /// <summary>Steps until <paramref name="target"/> takes damage; checks <paramref name="walker"/> never overlaps an obstacle.</summary>
        private static bool StepUntilHurt(ArenaSim sim, Fighter walker, Fighter target, int limit, ref int maxX, ref int maxY)
        {
            for (int t = 0; t < limit; t++)
            {
                sim.Step(null);
                foreach (var o in sim.Layout.Obstacles)
                    Assert.IsTrue(o.Clear(walker.X, walker.Y, walker.Radius), sim.Layout.Id + ": inside an obstacle at " + walker.X + "," + walker.Y);
                if (walker.X > maxX) maxX = walker.X;
                if (walker.Y > maxY) maxY = walker.Y;
                if (target.Hp < target.Stats.MaxHp) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- geometry

        [Test]
        public void ASweptBodyTouchingAnObstacleIsClear_OneMilNearerIsNot()
        {
            var box = Box(8000, 4500, 1000, 1000); // 7500..8500 × 4000..5000
            Assert.IsTrue(Geometry.SweepClear(box, 6000, 5300, 10000, 5300, 300), "along the far side at the radius");
            Assert.IsFalse(Geometry.SweepClear(box, 6000, 5299, 10000, 5299, 300));
            Assert.IsFalse(Geometry.SweepClear(box, 6000, 4500, 10000, 4500, 1), "straight through");
            Assert.IsTrue(Geometry.SweepClear(box, 6000, 4500, 7000, 4500, 300), "stops short of it");
            // Past the corner (8500, 5000) along x + y = 14000: 353 mils from it.
            Assert.IsTrue(Geometry.SweepClear(box, 8000, 6000, 9000, 5000, 300));
            Assert.IsFalse(Geometry.SweepClear(box, 8000, 6000, 9000, 5000, 400));

            var cup = Cup(8000, 4500, 600);
            Assert.IsTrue(Geometry.SweepClear(cup, 6000, 5400, 10000, 5400, 300));
            Assert.IsFalse(Geometry.SweepClear(cup, 6000, 5399, 10000, 5399, 300));
            Assert.IsTrue(With(box, cup).LineClear(1000, 1000, 15000, 1000, 300));
            Assert.IsFalse(With(box, cup).LineClear(1000, 1000, 15000, 8000, 300));
        }

        // ---------------------------------------------------------------- the way

        [Test]
        public void AnEnemyReachesAHeroAcrossEveryMap_ABossToo()
        {
            int[] ys = { 1000, 4500, 8000 };
            foreach (var layout in TestData.Arenas.All)
            {
                foreach (bool boss in new[] { false, true })
                {
                    foreach (int from in ys)
                    {
                        foreach (int to in ys)
                        {
                            var sim = Sim(layout, new[] { Post(1000, to) }, new[] { Walker(15000, from, boss: boss ? Boss() : null) });
                            int maxX = 0, maxY = 0;
                            bool reached = StepUntilHurt(sim, sim.Fighters[1], sim.Fighters[0], 300, ref maxX, ref maxY);
                            Assert.IsTrue(reached, layout.Id + (boss ? " boss" : "") + " from y " + from + " to y " + to + ": stuck at " + sim.Fighters[1].X + "," + sim.Fighters[1].Y);
                        }
                    }
                }
            }
        }

        [Test]
        public void AnEnemyWalksRoundAWall_AndOutOfAPocket()
        {
            // A wall from the near edge up to 2000 short of the far one.
            var sim = Sim(With(Box(8000, 3500, 600, 7000)), new[] { Post(2000, 1000) }, new[] { Walker(14000, 1000) });
            int maxX = 0, maxY = 0;
            Assert.IsTrue(StepUntilHurt(sim, sim.Fighters[1], sim.Fighters[0], 300, ref maxX, ref maxY));
            Assert.GreaterOrEqual(maxY, 7000 + A.UnitRadius, "round the wall's far end");

            // A pocket open away from the target, the walker inside.
            var pocket = With(Box(10000, 4500, 400, 4000), Box(11700, 6700, 3800, 400), Box(11700, 2300, 3800, 400));
            sim = Sim(pocket, new[] { Post(2000, 4500) }, new[] { Walker(11000, 4500) });
            maxX = 0;
            Assert.IsTrue(StepUntilHurt(sim, sim.Fighters[1], sim.Fighters[0], 300, ref maxX, ref maxY));
            Assert.Greater(maxX, 13600, "out through the open side");
        }

        // ---------------------------------------------------------------- targets

        [Test]
        public void AGuardDrawsEnemiesWithinItsRadius_ABearHeadHeroToo()
        {
            // The walker (id 1) at (11000, 4500): a post 1200 away (id 0), a Guard 1800 away (id 2).
            var sim = Sim(Open(), new[] { Post(9800, 4500), Post(11000, 6300, behavior: Behavior.Guard) }, new[] { Walker(11000, 4500) });
            sim.Step(null);
            Assert.AreEqual(2, sim.Fighters[1].Target, "drawn by the Guard");

            sim = Sim(Open(), new[] { Post(9800, 4500), Post(11000, 6600, behavior: Behavior.Guard) }, new[] { Walker(11000, 4500) });
            sim.Step(null);
            Assert.AreEqual(0, sim.Fighters[1].Target, "a Guard 2100 away draws nobody");

            sim = Sim(Open(), new[] { Post(9800, 4500), Hero(0, 11000, 6300, head: "bear_head") }, new[] { Walker(11000, 4500) });
            sim.Step(null);
            Assert.AreEqual(2, sim.Fighters[1].Target, "a hero with Bear Head draws them too");
        }

        [Test]
        public void ASniperGoesForTheWeakest_ABrawlerForTheNearest()
        {
            // The healthy post is nearer (id 0), the weak one farther (id 2).
            var team = new[] { Post(9000, 7500, 1000), Post(6000, 1500, 300) };
            var sim = Sim(Open(), team, new[] { Walker(12000, 4500, 4, Behavior.Sniper) });
            sim.Step(null);
            Assert.AreEqual(2, sim.Fighters[1].Target);
            for (int t = 0; t < 200 && sim.Fighters[2].Hp == 300; t++) sim.Step(null);
            Assert.Less(sim.Fighters[2].Hp, 300, "shot the weak one");
            Assert.AreEqual(1000, sim.Fighters[0].Hp);

            sim = Sim(Open(), new[] { Post(9000, 7500, 1000), Post(6000, 1500, 300) }, new[] { Walker(12000, 4500, 4) });
            sim.Step(null);
            Assert.AreEqual(0, sim.Fighters[1].Target);
        }

        [Test]
        public void ARangedAiShootsOnlyAlongAClearLine()
        {
            // In reach (3500 < 80% of 6000), but a book stands between them.
            var sim = Sim(With(Box(10000, 4500, 1000, 3000)), new[] { Post(8000, 4500) }, new[] { Walker(11500, 4500, 4) });
            var shooter = sim.Fighters[1];
            var post = sim.Fighters[0];
            int shots = 0;
            for (int t = 0; t < 200; t++)
            {
                int before = sim.Events.Count;
                sim.Step(null);
                for (int i = before; i < sim.Events.Count; i++)
                {
                    if (sim.Events[i].Type != ArenaEventType.Shoot) continue;
                    shots++;
                    Assert.IsTrue(sim.Layout.LineClear(shooter.X, shooter.Y, post.X, post.Y, A.ProjectileRadius), "a shot at tick " + sim.Events[i].Tick + " from " + shooter.X + "," + shooter.Y);
                }
            }
            Assert.Greater(shots, 3);
            Assert.AreEqual(0, sim.Events.Count(e => e.Type == ArenaEventType.Miss), "no shot hit the book");
            Assert.Less(post.Hp, post.Stats.MaxHp);
        }

        [Test]
        public void AHealerWalksToTheMostHurtAlly()
        {
            var healer = new ArenaUnit { Stats = Stats(1000, range: 2, moveTicks: 8, kind: ToolKind.Heal), X = 2000, Y = 4500, Owner = 0, Label = "healer" };
            healer.Stats.Heal = 10;
            var sim = Sim(With(Cup(4000, 4500, 800)), new[] { healer, Post(6000, 1000, 1000), Post(6000, 8000, 1000) }, new[] { Post(15000, 4500) });
            var a = sim.Fighters[2];
            var b = sim.Fighters[3];
            a.Hp = 900;
            b.Hp = 300;
            for (int t = 0; t < 200; t++) sim.Step(null);
            Assert.Greater(b.Hp, 300);
            Assert.AreEqual(900, a.Hp, "the less hurt one waits");
        }

        // ---------------------------------------------------------------- bot heroes

        [Test]
        public void AnAiHeroWindsUpADownedTeammate_UnlessAnEnemyIsNear()
        {
            var sim = Sim(Open(), new[] { Hero(0, 3000, 4500), Hero(1, 1500, 1500) }, new[] { Post(15000, 4500) });
            var down = sim.HeroOf(0);
            var bot = sim.HeroOf(1);
            sim.SetAi(1, true);
            sim.Damage(-1, down, 100000, sim.Tick);
            Assert.IsTrue(down.Down);
            for (int t = 0; t < 120 && down.Down; t++) sim.Step(null);
            Assert.IsFalse(down.Down, "wound up well before getting up by itself");
            var up = sim.Events.Last(e => e.Type == ArenaEventType.Up);
            Assert.AreEqual(bot.Id, up.Unit);
            Assert.AreEqual(down.Stats.MaxHp * A.WindHpPercent / 100, down.Hp);

            sim = Sim(Open(), new[] { Hero(0, 3000, 4500), Hero(1, 1500, 1500) }, new[] { Post(2500, 1500) });
            down = sim.HeroOf(0);
            sim.SetAi(1, true);
            sim.Damage(-1, down, 100000, sim.Tick);
            for (int t = 0; t < 120; t++) sim.Step(null);
            Assert.IsTrue(down.Down, "an enemy 1000 away keeps the bot fighting");
            Assert.AreEqual(0, down.WindProgress);
        }

        // ---------------------------------------------------------------- bosses

        /// <summary>Jack (id 1, never walks) and the team: hero 0 at (2000, 2000), a post next to it (id 2), a post farther from Jack (id 3).</summary>
        private static ArenaSim JackFight()
        {
            var jack = new ArenaUnit { Stats = Stats(5000, 30, 1), X = 14000, Y = 4500, Boss = Boss(100), Label = "jack" };
            var team = new[] { Hero(0, 2000, 2000), Post(2600, 2000), Post(500, 8500) };
            return Sim(Open(), team, new[] { jack });
        }

        private static ArenaEvent StepUntil(ArenaSim sim, ArenaEventType type, Intent input, int limit)
        {
            for (int t = 0; t < limit; t++)
            {
                int before = sim.Events.Count;
                sim.Step(new[] { input });
                for (int i = before; i < sim.Events.Count; i++) if (sim.Events[i].Type == type) return sim.Events[i];
            }
            Assert.Fail("no " + type + " in " + limit + " ticks");
            return default(ArenaEvent);
        }

        [Test]
        public void JacksRingFallsOnTheFarthestHero_AndMissesWhoWalksOut()
        {
            var up = new Intent { MoveY = 1000, AimX = 14000, AimY = 4500 };
            foreach (bool walkOut in new[] { true, false })
            {
                var sim = JackFight();
                var jack = sim.Fighters[1];
                var hero = sim.HeroOf(0);
                var post = sim.Fighters[2];
                var ring = StepUntil(sim, ArenaEventType.Ring, Intent.Idle, 200);
                Assert.AreEqual(A.CountdownTicks + jack.Boss.JumpEveryTicks, ring.Tick);
                Assert.AreEqual(hero.Id, ring.Target, "the farthest hero, not the farther post");
                Assert.AreEqual(2000, ring.X);
                Assert.AreEqual(2000, ring.Y);

                var land = StepUntil(sim, ArenaEventType.Land, walkOut ? up : Intent.Idle, 100);
                Assert.AreEqual(ring.Tick + A.JackRingTicks, land.Tick);
                Assert.AreEqual(2000, jack.X);
                Assert.AreEqual(2000, jack.Y);
                Assert.AreEqual(post.Stats.MaxHp - 30, post.Hp, "the post stood in the ring");
                if (walkOut) Assert.AreEqual(hero.Stats.MaxHp, hero.Hp, "walked out in time");
                else Assert.AreEqual(hero.Stats.MaxHp - (30 - hero.Stats.Armor), hero.Hp);
                Assert.AreEqual(sim.Fighters[3].Stats.MaxHp, sim.Fighters[3].Hp);
            }
        }

        [Test]
        public void JackCrouchesWhileItsRingIsUp()
        {
            var jack = new ArenaUnit { Stats = Stats(5000, 30, 1, 8), X = 14000, Y = 4500, Boss = Boss(100), Label = "jack" };
            var sim = Sim(Open(), new[] { Hero(0, 2000, 2000) }, new[] { jack });
            var j = sim.Fighters[1];
            StepUntil(sim, ArenaEventType.Ring, Intent.Idle, 200);
            int x = j.X, y = j.Y;
            for (int t = 1; t < A.JackRingTicks; t++)
            {
                sim.Step(null);
                Assert.AreEqual(x, j.X);
                Assert.AreEqual(y, j.Y);
            }
        }

        // ---------------------------------------------------------------- whole fights

        /// <summary>
        /// The round's enemy army against a team generated the same way (one round earlier on a boss round), each toy
        /// to a player in turn, the first one of each a hero; both in formation in their start zones, every hero on AI.
        /// </summary>
        internal static ArenaSim MirrorFight(int seed)
        {
            int round = 1 + seed % Cfg.Rounds, players = 1 + seed / Cfg.Rounds % Cfg.MaxPlayers;
            var rng = new Rng((ulong)seed * 7919 + 17);
            var enemy = ArmyGenerator.Generate(round, players, Cfg, TestData.Catalog, ref rng);
            var friends = ArmyGenerator.Generate(enemy.Boss != null ? round - 1 : round, players, Cfg, TestData.Catalog, ref rng);
            var synergy = SynergyLevels.Of(friends.Toys, Cfg.Synergy);
            int rows = Cfg.Board.Rows, step = A.TeamZone / Cfg.Board.TeamColumns, rowStep = A.Depth / rows;
            var team = new List<ArenaUnit>();
            for (int i = 0; i < friends.Units.Count; i++)
            {
                var u = friends.Units[i];
                int x = A.TeamZone - step / 2 - i / rows * step, y = rowStep / 2 + i % rows * rowStep;
                team.Add(ArenaUnit.FromToy(friends.Toys[u.SourceId], synergy, Cfg, i % players, i < players, x, y, u.SourceId));
            }
            for (int p = friends.Units.Count; p < players; p++) team.Add(ArenaUnit.Bare(Cfg, p, step / 2, rowStep / 2 + p * rowStep));
            var enemies = enemy.Units.Select(u => ArenaUnit.FromEnemy(u, A.Width - A.EnemyZone + step / 2 + (u.X - Cfg.Board.TeamColumns) * step, rowStep / 2 + u.Y * rowStep)).ToList();
            var sim = new ArenaSim(Cfg, TestData.Arenas.For((ulong)seed, round, enemy.Boss != null), team, enemies);
            for (int p = 0; p < players; p++) sim.SetAi(p, true);
            return sim;
        }

        [Test]
        public void AiOnlyFightsEndBeforeTheTimeout()
        {
            const int Fights = 1000;
            int timeouts = 0, wins = 0;
            var ticks = new List<int>();
            for (int seed = 0; seed < Fights; seed++)
            {
                var result = MirrorFight(seed).RunWithAi();
                if (result.Timeout) timeouts++;
                if (result.Winner == Side.Team) wins++;
                ticks.Add(result.Ticks);
            }
            ticks.Sort();
            TestContext.WriteLine("timeouts " + timeouts + "/" + Fights + ", team wins " + wins + ", median " + ticks[Fights / 2] + " ticks, 95th " + ticks[Fights * 95 / 100]);
            Assert.LessOrEqual(timeouts * 100, Fights * 5, "at most 5% time out");
        }

        [Test]
        public void AnAiFightIsTheSameTwice_AndACloneDecidesTheSame()
        {
            for (int seed = 0; seed < 24; seed += 5)
            {
                var a = MirrorFight(seed);
                var b = MirrorFight(seed);
                ArenaSim clone = null;
                while (!a.IsOver)
                {
                    a.Step(null);
                    b.Step(null);
                    if (clone != null) clone.Step(null);
                    if (a.Tick == 200) clone = a.Clone();
                    if (clone != null) Assert.AreEqual(a.Checksum(), clone.Checksum(), "seed " + seed + ", clone at tick " + a.Tick);
                }
                Assert.AreEqual(a.Checksum(), b.Checksum(), "seed " + seed);
                Assert.AreEqual(a.Result.Winner, b.Result.Winner);
            }
        }
    }
}
