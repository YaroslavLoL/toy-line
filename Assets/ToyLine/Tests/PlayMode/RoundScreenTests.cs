using System.Collections;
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
    /// holds still and only the parts a test puts there are on it.
    /// </summary>
    public class RoundScreenTests
    {
        private ScreenRouter _router;
        private RoundScreen _screen;

        private RunSession Run { get { return _router.Run; } }
        private Camera Cam { get { return _router.Canvas.worldCamera; } }

        [UnitySetUp]
        public IEnumerator StartRun()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _router = Object.FindAnyObjectByType<GameBoot>().Router;
            _router.GameSpeed = 0f;
            _router.NewRun(21);
            _screen = _router.Round;
            yield return null;
            Assert.AreSame(_screen, _router.Active);
            Assert.AreEqual(0, Run.BuildTick, "Game speed 0: the clock stands");
        }

        [TearDown]
        public void RestoreTime() { Time.timeScale = 1f; }

        private Vector2 Center(RectTransform rt)
        {
            return RectTransformUtility.WorldToScreenPoint(Cam, rt.TransformPoint(rt.rect.center));
        }

        /// <summary>Puts one part on the belt and waits a frame for its tile.</summary>
        private IEnumerator OnBelt(string id, int stars = 1)
        {
            int instance = Run.PutOnBelt(id, stars);
            yield return null;
            _lastPart = instance;
            Assert.IsNotNull(_screen.Belt.PartTile(instance), "The belt shows the part");
        }

        private int _lastPart;

        private Vector2 LastPart { get { return Center(_screen.Belt.PartTile(_lastPart)); } }

        private IEnumerator GrabAndDropOnFrame(string id, int frame, int stars = 1)
        {
            yield return OnBelt(id, stars);
            _screen.Builder.Press(LastPart);
            _screen.Builder.Release(Center(_screen.Bench.Frame(frame)));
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

            _screen.Builder.Release(Center(_screen.Bench.Frame(1)));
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

            _screen.Builder.Press(Center(_screen.Bench.Bin));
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
            _screen.Builder.Release(Center(_screen.Bench.Frame(0)));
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
            Assert.AreEqual(1, _screen.Table.ToyTiles);
            Assert.IsNotNull(_screen.Table.ToyTile(toy.ToyId));

            _screen.Builder.Press(_screen.Table.CellCenter(5, 0, Cam));
            Assert.AreEqual(BuildInput.DragKind.Toy, _screen.Builder.Dragging);
            yield return null;
            Assert.IsNull(_screen.Table.ToyTile(toy.ToyId), "The dragged toy leaves its cell");
            _screen.Builder.Release(_screen.Table.CellCenter(2, 4, Cam));
            Assert.AreEqual(2, toy.X);
            Assert.AreEqual(4, toy.Y);

            yield return OnBelt("saw");
            _screen.Builder.Press(LastPart);
            _screen.Builder.Release(_screen.Table.CellCenter(2, 4, Cam));
            Assert.AreEqual(2, toy.Parts.Tool.Stars, "Dropping a matching part on a toy merges it");

            _screen.Builder.Press(_screen.Table.CellCenter(2, 4, Cam));
            _screen.Builder.Release(Center(_screen.Bench.Bin));
            Assert.AreEqual(0, Run.Toys.Count, "A toy dropped on the bin is scrapped");
            yield return null;
            Assert.AreEqual(0, _screen.Table.ToyTiles);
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
                var frame = Center(_screen.Bench.Frame(0));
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
            Assert.AreEqual(0, _screen.Table.ToyTiles, "Build tiles are hidden during the battle");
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
            Assert.AreEqual(1, _screen.Table.ToyTiles, "The toy is back on the table for Build");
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
