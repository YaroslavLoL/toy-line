using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ToyLine.Game.Tests
{
    public class MainSceneTests
    {
        /// <summary>The Main scene starts and runs a few frames; the Test Framework fails the test on any error log.</summary>
        [UnityTest]
        public IEnumerator MainSceneRunsWithoutErrors()
        {
            yield return SceneManager.LoadSceneAsync("Main", LoadSceneMode.Single);
            for (int i = 0; i < 30; i++) yield return null;
            Assert.IsNotNull(Camera.main, "Main scene has no main camera");
            var boot = Object.FindAnyObjectByType<GameBoot>();
            Assert.IsNotNull(boot, "Main scene has no GameBoot");
            Assert.IsTrue(boot.enabled, "GameBoot disabled itself: GameData is missing or incomplete");
        }
    }
}
