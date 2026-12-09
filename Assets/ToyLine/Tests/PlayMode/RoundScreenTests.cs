using System.Collections;
using System.Collections.Generic;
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
    /// M0-T8: the round screen. Mouse rules of Build through <see cref="BuildInput"/> at the screen points of the views,
    /// one pass through a real (virtual) mouse, and the live fight in 3D (M1.5-A4, A5; steering is <see cref="ArenaFightTests"/>). Build tests run at game speed 0, so the
    /// belt holds still and only the parts a test puts there are on it. M1.5-D3: the table is 3D, points are picked
    /// through it, and every test runs at 1920×1080 and at 1280×800 (the camera renders into a texture of that size).
    /// </summary>
    [TestFixture(1920, 1080)]
    [TestFixture(1280, 800)]
    public class RoundScreenTests
    {
        private readonly int _width;
        private readonly int _height;
        private ScreenRouter _router;
        private RoundScreen _screen;
        private RenderTexture _target;

        public RoundScreenTests(int width, int height)
        {
            _width = width;
            _height = height;
        }

        private RunSession Run { get { return _router.Run; } }
        private Camera Cam { get { return _router.Canvas.worldCamera; } }

        [UnitySetUp]
        public IEnumerator StartRun()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _router = Object.FindAnyObjectByType<GameBoot>().Router;
            _target = new RenderTexture(_width, _height, 24);
            Cam.targetTexture = _target;
            _router.GameSpeed = 0f;
            _router.NewRun(21);
            _screen = _router.Round;
            yield return null;
            Assert.AreEqual(_width, Cam.pixelWidth);
            Assert.AreSame(_screen, _router.Active);
            Assert.AreEqual(0, Run.BuildTick, "Game speed 0: the clock stands");
            Assert.IsFalse(Run.Players[0].Autopilot, "Solo, the player steers their hero (M1.5-A5)");
        }

        [TearDown]
        public void RestoreTime()
        {
            Time.timeScale = 1f;
            var cam = Camera.main;
            if (cam != null) cam.targetTexture = null;
            if (_target != null)
            {
                _target.Release();
                Object.Destroy(_target);
            }
        }

        private Vector2 Frame(int index) { return _screen.Bench.FramePoint(index, Cam); }
        private Vector2 Bin { get { return _screen.Bench.BinPoint(Cam); } }

        /// <summary>Puts one part on the belt and waits a frame for its tile.</summary>
        private IEnumerator OnBelt(string id, int stars = 1)
        {
            int instance = Run.PutOnBelt(id, stars);
            yield return null;
            _lastPart = instance;
            Assert.IsTrue(_screen.Belt.Shows(instance), "The belt shows the part");
        }

        private int _lastPart;

        /// <summary>A point of the enemy's zone, where nothing of the player's stands.</summary>
        private Vector2 EnemyZone { get { return _screen.Table.ArenaCenter(Run.Config.Arena.Width - 2000, Run.Config.Arena.Depth / 2, Cam); } }

        private Vector2 LastPart { get { return _screen.Belt.PartPoint(_lastPart, Cam); } }

        private IEnumerator GrabAndDropOnFrame(string id, int frame, int stars = 1)
        {
            yield return OnBelt(id, stars);
            _screen.Builder.Press(LastPart);
            _screen.Builder.Release(Frame(frame));
            Assert.IsTrue(_screen.Builder.LastResult.Accepted, "Place " + id + ": " + _screen.Builder.LastResult);
        }

        [UnityTest]
        public IEnumerator DragFromTheBeltOntoAFrame()
        {
            yield return OnBelt("saw", 2);
            _screen.Builder.Press(LastPart);
            Assert.AreEqual("saw", Run.Players[0].Hand.Def.Id, "Press on a belt part grabs it");
            Assert.AreEqual(BuildInput.DragKind.Part, _screen.Builder.Dragging);
            Assert.IsNull(Run.FindOnBelt(_lastPart));

            _screen.Builder.Release(Frame(1));
            Assert.IsTrue(Run.Players[0].Hand.IsEmpty);
            Assert.AreEqual("saw", Run.Players[0].Frames[1].Tool.Def.Id);
            Assert.AreEqual(2, Run.Players[0].Frames[1].Tool.Stars);
            yield return null;
            StringAssert.Contains("Saw", _screen.Bench.SlotText(1, Slot.Tool));
            Assert.AreEqual(0, _screen.Belt.Count);
        }

        [UnityTest]
        public IEnumerator ReleasedOverNothingThePartStaysInHandAndTheNextClickPlacesIt()
        {
            yield return OnBelt("owl_head");
            _screen.Builder.Press(LastPart);
            _screen.Builder.Release(EnemyZone); // nothing to drop on
            Assert.AreEqual("owl_head", Run.Players[0].Hand.Def.Id, "Still in hand");
            Assert.AreEqual(BuildInput.DragKind.None, _screen.Builder.Dragging);

            _screen.Builder.Press(Bin);
            Assert.IsTrue(Run.Players[0].Hand.IsEmpty, "A click on the bin scraps it");
            Assert.AreEqual(CommandType.Scrap, Run.Log[Run.Log.Count - 1].Command.Type);
        }

        [UnityTest]
        public IEnumerator ARefusedPlacementShakesAndKeepsThePart()
        {
            yield return GrabAndDropOnFrame("saw", 0, 3);
            yield return OnBelt("saw");
            _screen.Builder.Press(LastPart);
            int logged = Run.Log.Count;
            _screen.Builder.Release(Frame(0));
            Assert.IsFalse(_screen.Builder.LastResult.Accepted);
            Assert.AreEqual("too many stars", _screen.Builder.LastResult.Reason);
            Assert.AreEqual("saw", Run.Players[0].Hand.Def.Id, "The part goes back to the hand");
            Assert.IsTrue(_screen.Hand.IsShaking);
            Assert.AreEqual(logged, Run.Log.Count, "A refusal changes nothing");
        }

        [UnityTest]
        public IEnumerator AnotherPartDroppedOnYourFrameSwapsWithTheOneThere()
        {
            yield return GrabAndDropOnFrame("saw", 0, 2);
            yield return OnBelt("hammer");
            _screen.Builder.Press(LastPart);
            _screen.Builder.Release(Frame(0));
            Assert.IsTrue(_screen.Builder.LastResult.Accepted, _screen.Builder.LastResult.ToString());
            Assert.AreEqual("hammer", Run.Players[0].Frames[0].Tool.Def.Id);
            Assert.AreEqual("saw*2", Run.Players[0].Hand.ToString(), "The old part comes to hand");
            yield return null;
            Assert.IsTrue(_screen.Hand.HoldsPart);
        }

        [UnityTest]
        public IEnumerator AFullFrameBecomesAToyInFormationThatCanBeMergedAndScrapped()
        {
            yield return GrabAndDropOnFrame("knight_helmet", 0);
            yield return GrabAndDropOnFrame("tin_can", 0);
            yield return GrabAndDropOnFrame("saw", 0);
            Assert.AreEqual(1, Run.Toys.Count, "The full frame became a toy");
            var toy = Run.Toys[0];
            var spot = Run.Lineup()[0];
            Assert.AreSame(toy, spot.Toy, "The first toy is the hero, in front");
            yield return null;
            Assert.AreEqual(1, _screen.Table.ToysShown);
            var model = _screen.Table.ToyModelOf(toy.ToyId);
            Assert.Less(Vector3.Distance(_screen.Table.ArenaPoint(spot.X, spot.Y), model.transform.localPosition), 0.001f, "At its spot");
            var at = _screen.Table.ArenaCenter(spot.X, spot.Y, Cam);

            yield return OnBelt("saw");
            _screen.Builder.Press(LastPart);
            _screen.Builder.Release(at);
            Assert.AreEqual(2, toy.Parts.Tool.Stars, "Dropping a matching part on a toy merges it");

            int logged = Run.Log.Count;
            _screen.Builder.Press(at);
            Assert.AreEqual(BuildInput.DragKind.Toy, _screen.Builder.Dragging);
            yield return null;
            Assert.IsFalse(_screen.Table.ShowsToy(toy.ToyId), "The dragged toy is in the hand");
            _screen.Builder.Release(EnemyZone);
            Assert.AreEqual(logged, Run.Log.Count, "Toys are not moved: let go elsewhere, it goes back");
            yield return null;
            Assert.IsTrue(_screen.Table.ShowsToy(toy.ToyId));

            _screen.Builder.Press(at);
            _screen.Builder.Release(Bin);
            Assert.AreEqual(0, Run.Toys.Count, "A toy dropped on the bin is scrapped");
            yield return null;
            Assert.AreEqual(0, _screen.Table.ToysShown);
        }

        [UnityTest]
        public IEnumerator BenchNamesSitUnderTheirBenches_FromTheFirstFrameOfANewSize()
        {
            // Labels over 3D places used to be put through the canvas's plane, which catches up with the camera only when
            // it renders: the first frame after a resize put them a screen off (and the screenshots at 1280×800 read
            // exactly that frame), and during the flight to the arena they trailed by a frame.
            AssertTitleUnderBench(_width, _height);
            int width = _width == 1920 ? 1280 : 1920, height = _width == 1920 ? 800 : 1080;
            var other = new RenderTexture(width, height, 24);
            Cam.targetTexture = other;
            yield return null;
            AssertTitleUnderBench(width, height);
            Cam.targetTexture = _target;
            yield return null;
            AssertTitleUnderBench(_width, _height);
            other.Release();
            Object.Destroy(other);
        }

        /// <summary>"Your bench" is where it will be drawn: under its frames' middle, inside the view.</summary>
        private void AssertTitleUnderBench(int width, int height)
        {
            Assert.AreEqual(width, Cam.pixelWidth);
            Assert.AreEqual("Your bench", _screen.Bench.SeatTitle(0));
            var title = _screen.Bench.TitleRect(0);
            var space = ((RectTransform)title.parent).rect;
            var at = title.anchoredPosition + new Vector2(0f, BenchView.TitleNudge);
            var want = Cam.WorldToScreenPoint(_screen.Bench.TitlePoint(0));
            float fx = (at.x - space.xMin) / space.width, fy = (at.y - space.yMin) / space.height;
            Assert.AreEqual(want.x / width, fx, 0.005f, "across, at " + width + "x" + height);
            Assert.AreEqual(want.y / height, fy, 0.005f, "up, at " + width + "x" + height);
            Assert.That(fx, Is.InRange(0.05f, 0.95f));
            Assert.That(fy, Is.InRange(0.005f, 0.5f));
        }

        [UnityTest]
        public IEnumerator RightClickPingsWithoutACommand()
        {
            int logged = Run.Log.Count;
            _screen.Ping(_screen.Table.ArenaCenter(4000, 3000, Cam));
            Assert.AreEqual(1, _screen.Cursors.Pings, "A ring and a \"!\" on the table");
            Assert.AreEqual(logged, Run.Log.Count);
            for (float t = 0f; t < CursorsView.PingSeconds + 0.2f; t += Time.unscaledDeltaTime) yield return null;
            Assert.AreEqual(0, _screen.Cursors.Pings, "The ping fades");
        }

        [UnityTest]
        public IEnumerator TheRealMouseGrabsAndDrops()
        {
            var settings = InputSystem.settings;
            var background = settings.backgroundBehavior;
            var editorFocus = settings.editorInputBehaviorInPlayMode;
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                yield return OnBelt("cork_popper");
                yield return MouseAt(mouse, LastPart, false);
                yield return MouseAt(mouse, LastPart, true);
                Assert.AreEqual("cork_popper", Run.Players[0].Hand.Def.Id, "Left press grabbed the part");
                var frame = Frame(0);
                yield return MouseAt(mouse, frame, true);
                Assert.IsTrue(_screen.Hand.HoldsPart, "The part follows the cursor");
                yield return MouseAt(mouse, frame, false);
                Assert.AreEqual("cork_popper", Run.Players[0].Frames[0].Tool.Def.Id, "Left release dropped it on the frame");
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                settings.backgroundBehavior = background;
                settings.editorInputBehaviorInPlayMode = editorFocus;
            }
        }

        [UnityTest]
        public IEnumerator TheFightPlaysLive_AndTheResultWaitsForContinue()
        {
            yield return GrabAndDropOnFrame("bear_head", 0, 3);
            yield return GrabAndDropOnFrame("plush_belly", 0, 3);
            yield return GrabAndDropOnFrame("cork_popper", 0, 3);
            Assert.AreEqual(1, Run.Toys.Count);

            _screen.Hud.ReadyButton.onClick.Invoke();
            _router.GameSpeed = 20f;
            float deadline = Time.realtimeSinceStartup + 20f;
            while (Run.Phase == Phase.Build && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.AreEqual(Phase.Battle, Run.Phase);
            _router.GameSpeed = 1f;
            yield return null;
            var fight = Run.Fight;
            Assert.AreEqual(fight.Fighters.Count, _screen.Arena.Units, "A model per fighter");
            Assert.AreEqual(0, _screen.Table.ToysShown, "Build models are hidden during the fight");
            Assert.IsFalse(_screen.Hud.ContinueButton.gameObject.activeSelf, "Continue only after the fight");
            Assert.IsFalse(fight.HeroOf(0).Ai, "The player steers the hero");
            Assert.IsTrue(_screen.FightHud.Visible);
            Assert.AreEqual("You", _screen.FightHud.HeroName);
            Assert.IsTrue(_screen.Arena.HasHeroRing(fight.HeroOf(0).Id), "The hero stands on a ring in its player's colour");
            Assert.AreSame(Run.Map, _screen.Arena.Map);
            Assert.AreEqual(Run.Map.Obstacles.Count, _screen.Arena.Obstacles, "The map's obstacles stand on the mat");

            int before = fight.Tick;
            yield return new WaitForSeconds(0.5f);
            Assert.That(fight.Tick - before, Is.InRange(6, 14), "The fight runs at 20 ticks a second");
            // Each model stands over its fighter on screen: at most a tick of movement behind it.
            foreach (var f in fight.Fighters)
            {
                if (!_screen.Arena.IsUnitVisible(f.Id)) continue;
                var over = (Vector2)Cam.WorldToScreenPoint(_screen.World.ArenaPoint(f.X, f.Y) + new Vector3(0f, ArenaView.AimHeight, 0f));
                Assert.Less(Vector2.Distance(over, _screen.Arena.UnitScreenPoint(f.Id)), 0.03f * _width, "Fighter " + f.Id + "'s model on screen");
            }
            StringAssert.StartsWith(fight.InCountdown ? "Get ready" : "Fight", _screen.Hud.StatusText);

            // The camera has flown to the arena: the mat fills the screen between the HUD and the fight's cards.
            yield return new WaitForSecondsRealtime(RoundScreen.FlightSeconds);
            Assert.AreEqual(1f, _screen.ToArena, "The camera is on the arena");
            float scale = Mathf.Sqrt(_width / 1920f * (_height / 1080f));
            float hudBottom = _height - HudView.Height * scale, cardsTop = FightHud.Height * scale;
            var a = Run.Config.Arena;
            float left = float.MaxValue, right = float.MinValue;
            foreach (var corner in new[] { new Vector2(0, 0), new Vector2(a.Width, 0), new Vector2(0, a.Depth), new Vector2(a.Width, a.Depth) })
            {
                var v = Cam.WorldToScreenPoint(_screen.World.ArenaPoint(corner.x, corner.y));
                Assert.That(v.x, Is.InRange(0f, _width), "Arena corner " + corner + " across the screen");
                Assert.That(v.y, Is.InRange(cardsTop, hudBottom), "Arena corner " + corner + " between the bars");
                left = Mathf.Min(left, v.x);
                right = Mathf.Max(right, v.x);
            }
            Assert.Greater(right - left, 0.85f * _width, "The arena fills the screen across");

            _router.GameSpeed = 20f;
            deadline = Time.realtimeSinceStartup + 30f;
            while (Run.Phase == Phase.Battle && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.AreEqual(Phase.Result, Run.Phase);
            yield return null;
            foreach (var f in fight.Fighters)
                if (f.Hp <= 0 && !f.Down) Assert.IsFalse(_screen.Arena.IsUnitVisible(f.Id), "The fallen fell off the table");
            Assert.IsTrue(_screen.Hud.ContinueButton.gameObject.activeSelf);
            StringAssert.StartsWith("Battle ", _screen.Hud.StatusText);
            Assert.AreEqual(fight.Fighters.Count, _screen.Arena.Units, "The result stays on the table");
            Assert.AreEqual(Strings.Get(fight.Result.TeamWon ? "fight.won" : "fight.lost"), _screen.FightHud.BigText, "The banner");

            _router.GameSpeed = 0f;
            _screen.Hud.ContinueButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(2, Run.Round);
            Assert.AreEqual(Phase.Build, Run.Phase);
            Assert.AreEqual(0, _screen.Arena.Units);
            Assert.IsFalse(_screen.FightHud.Visible);
            Assert.AreEqual(1, _screen.Table.ToysShown, "The toy is back on the table for Build");
            Assert.AreSame(Run.Map, _screen.Arena.Map, "Round 2's map is on the table in Build");
            yield return new WaitForSecondsRealtime(RoundScreen.FlightSeconds + 0.1f);
            Assert.AreEqual(0f, _screen.ToArena, "The camera is back over the whole table");
        }

        [UnityTest]
        public IEnumerator TheTableFillsTheScreenUnderTheHud()
        {
            yield return OnBelt("saw");
            float scale = Mathf.Sqrt(_width / 1920f * (_height / 1080f));
            float hudBottom = _height - HudView.Height * scale;
            var world = _screen.World;
            var a = Run.Config.Arena;
            var points = new List<Vector3>
            {
                world.ArenaPoint(0, a.Depth) + new Vector3(0f, 1f, 0f), // the far corners, as high as a toy
                world.ArenaPoint(a.Width, a.Depth) + new Vector3(0f, 1f, 0f),
                world.ArenaPoint(0, 0),
                world.ArenaPoint(a.Width, 0),
                world.HopperPoint,
                world.BeltPoint(1f),
                world.BinVolume.min,
            };
            for (int seat = 0; seat < _screen.Bench.Seats; seat++)
                for (int f = 0; f < Run.Config.Build.Frames; f++)
                {
                    points.Add(world.JigVolume(seat, f).min);
                    points.Add(world.JigVolume(seat, f).max);
                }
            foreach (var p in points)
            {
                var v = Cam.WorldToScreenPoint(p);
                Assert.That(v.x, Is.InRange(0f, _width), p + " is across the screen");
                Assert.That(v.y, Is.InRange(0f, hudBottom), p + " is under the HUD");
            }
            int mid = a.Depth / 2;
            float step = Vector2.Distance(_screen.Table.ArenaCenter(a.Width / 2, mid, Cam), _screen.Table.ArenaCenter(a.Width / 2 + Formation.Step, mid, Cam));
            Assert.Greater(step, 64f * _height / 1080f, "Toys a formation step apart in the middle of the arena are far enough apart to read");
        }

        [UnityTest]
        public IEnumerator PointingAtAToysHead_PicksTheToy_NotTheTableBehindIt()
        {
            yield return GrabAndDropOnFrame("knight_helmet", 0);
            yield return GrabAndDropOnFrame("tin_can", 0);
            yield return GrabAndDropOnFrame("saw", 0);
            var toy = Run.Toys[0];
            var spot = Run.Lineup()[0];
            yield return null;
            var model = _screen.Table.ToyModelOf(toy.ToyId);
            Assert.IsNotNull(model, "The toy stands on the arena");
            var b = ToyKit.Bounds(model);
            Vector2 head = Cam.WorldToScreenPoint(new Vector3(b.center.x, b.max.y - 0.04f, b.center.z));
            int x, y;
            Assert.IsTrue(_screen.Table.ArenaAt(head, Cam, out x, out y));
            Assert.Greater(y, spot.Y + 300, "On the table, the head is over a point further back");
            Assert.AreEqual(toy.ToyId, _screen.Builder.ToyUnder(head));

            int logged = Run.Log.Count;
            _screen.Builder.Press(head);
            Assert.AreEqual(BuildInput.DragKind.Toy, _screen.Builder.Dragging);
            Assert.AreEqual(toy.ToyId, _screen.Builder.DraggedToy);
            _screen.Builder.Release(head);
            Assert.AreEqual(logged, Run.Log.Count, "A click on a toy does nothing");
            Assert.AreEqual(1, Run.Toys.Count);
        }

        [UnityTest]
        public IEnumerator AFrameStandShowsEachPartInItsSlot_AndTheHoverNamesWhatIsUnderThePointer()
        {
            yield return GrabAndDropOnFrame("bear_head", 1, 2);
            yield return null;
            var head = _screen.Bench.SlotModel(0, 1, Slot.Head);
            Assert.IsNotNull(head, "The head stands on the stand");
            Assert.Less(Vector3.Distance(ToyKit.SlotPosition(Slot.Head), head.transform.localPosition), 0.001f, "In the head's slot");
            Assert.IsNull(_screen.Bench.SlotModel(0, 1, Slot.Body), "The body slot is still empty");
            Assert.IsNull(_screen.Bench.SlotModel(0, 0, Slot.Head), "Frame 1 is untouched");

            var target = _screen.Builder.TargetAt(Frame(1));
            Assert.AreEqual(BuildInput.TargetKind.Frame, target.Kind);
            Assert.AreEqual(1, target.Id);
            Assert.AreEqual(0, target.Owner);
            _screen.Hover.Show(target, _screen, Run, Vector2.zero, Look.Player);
            Assert.IsTrue(_screen.Hover.Outlined);
            StringAssert.Contains("Bear Head", _screen.Hover.Text);
            StringAssert.Contains("Body", _screen.Hover.Text);

            yield return OnBelt("wrench", 3);
            target = _screen.Builder.TargetAt(LastPart);
            Assert.AreEqual(BuildInput.TargetKind.Part, target.Kind);
            Assert.AreEqual(_lastPart, target.Id);
            _screen.Hover.Show(target, _screen, Run, Vector2.zero, Look.Player);
            StringAssert.Contains("Wrench", _screen.Hover.Text);
            StringAssert.Contains("Tool", _screen.Hover.Text);
            StringAssert.Contains("Plush", _screen.Hover.Text);

            Assert.AreEqual(BuildInput.TargetKind.None, _screen.Builder.TargetAt(EnemyZone).Kind, "The enemy's empty zone");
            _screen.Hover.Show(_screen.Builder.TargetAt(EnemyZone), _screen, Run, Vector2.zero, Look.Player);
            Assert.IsFalse(_screen.Hover.Outlined);
            Assert.AreEqual("", _screen.Hover.Text);
        }

        [UnityTest]
        public IEnumerator TheHopperShowsTheNextPart()
        {
            yield return null;
            StringAssert.StartsWith("Next: ", _screen.Belt.NextText);
            StringAssert.Contains(Run.Upcoming.Def.Name, _screen.Belt.NextText);
        }

        private static IEnumerator MouseAt(Mouse mouse, Vector2 position, bool leftDown)
        {
            var state = new MouseState { position = position };
            if (leftDown) state = state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(mouse, state);
            yield return null;
            yield return null;
        }
    }
}
