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
    /// one pass through a real (virtual) mouse, and the battle playback. Build tests run at game speed 0, so the belt
    /// holds still and only the parts a test puts there are on it. M1.5-D3: the table is 3D, points are picked through
    /// it, and every test runs at 1920×1080 and at 1280×800 (the camera renders into a texture of that size).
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
            _screen.Builder.Release(_screen.Table.CellCenter(9, 3, Cam)); // the enemy half: nothing to drop on
            Assert.AreEqual("owl_head", Run.Players[0].Hand.Def.Id, "Still in hand");
            Assert.AreEqual(BuildInput.DragKind.None, _screen.Builder.Dragging);

            _screen.Builder.Press(Bin);
            Assert.IsTrue(Run.Players[0].Hand.IsEmpty, "A click on the bin scraps it");
            Assert.AreEqual(CommandType.Scrap, Run.Log[Run.Log.Count - 1].Command.Type);
        }

        [UnityTest]
        public IEnumerator ARefusedPlacementShakesAndKeepsThePart()
        {
            yield return GrabAndDropOnFrame("saw", 0);
            yield return OnBelt("hammer");
            _screen.Builder.Press(LastPart);
            int logged = Run.Log.Count;
            _screen.Builder.Release(Frame(0));
            Assert.IsFalse(_screen.Builder.LastResult.Accepted);
            Assert.AreEqual("slot taken", _screen.Builder.LastResult.Reason);
            Assert.AreEqual("hammer", Run.Players[0].Hand.Def.Id, "The part goes back to the hand");
            Assert.IsTrue(_screen.Hand.IsShaking);
            Assert.AreEqual(logged, Run.Log.Count, "A refusal changes nothing");
        }

        [UnityTest]
        public IEnumerator AFullFrameBecomesAToyThatCanBeMovedMergedAndScrapped()
        {
            yield return GrabAndDropOnFrame("knight_helmet", 0);
            yield return GrabAndDropOnFrame("tin_can", 0);
            yield return GrabAndDropOnFrame("saw", 0);
            Assert.AreEqual(1, Run.Toys.Count, "The full frame became a toy");
            var toy = Run.Toys[0];
            Assert.AreEqual(5, toy.X, "First free cell: column 5, top");
            Assert.AreEqual(0, toy.Y);
            yield return null;
            Assert.AreEqual(1, _screen.Table.ToysShown);
            Assert.IsTrue(_screen.Table.ShowsToy(toy.ToyId));

            _screen.Builder.Press(_screen.Table.CellCenter(5, 0, Cam));
            Assert.AreEqual(BuildInput.DragKind.Toy, _screen.Builder.Dragging);
            yield return null;
            Assert.IsFalse(_screen.Table.ShowsToy(toy.ToyId), "The dragged toy leaves its cell");
            _screen.Builder.Release(_screen.Table.CellCenter(2, 4, Cam));
            Assert.AreEqual(2, toy.X);
            Assert.AreEqual(4, toy.Y);

            yield return OnBelt("saw");
            _screen.Builder.Press(LastPart);
            _screen.Builder.Release(_screen.Table.CellCenter(2, 4, Cam));
            Assert.AreEqual(2, toy.Parts.Tool.Stars, "Dropping a matching part on a toy merges it");

            _screen.Builder.Press(_screen.Table.CellCenter(2, 4, Cam));
            _screen.Builder.Release(Bin);
            Assert.AreEqual(0, Run.Toys.Count, "A toy dropped on the bin is scrapped");
            yield return null;
            Assert.AreEqual(0, _screen.Table.ToysShown);
        }

        [UnityTest]
        public IEnumerator RightClickPingsWithoutACommand()
        {
            _screen.Ping(_screen.Table.CellCenter(3, 3, Cam));
            Assert.AreEqual(1, _screen.Hand.Pings);
            Assert.AreEqual(0, Run.Log.Count);
            for (float t = 0f; t < HandView.PingSeconds + 0.2f; t += Time.unscaledDeltaTime) yield return null;
            Assert.AreEqual(0, _screen.Hand.Pings, "The ping fades");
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
        public IEnumerator TheBattlePlaysBackAtTwoSpeedsAndMatchesCore()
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
            yield return null;
            var replay = _screen.Replay;
            Assert.IsNotNull(replay, "The screen plays the battle");
            Assert.AreEqual(replay.Units.Count, _screen.Table.UnitTiles);
            Assert.AreEqual(0, _screen.Table.ToysShown, "Build tiles are hidden during the battle");
            Assert.IsFalse(_screen.Hud.ContinueButton.gameObject.activeSelf, "Continue only after the battle");

            _router.GameSpeed = 1f;
            _screen.Hud.Speed2Button.onClick.Invoke();
            Assert.AreEqual(2f, _screen.BattleSpeed);
            int before = replay.Tick;
            yield return new WaitForSeconds(0.5f);
            Assert.Greater(replay.Tick - before, 14, "×2 plays ~40 ticks per second");

            _screen.FinishBattle();
            Assert.IsTrue(replay.IsDone);
            Assert.AreEqual(Run.LastBattle.Result.Checksum, replay.Checksum(), "The screen showed the battle Core computed");
            for (int i = 0; i < replay.Units.Count; i++)
                if (!replay.Units[i].Alive) Assert.IsFalse(_screen.Table.IsUnitVisible(i), "Dead units fell off the table");
            yield return null;
            Assert.IsTrue(_screen.Hud.ContinueButton.gameObject.activeSelf);
            StringAssert.StartsWith("Battle ", _screen.Hud.StatusText);

            _screen.Hud.ContinueButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(2, Run.Round);
            Assert.AreEqual(Phase.Build, Run.Phase);
            Assert.AreEqual(0, _screen.Table.UnitTiles);
            Assert.AreEqual(1, _screen.Table.ToysShown, "The toy is back on the table for Build");
        }

        [UnityTest]
        public IEnumerator TheTableFillsTheScreenUnderTheHud()
        {
            yield return OnBelt("saw");
            float scale = Mathf.Sqrt(_width / 1920f * (_height / 1080f));
            float hudBottom = _height - HudView.Height * scale;
            var world = _screen.World;
            int last = Run.Config.Board.Columns - 1, bottom = Run.Config.Board.Rows - 1;
            var points = new List<Vector3>
            {
                world.CellPoint(0, 0) + new Vector3(-0.5f, 1f, 0.5f), // the far corners, as high as a toy
                world.CellPoint(last, 0) + new Vector3(0.5f, 1f, 0.5f),
                world.CellPoint(0, bottom) + new Vector3(-0.5f, 0f, -0.5f),
                world.CellPoint(last, bottom) + new Vector3(0.5f, 0f, -0.5f),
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
            float cell = Vector2.Distance(_screen.Table.CellCenter(5, 3, Cam), _screen.Table.CellCenter(6, 3, Cam));
            Assert.Greater(cell, 80f * _height / 1080f, "A cell in the middle of the board is wide enough to read");
        }

        [UnityTest]
        public IEnumerator PointingAtAToysHead_PicksTheToy_NotTheCellBehindIt()
        {
            yield return GrabAndDropOnFrame("knight_helmet", 0);
            yield return GrabAndDropOnFrame("tin_can", 0);
            yield return GrabAndDropOnFrame("saw", 0);
            var toy = Run.Toys[0];
            Assert.IsTrue(Run.Apply(Command.MoveToy(0, toy.ToyId, 2, 4)).Accepted);
            yield return null;
            var model = _screen.Table.ToyModelOf(toy.ToyId);
            Assert.IsNotNull(model, "The toy stands on the board");
            Assert.Less(Vector3.Distance(_screen.Table.CellPoint(2, 4), model.transform.position), 0.001f, "In its cell");
            var b = ToyKit.Bounds(model);
            Vector2 head = Cam.WorldToScreenPoint(new Vector3(b.center.x, b.max.y - 0.04f, b.center.z));
            int x, y;
            Assert.IsTrue(_screen.Table.CellAt(head, Cam, out x, out y));
            Assert.Less(y, 4, "On the table, the head is over a row further back");
            Assert.AreEqual(toy.ToyId, _screen.Builder.ToyUnder(head));

            _screen.Builder.Press(head);
            Assert.AreEqual(BuildInput.DragKind.Toy, _screen.Builder.Dragging);
            Assert.AreEqual(toy.ToyId, _screen.Builder.DraggedToy);
            _screen.Builder.Release(head);
            Assert.AreEqual(2, toy.X, "A click is not a move");
            Assert.AreEqual(4, toy.Y);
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

            Assert.AreEqual(BuildInput.TargetKind.None, _screen.Builder.TargetAt(_screen.Table.CellCenter(9, 3, Cam)).Kind, "An empty cell of the enemy half");
            _screen.Hover.Show(_screen.Builder.TargetAt(_screen.Table.CellCenter(9, 3, Cam)), _screen, Run, Vector2.zero, Look.Player);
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
