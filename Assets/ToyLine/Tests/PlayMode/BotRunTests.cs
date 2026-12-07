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
    /// M0-T9: whole runs through the real screens. A bot plays the local player through <see cref="ICommandSink"/>
    /// (the way the mouse does), the <see cref="GameClock"/> ticks the run, and the HUD buttons move between rounds.
    /// The run must end exactly as <see cref="BotRunner.Play(ulong, System.Collections.Generic.IReadOnlyList{IBuildPolicy}, ulong, BalanceConfig, PartCatalog)"/>
    /// ends it in Core.
    /// </summary>
    public class BotRunTests
    {
        /// <summary>SynergyBot (Wood, seed % 3) wins this seed with 3 springs left (found with the bot simulation).</summary>
        public const ulong WinSeed = 5;
        /// <summary>RandomBot loses its last spring in round 12 on this seed.</summary>
        public const ulong LoseSeed = 2;

        private const float GameSpeed = 100f;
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
        /// Every battle of a run is played out on the screen at ×2 (no skipping), and what the screen ends on is Core's
        /// battle: the same checksum and event count, dead units gone, live units on their cells, and the right result.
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
            var expected = BotRunner.Play(seed, BotRunner.Team(kind, 1, seed), seed, data.Balance, data.Catalog);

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
                if (run.Phase != Phase.Build && round.Replay != null && round.Replay.Report == run.LastBattle)
                {
                    if (watchBattles) yield return WatchBattle(round, run, deadline);
                    else round.FinishBattle();
                    Assert.IsTrue(round.Replay.IsDone);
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
            CollectionAssert.AreEqual(expected.History.Select(h => h.Won + "/" + h.BattleTicks + "/" + h.Toys).ToList(),
                run.History.Select(h => h.Won + "/" + h.BattleTicks + "/" + h.Toys).ToList());
            Assert.AreEqual(run.History.Count, _battlesShown, "Every battle, the final one too, was shown and dismissed");
        }

        private IEnumerator WatchBattle(RoundScreen round, RunSession run, float deadline)
        {
            var replay = round.Replay;
            var result = replay.Result;
            round.Hud.Speed2Button.onClick.Invoke();
            Assert.AreEqual(2f, round.BattleSpeed);
            Assert.AreEqual(replay.Units.Count, round.Table.UnitTiles, "One tile per unit");
            while (!replay.IsDone)
            {
                Assert.Less(Time.realtimeSinceStartup, deadline, "The battle of round " + run.Round + " did not finish");
                yield return null;
            }
            float settle = Time.time + 1f; // one second of game time: deaths finish fading out
            while (Time.time < settle) yield return null;

            string where = "round " + replay.Report.Round;
            Assert.AreEqual(result.Checksum, replay.Checksum(), "Checksum of the battle on screen, " + where);
            Assert.AreEqual(result.Events.Count, replay.EventsPlayed, where);
            foreach (var u in replay.Units)
            {
                Assert.AreEqual(u.Alive, round.Table.IsUnitVisible(u.Id), "Unit " + u.Id + " visible = alive, " + where);
                if (u.Alive) Assert.AreEqual(new Vector2(u.X, u.Y), round.Table.UnitCell(u.Id), "Unit " + u.Id + " cell, " + where);
            }
            Assert.AreEqual(Strings.Get(result.TeamWon ? "hud.battle_won" : "hud.battle_lost"), round.Hud.StatusText, where);
            Assert.IsTrue(round.Hud.ContinueButton.gameObject.activeSelf, "Continue appears when the battle ends");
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
                host.BeforeTick += Act;
            }

            public int Sent { get; private set; }
            public int Rejected { get; private set; }

            private void Act()
            {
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
