using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ToyLine.Game.Tests
{
    /// <summary>
    /// M1.5-A5: the player steers their hero through a real (virtual) keyboard and mouse. The run is played on a test
    /// map with one wall (a ruler across the middle of the arena, in the hero's way) and ticked by the test at game
    /// speed 0, so every step is exact: the screen reads the keys each frame and sends the hero's intent, the test runs
    /// the ticks. Where round 1's army would take long to come close or to knock a hero down, the test moves a fighter
    /// itself (said where it does); the wind-up tests keep the army on its start line, out of every tool's range, so
    /// the army's pace does not decide them. Every test runs at 1920×1080 and at 1280×800.
    /// </summary>
    [TestFixture(1920, 1080)]
    [TestFixture(1280, 800)]
    public class ArenaFightTests
    {
        private const ulong Seed = 3;

        private const string Arenas = @"{ ""arenas"": [
            { ""id"": ""test_wall"", ""boss"": false, ""obstacles"": [ { ""shape"": ""Box"", ""look"": ""Ruler"", ""x"": 7000, ""y"": 4500, ""w"": 400, ""d"": 3000 } ] },
            { ""id"": ""test_boss"", ""boss"": true, ""obstacles"": [ { ""shape"": ""Box"", ""look"": ""Ruler"", ""x"": 7000, ""y"": 4500, ""w"": 400, ""d"": 3000 } ] } ] }";

        private readonly int _width;
        private readonly int _height;
        private ScreenRouter _router;
        private RoundScreen _screen;
        private RenderTexture _target;
        private Keyboard _keyboard;
        private Mouse _mouse;
        private InputSettings.BackgroundBehavior _background;
        private InputSettings.EditorInputBehaviorInPlayMode _editorFocus;
        private readonly Dictionary<int, Vector2Int> _armyAt = new Dictionary<int, Vector2Int>();

        public ArenaFightTests(int width, int height)
        {
            _width = width;
            _height = height;
        }

        private RunSession Run { get { return _router.Run; } }
        private ArenaSim Fight { get { return Run.Fight; } }
        private Camera Cam { get { return _router.Canvas.worldCamera; } }
        private LocalHost Host { get { return ((SoloSession)_router.Session).Host; } }
        private ArenaConfig A { get { return Run.Config.Arena; } }

        [UnitySetUp]
        public IEnumerator LoadMain()
        {
            _armyAt.Clear();
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _router = Object.FindAnyObjectByType<GameBoot>().Router;
            _target = new RenderTexture(_width, _height, 24);
            Cam.targetTexture = _target;
            var settings = InputSystem.settings;
            _background = settings.backgroundBehavior;
            _editorFocus = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            _keyboard = InputSystem.AddDevice<Keyboard>();
            _mouse = InputSystem.AddDevice<Mouse>();
        }

        [TearDown]
        public void Restore()
        {
            if (_keyboard != null) InputSystem.RemoveDevice(_keyboard);
            if (_mouse != null) InputSystem.RemoveDevice(_mouse);
            var settings = InputSystem.settings;
            settings.backgroundBehavior = _background;
            settings.editorInputBehaviorInPlayMode = _editorFocus;
            Time.timeScale = 1f;
            var cam = Camera.main;
            if (cam != null) cam.targetTexture = null;
            if (_target != null)
            {
                _target.Release();
                Object.Destroy(_target);
            }
        }

        // ---------------------------------------------------------------- helpers

        /// <summary>
        /// A run of <paramref name="players"/> on the test map (players 2.. are bots on autopilot), everyone Ready, ticked
        /// through Build and the countdown; returns once the camera is on the arena.
        /// </summary>
        private IEnumerator StartFight(int players = 1)
        {
            var data = _router.Data;
            var rules = new Rules(data.Balance, data.Catalog, ArenaCatalog.FromJson(Arenas, data.Balance.Arena));
            _router.GameSpeed = 0f;
            _router.Begin(new SoloSession(data, Seed, players, rules));
            _screen = _router.Round;
            yield return null;
            Assert.AreSame(_screen, _router.Active);
            Assert.AreEqual("test_wall", Run.Map.Id);
            Assert.AreEqual(1, _screen.Arena.Obstacles, "The round's wall stands on the mat in Build");
            Assert.AreEqual(0f, _screen.ToArena, "Build: the camera shows the whole table");
            for (int p = 1; p < players; p++) Assert.IsTrue(Host.Send(Command.SetAutopilot(p, true)).Accepted);
            for (int p = 0; p < players; p++) Assert.IsTrue(Host.Send(Command.SetReady(p, true)).Accepted);
            while (Run.Phase == Phase.Build) Host.Tick();
            yield return null;
            Assert.AreEqual(Fight.Fighters.Count, _screen.Arena.Units, "A model per fighter");
            Assert.AreEqual("3", _screen.FightHud.BigText, "The countdown");
            while (Fight.InCountdown) Host.Tick();
            float until = Time.realtimeSinceStartup + 3f;
            while (_screen.ToArena < 1f && Time.realtimeSinceStartup < until) yield return null;
            Assert.AreEqual(1f, _screen.ToArena, "The camera has flown to the arena");
            Assert.AreEqual(Strings.Get("fight.go"), _screen.FightHud.BigText);
        }

        /// <summary><paramref name="n"/> ticks; an army held by <see cref="HoldArmy"/> is put back on its line before each.</summary>
        private void Ticks(int n)
        {
            for (int i = 0; i < n; i++)
            {
                foreach (var at in _armyAt)
                {
                    var f = Fight.Fighters[at.Key];
                    f.X = at.Value.x;
                    f.Y = at.Value.y;
                }
                Host.Tick();
            }
        }

        /// <summary>
        /// The test stands in for the enemies: they stay where they stand now (their start line, farther from the
        /// heroes than any tool reaches), so a bot hero never breaks off a wind-up because an enemy came close.
        /// </summary>
        private void HoldArmy()
        {
            _armyAt.Clear();
            foreach (var f in Fight.Fighters) if (f.Side == Side.Enemy) _armyAt[f.Id] = new Vector2Int(f.X, f.Y);
        }

        /// <summary>Holds exactly these keys (none: lets go of all) and waits for the screen to read them.</summary>
        private IEnumerator Keys(params Key[] keys)
        {
            InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
            yield return null;
            yield return null;
        }

        private IEnumerator MouseAt(Vector2 position, bool leftDown)
        {
            var state = new MouseState { position = position };
            if (leftDown) state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(_mouse, state);
            yield return null;
            yield return null;
        }

        /// <summary>Where a fighter is on screen, at the height the pointer aims at.</summary>
        private Vector2 ScreenOf(Fighter f)
        {
            return Cam.WorldToScreenPoint(_screen.World.ArenaPoint(f.X, f.Y) + new Vector3(0f, ArenaView.AimHeight, 0f));
        }

        /// <summary>The test stands in for the enemies: the hero goes down at (x, y) as if hit to 0 HP.</summary>
        private static void KnockDown(Fighter hero, int x, int y)
        {
            hero.X = x;
            hero.Y = y;
            hero.Hp = 0;
            hero.Down = true;
            hero.DownTicks = 0;
            hero.WindProgress = 0;
            hero.DashLeft = 0;
            hero.Target = -1;
        }

        private Intent Held { get { return Run.IntentOf(0); } }

        // ---------------------------------------------------------------- tests

        [UnityTest]
        public IEnumerator HoldingDWalksTheHeroRightAtItsSpeed_TheOtherKeysSteerToo()
        {
            yield return StartFight();
            var hero = Fight.HeroOf(0);
            Assert.IsFalse(hero.Ai, "Solo, the player steers");
            Assert.IsTrue(_screen.Hero.Steering);
            Assert.AreEqual("You", _screen.FightHud.HeroName);
            Assert.AreEqual(hero.Hp + "/" + hero.Stats.MaxHp, _screen.FightHud.HeroHpText);
            int x = hero.X, y = hero.Y;

            yield return Keys(Key.D);
            Assert.AreEqual(1000, Held.MoveX, "D: right");
            Assert.AreEqual(0, Held.MoveY);
            Ticks(8);
            Assert.AreEqual(x + 8 * hero.Speed, hero.X, "Eight ticks at the hero's speed");
            Assert.AreEqual(y, hero.Y);
            yield return null;
            Assert.AreEqual(new Vector2(hero.X, hero.Y), _screen.Arena.UnitPoint(hero.Id), "The model walks with it");

            yield return Keys(Key.W);
            Assert.AreEqual(0, Held.MoveX);
            Assert.AreEqual(1000, Held.MoveY, "W: away from the players");
            yield return Keys(Key.S, Key.A);
            Assert.AreEqual(-707, Held.MoveX, "a diagonal is no faster");
            Assert.AreEqual(-707, Held.MoveY);
            yield return Keys(Key.RightArrow);
            Assert.AreEqual(1000, Held.MoveX, "the arrows steer too");
            yield return Keys();
            Assert.AreEqual(0, Held.MoveX, "let go: it stands");
            Assert.AreEqual(0, Held.MoveY);
            int stop = hero.X;
            Ticks(5);
            Assert.AreEqual(stop, hero.X);

            // The mouse aims: at the point of the table under it, at a toy's height; a ring marks it.
            var middle = _screen.World.ArenaPoint(A.Width / 2, A.Depth / 2) + new Vector3(0f, ArenaView.AimHeight, 0f);
            yield return MouseAt(Cam.WorldToScreenPoint(middle), false);
            Assert.Less(Mathf.Abs(Held.AimX - A.Width / 2), 2 * HeroControl.AimStep, "aim x");
            Assert.Less(Mathf.Abs(Held.AimY - A.Depth / 2), 2 * HeroControl.AimStep, "aim y");
            Assert.IsTrue(_screen.Arena.AimShown, "The aim ring is on the table");
            Assert.Less(Vector2.Distance(new Vector2(_screen.Arena.AimPoint.x, _screen.Arena.AimPoint.z), new Vector2(middle.x, middle.z)), 0.1f);
        }

        [UnityTest]
        public IEnumerator TheWallStopsTheHero_ADashToo()
        {
            yield return StartFight();
            var hero = Fight.HeroOf(0);
            var wall = Run.Map.Obstacles[0];
            int stop = wall.MinX - hero.Radius;
            yield return Keys(Key.D);
            Ticks(20);
            Assert.AreEqual(stop, hero.X, "Against the wall, not in it");
            Ticks(5);
            Assert.AreEqual(stop, hero.X, "It stays there");

            yield return Keys(Key.D, Key.Space);
            yield return Keys(Key.D);
            Ticks(1);
            Assert.IsTrue(hero.Dashing, "A dash into the wall");
            for (int t = 0; t < A.DashTicks; t++)
            {
                Assert.LessOrEqual(hero.X, stop, "The dash does not go through the wall");
                Ticks(1);
            }
            Assert.AreEqual(stop, hero.X);
        }

        [UnityTest]
        public IEnumerator AClickOnAnEnemyInReach_HitsIt()
        {
            yield return StartFight();
            var hero = Fight.HeroOf(0);
            // Round 1's army shoots from afar: the test brings one enemy within the bare key's punch.
            var enemy = Fight.Fighters.First(f => f.Side == Side.Enemy);
            int ex = hero.X + 800, ey = hero.Y;
            enemy.X = ex;
            enemy.Y = ey;
            var at = ScreenOf(enemy);
            yield return MouseAt(at, false);
            // A change of aim alone goes once a tick: one tick for it to reach the run, then the enemy back in place.
            Ticks(1);
            yield return null;
            yield return null;
            enemy.X = ex;
            enemy.Y = ey;
            int hp = enemy.Hp;
            Assert.Less(Mathf.Abs(Held.AimX - enemy.X), 2 * HeroControl.AimStep, "The pointer aims at the enemy");
            Assert.Less(Mathf.Abs(Held.AimY - enemy.Y), 2 * HeroControl.AimStep);
            Assert.IsFalse(Held.Attack);

            int events = Fight.Events.Count;
            yield return MouseAt(at, true);
            Assert.IsTrue(Held.Attack, "Left button: use the tool");
            yield return MouseAt(at, false);
            Assert.IsTrue(Held.Attack, "A click shorter than a tick still counts");
            Ticks(1);
            Assert.IsTrue(Fight.Events.Skip(events).Any(e => e.Type == ArenaEventType.Hit && e.Unit == hero.Id && e.Target == enemy.Id),
                "The click hit the enemy under the pointer");
            Assert.Less(enemy.Hp, hp);
            yield return null;
            Assert.IsTrue(_screen.Arena.IsFlashing(enemy.Id), "The enemy flashes white");
            Assert.Greater(_screen.Arena.Floaters, 0, "The damage shows over it");
            yield return null;
            Assert.IsFalse(Held.Attack, "Let go after the tick");
        }

        [UnityTest]
        public IEnumerator SpaceDashes_OneTapOneDash()
        {
            yield return StartFight();
            var hero = Fight.HeroOf(0);
            yield return Keys(Key.D);
            Ticks(2);
            Assert.AreEqual(Strings.Get("hud.dash_ready"), _screen.FightHud.DashText);
            int x = hero.X;

            yield return Keys(Key.D, Key.Space);
            Assert.IsTrue(Held.Dash, "Space: dash");
            yield return Keys(Key.D);
            Assert.IsTrue(Held.Dash, "A tap shorter than a tick still counts");
            Ticks(1);
            Assert.IsTrue(hero.Dashing);
            Assert.AreEqual(x + hero.Speed * A.DashSpeedPercent / 100, hero.X, "Three times as fast");
            yield return null;
            Assert.IsFalse(Held.Dash, "One tap, one dash");
            Assert.AreEqual(Strings.Get("hud.dash"), _screen.FightHud.DashText, "Recharging");
            Assert.Less(_screen.FightHud.DashFill, 0.1f);

            Ticks(A.DashCooldownTicks + 10);
            Assert.AreEqual(1, Fight.Events.Count(e => e.Type == ArenaEventType.Dash && e.Unit == hero.Id), "Holding nothing, no more dashes");
            yield return null;
            Assert.AreEqual(Strings.Get("hud.dash_ready"), _screen.FightHud.DashText);
            Assert.AreEqual(1f, _screen.FightHud.DashFill);
        }

        [UnityTest]
        public IEnumerator TheBotsHeroWindsUpTheDownedHero()
        {
            yield return StartFight(2);
            var me = Fight.HeroOf(0);
            var bot = Fight.HeroOf(1);
            Assert.IsFalse(me.Ai);
            Assert.IsTrue(bot.Ai, "Player 2 is a bot on autopilot");
            HoldArmy();
            Assert.AreEqual(1, _screen.FightHud.MatesShown, "The teammate's card");
            StringAssert.StartsWith("Bot 2 · ", _screen.FightHud.MateText(0));

            KnockDown(me, bot.X, bot.Y + 1500);
            Ticks(1);
            yield return null;
            Assert.IsTrue(_screen.Arena.WindRingShown(me.Id), "A ring around the downed hero");
            StringAssert.StartsWith("Down", _screen.FightHud.HeroState);
            Assert.IsFalse(_screen.Hero.Steering, "Nothing to steer while down");

            for (int t = 0; t < 200 && me.Down; t++) Ticks(1);
            Assert.IsFalse(me.Down, "Wound up");
            var up = Fight.Events.Last(e => e.Type == ArenaEventType.Up && e.Target == me.Id);
            Assert.AreEqual(bot.Id, up.Unit, "By the bot, not by itself");
            Assert.AreEqual(me.Stats.MaxHp * A.WindHpPercent / 100, up.Amount, "Up with windHpPercent of its HP");
            yield return null;
            Assert.IsFalse(_screen.Arena.WindRingShown(me.Id));
            Assert.IsTrue(_screen.Hero.Steering, "Back on its feet, back in the player's hands");
        }

        [UnityTest]
        public IEnumerator HoldingENearADownedTeammate_WindsThemUp()
        {
            yield return StartFight(2);
            var me = Fight.HeroOf(0);
            var bot = Fight.HeroOf(1);
            HoldArmy();
            KnockDown(bot, me.X, me.Y - 800);
            Ticks(1);
            yield return null;
            Assert.AreEqual(Strings.Format("hud.wind_hint", "Bot 2"), _screen.FightHud.HintText);

            yield return Keys(Key.E);
            Assert.IsTrue(Held.Wind, "E: wind up");
            Ticks(5);
            yield return null;
            Assert.AreEqual(Strings.Format("hud.winding", "Bot 2"), _screen.FightHud.HintText);
            Assert.AreEqual(5, bot.WindProgress);
            Ticks(A.WindTicks - 5);
            Assert.IsFalse(bot.Down, "Two seconds of E");
            Assert.AreEqual(me.Id, Fight.Events.Last(e => e.Type == ArenaEventType.Up && e.Target == bot.Id).Unit, "Wound up by the player");
            yield return Keys();
            yield return null;
            Assert.AreEqual("", _screen.FightHud.HintText);
        }
    }
}
