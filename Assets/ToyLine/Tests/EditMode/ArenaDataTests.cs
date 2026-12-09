using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;

namespace ToyLine.Core.Tests
{
    /// <summary>M1.5-A1: the arena's numbers, the maps of arenas.json, their validator and the AI's path grid.</summary>
    public class ArenaDataTests
    {
        private static ArenaConfig Cfg { get { return TestData.Config.Arena; } }

        private static Obstacle Box(int x, int y, int w, int d, ObstacleLook look = ObstacleLook.Book)
        {
            return new Obstacle { Shape = ObstacleShape.Box, Look = look, X = x, Y = y, W = w, D = d };
        }

        private static Obstacle Round(int x, int y, int r, ObstacleLook look = ObstacleLook.Cup)
        {
            return new Obstacle { Shape = ObstacleShape.Round, Look = look, X = x, Y = y, R = r };
        }

        private static ArenaLayout Map(string id, params Obstacle[] obstacles)
        {
            return new ArenaLayout { Id = id, Obstacles = obstacles.ToList() };
        }

        /// <summary>The validator's errors for one ordinary map (with an empty boss map beside it, so only the map counts).</summary>
        private static List<string> Errors(params Obstacle[] obstacles)
        {
            return ArenaCatalog.Validate(new[] { Map("test", obstacles), new ArenaLayout { Id = "boss", Boss = true } }, Cfg);
        }

        private static void AssertError(string expected, params Obstacle[] obstacles)
        {
            var errors = Errors(obstacles);
            Assert.IsTrue(errors.Any(e => e.Contains(expected)), "expected \"" + expected + "\", got: " + string.Join("; ", errors));
        }

        // ---------------------------------------------------------------- shipped data

        [Test]
        public void ShippedBalanceHasTheArenaAndTheHero()
        {
            Assert.IsNotNull(TestData.Config.Arena);
            Assert.IsNotNull(TestData.Config.Hero);
            CollectionAssert.IsEmpty(TestData.Config.Validate());
            Assert.AreEqual(16000, Cfg.Width);
            Assert.AreEqual(9000, Cfg.Depth);
        }

        [Test]
        public void ShippedArenasAreValid_ThreeOrdinaryAndOneForBosses()
        {
            var arenas = TestData.Arenas;
            CollectionAssert.AreEquivalent(new[] { "library", "tea_time", "blocks" }, arenas.All.Where(a => !a.Boss).Select(a => a.Id));
            CollectionAssert.AreEquivalent(new[] { "boss_hall" }, arenas.All.Where(a => a.Boss).Select(a => a.Id));
            foreach (var a in arenas.All) Assert.Greater(a.Obstacles.Count, 0, a.Id);
        }

        // ---------------------------------------------------------------- the validator, one rule at a time

        [Test]
        public void AnObstacleInTheMiddle_IsFine()
        {
            CollectionAssert.IsEmpty(Errors(Box(8000, 4500, 1000, 1000)));
        }

        [Test]
        public void AnObstacleMustStayInsideTheArena()
        {
            AssertError("outside the arena", Box(8000, 8800, 1000, 1000));
            AssertError("outside the arena", Round(8000, 300, 500));
        }

        [Test]
        public void AnObstacleIsThickEnoughThatADashCannotPassThrough()
        {
            // A body's edge to the obstacle's middle must be longer than one step of a move (ArenaSim.MoveSubStep).
            // The shipped bodies (300) are wider than a step, so try small ones.
            var small = TestData.NewRulesConfig().Arena;
            small.UnitRadius = 100;
            int thin = 2 * (ArenaSim.MoveSubStep - small.UnitRadius);
            var boss = new ArenaLayout { Id = "boss", Boss = true };
            var errors = ArenaCatalog.Validate(new[] { Map("test", Box(8000, 4500, thin, 3000, ObstacleLook.Ruler)), boss }, small);
            Assert.IsTrue(errors.Any(e => e.Contains("too thin")), string.Join("; ", errors));
            errors = ArenaCatalog.Validate(new[] { Map("test", Box(8000, 4500, thin + 2, 3000, ObstacleLook.Ruler)), boss }, small);
            Assert.IsFalse(errors.Any(e => e.Contains("too thin")), string.Join("; ", errors));
            Assert.Greater(Cfg.UnitRadius, ArenaSim.MoveSubStep, "the shipped bodies: no obstacle is too thin");
        }

        [Test]
        public void NoObstacleInAStartZone()
        {
            AssertError("team's start zone", Box(4600, 4500, 1000, 1000));
            AssertError("enemy's start zone", Round(11200, 4500, 500));
        }

