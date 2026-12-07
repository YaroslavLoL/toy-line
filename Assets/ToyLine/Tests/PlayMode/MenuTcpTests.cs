using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using NUnit.Framework;
using ToyLine.Core.Net;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace ToyLine.Game.Tests
{
    /// <summary>
    /// M1-T7: Host Game and Join from the main menu over real TCP on this machine (127.0.0.1), the lobby, and the
    /// messages a failed Host or Join leaves in the menu.
    /// </summary>
    public class MenuTcpTests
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
        private MenuScreen Menu { get { return _router.Menu; } }

        private static IEnumerator Until(Func<bool> done, float seconds, string what)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (!done())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out: " + what);
                yield return null;
            }
        }

        private TcpTransport Open(TcpTransport t)
        {
            _open.Add(t);
            return t;
        }

        private static int FreePort()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            return port;
        }

        [UnityTest]
        public IEnumerator HostFromTheMenu_ATcpClientJoins_AndBothStartRoundOne()
        {
            Menu.HostPort = 0;
            Menu.SeedField.text = "12";
            Menu.HostButton.onClick.Invoke();
            yield return null;
            Assert.AreSame(_router.Lobby, _router.Active);
            var host = (HostSession)_router.Session;
            int port = ((TcpTransport)host.Transport).LocalPort;
            Assert.Greater(port, 0);
            StringAssert.EndsWith(":" + port, _router.Lobby.AddressText, "the address to tell friends");
            Assert.AreEqual("Player 1 (you) · host", _router.Lobby.NameText(0));

            var client = new NetClient(Open(new TcpTransport()), Data.Balance, Data.Catalog, GameVersion.DataHash(Data), GameVersion.Probe(Data), "");
            client.Connect("127.0.0.1:" + port);
            _pump.Each += (dt, now) => client.Update(now);
            yield return Until(() => client.State == ClientState.Lobby && host.Players.Count == 2, 10f, "the client in the lobby");
            yield return null;
            Assert.AreEqual(1, client.Player);
            Assert.AreEqual("Player 2", _router.Lobby.NameText(1));
            Assert.AreEqual("Not ready", _router.Lobby.StateText(1));
            Assert.IsFalse(_router.Lobby.StartButton.interactable);

            client.SetLobbyReady(true);
            yield return Until(() => _router.Lobby.StartButton.interactable, 5f, "Start once everyone is ready");
            Assert.AreEqual("Ready", _router.Lobby.StateText(1));
            _router.Lobby.StartButton.onClick.Invoke();
            yield return Until(() => _router.Active == _router.Round && client.State == ClientState.Running, 5f, "round 1 on both");
            Assert.AreEqual(12UL, host.Run.Seed, "the menu's seed");
            Assert.AreEqual(12UL, client.Run.Seed);
            Assert.AreEqual(1, client.Run.Round);
            Assert.AreEqual(2, client.Run.PlayerCount);

            // The client follows the host's ticks over the socket.
            yield return Until(() => client.Run.BuildTick >= 20, 5f, "steps over TCP");
            Assert.AreEqual(0, client.Desyncs, string.Join("\n", client.Log));
        }

        [UnityTest]
        public IEnumerator JoiningAHostOfAnotherVersion_SaysSoInTheMenu()
        {
            var hostEnd = Open(new TcpTransport(0));
            var host = new NetHost(hostEnd, Data.Balance, Data.Catalog, GameVersion.DataHash(Data) + 1, GameVersion.Probe(Data), "Other");
            _pump.Each += (dt, now) => host.Update(now);

            Menu.AddressField.text = "127.0.0.1:" + hostEnd.LocalPort;
            Menu.JoinButton.onClick.Invoke();
            yield return null;
            Assert.AreSame(Menu, _router.Active, "the menu stays up while connecting");
            Assert.IsInstanceOf<ClientSession>(_router.Session);
            Assert.AreEqual("Connecting to 127.0.0.1:" + hostEnd.LocalPort + "…", Menu.StatusText);
            Assert.AreEqual("Cancel", Ui.LabelOf(Menu.JoinButton).text);
            Assert.IsFalse(Menu.HostButton.interactable);

            yield return Until(() => _router.Session == null, 10f, "refused");
            Assert.AreSame(Menu, _router.Active);
            Assert.AreEqual(Strings.Get("menu.error_version"), Menu.StatusText);
            Assert.AreEqual("Join", Ui.LabelOf(Menu.JoinButton).text);
            Assert.IsTrue(Menu.HostButton.interactable);
            Assert.AreEqual(1, host.Lobby.Count, "nobody joined the other host");
        }

        [UnityTest]
        public IEnumerator JoinWithoutAnAddress_OrWhereNobodyHosts_SaysSo()
        {
            Menu.AddressField.text = "";
            Menu.JoinButton.onClick.Invoke();
            yield return null;
            Assert.IsNull(_router.Session);
            Assert.AreEqual(Strings.Get("menu.error_address"), Menu.StatusText);

            string address = "127.0.0.1:" + FreePort();
            Menu.AddressField.text = address;
            Menu.JoinButton.onClick.Invoke();
            yield return Until(() => _router.Session == null, 15f, "no host there");
            Assert.AreEqual(Strings.Format("menu.error_unreachable", address), Menu.StatusText);

            // Play Solo clears it.
            Menu.PlayButton.onClick.Invoke();
            Assert.AreEqual("", Menu.StatusText);
            Assert.AreSame(_router.Round, _router.Active);
        }

        [UnityTest]
        public IEnumerator HostingOnAPortInUse_SaysSo()
        {
            var other = Open(new TcpTransport(0));
            other.Listen();
            Menu.HostPort = other.LocalPort;
            Menu.HostButton.onClick.Invoke();
            yield return null;
            Assert.IsNull(_router.Session);
            Assert.AreSame(Menu, _router.Active);
            Assert.AreEqual(Strings.Format("menu.error_port", other.LocalPort), Menu.StatusText);
        }

        [UnityTest]
        public IEnumerator CancelWhileTheHostDoesNotAnswer_BackToTheMenu()
        {
            // A port that accepts connections but never answers: the join waits for the host's Welcome.
            var silent = Open(new TcpTransport(0));
            silent.Listen();
            Menu.AddressField.text = "127.0.0.1:" + silent.LocalPort;
            Menu.JoinButton.onClick.Invoke();
            yield return new WaitForSecondsRealtime(0.3f);
            Assert.IsInstanceOf<ClientSession>(_router.Session);
            Assert.AreEqual(SessionState.Connecting, _router.Session.State);
            Menu.JoinButton.onClick.Invoke();
            yield return null;
            Assert.IsNull(_router.Session);
            Assert.AreSame(Menu, _router.Active);
            Assert.AreEqual("", Menu.StatusText);
            Assert.AreEqual("Join", Ui.LabelOf(Menu.JoinButton).text);
        }
    }
}
