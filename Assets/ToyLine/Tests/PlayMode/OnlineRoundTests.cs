using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using ToyLine.Core;
using ToyLine.Core.Net;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ToyLine.Game.Tests
{
    /// <summary>
    /// M1-T6: the online round through the real screens, on a <see cref="LoopbackNetwork"/> in this process. The other
    /// players are headless (a <see cref="NetClient"/> or <see cref="NetHost"/> with bots), pumped every frame on the
    /// same real-time clock as the game's session.
    /// </summary>
    public class OnlineRoundTests
    {
        private static readonly LinkConditions Link = new LinkConditions(20, 5, 0);

        private ScreenRouter _router;
        private PeerPump _pump;
        private LoopbackNetwork _net;

        [UnitySetUp]
        public IEnumerator LoadMain()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _router = Object.FindAnyObjectByType<GameBoot>().Router;
            _pump = new GameObject("Peers").AddComponent<PeerPump>();
            _net = new LoopbackNetwork(Link, 1);
        }

        [TearDown]
        public void RestoreTime()
        {
            if (_router != null) _router.ToMenu();
            Time.timeScale = 1f;
        }

        private GameData Data { get { return _router.Data; } }
        private Camera Cam { get { return _router.Canvas.worldCamera; } }
        private RoundScreen Round { get { return _router.Round; } }

        private NetClient HeadlessClient(string name)
        {
            var c = new NetClient(_net.CreateEnd(name), Data.Rules, GameVersion.DataHash(Data), GameVersion.Probe(Data), name);
            c.Connect("host");
            _pump.Each += (dt, now) => c.Update(now);
            return c;
        }

        /// <summary>A headless host ticked 20 times a second of game time, like the game's own host.</summary>
        private NetHost HeadlessHost()
        {
            var host = new NetHost(_net.CreateEnd("host"), Data.Rules, GameVersion.DataHash(Data), GameVersion.Probe(Data), "Bot Host");
            var clock = new GameClock(() => host.Run, host.Tick, Data.Balance.TicksPerSecond);
            _pump.Each += (dt, now) =>
            {
                host.Update(now);
                if (host.State == HostState.Running) clock.Advance(dt);
            };
            return host;
        }

        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out: " + what);
                yield return null;
            }
        }

        private void BotOnClient(NetClient c, string kind, ulong seed)
        {
            var bot = new BotDriver(BotRunner.Team(kind, 4, seed)[0], c.Player, seed);
            c.BeforeStep += () =>
            {
                var cmd = bot.Next(c.Run);
                if (cmd != null) c.Send(cmd);
            };
            int voted = 0;
            _pump.Each += (dt, now) =>
            {
                if (c.State != ClientState.Running || c.Run.Phase != Phase.Result || voted == c.Run.Round) return;
                voted = c.Run.Round;
                c.Vote(VoteKind.Continue, true);
            };
        }

        // ---------------------------------------------------------------- the game hosts

        // M1-T9: the game hosting 2, 3 and 4 players, each a whole run with bots.

        [UnityTest]
        public IEnumerator HostWithOneBotClient_PlaysARunToTheEnd() { return HostPlaysARunToTheEnd(2); }

        [UnityTest]
        public IEnumerator HostWithTwoBotClients_PlaysARunToTheEnd() { return HostPlaysARunToTheEnd(3); }

        [UnityTest]
        public IEnumerator HostWithThreeBotClients_PlaysARunToTheEnd() { return HostPlaysARunToTheEnd(4); }

        private IEnumerator HostPlaysARunToTheEnd(int players)
        {
            int others = players - 1;
            // The player log: the run's start and its summary, for friends to send after a playtest.
            LogAssert.Expect(LogType.Log, new Regex(@"^\[ToyLine\] hosting on Loopback"));
            LogAssert.Expect(LogType.Log, new Regex(@"^\[ToyLine\] run started: seed \d+, " + players + " players$"));
            LogAssert.Expect(LogType.Log, new Regex(@"^\[ToyLine\] run over at round \d+ \((Won|Lost)\), " + players + @" players, desyncs 0, sent [\d.]+ KB, received [\d.]+ KB$"));
            var session = new HostSession(Data, _net.CreateEnd("host"), "Host");
            _router.Begin(session);
            // One at a time, so "Bot n" is player n (with jitter, Hellos sent together arrive in any order).
            var clients = new List<NetClient>();
            for (int i = 1; i <= others; i++)
            {
                var c = HeadlessClient("Bot " + i);
                clients.Add(c);
                yield return Until(() => c.State == ClientState.Lobby, 5f, "Bot " + i + " in");
            }
            yield return Until(() => clients.All(c => c.State == ClientState.Lobby) && session.Players.Count == players, 5f, "lobby of " + players);
            Assert.AreSame(_router.Lobby, _router.Active);
            Assert.IsFalse(_router.Lobby.StartButton.interactable);
            foreach (var c in clients) c.SetLobbyReady(true);
            yield return Until(() => session.CanStart, 5f, "everyone ready");
            Assert.IsTrue(_router.Lobby.StartButton.interactable);

            foreach (var c in clients) BotOnClient(c, "greedy", 31);
            int cursorFrame = 0;
            _pump.Each += (dt, now) =>
            {
                cursorFrame++;
                foreach (var c in clients) c.SendCursor(300 + 200 * c.Player, 500 + (cursorFrame % 50), c.Player == others ? "saw" : null, 2);
            };
            var hostBot = new BotDriver(BotRunner.Team("greedy", 4, 31)[0], 0, 31);
            session.Net.BeforeTick += () =>
            {
                var cmd = hostBot.Next(session.Run);
                if (cmd != null) session.Send(cmd);
            };

            _router.Lobby.StartButton.onClick.Invoke();
            yield return Until(() => _router.Active == Round && clients.All(c => c.State == ClientState.Running), 5f, "round 1 everywhere");
            _router.GameSpeed = 10f;
            yield return Until(() => Round.Cursors.Visible == others, 5f, others + " cursors");

            // Teammates' benches: names in their seats, and their cursors with what they hold.
            Assert.AreEqual("Your bench", Round.Bench.SeatTitle(0));
            for (int seat = 1; seat <= others; seat++)
            {
                Assert.AreEqual(seat, Round.Bench.SeatPlayer(seat));
                Assert.AreEqual("Bot " + seat, Round.Bench.SeatTitle(seat));
            }
            StringAssert.Contains("Saw", Round.Cursors.HeldText(others));

            _router.GameSpeed = 50f;
            float deadline = Time.realtimeSinceStartup + 240f;
            while (!(session.Run.IsOver && _router.Active == _router.End))
            {
                // The host's player watches each fight to its end, then votes Continue (the bots too).
                var phase = session.Run.Phase;
                if ((phase == Phase.Result || Round.Holds) && Round.Hud.ContinueButton.IsVisible() && !session.VotedContinue)
                    Round.Hud.ContinueButton.onClick.Invoke();
                if (Time.realtimeSinceStartup > deadline) Assert.Fail("The run did not end in time (round " + session.Run.Round + ")");
                yield return null;
            }
            _router.GameSpeed = 1f;
            yield return new WaitForSecondsRealtime(0.3f);

            ulong hash = session.Run.StateHash();
            var r = session.Run;
            Assert.AreEqual(RunSession.Replay(r.Seed, r.PlayerCount, Data.Rules, r.Log).StateHash(), hash);
            foreach (var c in clients)
            {
                Assert.AreEqual(hash, c.Run.StateHash(), "player " + c.Player);
                Assert.AreEqual(0, c.Desyncs, string.Join("\n", c.Log));
            }
            Assert.AreEqual(0, session.Net.Desyncs);
            Assert.AreEqual(players, r.PlayerCount);
            Assert.That(r.Log.Select(l => l.Command.Player).Distinct().Count(), Is.EqualTo(players), "everyone played");
            Assert.IsTrue(r.Players.All(p => p.Autopilot), "every hero on autopilot (the screen's and the bots')");
            Assert.IsTrue(_router.End.BackToLobbyButton.IsVisible());

            _router.End.BackToLobbyButton.onClick.Invoke();
            yield return null;
            Assert.AreSame(_router.Lobby, _router.Active);
            yield return Until(() => clients.All(c => c.State == ClientState.Lobby), 5f, "everyone back in the lobby");
        }

        [UnityTest]
        public IEnumerator Host_EscOpensAMenuWithoutPausing_AndLeavingEndsTheGameForAll()
        {
            var session = new HostSession(Data, _net.CreateEnd("host"), "Host");
            _router.Begin(session);
            var client = HeadlessClient("Bot 1");
            yield return Until(() => client.State == ClientState.Lobby, 5f, "lobby");
            client.SetLobbyReady(true);
            yield return Until(() => session.CanStart, 5f, "ready");
            session.StartRun(5);
            yield return Until(() => _router.Active == Round && client.State == ClientState.Running, 5f, "round 1");

            _router.TogglePause();
            Assert.IsTrue(_router.MenuOpen);
            Assert.IsFalse(_router.IsPaused);
            Assert.IsTrue(_router.Pause.LeaveButton.IsVisible());
            Assert.IsFalse(_router.Pause.MenuButton.IsVisible());
            int tick = session.Run.BuildTick;
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.Greater(session.Run.BuildTick, tick, "the game goes on behind the menu");

            _router.Pause.LeaveButton.onClick.Invoke();
            yield return null;
            Assert.AreSame(_router.Menu, _router.Active);
            yield return Until(() => client.State == ClientState.HostLeft, 5f, "the client hears Host left");
        }

        [UnityTest]
        public IEnumerator Host_AClientWhoLeavesGetsAGreyLeftBench()
        {
            var session = new HostSession(Data, _net.CreateEnd("host"), "Host");
            _router.Begin(session);
            var a = HeadlessClient("Ann");
            yield return Until(() => a.State == ClientState.Lobby, 5f, "Ann in");
            var b = HeadlessClient("Bob");
            yield return Until(() => b.State == ClientState.Lobby, 5f, "Bob in");
            a.SetLobbyReady(true);
            b.SetLobbyReady(true);
            yield return Until(() => session.CanStart, 5f, "ready");
            session.StartRun(6);
            yield return Until(() => _router.Active == Round && b.State == ClientState.Running, 5f, "round 1");

            b.Leave();
            yield return Until(() => session.Run.Players[2].Left, 5f, "Bob left");
            yield return null;
            int seat = Round.Bench.SeatOf(2);
            Assert.AreEqual("Bob · left", Round.Bench.SeatTitle(seat));
            Assert.AreEqual("Ann", Round.Bench.SeatTitle(Round.Bench.SeatOf(1)));
            Assert.AreEqual(2, session.Voters);
        }

        // ---------------------------------------------------------------- the game joins

        private IEnumerator JoinAsClient(NetHost host, ulong seed)
        {
            var session = new ClientSession(Data, _net.CreateEnd("me"), "Me", "host");
            _router.Begin(session);
            yield return Until(() => session.LocalPlayer == 1 && _router.Active == _router.Lobby, 5f, "lobby");
            Assert.IsTrue(_router.Lobby.ReadyButton.IsVisible());
            Assert.IsFalse(_router.Lobby.StartButton.IsVisible());
            _router.Lobby.ReadyButton.onClick.Invoke();
            yield return Until(() => host.CanStart, 5f, "client ready");
            host.StartRun(seed);
            yield return Until(() => _router.Active == Round, 5f, "round 1 on the client");
        }

        [UnityTest]
        public IEnumerator Client_GrabsAtOnce_IsSnatched_AndVotesContinue()
        {
            var host = HeadlessHost();
            yield return JoinAsClient(host, 8);
            var session = (ClientSession)_router.Session;
            var run = session.Run;
            yield return Until(() => run.Belt.Any(p => Round.Belt.Shows(p.InstanceId)), 10f, "a part on the client's belt");

            // Optimistic grab: in hand at once, gone from the belt, while the run has not seen it yet.
            int id = run.Belt.Last(p => Round.Belt.Shows(p.InstanceId)).InstanceId;
            Round.Builder.Press(Round.Belt.PartPoint(id, Cam));
            Assert.IsTrue(Round.Builder.LastResult.Accepted);
            Assert.IsFalse(session.Hand.IsEmpty, "in hand at once");
            Assert.IsTrue(run.Players[1].Hand.IsEmpty, "the run waits for the host");
            yield return null;
            Assert.IsFalse(Round.Belt.Shows(id), "hidden on the belt");
            yield return Until(() => !run.Players[1].Hand.IsEmpty, 5f, "the host's step puts it in the run");
            Round.Builder.Release(Round.Bench.BinPoint(Cam));
            Assert.IsTrue(session.Hand.IsEmpty);
            yield return Until(() => run.Players[1].Hand.IsEmpty && session.Prediction.Count == 0, 5f, "scrapped");

            // Snatched: the host's player takes a part the client still sees on its belt.
            Func<BeltPart> onBoth = () => run.Belt.LastOrDefault(p => Round.Belt.Shows(p.InstanceId) && host.Run.FindOnBelt(p.InstanceId) != null);
            yield return Until(() => onBoth() != null, 10f, "a part on both belts");
            int contested = onBoth().InstanceId;
            Assert.IsTrue(host.Send(Command.Grab(0, contested)).Accepted);
            Round.Builder.Press(Round.Belt.PartPoint(contested, Cam));
            Assert.IsTrue(Round.Builder.LastResult.Accepted, "the client did not know yet");
            yield return Until(() => Round.Hand.ShowsSnatched, 5f, "snatched!");
            Assert.IsTrue(session.Hand.IsEmpty, "rolled back");
            Round.Builder.Cancel();

            // The fight plays on the client too; Continue is a vote: the result ends for everyone once both have voted.
            host.Send(Command.SetReady(0, true));
            Round.Hud.ReadyButton.onClick.Invoke();
            _router.GameSpeed = 20f;
            yield return Until(() => run.Phase == Phase.Battle, 20f, "fight");
            Assert.IsFalse(Round.Hud.ContinueButton.IsVisible(), "no Continue during the fight");
            yield return Until(() => Round.Table.UnitTiles == run.Fight.Fighters.Count, 5f, "the fighters on the client's table");
            Assert.IsTrue(run.Players[1].Autopilot, "the client's hero is on autopilot");
            yield return Until(() => run.Phase == Phase.Result, 60f, "the fight's result");
            yield return null;
            Assert.IsTrue(Round.Hud.ContinueButton.IsVisible());
            StringAssert.StartsWith("Continue 0/2", Ui.LabelOf(Round.Hud.ContinueButton).text);
            Round.Hud.ContinueButton.onClick.Invoke();
            yield return Until(() => host.ContinueVotes.Contains(1), 5f, "the host has our vote");
            yield return Until(() => Ui.LabelOf(Round.Hud.ContinueButton).text.StartsWith("Continue 1/2"), 5f, "the count shows it");
            host.Vote(VoteKind.Continue, true);
            yield return Until(() => run.Round == 2 && run.Phase == Phase.Build, 5f, "round 2");
            Assert.AreEqual(0, session.Net.Desyncs, string.Join("\n", session.Net.Log));
        }

        [UnityTest]
        public IEnumerator Client_HostLeaves_ShowsHostLeft()
        {
            var host = HeadlessHost();
            yield return JoinAsClient(host, 9);
            host.Close(null);
            yield return Until(() => _router.Active == _router.Ended, 5f, "Host left screen");
            Assert.AreEqual("Host left", _router.Ended.TitleText);
            _router.Ended.MenuButton.onClick.Invoke();
            yield return null;
            Assert.AreSame(_router.Menu, _router.Active);
        }
    }
}