        [Test]
        public void AnObstacleTouchesAnEdgeOrLeavesRoomForABoss()
        {
            AssertError("from the near edge", Box(8000, 1000, 1000, 1000));
            AssertError("from the far edge", Round(8000, 8000, 500));
            CollectionAssert.IsEmpty(Errors(Box(8000, 500, 1000, 1000)), "touching the near edge is a wall, not a gap");
            CollectionAssert.IsEmpty(Errors(Box(8000, 1900, 1000, 1000)), "exactly minGap from the edge");
        }

        [Test]
        public void ObstaclesMustNotOverlap()
        {
            AssertError("overlap", Box(7500, 4500, 1000, 1000), Box(8200, 4500, 1000, 1000));
            AssertError("overlap", Round(7000, 4500, 600), Round(8000, 4500, 600));
            AssertError("overlap", Box(7000, 4500, 1000, 1000), Round(7900, 4500, 500));
        }

        [Test]
        public void ObstaclesTouchOrLeaveRoomForABoss()
        {
            AssertError("narrower than", Box(7000, 4500, 1000, 1000), Box(9000, 4500, 1000, 1000));
            AssertError("narrower than", Round(6500, 4500, 500), Round(8700, 4500, 500));
            AssertError("narrower than", Box(7000, 4500, 1000, 1000), Round(8800, 4500, 500));
            CollectionAssert.IsEmpty(Errors(Box(7500, 4500, 1000, 1000), Box(8500, 4500, 1000, 1000)), "touching boxes make a wall");
            CollectionAssert.IsEmpty(Errors(Box(7000, 4500, 1000, 1000), Box(9400, 4500, 1000, 1000)), "exactly minGap apart");
            CollectionAssert.IsEmpty(Errors(Round(6500, 4500, 500), Round(8900, 4500, 500)), "exactly minGap apart");
        }

        [Test]
        public void AWallAcrossTheArena_CutsTheEnemyOff()
        {
            AssertError("cannot reach", Box(8000, 4500, 1000, 9000));
        }

        [Test]
        public void ShapesNeedTheirOwnSizesAndLooks()
        {
            AssertError("a box needs", new Obstacle { Shape = ObstacleShape.Box, Look = ObstacleLook.Book, X = 8000, Y = 4500, W = 1001, D = 1000 });
            AssertError("a box needs", new Obstacle { Shape = ObstacleShape.Box, Look = ObstacleLook.Book, X = 8000, Y = 4500, W = 1000, D = 1000, R = 5 });
            AssertError("a round obstacle needs", new Obstacle { Shape = ObstacleShape.Round, Look = ObstacleLook.Cup, X = 8000, Y = 4500, R = 500, W = 2 });
            AssertError("not a box look", Box(8000, 4500, 1000, 1000, ObstacleLook.Cup));
            AssertError("not a round look", Round(8000, 4500, 500, ObstacleLook.Ruler));
        }

        [Test]
        public void IdsAreUnique_AndBothKindsOfMapExist()
        {
            var errors = ArenaCatalog.Validate(new[] { Map("a"), Map("a") }, Cfg);
            Assert.IsTrue(errors.Any(e => e.Contains("duplicate id")));
            Assert.IsTrue(errors.Any(e => e.Contains("no arena for boss rounds")));
            errors = ArenaCatalog.Validate(new[] { new ArenaLayout { Id = "b", Boss = true } }, Cfg);
            Assert.IsTrue(errors.Any(e => e.Contains("no arena for ordinary rounds")));
        }

        [Test]
        public void BalanceChecksTheArenaAndTheHero()
        {
            var cfg = TestData.NewConfig();
            cfg.Arena.MinGap = 2 * cfg.Arena.BossRadius - 1;
            Assert.IsTrue(cfg.Validate().Any(e => e.Contains("minGap")));

            cfg = TestData.NewConfig();
            cfg.Arena.Width = 16100;
            Assert.IsTrue(cfg.Validate().Any(e => e.Contains("multiples of navCell")));

            cfg = TestData.NewConfig();
            cfg.Hero.Bare.Damage = 0;
            Assert.IsTrue(cfg.Validate().Any(e => e.Contains("hero.bare")));

            cfg = TestData.NewConfig();
            cfg.Hero = null;
            Assert.IsTrue(cfg.Validate().Any(e => e.Contains("hero missing")));

            cfg = TestData.NewConfig();
            cfg.Arena.OvertimeTicks = cfg.Arena.MaxTicks;
            Assert.IsTrue(cfg.Validate().Any(e => e.Contains("overtime")), "overtime after the timeout");
            cfg.Arena.OvertimeTicks = 0;
            Assert.IsFalse(cfg.Validate().Any(e => e.Contains("overtime")), "0 = no overtime");
        }

        // ---------------------------------------------------------------- shapes and the path grid

