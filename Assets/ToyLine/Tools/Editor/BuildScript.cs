using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace ToyLine.Tools
{
    /// <summary>
    /// M1 dev builds to play with friends (M1-T9): Windows x64 and macOS (Intel and Apple silicon), Mono, Development.
    /// Each goes to <c>Build/Windows/</c> or <c>Build/macOS/</c> with <c>steam_appid.txt</c> (copied from the project
    /// root) and a README for friends, and is zipped to <c>Build/ToyLine-Windows.zip</c> / <c>Build/ToyLine-macOS.zip</c>
    /// to send. Menu: ToyLine ▸ Build. Batchmode:
    /// <c>Unity -batchmode -quit -projectPath . -executeMethod ToyLine.Tools.BuildScript.BuildAll</c> (or
    /// <c>BuildWindows</c>, <c>BuildMac</c>), exit code 1 if a build fails. Release builds and Steam depots are M3.
    /// </summary>
    public static class BuildScript
    {
        public const string Root = "Build";
        public const string Name = "ToyLine";
        private const string AppIdFile = "steam_appid.txt";

        [MenuItem("ToyLine/Build/Windows + macOS Dev Builds")]
        private static void MenuAll() { Run(true, true); }

        [MenuItem("ToyLine/Build/Windows Dev Build")]
        private static void MenuWindows() { Run(true, false); }

        [MenuItem("ToyLine/Build/macOS Dev Build")]
        private static void MenuMac() { Run(false, true); }

        public static void BuildAll() { Exit(Run(true, true)); }
        public static void BuildWindows() { Exit(Run(true, false)); }
        public static void BuildMac() { Exit(Run(false, true)); }

        private static void Exit(bool ok)
        {
            if (Application.isBatchMode) EditorApplication.Exit(ok ? 0 : 1);
        }

        /// <summary>Builds what was asked, Windows first, and leaves the editor on the build target it was on.</summary>
        public static bool Run(bool windows, bool mac)
        {
            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x)
            {
                Debug.LogError("[ToyLine] Build: the Standalone scripting backend must be Mono (IL2CPP cannot build Windows on a Mac)");
                return false;
            }
            if (!File.Exists(AppIdFile))
            {
                Debug.LogError("[ToyLine] Build: " + AppIdFile + " is missing from the project root");
                return false;
            }
            var original = EditorUserBuildSettings.activeBuildTarget;
            bool ok = true;
            try
            {
                if (windows) ok = Build(BuildTarget.StandaloneWindows64, "Windows", Name + ".exe");
                if (mac && ok) ok = Build(BuildTarget.StandaloneOSX, "macOS", Name + ".app");
            }
            finally
            {
                if (EditorUserBuildSettings.activeBuildTarget != original)
                    EditorUserBuildSettings.SwitchActiveBuildTarget(BuildPipeline.GetBuildTargetGroup(original), original);
            }
            return ok;
        }

        private static bool Build(BuildTarget target, string folder, string file)
        {
            if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, target))
            {
                Debug.LogError("[ToyLine] Build " + folder + ": add " + folder + " Build Support (Mono) to this editor in Unity Hub");
                return false;
            }
            if (target == BuildTarget.StandaloneOSX) MacUniversal();

            string dir = Path.Combine(Root, folder);
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.CreateDirectory(dir);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray(),
                locationPathName = Path.Combine(dir, file),
                target = target,
                targetGroup = BuildTargetGroup.Standalone,
                options = BuildOptions.Development,
            });
            var summary = report.summary;
            if (summary.result != BuildResult.Succeeded)
            {
                Debug.LogError("[ToyLine] Build " + folder + " " + summary.result + " with " + summary.totalErrors + " errors");
                return false;
            }

            // Burst's debug information is for us, not for friends.
            foreach (var extra in Directory.GetDirectories(dir, "*_DoNotShip")) Directory.Delete(extra, true);
            File.Copy(AppIdFile, Path.Combine(dir, AppIdFile), true);
            File.WriteAllText(Path.Combine(dir, "README.txt"), target == BuildTarget.StandaloneOSX ? MacReadme : WindowsReadme);
            if (target == BuildTarget.StandaloneOSX && !Sign(Path.Combine(dir, file))) return false;

            string zip = Path.Combine(Root, Name + "-" + folder + ".zip");
            if (File.Exists(zip)) File.Delete(zip);
            if (!Zip(dir, zip, target)) return false;
            Debug.Log(string.Format("[ToyLine] Build {0}: {1} in {2:0}s, {3} ({4:0.0} MB)", folder, Path.Combine(dir, file),
                summary.totalTime.TotalSeconds, zip, new FileInfo(zip).Length / (1024.0 * 1024.0)));
            return true;
        }

        /// <summary>
        /// Intel and Apple silicon in one app, through the Mac build module's own setting (found by name, so this
        /// compiles without the module).
        /// </summary>
        private static void MacUniversal()
        {
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("UnityEditor.OSXStandalone.UserBuildSettings", false))
                .FirstOrDefault(t => t != null);
            var property = type != null ? type.GetProperty("architecture", BindingFlags.Public | BindingFlags.Static) : null;
            if (property == null || !property.PropertyType.IsEnum || !Enum.GetNames(property.PropertyType).Contains("x64ARM64"))
            {
                Debug.LogWarning("[ToyLine] Build macOS: could not choose Intel + Apple silicon, building the editor's default");
                return;
            }
            property.SetValue(null, Enum.Parse(property.PropertyType, "x64ARM64"));
        }

        /// <summary>An ad-hoc signature, without which an Apple silicon Mac does not start the app.</summary>
        private static bool Sign(string app)
        {
            if (Application.platform != RuntimePlatform.OSXEditor) return true;
            return Tool("/usr/bin/codesign", "--force --deep --sign - \"" + Path.GetFullPath(app) + "\"");
        }

        private static bool Zip(string dir, string zip, BuildTarget target)
        {
            if (target != BuildTarget.StandaloneOSX)
            {
                ZipFile.CreateFromDirectory(dir, zip, System.IO.Compression.CompressionLevel.Optimal, false);
                return true;
            }
            // A Mac app needs its executable bits and links, which ditto keeps.
            if (Application.platform != RuntimePlatform.OSXEditor)
            {
                Debug.LogWarning("[ToyLine] Build macOS: zip " + dir + " on a Mac (this zip would lose the app's executable bits)");
                return true;
            }
            return Tool("/usr/bin/ditto", "-c -k --norsrc --noextattr --noqtn \"" + Path.GetFullPath(dir) + "\" \"" + Path.GetFullPath(zip) + "\"");
        }

        private static bool Tool(string path, string arguments)
        {
            var info = new ProcessStartInfo(path, arguments)
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using (var process = Process.Start(info))
            {
                string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
                process.WaitForExit();
                if (process.ExitCode == 0) return true;
                Debug.LogError("[ToyLine] Build: " + Path.GetFileName(path) + " failed (" + process.ExitCode + "): " + output);
                return false;
            }
        }

        private const string WindowsReadme =
