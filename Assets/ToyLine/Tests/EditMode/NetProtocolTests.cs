using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using ToyLine.Core.Net;

namespace ToyLine.Core.Tests
{
    /// <summary>M1-T1: protocol messages on the wire, the data hash and the determinism probe.</summary>
    public class NetProtocolTests
    {
        /// <summary>
        /// The probe of the frozen fixtures (rules-parts.json, rules-balance.json, rules-arenas.json). The same value must come out of
        /// `dotnet test` (Linux, .NET 8) and Unity EditMode (macOS, Mono); a different value means this runtime does not
        /// simulate like the others, and players on it could not play together.
        /// </summary>
        public const ulong GoldenProbe = 14411479447946842424UL;

        /// <summary><see cref="DataHash"/> of the three frozen fixtures.</summary>
        public const ulong GoldenFixturesHash = 5272289363206926980UL;

        private static string Fixture(string name) { return File.ReadAllText(Path.Combine(TestData.FixturesDir, name)); }

        private static IEnumerable<NetMessage> Samples()
        {
            var lobby = new LobbyState
            {
                Players = new List<LobbyPlayer>
                {
                    new LobbyPlayer { Index = 0, Name = "Host", Ready = true, Connected = true },
                    new LobbyPlayer { Index = 1, Name = "Ïgor \"2\"", Ready = false, Connected = true },
                },
                You = 1,
            };
            yield return new Hello { Version = Protocol.Version, DataHash = ulong.MaxValue, Probe = 0x8000000000000001UL, Name = "Ярик" };
            yield return new Welcome { Player = 2, Lobby = lobby };
            yield return new Reject { Reason = "Different game version" };
            yield return new Bye { Reason = "quit" };
            yield return new KeepAlive();
            yield return lobby;
            yield return new LobbyReady { Ready = true };
            yield return new Start { Seed = 18446744073709551557UL, Players = 4 };
            yield return new BackToLobby();
            yield return new Cmd { Seq = 7, Command = Command.PlaceOnFrame(1, 3, 1) };
            yield return new CmdResult { Seq = 7, Accepted = false, Reason = "snatched" };
            yield return new Step
            {
                Round = 3, Tick = 120, HashAfter = 12345678901234567890UL,
                Commands = new List<Command> { Command.Grab(0, 41), Command.ScrapToy(2, 5), Command.SetReady(1, true), Command.Scrap(3) },
            };
            yield return new Step
            {
                Round = 5, Phase = Phase.Battle, Tick = 431,
                Commands = new List<Command>
                {
                    Command.Steer(0, new Intent { MoveX = -707, MoveY = 707, AimX = 15999, AimY = 1, Attack = true, Dash = true, Wind = true }),
                    Command.SetAutopilot(1, true), Command.Leave(2),
                },
            };
            yield return new Step { Round = 1, Tick = 0, Commands = new List<Command>() };
            yield return new Step
            {
                Round = 7, Phase = Phase.Battle, Tick = 88,
                Inputs = new List<StepInput>
                {
                    StepInput.Of(1, new Intent { MoveX = 1000, AimX = 4000, AimY = 4500, Attack = true }),
                    StepInput.Of(3, new Intent { MoveX = -707, MoveY = -707, AimX = 0, AimY = 9000, Dash = true, Wind = true }),
                },
                Acks = new List<int> { 0, 512, 0, 498 },
            };
            yield return HeroInput.Of(513, new Intent { MoveX = 707, MoveY = -707, AimX = 15950, AimY = 50, Attack = true, Dash = true, Wind = true });
            yield return HeroInput.Of(1, Intent.Idle);
            yield return new Continue { Round = 6 };
            yield return new Vote { Kind = VoteKind.Continue, On = true };
            yield return new VoteState { Round = 2, Continue = new List<int> { 0, 2 }, Voters = 3 };
            yield return new PlayerLeft { Player = 3 };
            yield return new Checksum { Round = 12, Battle = 1UL, State = ulong.MaxValue - 1 };
            yield return new ResyncRequest { Round = 4, Phase = Phase.Battle, Tick = 640 };
            yield return new Snapshot { State = "{\"round\":4,\"text\":\"a \\\"quoted\\\" value\"}" };
            yield return new Cursor { Player = 1, Bench = 2, X = 1919, Y = 0, Held = "saw", Stars = 3 };
            yield return new Cursor { Player = 3, X = -4520, Y = 2650 };
            yield return new Ping { Player = 2, Target = PingTarget.Toy, Id = 9, Bench = 3, X = 4, Y = 5 };
        }