        [Test]
        public void ClearIsExactAtTheEdge()
        {
            var box = Box(8000, 4500, 1000, 1000);
            Assert.IsTrue(box.Clear(8800, 4500, 300), "touching the right side");
            Assert.IsFalse(box.Clear(8799, 4500, 300));
            Assert.IsTrue(box.Clear(8500 + 300, 5000 + 400, 500), "3-4-5 from the corner");
            Assert.IsFalse(box.Clear(8500 + 300, 5000 + 399, 500));
            Assert.IsFalse(box.Clear(8000, 4500, 0), "a point inside");
            Assert.IsTrue(box.Clear(8500, 4500, 0), "a point on the side");

            var cup = Round(8000, 4500, 500);
            Assert.IsTrue(cup.Clear(8800, 4500, 300));
            Assert.IsFalse(cup.Clear(8799, 4500, 300));
        }

        [Test]
        public void TheGridKeepsARadiusAwayFromObstaclesAndEdges()
        {
            var map = Map("one", Box(8000, 4500, 1000, 1000));
            var grid = new NavGrid(map, Cfg, Cfg.UnitRadius);
            Assert.AreEqual(64, grid.Cols);
            Assert.AreEqual(36, grid.Rows);
            Assert.IsFalse(grid.IsFree(grid.IndexOf(8000, 4500)), "inside the box");
            Assert.IsFalse(grid.IsFree(grid.IndexOf(8600, 4500)), "centre 8625: 125 from the side, less than the radius");
            Assert.IsTrue(grid.IsFree(grid.IndexOf(8900, 4500)), "centre 8875: 375 from the side");
            Assert.IsFalse(grid.IsFree(0, 0), "centre 125 from the edges");
            Assert.IsTrue(grid.IsFree(1, 1), "centre 375 from the edges");

            var boss = new NavGrid(map, Cfg, Cfg.BossRadius);
            Assert.IsFalse(boss.IsFree(grid.IndexOf(8900, 4500)), "a boss needs 550");
            Assert.Less(Enumerable.Range(0, boss.Count).Count(boss.IsFree), Enumerable.Range(0, grid.Count).Count(grid.IsFree));
        }

        [Test]
        public void DistancesGoAroundObstacles()
        {
            var open = new NavGrid(Map("open"), Cfg, Cfg.UnitRadius);
            int from = open.Index(10, 10);
            var d = open.Distances(from);
            Assert.AreEqual(0, d[from]);
            Assert.AreEqual(5 * NavGrid.Straight, d[open.Index(15, 10)]);
            Assert.AreEqual(5 * NavGrid.Diagonal, d[open.Index(15, 15)]);
            Assert.AreEqual(5 * NavGrid.Diagonal + 3 * NavGrid.Straight, d[open.Index(18, 15)]);
            Assert.AreEqual(-1, d[open.Index(0, 0)], "a blocked cell");

            // A wall from the near edge up to y 7000 between x 7500 and 8500: the way from left to right goes over it.
            var walled = new NavGrid(Map("wall", Box(8000, 3500, 1000, 7000)), Cfg, Cfg.UnitRadius);
            int left = walled.IndexOf(6000, 1000), right = walled.IndexOf(10000, 1000);
            int straight = open.Distances(open.IndexOf(6000, 1000))[open.IndexOf(10000, 1000)];
            int around = walled.Distances(left)[right];
            Assert.AreEqual(16 * NavGrid.Straight, straight);
            Assert.GreaterOrEqual(around, 2 * 25 * NavGrid.Straight, "has to climb 25 rows to y > 7300 and back down");
        }

        // ---------------------------------------------------------------- which map a round gets

        [Test]
        public void TheRoundsMapComesFromTheSeed()
        {
            var arenas = TestData.Arenas;
            Assert.AreSame(arenas.For(42, 3, false), arenas.For(42, 3, false), "same seed and round, same map");
            var seen = new HashSet<string>();
            for (ulong seed = 1; seed <= 200; seed++)
            {
                var map = arenas.For(seed, 1 + (int)(seed % 11), false);
                Assert.IsFalse(map.Boss, "an ordinary round never gets the boss map");
                seen.Add(map.Id);
                Assert.IsTrue(arenas.For(seed, 6, true).Boss);
            }
            CollectionAssert.AreEquivalent(new[] { "library", "tea_time", "blocks" }, seen, "every ordinary map comes up");
        }

        [Test]
        public void SqrtIsTheFloorOfTheRoot()
        {
            for (long n = 0; n <= 20000; n++)
            {
                long r = IntMath.Sqrt(n);
                Assert.IsTrue(r * r <= n && (r + 1) * (r + 1) > n, n.ToString());
            }
            Assert.AreEqual(3037000499L, IntMath.Sqrt(long.MaxValue));
            foreach (long r in new[] { 46340L, 46341L, 1000000L, 3037000498L })
            {
                Assert.AreEqual(r, IntMath.Sqrt(r * r));
                Assert.AreEqual(r - 1, IntMath.Sqrt(r * r - 1));
                Assert.AreEqual(r, IntMath.Sqrt(r * r + 2 * r));
            }
        }
    }
}
