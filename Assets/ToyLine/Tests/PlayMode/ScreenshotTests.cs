using System.Collections;
using System.IO;
using NUnit.Framework;
using ToyLine.Core;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace ToyLine.Game.Tests
{
    /// <summary>
    /// M0-T9 <c>ScreenshotTour</c>: menu, Build, battle and the end of a run, captured at 1920×1080 and 1280×800 into
    /// <c>Build/Screens/</c> (not committed). The UI renders through the main camera (Screen Space – Camera), so a
    /// RenderTexture on the camera captures any resolution in batchmode.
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

            // Battle, part way through.
            _router.GameSpeed = 20f;
            _router.Round.Hud.ReadyButton.onClick.Invoke();
            float deadline = Time.realtimeSinceStartup + 20f;
            while (run.Phase == Phase.Build && Time.realtimeSinceStartup < deadline) yield return null;
            _router.GameSpeed = 1f;
            var replay = _router.Round.Replay;
            while (replay != null && replay.Tick < replay.Result.Ticks * 2 / 5 && Time.realtimeSinceStartup < deadline + 30f) yield return null;
            _router.GameSpeed = 0f;
            yield return CaptureAll("3-battle");

            // The end: let the run lose its springs.
            _router.GameSpeed = 20f;
            _router.Round.FinishBattle();
            for (int guard = 0; guard < 20000 && _router.Active != _router.End; guard++)
            {
                if (run.Phase == Phase.Build && !run.Players[0].Ready) _router.Round.Hud.ReadyButton.onClick.Invoke();
                else if (run.Phase != Phase.Build && _router.Round.Replay != null && _router.Round.Replay.Report == run.LastBattle)
                {
                    _router.Round.FinishBattle();
                    _router.Round.Hud.ContinueButton.onClick.Invoke();
                }
                yield return null;
            }
            Assert.AreSame(_router.End, _router.Active);
            _router.GameSpeed = 0f;
            yield return CaptureAll("4-end");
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