        [Test]
        public void EveryMessageSurvivesTheWire()
        {
            foreach (var message in Samples())
            {
                string text = Wire.Write(message);
                var back = Wire.Read(text);
                Assert.AreEqual(message.GetType(), back.GetType(), text);
                Assert.AreEqual(text, Wire.Write(back), "Write → Read → Write is stable");
                StringAssert.StartsWith("{\"t\":\"" + message.GetType().Name + "\"", text);
            }
        }

        [Test]
        public void EveryMessageTypeIsListedAndSampled()
        {
            var all = typeof(NetMessage).Assembly.GetTypes().Where(t => t.IsSubclassOf(typeof(NetMessage)) && !t.IsAbstract).ToList();
            CollectionAssert.AreEquivalent(all, Wire.Messages, "Wire.Messages lists every NetMessage");
            CollectionAssert.AreEquivalent(all, Samples().Select(m => m.GetType()).Distinct(), "this test samples every NetMessage");
        }

        [Test]
        public void ValuesComeBackExactly()
        {
            var hello = (Hello)Wire.Read(Wire.Write(new Hello { Version = 1, DataHash = ulong.MaxValue, Probe = 1UL << 63, Name = "Ярик" }));
            Assert.AreEqual(ulong.MaxValue, hello.DataHash);
            Assert.AreEqual(1UL << 63, hello.Probe);
            Assert.AreEqual("Ярик", hello.Name);

            var step = (Step)Wire.Read(Wire.Write(new Step
            {
                Round = 2, Tick = 33, HashAfter = 0UL,
                Commands = new List<Command> { Command.PlaceOnToy(1, 17), Command.Grab(0, 0) },
            }));
            Assert.AreEqual(0UL, step.HashAfter, "A hash of 0 is kept: only null is left out");
            Assert.AreEqual(2, step.Commands.Count);
            Assert.AreEqual(CommandType.Place, step.Commands[0].Type);
            Assert.AreEqual(PlaceTarget.Toy, step.Commands[0].Target);
            Assert.AreEqual(17, step.Commands[0].ToyId);
            Assert.AreEqual(CommandType.Grab, step.Commands[1].Type);
            Assert.AreEqual(0, step.Commands[1].InstanceId);

            var noHash = (Step)Wire.Read(Wire.Write(new Step { Round = 1, Tick = 1, Commands = new List<Command>() }));
            Assert.IsNull(noHash.HashAfter);

            var aim = new Intent { MoveX = -1000, MoveY = 0, AimX = 8000, AimY = 4500, Attack = true };
            var fight = (Step)Wire.Read(Wire.Write(new Step { Round = 7, Phase = Phase.Battle, Tick = 9, Commands = new List<Command> { Command.Steer(1, aim) } }));
            Assert.AreEqual(Phase.Battle, fight.Phase);
            Assert.AreEqual(CommandType.Intent, fight.Commands[0].Type);
            Assert.AreEqual(aim, fight.Commands[0].Intent.Value);

            var every = new Intent { MoveX = -707, MoveY = 707, AimX = 15950, AimY = 0, Attack = true, Dash = true, Wind = true };
            var input = (HeroInput)Wire.Read(Wire.Write(HeroInput.Of(int.MaxValue, every)));
            Assert.AreEqual(int.MaxValue, input.Seq);
            Assert.AreEqual(every, input.ToIntent());
            var steered = (Step)Wire.Read(Wire.Write(new Step
            {
                Round = 2, Phase = Phase.Battle, Tick = 70,
                Inputs = new List<StepInput> { StepInput.Of(2, every), StepInput.Of(1, Intent.Idle) },
                Acks = new List<int> { 0, 0, 77 },
            }));
            Assert.AreEqual(2, steered.Inputs[0].P);
            Assert.AreEqual(every, steered.Inputs[0].ToIntent());
            Assert.AreEqual(1, steered.Inputs[1].P);
            Assert.AreEqual(Intent.Idle, steered.Inputs[1].ToIntent());
            CollectionAssert.AreEqual(new[] { 0, 0, 77 }, steered.Acks);
        }

