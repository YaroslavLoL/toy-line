using NUnit.Framework;
using ToyLine.Core;
using UnityEngine;

namespace ToyLine.Game.Tests
{
    /// <summary>M0-T7: the clock turns game time into Core ticks, 20 per second, in Build and the fight (M1.5-A4), not in the result.</summary>
    public class GameClockTests
    {
        private static LocalHost NewHost(ulong seed = 3)
        {
            var data = Resources.FindObjectsOfTypeAll<GameData>();
            GameData gameData = data.Length > 0 ? data[0] : null;
            if (gameData == null)
            {
#if UNITY_EDITOR
                gameData = UnityEditor.AssetDatabase.LoadAssetAtPath<GameData>("Assets/ToyLine/Data/GameData.asset");
#endif
            }
            Assert.IsNotNull(gameData, "GameData asset not found");
            return new LocalHost(new RunSession(seed, 1, gameData.Rules));
        }

        [Test]
        public void OneTickPer50MsOfGameTime()
        {
            var host = NewHost();
            Assert.AreEqual(20, host.Run.Config.TicksPerSecond, "balance.json: ticksPerSecond");
            var clock = new GameClock(host, host.Run.Config.TicksPerSecond);

            Assert.AreEqual(0, clock.Advance(0.049f));
            Assert.AreEqual(0, host.Run.BuildTick);
            Assert.AreEqual(1, clock.Advance(0.002f));
            Assert.AreEqual(1, host.Run.BuildTick);

            int ticks = 0;
            for (int frame = 0; frame < 60; frame++) ticks += clock.Advance(1f / 60f);
            Assert.AreEqual(20, ticks, "One second at 60 fps");
            Assert.AreEqual(21, host.Run.BuildTick);

            Assert.AreEqual(0, clock.Advance(0f), "Time scale 0 (pause) adds no ticks");
        }

        [Test]
        public void ALongFrameIsCappedAndTheBacklogDropped()
        {
            var host = NewHost();
            var clock = new GameClock(host, host.Run.Config.TicksPerSecond);
            Assert.AreEqual(GameClock.MaxTicksPerFrame, clock.Advance(10f));
            Assert.AreEqual(0.0, clock.Pending);
            Assert.AreEqual(GameClock.MaxTicksPerFrame, host.Run.BuildTick);
        }

        [Test]
        public void TicksTheFightAndCountsNothingInTheResult()
        {
            var host = NewHost();
            var clock = new GameClock(host, host.Run.Config.TicksPerSecond);
            for (int i = 0; i < 1000 && host.Run.Phase == Phase.Build; i++) clock.Advance(0.5f);
            Assert.AreEqual(Phase.Battle, host.Run.Phase);
            Assert.AreEqual(host.Run.Config.Build.Ticks, host.Run.BuildTick, "Build runs its full time when nobody is ready");
            int fightTick = host.Run.Fight.Tick;
            Assert.AreEqual(20, clock.Advance(1f), "The fight ticks too");
            Assert.AreEqual(fightTick + 20, host.Run.Fight.Tick);

            for (int i = 0; i < 1000 && host.Run.Phase == Phase.Battle; i++) clock.Advance(0.5f);
            Assert.AreEqual(Phase.Result, host.Run.Phase);
            Assert.AreEqual(0, clock.Advance(1f));
            Assert.AreEqual(0.0, clock.Pending);

            host.Continue();
            Assert.AreEqual(Phase.Build, host.Run.Phase);
            Assert.AreEqual(2, host.Run.Round);
            Assert.AreEqual(1, clock.Advance(0.05f), "Result time does not carry over into the next Build");
        }
    }
}
