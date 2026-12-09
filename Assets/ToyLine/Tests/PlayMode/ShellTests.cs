using System.Collections;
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
    /// <summary>M0-T7/T8: the game shell. Menu → Play → round 1, the clock, Esc pause, and a whole run walkable through the screens.</summary>
    public class ShellTests
    {
        private ScreenRouter _router;

        [UnitySetUp]
        public IEnumerator LoadMain()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _router = Object.FindAnyObjectByType<GameBoot>().Router;
            Assert.IsNotNull(_router, "GameBoot did not build the ScreenRouter");
        }

        [TearDown]
        public void RestoreTime() { Time.timeScale = 1f; }

        [UnityTest]
        public IEnumerator StartsInTheMenuWithAnEmptySeed()
        {
            Assert.IsNull(_router.Run);
            Assert.AreSame(_router.Menu, _router.Active);
            Assert.AreEqual("", _router.Menu.SeedField.text, "Empty seed field = a random seed");
            Assert.AreNotEqual(0UL, _router.Menu.Seed);
            yield break;
        }

        [UnityTest]
        public IEnumerator PlayStartsRoundOneWithTheTypedSeed()
        {
            _router.Menu.SeedField.text = "4242";
            _router.Menu.PlayButton.onClick.Invoke();
            yield return null;

            var run = _router.Run;
            Assert.IsNotNull(run);
            Assert.AreEqual(4242UL, run.Seed, "The typed seed is used");
            Assert.AreEqual(1, run.PlayerCount, "M0 is solo");
            Assert.AreEqual(1, run.Round);
            Assert.AreEqual(Phase.Build, run.Phase);
            Assert.AreSame(_router.Round, _router.Active);
            Assert.AreEqual("Round 1/12", _router.Round.Hud.RoundText);
            Assert.AreEqual("Springs 3/3", _router.Round.Hud.SpringsText);
            StringAssert.StartsWith("Build · ", _router.Round.Hud.StatusText);
        }

        [UnityTest]
        public IEnumerator TheClockTicksTheRunInGameTime()
        {
            _router.NewRun(5);
            yield return null;
            int start = _router.Run.BuildTick;
            float t0 = Time.time;
            yield return new WaitForSeconds(0.5f);
            int ticks = _router.Run.BuildTick - start;
            float elapsed = Time.time - t0;
            int expected = Mathf.FloorToInt(elapsed * _router.Data.Balance.TicksPerSecond);
            Assert.That(ticks, Is.InRange(expected - 2, expected + 2), "~20 ticks per second of game time");
        }

        [UnityTest]
        public IEnumerator EscPausesAndResumes()
        {
            var settings = InputSystem.settings;
            var background = settings.backgroundBehavior;
            var editorFocus = settings.editorInputBehaviorInPlayMode;
            // Batchmode has no focused Game view; let the test keyboard reach the game anyway.
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            try
            {
                yield return Press(keyboard, Key.Escape);
                Assert.IsFalse(_router.IsPaused, "Esc does nothing in the main menu");

                _router.NewRun(7);
                yield return null;

                yield return Press(keyboard, Key.Escape);
                Assert.IsTrue(_router.IsPaused);
                Assert.AreEqual(0f, Time.timeScale);
                Assert.IsTrue(_router.Pause.IsVisible);
                StringAssert.StartsWith("Seed 7 ", _router.Pause.InfoText, "The pause menu shows the seed");

                int tick = _router.Run.BuildTick;
                for (int i = 0; i < 10; i++) yield return null;
                Assert.AreEqual(tick, _router.Run.BuildTick, "The run does not tick while paused");

                yield return Press(keyboard, Key.Escape);
                Assert.IsFalse(_router.IsPaused);
                Assert.AreEqual(1f, Time.timeScale);
                Assert.IsFalse(_router.Pause.IsVisible);
            }
            finally
            {
                InputSystem.RemoveDevice(keyboard);
                settings.backgroundBehavior = background;
                settings.editorInputBehaviorInPlayMode = editorFocus;
            }
        }

        [UnityTest]
        public IEnumerator PauseButtonsResumeAndLeaveToMenu()
        {
            _router.NewRun(11);
            yield return null;
            _router.Round.Hud.PauseButton.onClick.Invoke();
            Assert.IsTrue(_router.IsPaused);
            _router.Pause.ResumeButton.onClick.Invoke();
            Assert.IsFalse(_router.IsPaused);

            _router.TogglePause();
            _router.Pause.MenuButton.onClick.Invoke();
            yield return null;
            Assert.IsFalse(_router.IsPaused);
            Assert.IsNull(_router.Run);
            Assert.AreSame(_router.Menu, _router.Active);
            Assert.AreEqual(1f, Time.timeScale);
        }

        [UnityTest]
        public IEnumerator ReadyGoesThroughTheSinkAndCanBeTakenBack()
        {
            _router.NewRun(13);
            yield return null;
            Assert.AreSame(_router.Round.Hud.ReadyButton, _router.Round.PrimaryButton);
            int logged = _router.Run.Log.Count;
            _router.Round.Hud.ReadyButton.onClick.Invoke();
            Assert.IsTrue(_router.Run.Players[0].Ready);
            Assert.AreEqual(logged + 1, _router.Run.Log.Count, "Ready is a logged command");
            yield return null;
            Assert.AreEqual("Not Ready", Ui.LabelOf(_router.Round.Hud.ReadyButton).text);
            _router.Round.Hud.ReadyButton.onClick.Invoke();
            Assert.IsFalse(_router.Run.Players[0].Ready);
        }

        /// <summary>
        /// Pressing the primary button of each screen (Ready, Continue) walks a run to its end. Nothing is built and no
        /// key is pressed, so the hero is a bare key standing still and every fight is lost: the run ends in DEFEAT after as many rounds as there
        /// are springs. The fights play live, with no Continue; each result waits for Continue, and the last one leads
        /// to the end screen.
        /// </summary>
        [UnityTest]
        public IEnumerator PrimaryButtonsWalkARunToDefeat()
        {
            _router.NewRun(1);
            _router.GameSpeed = 20f;
            yield return null;
            var cfg = _router.Data.Balance;
            int results = 0, fightFrames = 0;
            float giveUp = Time.realtimeSinceStartup + 90f;
            while (!_router.Run.IsOver && Time.realtimeSinceStartup < giveUp)
            {
                var run = _router.Run;
                Assert.AreSame(_router.ScreenFor(run.Phase), _router.Active);
                if (run.Phase == Phase.Battle)
                {
                    fightFrames++;
                    Assert.IsFalse(run.Players[0].Autopilot, "Solo, the player steers their hero (M1.5-A5)");
                    Assert.IsFalse(_router.Round.Hud.ContinueButton.gameObject.activeSelf, "No Continue while the fight is on");
                }
                else if (run.Phase == Phase.Result)
                {
                    Assert.AreEqual("Battle lost", _router.Round.Hud.StatusText);
                    results++;
                    _router.Round.PrimaryButton.onClick.Invoke();
                }
                else if (!run.Players[0].Ready)
                {
                    _router.Round.PrimaryButton.onClick.Invoke();
                }
                yield return null;
            }
            Assert.AreEqual(Phase.Lost, _router.Run.Phase);
            Assert.Greater(fightFrames, 0, "The fights were shown");
            Assert.AreEqual(cfg.Lives, _router.Run.Round, "Each empty round costs a spring");
            Assert.AreEqual(cfg.Lives - 1, results, "Continue after every fight but the last");
            Assert.IsTrue(_router.Run.History.All(r => r.BuildTicks == cfg.Build.ReadyMinTicks), "Ready ends Build at the minimum");
            Assert.AreSame(_router.Round, _router.Active, "The last fight is shown before the end screen");
            Assert.AreEqual("Battle lost", _router.Round.Hud.StatusText);
            Assert.AreSame(_router.Round.Hud.ContinueButton, _router.Round.PrimaryButton);
            _router.Round.PrimaryButton.onClick.Invoke();
            yield return null;
            Assert.AreSame(_router.End, _router.Active);
            Assert.AreEqual("DEFEAT", _router.End.TitleText);
            Assert.AreEqual("Round 3 of 12", _router.End.RoundText);

            _router.End.PrimaryButton.onClick.Invoke();
            yield return null;
            Assert.AreSame(_router.Menu, _router.Active);
            Assert.IsNull(_router.Run);
        }

        private static IEnumerator Press(Keyboard keyboard, Key key)
        {
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            yield return null;
        }
    }
}