        [Test]
        public void AHeroInputIsSmall()
        {
            // 20 a second from every client: the names are short, and what is idle is left out.
            Assert.AreEqual("{\"t\":\"HeroInput\",\"seq\":12,\"mx\":1000,\"ax\":4000,\"ay\":4500,\"b\":1}",
                Wire.Write(HeroInput.Of(12, new Intent { MoveX = 1000, AimX = 4000, AimY = 4500, Attack = true })));
        }

        [Test]
        public void DefaultsAreLeftOutToKeepMessagesSmall()
        {
            Assert.AreEqual("{\"t\":\"Step\",\"round\":1,\"tick\":5,\"commands\":[]}",
                Wire.Write(new Step { Round = 1, Phase = Phase.Build, Tick = 5, Commands = new List<Command>() }));
            Assert.AreEqual("{\"t\":\"Cursor\",\"player\":2,\"x\":960,\"y\":540}", Wire.Write(new Cursor { Player = 2, X = 960, Y = 540 }));
        }

        [Test]
        public void BadTextIsAFormatError()
        {
            Assert.Throws<FormatException>(() => Wire.Read("not json"));
            Assert.Throws<FormatException>(() => Wire.Read("{\"round\":1}"), "no type");
            Assert.Throws<FormatException>(() => Wire.Read("{\"t\":\"System.IO.File\"}"), "unknown type");
            Assert.Throws<FormatException>(() => Wire.Read("{\"t\":\"Step\",\"round\":1,\"bogus\":2}"), "unknown field");
            Assert.Throws<FormatException>(() => Wire.Read("{\"t\":\"Step\",\"round\":\"x\"}"), "wrong field type");
            NetMessage m;
            string error;
            Assert.IsFalse(Wire.TryRead("[]", out m, out error));
            Assert.IsNull(m);
            Assert.IsNotEmpty(error);
            Assert.IsTrue(Wire.TryRead("{\"t\":\"BackToLobby\"}", out m, out error));
            Assert.IsInstanceOf<BackToLobby>(m);
        }

        [Test]
        public void DataHashIgnoresFormattingButNotValues()
        {
            string parts = Fixture("rules-parts.json");
            string balance = Fixture("rules-balance.json");
            ulong h = DataHash.Of(parts, balance);

            Assert.AreEqual(h, DataHash.Of(parts.Replace("\r\n", "\n").Replace("\n", "\r\n"), balance), "CRLF");
            Assert.AreEqual(h, DataHash.Of(Newtonsoft.Json.Linq.JToken.Parse(parts).ToString(Newtonsoft.Json.Formatting.None), balance), "minified");
            Assert.AreEqual(DataHash.Of("{\"a\":1,\"b\":[1,2]}"), DataHash.Of("{ \"b\" : [1, 2], \"a\" : 1 }"), "key order");

            Assert.AreNotEqual(h, DataHash.Of(balance, parts), "the order of the files counts");
            Assert.AreNotEqual(DataHash.Of("{\"a\":[1,2]}"), DataHash.Of("{\"a\":[2,1]}"), "array order counts");
            var changed = Newtonsoft.Json.Linq.JObject.Parse(balance);
            changed["lives"] = (int)changed["lives"] + 1;
            Assert.AreNotEqual(h, DataHash.Of(parts, changed.ToString()), "one changed number");
        }

        [Test]
        public void FixturesHashIsGolden()
        {
            Assert.AreEqual(GoldenFixturesHash, DataHash.Of(Fixture("rules-parts.json"), Fixture("rules-balance.json"), Fixture("rules-arenas.json")),
                "DataHash of the frozen fixtures changed: the canonical form or FNV changed (protocol change: bump Protocol.Version)");
        }

        [Test]
        public void ProbeIsGoldenOnEveryRuntime()
        {
            ulong probe = DeterminismProbe.Compute(TestData.FrozenRules());
            Assert.AreEqual(probe, DeterminismProbe.Compute(TestData.FrozenRules()), "same runtime, same probe");
            Assert.AreEqual(GoldenProbe, probe, "This runtime simulates the frozen run differently: online play with other platforms would desync");
        }

        [Test]
        public void ProbeSeesARuleChange()
        {
            var config = TestData.NewRulesConfig();
            ulong probe = DeterminismProbe.Compute(TestData.FrozenRules(config));
            config.Lives += 1;
            Assert.AreNotEqual(probe, DeterminismProbe.Compute(TestData.FrozenRules(config)));
        }
    }
}
