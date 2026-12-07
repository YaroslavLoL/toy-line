using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>
    /// M1-T4 soak: four players on a bad link (150±50 ms, 5% of unreliable messages lost) play run after run with bots,
    /// cursors at 20 Hz and Continue votes, until 100 rounds have been played. No desync, every run identical everywhere,
    /// and each client's traffic stays under 10 KB/s each way.
    /// </summary>
    public class NetSoakTest
    {
        public const int Rounds = 100;
        public const int KilobytesPerSecond = 10;

        [Test]
        public void FourPlayers_BadLink_HundredRounds_NoDesync()
        {
            var link = new LinkConditions(150, 50, 5);
            var rig = NetRig.Lobby(4, link, 2026);
            rig.AddBots("greedy", 99);
            long startedAt = rig.Now;
            int rounds = 0;
            int runs = 0;
            ulong runSeed = 500;
            long cursorAt = 0;
            var cursorRng = new Rng(3);

            rig.Stepped += () =>
            {
                if (rig.Now < cursorAt) return;
                cursorAt = rig.Now + 50;
                int x = cursorRng.Range(0, 1920), y = cursorRng.Range(0, 1080);
                if (rig.Host.State == HostState.Running) rig.Host.SendCursor(x, y, "spring-tool", 1);
                foreach (var c in rig.Clients) c.SendCursor(x, y, "spring-tool", 1);
            };

            while (rounds < Rounds)
            {
                foreach (var c in rig.Clients) if (c.State == ClientState.Lobby) c.SetLobbyReady(true);
                rig.RunUntil(() => rig.Host.CanStart, 5000);
                rig.Start(runSeed++);
                rig.PlayToEnd();
                runs++;
                rounds += rig.Host.Run.History.Count;

                ulong hash = rig.Host.Run.StateHash();
                Assert.AreEqual(rig.ReplayHash(), hash, "run " + runs);
                foreach (var c in rig.Clients)
                {
                    Assert.AreEqual(ClientState.Running, c.State, c.Reason);
                    Assert.AreEqual(hash, c.Run.StateHash(), "run " + runs + ", player " + c.Player);
                }
                rig.Host.BackToLobby();
                rig.Run(1000);
            }

            Assert.AreEqual(0, rig.Host.Desyncs, string.Join("\n", rig.Host.Log));
            foreach (var c in rig.Clients)
            {
                Assert.AreEqual(0, c.Desyncs, string.Join("\n", c.Log));
                Assert.AreEqual(0, c.Resyncs);
            }
            Assert.That(rig.Host.Log.Count(l => l.Contains("grace time")), Is.EqualTo(0), "every battle ended on votes");

            double seconds = (rig.Now - startedAt) / 1000.0;
            var lines = new List<string>();
            foreach (var c in rig.Clients)
            {
                var t = c.Traffic;
                double down = t.BytesReceived / seconds / 1024, up = t.BytesSent / seconds / 1024;
                lines.Add(string.Format("player {0}: down {1:0.00} KB/s, up {2:0.00} KB/s", c.Player, down, up));
                Assert.That(down, Is.LessThan(KilobytesPerSecond), "player " + c.Player + " download");
                Assert.That(up, Is.LessThan(KilobytesPerSecond), "player " + c.Player + " upload");
            }
            TestContext.WriteLine("{0} runs, {1} rounds, {2:0} s of play; {3}", runs, rounds, seconds, string.Join("; ", lines));
        }
    }
}
