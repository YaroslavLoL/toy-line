using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using ToyLine.Core;
using ToyLine.Core.Net;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ToyLine.Game.Tests
{
    /// <summary>
    /// M0-T9 <c>ScreenshotTour</c>: menu, Build, the live fight and the end of a run, captured at 1920×1080 and 1280×800 into
    /// <c>Build/Screens/</c> (not committed). The UI renders through the main camera (Screen Space – Camera), so a
    /// RenderTexture on the camera captures any resolution in batchmode. M1-T7 <c>ScreenshotTourOnline</c>: a lobby of
    /// 4 hosted over TCP on this machine, and a round with 4 benches and the others' cursors.
    /// </summary>
    public class ScreenshotTests
    {
        private static readonly Vector2Int[] Sizes = { new Vector2Int(1920, 1080), new Vector2Int(1280, 800) };

        private ScreenRouter _router;

        [UnitySetUp]
        public IEnumerator LoadMain()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            yield return null;
            _router = Object.FindAnyObjectByType<GameBoot>().Router;
        }

        [TearDown]
        public void RestoreTime() { Time.timeScale = 1f; }

        public static string ScreensDir
        {
            get { return Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Build", "Screens")); }
        }

        [UnityTest]
        public IEnumerator ScreenshotTour()
        {
            Directory.CreateDirectory(ScreensDir);
            yield return CaptureAll("1-menu");

            // Build: a few seconds of belt, two toys on the table, parts on the bench.
            _router.GameSpeed = 4f;
            _router.NewRun(7);
            var run = _router.Run;
            Give("knight_helmet", 2, 0); Give("tin_can", 1, 0); Give("saw", 3, 0);
            Give("bear_head", 1, 0); Give("plush_belly", 2, 0); Give("cork_popper", 1, 0);
            Give("owl_head", 1, 1); Give("slingshot", 2, 1);
            float until = Time.time + 3f;
            while (Time.time < until) yield return null;
            Assert.AreEqual(2, run.Toys.Count);
            _router.GameSpeed = 0f;
            yield return CaptureAll("2-build");

            // The fight, a few seconds after the countdown, the hero on autopilot (nobody holds the keys in batchmode).
            _router.GameSpeed = 20f;
            Assert.IsTrue(_router.Session.Send(Command.SetAutopilot(0, true)).Accepted);
            _router.Round.Hud.ReadyButton.onClick.Invoke();
            float deadline = Time.realtimeSinceStartup + 20f;
            while (run.Phase == Phase.Build && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.AreEqual(Phase.Battle, run.Phase);
            var fight = run.Fight;
            int shot = run.Config.Arena.CountdownTicks + 4 * run.Config.TicksPerSecond;
            _router.GameSpeed = 2f;
            while (!fight.IsOver && fight.Tick < shot && Time.realtimeSinceStartup < deadline + 30f) yield return null;
            _router.GameSpeed = 0f;
            yield return new WaitForSecondsRealtime(RoundScreen.FlightSeconds); // the camera has flown to the arena
            yield return CaptureAll("3-battle");

            // The end: let the run lose its springs.
            _router.GameSpeed = 20f;
            // A real-time limit, not a frame count: how many frames a run takes depends on the frame rate.
            float giveUp = Time.realtimeSinceStartup + 120f;
            while (_router.Active != _router.End && Time.realtimeSinceStartup < giveUp)
            {
                if (run.Phase == Phase.Build && !run.Players[0].Ready) _router.Round.Hud.ReadyButton.onClick.Invoke();
                else if (run.Phase == Phase.Result || _router.Round.Holds) _router.Round.Hud.ContinueButton.onClick.Invoke();
                yield return null;
            }
            Assert.AreSame(_router.End, _router.Active);
            _router.GameSpeed = 0f;
            yield return CaptureAll("4-end");
        }

        [UnityTest]
        public IEnumerator ScreenshotTourOnline()
        {
            Directory.CreateDirectory(ScreensDir);
            var data = _router.Data;
            var pump = new GameObject("Peers").AddComponent<PeerPump>();
            var ends = new List<TcpTransport>();
            try
            {
                _router.Menu.HostPort = 0;
                _router.Menu.HostButton.onClick.Invoke();
                var host = (HostSession)_router.Session;
                int port = ((TcpTransport)host.Transport).LocalPort;
                var clients = new List<NetClient>();
                for (int i = 0; i < 3; i++)
                {
                    var end = new TcpTransport();
                    ends.Add(end);
                    var c = new NetClient(end, data.Rules, GameVersion.DataHash(data), GameVersion.Probe(data), "");
                    c.Connect("127.0.0.1:" + port);
                    pump.Each += (dt, now) => c.Update(now);
                    clients.Add(c);
                    yield return Until(() => c.State == ClientState.Lobby, "player " + (i + 2) + " in the lobby");
                }
                clients[0].SetLobbyReady(true);
                clients[1].SetLobbyReady(true);
                yield return Until(() => host.Players.Count == 4 && host.Players[1].Ready && host.Players[2].Ready, "two ready");
                yield return CaptureAll("5-lobby");

                // Everyone plays a bot for a few seconds of Build, the clients show where their mouse is.
                clients[2].SetLobbyReady(true);
                yield return Until(() => host.CanStart, "everyone ready");
                foreach (var c in clients)
                {
                    var client = c;
                    var bot = new BotDriver(BotRunner.Team("greedy", 4, 7)[0], client.Player, 7);
                    client.BeforeStep += () =>
                    {
                        var cmd = bot.Next(client.Run);
                        if (cmd != null) client.Send(cmd);
                    };
                }
                var hostBot = new BotDriver(BotRunner.Team("greedy", 4, 7)[0], 0, 7);
                host.Net.BeforeTick += () =>
                {
                    var cmd = hostBot.Next(host.Run);
                    if (cmd != null) host.Send(cmd);
                };
                int frame = 0;
                pump.Each += (dt, now) =>
                {
                    frame++;
                    foreach (var c in clients)
                    {
                        if (c.State != ClientState.Running) continue;
                        var hand = c.Run.Players[c.Player].Hand;
                        float wave = Mathf.Sin((frame + 40 * c.Player) * 0.05f);
                        // Table coordinates: Bot 1 over its own bench, the others over the belt.
                        if (c.Player == 1) c.SendCursor((int)(1600 + 500 * wave), 700, hand.IsEmpty ? null : hand.Def.Id, hand.Stars, 2);
                        // Player 3 shows a part in hand even between grabs, so the shot has one hanging over a cursor.
                        else if (c.Player == 2 && hand.IsEmpty) c.SendCursor(-1200, (int)(2300 + 250 * wave), "saw", 2);
                        else c.SendCursor(-3600 + 2400 * (c.Player - 1), (int)(2300 + 250 * wave), hand.IsEmpty ? null : hand.Def.Id, hand.Stars);
                    }
                };
                _router.Lobby.StartButton.onClick.Invoke();
                yield return Until(() => _router.Active == _router.Round, "round 1");
                _router.GameSpeed = 4f;
                float until = Time.time + 8f;
                while (Time.time < until && host.Run.Phase == Phase.Build) yield return null;
                _router.GameSpeed = 0f;
                yield return Until(() => _router.Round.Cursors.Visible == 3, "three cursors");
                yield return new WaitForSecondsRealtime(0.3f); // the cursors settle
                yield return CaptureAll("6-round-4-players");
            }
            finally
            {
                _router.GameSpeed = 1f;
                _router.ToMenu();
                foreach (var end in ends) end.Shutdown();
                Object.Destroy(pump);
            }
        }

        /// <summary>M1.5-D2: every part (stars 1–3), toys of one family and mixed, an enemy toy and both bosses, on a table.</summary>
        [UnityTest]
        public IEnumerator ToyKitShowcase()
        {
            Directory.CreateDirectory(ScreensDir);
            var catalog = _router.Data.Catalog;
            var stage = new GameObject("Showcase").transform;
            _router.Canvas.enabled = false;
            try
            {
                var table = new GameObject("Table");
                table.transform.SetParent(stage, false);
                table.transform.localPosition = new Vector3(0f, -0.1f, 0.3f);
                table.transform.localScale = new Vector3(14f, 0.2f, 8f);
                table.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
                table.AddComponent<MeshRenderer>().sharedMaterial = ToyKit.Mat(new Color32(150, 104, 66, 255), 0f, 0.3f);

                int i = 0;
                foreach (var def in catalog.All)
                {
                    var part = ToyKit.Part(new PartStack(def, 1 + i % 3), stage);
                    part.transform.localPosition = new Vector3(-5.5f + i, 0f, 2.6f);
                    i++;
                }
                string[][] toys =
                {
                    new[] { "knight_helmet", "tin_can", "saw" },
                    new[] { "bear_head", "plush_belly", "cork_popper" },
                    new[] { "owl_head", "wood_block", "slingshot" },
                    new[] { "bear_head", "tin_can", "hammer" },
                    new[] { "owl_head", "plush_belly", "wrench" },
                    new[] { "knight_helmet", "wood_block", "drum" },
                };
                for (int t = 0; t < toys.Length; t++)
                {
                    var blueprint = new ToyBlueprint(
                        new PartStack(catalog.Get(toys[t][0]), 1 + t % 3),
                        new PartStack(catalog.Get(toys[t][1]), 1 + (t + 1) % 3),
                        new PartStack(catalog.Get(toys[t][2]), 1 + (t + 2) % 3));
                    var toy = ToyKit.Toy(blueprint, t == 5 ? Look.Enemy : Look.PlayerColor(t % 4), stage);
                    toy.transform.localPosition = new Vector3(-4.5f + t * 1.8f, 0f, 0.8f);
                }
                int b = 0;
                foreach (var boss in _router.Data.Balance.Bosses)
                {
                    var model = ToyKit.Boss(boss, stage);
                    model.transform.localPosition = new Vector3(b == 0 ? -4.8f : 4.8f, 0f, -1.4f);
                    b++;
                }
                World3D.Frame(Camera.main, new Vector3(0f, 0f, 0.6f), 13f, 6.5f);
                yield return CaptureAll("toykit");
            }
            finally
            {
                _router.Canvas.enabled = true;
                Object.Destroy(stage.gameObject);
            }
        }

        private static IEnumerator Until(System.Func<bool> done, string what)
        {
            float end = Time.realtimeSinceStartup + 10f;
            while (!done())
            {
                if (Time.realtimeSinceStartup > end) Assert.Fail("Timed out: " + what);
                yield return null;
            }
        }

        private void Give(string id, int stars, int frame)
        {
            var run = _router.Run;
            Assert.IsTrue(run.Apply(Command.Grab(0, run.PutOnBelt(id, stars))).Accepted);
            Assert.IsTrue(run.Apply(Command.PlaceOnFrame(0, 0, frame)).Accepted);
        }

        private IEnumerator CaptureAll(string name)
        {
            foreach (var size in Sizes) yield return Capture(Camera.main, size.x, size.y, Path.Combine(ScreensDir, name + "-" + size.x + "x" + size.y + ".png"));
        }

        public static IEnumerator Capture(Camera camera, int width, int height, string path)
        {
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            camera.targetTexture = rt;
            yield return null; // the canvas scaler adapts to the new size
            yield return null; // and the camera renders into the texture
            var previous = RenderTexture.active;
            RenderTexture.active = rt;
            var texture = new Texture2D(width, height, TextureFormat.RGB24, false);
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply();
            RenderTexture.active = previous;
            camera.targetTexture = null;
            File.WriteAllBytes(path, texture.EncodeToPNG());
            Object.Destroy(texture);
            rt.Release();
            Object.Destroy(rt);
            yield return null;
        }
    }
}
