using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core.Net;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ToyLine.Game.Tests
{
    /// <summary>
    /// A platform for tests: Steam's part played by a <see cref="LoopbackNetwork"/> (hosting, joining by invite), with
    /// what the game asked of it recorded.
    /// </summary>
    internal sealed class FakePlatform : IPlatformServices
    {
        public readonly LoopbackNetwork Network = new LoopbackNetwork(new LinkConditions(30, 10, 0), 5);
        public readonly List<ulong> Invited = new List<ulong>();
        public readonly List<string> Presence = new List<string>();
        public int OverlayOpened;
        public int Left;
        public bool InLobby;
        public bool ShutDown;
        public PlatformJoin Pending;

        public bool Available { get { return true; } }
        public string PlayerName { get { return "Ann"; } }
        public void Update() { }

        public ITransport Host()
        {
            InLobby = true;
            return Network.CreateEnd("steam-host");
        }

        public bool CanInvite { get { return InLobby; } }
        public void InviteFriends() { OverlayOpened++; }

        public IReadOnlyList<PlatformFriend> Friends()
        {
            return new List<PlatformFriend>
            {
                new PlatformFriend { Id = 7, Name = "Bob", InGame = true },
                new PlatformFriend { Id = 8, Name = "Cid" },
            };
        }

        public void Invite(ulong friend) { Invited.Add(friend); }

        public PlatformJoin TakeJoin()
        {
            var join = Pending;
            Pending = null;
            if (join != null && join.Error == PlatformJoinError.None) InLobby = true;
            return join;
        }

        public void SetRichPresence(string status) { Presence.Add(status); }

        public void LeaveGame()
        {
            Left++;
            InLobby = false;
        }

        public void Shutdown() { ShutDown = true; }
        public void UnlockAchievement(string id) { }
        public void SetStat(string id, int value) { }
        public void OpenStorePage() { }
        public bool IsDemo { get { return false; } }
    }

    /// <summary>M1-T8: the game with and without a platform (Steam's part played by <see cref="FakePlatform"/>).</summary>
    public class PlatformTests
    {
        private readonly List<TcpTransport> _open = new List<TcpTransport>();
        private ScreenRouter _router;
        private PeerPump _pump;

        [UnitySetUp]
        public IEnumerator LoadMain()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _router = Object.FindAnyObjectByType<GameBoot>().Router;
            _pump = new GameObject("Peers").AddComponent<PeerPump>();
        }

        [TearDown]
        public void CloseEverything()
        {
            if (_router != null) _router.ToMenu();
            foreach (var t in _open) t.Shutdown();
            _open.Clear();
            Time.timeScale = 1f;
        }

        private GameData Data { get { return _router.Data; } }

        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out: " + what);
                yield return null;
            }
        }

        private NetClient Client(ITransport end, string address, string name)
        {
            var c = new NetClient(end, Data.Balance, Data.Catalog, GameVersion.DataHash(Data), GameVersion.Probe(Data), name);
            c.Connect(address);
            _pump.Each += (dt, now) => c.Update(now);
            return c;
        }

        [UnityTest]
        public IEnumerator WithoutSteam_TheMenuSaysSo_HostingIsTcpOnly_AndThereIsNothingToInvite()
        {
            Assert.IsInstanceOf<NullPlatformServices>(_router.Platform, "batchmode and tests run without Steam");
            Assert.AreEqual(Strings.Get("menu.steam_off"), _router.Menu.PlatformText);

            _router.Menu.HostPort = 0;
            _router.Menu.HostButton.onClick.Invoke();
            yield return null;
            var host = (HostSession)_router.Session;
            Assert.IsInstanceOf<TcpTransport>(host.Transport);
            Assert.AreEqual("Player 1 (you) · host", _router.Lobby.NameText(0));
            Assert.IsFalse(_router.Lobby.InviteButton.IsVisible());
            Assert.IsFalse(_router.Lobby.FriendsVisible);

            // Solo still works, and says so in rich presence terms.
            _router.ToMenu();
            _router.Menu.SeedField.text = "3";
            _router.Menu.PlayButton.onClick.Invoke();
            Assert.AreEqual("Solo · Round 1/12", _router.Presence());
        }

        [UnityTest]
        public IEnumerator WithSteam_TheHostListensOnSteamAndTcp_InvitesFriends_AndBothKindsOfClientJoin()
        {
            var steam = new FakePlatform();
            _router.SetPlatform(steam);
            yield return null;
            Assert.AreEqual("Steam: Ann", _router.Menu.PlatformText);

            _router.Menu.HostPort = 0;
            _router.Menu.HostButton.onClick.Invoke();
            yield return null;
            var host = (HostSession)_router.Session;
            var multi = (MultiTransport)host.Transport;
            var tcp = multi.Find<TcpTransport>();
            Assert.IsNotNull(tcp, "the LAN way in");
            Assert.IsNotNull(multi.Find<LoopbackTransport>(), "Steam's way in");
            Assert.AreEqual("Ann (you) · host", _router.Lobby.NameText(0));
            StringAssert.EndsWith(":" + tcp.LocalPort, _router.Lobby.AddressText);

            // Invite: Steam's own dialog, or friends one by one from the panel.
            Assert.IsTrue(_router.Lobby.InviteButton.IsVisible());
            _router.Lobby.InviteButton.onClick.Invoke();
            Assert.AreEqual(1, steam.OverlayOpened);
            yield return null;
            Assert.IsTrue(_router.Lobby.FriendsVisible);
            Assert.AreEqual("Bob · in game", _router.Lobby.FriendName(0));
            Assert.AreEqual("Cid", _router.Lobby.FriendName(1));
            _router.Lobby.FriendButton(0).onClick.Invoke();
            CollectionAssert.AreEqual(new ulong[] { 7 }, steam.Invited);
            Assert.AreEqual("Invited", Ui.LabelOf(_router.Lobby.FriendButton(0)).text);
            Assert.IsFalse(_router.Lobby.FriendButton(0).interactable);

            // A friend through Steam, then one on the LAN.
            var bob = Client(steam.Network.CreateEnd("bob"), "steam-host", "Bob");
            yield return Until(() => bob.State == ClientState.Lobby, 5f, "Bob in through Steam");
            var tcpEnd = new TcpTransport();
            _open.Add(tcpEnd);
            var cid = Client(tcpEnd, "127.0.0.1:" + tcp.LocalPort, "");
            yield return Until(() => cid.State == ClientState.Lobby && host.Players.Count == 3, 10f, "Cid in over TCP");
            Assert.AreEqual(1, bob.Player);
            Assert.AreEqual(2, cid.Player);
            yield return null;
            Assert.AreEqual("Bob", _router.Lobby.NameText(1));
            Assert.AreEqual("Player 3", _router.Lobby.NameText(2));
            yield return Until(() => steam.Presence.LastOrDefault() == "In the lobby · 3/4 players", 3f, "rich presence");

            bob.SetLobbyReady(true);
            cid.SetLobbyReady(true);
            yield return Until(() => host.CanStart, 5f, "everyone ready");
            _router.Lobby.StartButton.onClick.Invoke();
            yield return Until(() => bob.State == ClientState.Running && cid.State == ClientState.Running, 5f, "round 1 for both");
            yield return Until(() => steam.Presence.LastOrDefault() == "Round 1/12 · 3 players", 3f, "rich presence in the run");
            yield return Until(() => bob.Run.BuildTick >= 20 && cid.Run.BuildTick >= 20, 5f, "steps on both ways");
            Assert.AreEqual(0, bob.Desyncs + cid.Desyncs);

            // Leaving the game leaves the Steam lobby too.
            _router.ToMenu();
            Assert.AreEqual(1, steam.Left);
            Assert.IsFalse(steam.CanInvite);
            yield return Until(() => bob.State == ClientState.HostLeft && cid.State == ClientState.HostLeft, 5f, "both hear the host left");
            yield return Until(() => steam.Presence.LastOrDefault() == null, 3f, "presence cleared in the menu");
        }

        [UnityTest]
        public IEnumerator AnAcceptedInvite_JoinsThatHostFromWhereverThePlayerIs_AndAFailedOneSaysWhy()
        {
            var steam = new FakePlatform();
            _router.SetPlatform(steam);
            var friendHost = new NetHost(steam.Network.CreateEnd("friend-host"), Data.Balance, Data.Catalog, GameVersion.DataHash(Data), GameVersion.Probe(Data), "Bob");
            _pump.Each += (dt, now) => friendHost.Update(now);

            // In the middle of a solo run.
            _router.Menu.PlayButton.onClick.Invoke();
            Assert.AreSame(_router.Round, _router.Active);
            steam.Pending = new PlatformJoin { Transport = steam.Network.CreateEnd("me"), Address = "friend-host" };
            yield return null;
            Assert.IsInstanceOf<ClientSession>(_router.Session, "the solo run is left");
            yield return Until(() => _router.Active == _router.Lobby, 5f, "in Bob's lobby");
            Assert.AreEqual(2, friendHost.Lobby.Count);
            Assert.AreEqual("Ann", friendHost.Lobby[1].Name, "the Steam name");
            Assert.AreEqual("Bob · host", _router.Lobby.NameText(0));
            Assert.AreEqual(0, steam.Left, "still in the lobby we were invited to");

            // An invite to a lobby of another version: back to the menu, which says why.
            steam.Pending = new PlatformJoin { Error = PlatformJoinError.Version };
            yield return null;
            Assert.IsNull(_router.Session);
            Assert.AreSame(_router.Menu, _router.Active);
            Assert.AreEqual(Strings.Get("menu.error_version"), _router.Menu.StatusText);
            Assert.AreEqual(1, steam.Left);
            yield return Until(() => friendHost.Lobby.Count == 1, 5f, "we left Bob's game");

            steam.Pending = new PlatformJoin { Error = PlatformJoinError.Gone };
            yield return null;
            Assert.AreEqual(Strings.Get("menu.error_lobby_gone"), _router.Menu.StatusText);
            friendHost.Close(null);
        }
    }
}
