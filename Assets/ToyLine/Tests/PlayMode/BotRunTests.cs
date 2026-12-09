using System.Collections;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ToyLine.Game.Tests
{
    /// <summary>
    /// M0-T9: whole runs through the real screens. A bot builds for the local player through <see cref="ICommandSink"/>
    /// (the way the mouse does), the round screen puts the hero on autopilot (until A5), the <see cref="GameClock"/>
    /// ticks Build and the fights, and the HUD buttons move between rounds. The run must end exactly as
    /// <see cref="BotRunner.Play(ulong, System.Collections.Generic.IReadOnlyList{IBuildPolicy}, ulong, Rules)"/> ends it in Core.
    /// </summary>
    public class BotRunTests
    {
        /// <summary>SynergyBot (Wood, seed % 3) wins this seed with 3 springs left (found with the bot simulation).</summary>
        public const ulong WinSeed = 5;
        /// <summary>RandomBot loses its last spring in round 12 on this seed.</summary>
        public const ulong LoseSeed = 6;

        private const float GameSpeed = 100f;
        /// <summary>Fights watched frame by frame run at this speed.</summary>
        private const float WatchSpeed = 8f;
        private const float RunSeconds = 180f;

        private ScreenRouter _router;
        private int _battlesShown;

        [UnitySetUp]
        public IEnumerator LoadMain()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _router = Object.FindAnyObjectByType<GameBoot>().Router;
        }

        [TearDown]
        public void RestoreTime() { Time.timeScale = 1f; }

        [UnityTest]
        public IEnumerator RunWinsWithBot()
        {
            yield return PlayRun(WinSeed, "synergy", watchBattles: false);
            Assert.AreEqual(Phase.Won, _router.Run.Phase);
            Assert.AreEqual("VICTORY", _router.End.TitleText);
            Assert.AreEqual("Round 12 of 12", _router.End.RoundText);
        }

        [UnityTest]
        public IEnumerator RunLosesWithRandomBot()
        {
            yield return PlayRun(LoseSeed, "random", watchBattles: false);
            Assert.AreEqual(Phase.Lost, _router.Run.Phase);
            Assert.AreEqual(0, _router.Run.Lives);
            Assert.AreEqual("DEFEAT", _router.End.TitleText);
            Assert.AreEqual("Round 12 of 12", _router.End.RoundText);
        }

        /// <summary>
        /// Every fight of a run is watched on the screen frame by frame: a model for each fighter, each where its fighter
        /// is, the fallen gone, and the result on the HUD.
        /// </summary>
        [UnityTest]
        public IEnumerator ScreenRecordsMatchCore()
        {
            yield return PlayRun(WinSeed, "synergy", watchBattles: true);
            Assert.AreEqual(12, _battlesShown);
        }

        private IEnumerator PlayRun(ulong seed, string kind, bool watchBattles)
        {
            var data = _router.Data;
            var expected = BotRunner.Play(seed, BotRunner.Team(kind, 1, seed), seed, data.Rules);

            _router.NewRun(seed);
            var run = _router.Run;
            var round = _router.Round;
            var bot = new BotPlayer(_router.Host, BotRunner.Team(kind, 1, seed)[0], seed);
            _router.GameSpeed = GameSpeed;
            _battlesShown = 0;

            float deadline = Time.realtimeSinceStartup + RunSeconds;
            while (_router.Active != _router.End)
            {
                Assert.Less(Time.realtimeSinceStartup, deadline, "The run did not end in time (round " + run.Round + ", " + run.Phase + ")");
                Assert.AreSame(round, _router.Active, "Only the round screen until the end");
                if (run.Phase == Phase.Battle && watchBattles) yield return WatchFight(round, run, deadline);
                if (run.Phase == Phase.Result || round.Holds)
                {
                    Assert.IsTrue(round.Hud.ContinueButton.gameObject.activeSelf || !watchBattles, "Continue after the fight");
                    round.Hud.ContinueButton.onClick.Invoke();
                    _battlesShown++;
                }
                yield return null;
            }

            Assert.AreEqual(0, bot.Rejected, "The bot sent a command the run refused");
            Assert.Greater(bot.Sent, 0);
            Assert.AreEqual(expected.Phase, run.Phase, "The screens ended the run differently from Core");
            Assert.AreEqual(expected.Round, run.Round);
            Assert.AreEqual(expected.Lives, run.Lives);
            Assert.AreEqual(expected.Log.Count, run.Log.Count);
            Assert.IsTrue(run.Players[0].Autopilot, "The bot's hero fought on autopilot (solo, the screen leaves the hero to the player)");
            CollectionAssert.AreEqual(expected.History.Select(h => h.Won + "/" + h.BattleTicks + "/" + h.Toys).ToList(),
                run.History.Select(h => h.Won + "/" + h.BattleTicks + "/" + h.Toys).ToList());
            Assert.AreEqual(run.History.Count, _battlesShown, "Every battle, the final one too, was shown and dismissed");
        }

        private IEnumerator WatchFight(RoundScreen round, RunSession run, float deadline)
        {
            var fight = run.Fight;
            string where = "round " + run.Round;
            _router.GameSpeed = WatchSpeed;
            while (run.Phase == Phase.Battle)
            {
                Assert.Less(Time.realtimeSinceStartup, deadline, "The fight of " + where + " did not finish");
                yield return null;
                if (run.Phase != Phase.Battle) break; // it ended this frame: the result is checked below
                Assert.AreEqual(fight.Fighters.Count, round.Arena.Units, "One model per fighter, " + where);
                Assert.IsFalse(round.Hud.ContinueButton.gameObject.activeSelf, "No Continue during the fight");
                CheckModels(round, fight, where);
            }
            yield return null;
            CheckModels(round, fight, where);
            Assert.AreEqual(Strings.Get(fight.Result.TeamWon ? "hud.battle_won" : "hud.battle_lost"), round.Hud.StatusText, where);
            Assert.IsTrue(round.Hud.ContinueButton.gameObject.activeSelf, "Continue appears when the fight ends");
            _router.GameSpeed = GameSpeed;
        }

        /// <summary>Every fighter still in it has its model going to its spot; the fallen are gone.</summary>
        private static void CheckModels(RoundScreen round, ArenaSim fight, string where)
        {
            foreach (var f in fight.Fighters)
            {
                bool inIt = f.Hp > 0 || f.Down;
                Assert.AreEqual(inIt, round.Arena.IsUnitVisible(f.Id), "Fighter " + f.Id + " shown = still in, " + where);
                if (inIt) Assert.AreEqual(new Vector2(f.X, f.Y), round.Arena.UnitPoint(f.Id), "Fighter " + f.Id + " spot, " + where);
            }
        }

        /// <summary>
        /// One bot as the local player, with <see cref="BotRunner"/>'s timing: a reaction delay of
        /// <see cref="BotRunner.MinDelayTicks"/>–<see cref="BotRunner.MaxDelayTicks"/> ticks drawn from
        /// <c>Derive(policySeed, player)</c>, acting right before the tick. So the run matches <c>BotRunner.Play</c>.
        /// </summary>
        private sealed class BotPlayer
        {
            private readonly ICommandSink _sink;
            private readonly RunSession _run;
            private readonly IBuildPolicy _bot;
            private Rng _rng;
            private int _due;

            public BotPlayer(LocalHost host, IBuildPolicy bot, ulong policySeed)
            {
                _sink = host;
                _run = host.Run;
                _bot = bot;
                _rng = new Rng(Rng.Derive(policySeed, host.LocalPlayer));
                // As BotRunner.Play: the bot's hero fights on autopilot, asked for before the first tick.
                if (!_sink.Send(Command.SetAutopilot(host.LocalPlayer, true)).Accepted) Rejected++;
                host.BeforeTick += Act;
            }

            public int Sent { get; private set; }
            public int Rejected { get; private set; }

            private void Act()
            {
                if (_run.Phase != Phase.Build) return;
                if (_run.BuildTick == 0) _due = Delay();
                if (_run.BuildTick < _due) return;
                var command = _bot.Next(_run, _sink.LocalPlayer, ref _rng);
                if (command != null)
                {
                    Sent++;
                    if (!_sink.Send(command).Accepted) Rejected++;
                }
                _due = _run.BuildTick + Delay();
            }

            private int Delay() { return _rng.Range(BotRunner.MinDelayTicks, BotRunner.MaxDelayTicks + 1); }
        }
    }
}