@"Toy Line: тестова збірка M1, щоб грати з друзями через Steam

1. Запусти Steam і увійди у свій акаунт.
2. Запусти ToyLine.exe. Якщо Windows скаже «Windows захистила ваш ПК»: «Докладніше» > «Однаково запустити».
   Якщо Windows спитає про доступ до мережі, дозволь: це для гри в локальній мережі, через Steam працює і так.
   Steam покаже, що ти граєш у Spacewar. Так і має бути: це тестовий AppID 480, поки в гри немає свого.
3. Хост натискає Host Game і в лобі запрошує друзів: кнопка Invite біля друга або Invite friends.
   Друг спершу запускає гру, а потім приймає запрошення в чаті Steam
   (або «Приєднатися до гри» у списку друзів Steam).
   У тій самій мережі можна й без Steam: Join і адреса, яку лобі показує хосту.
4. Якщо щось пішло не так (розсинхрон, лаг, виліт), надішли журнал гри:
   %USERPROFILE%\AppData\LocalLow\Toy Line\Toy Line\Player.log
   (журнал попереднього запуску лежить поруч, Player-prev.log).

Не видаляй steam_appid.txt: без нього Steam не дізнається, що це за гра.
";

        private const string MacReadme =
@"Toy Line: тестова збірка M1, щоб грати з друзями через Steam

1. Запусти Steam і увійди у свій акаунт.
2. Відкрий ToyLine.app. Перший раз macOS скаже, що не може перевірити розробника:
   Системні параметри > Приватність і безпека > «Усе одно відкрити» (внизу), і ще раз відкрий гру.
   Або в Терміналі: xattr -dr com.apple.quarantine (і перетягни ToyLine.app у вікно Термінала), Enter.
   Якщо macOS спитає, чи приймати вхідні з'єднання, дозволь: це для гри в локальній мережі.
   Steam покаже, що ти граєш у Spacewar. Так і має бути: це тестовий AppID 480, поки в гри немає свого.
3. Хост натискає Host Game і в лобі запрошує друзів: кнопка Invite біля друга або Invite friends.
   Друг спершу запускає гру, а потім приймає запрошення в чаті Steam
   (або «Приєднатися до гри» у списку друзів Steam).
   У тій самій мережі можна й без Steam: Join і адреса, яку лобі показує хосту.
4. Якщо щось пішло не так (розсинхрон, лаг, виліт), надішли журнал гри:
   ~/Library/Logs/Toy Line/Toy Line/Player.log
   (у Finder: Перехід > Перейти до папки, і встав цей шлях; журнал попереднього запуску поруч, Player-prev.log).
";
    }
}
