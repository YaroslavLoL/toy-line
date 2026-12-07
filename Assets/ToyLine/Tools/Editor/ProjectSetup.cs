using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using ToyLine.Game;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace ToyLine.Tools
{
    /// <summary>
    /// One-time, repeatable project setup (M0-T6), copied from Blind Lot: URP with the 2D Renderer assigned in Graphics and
    /// every Quality level, Input System only, the Main scene in the build list, GameData, player resolution. Safe to run
    /// again. TextMeshPro essentials: see ImportTmpEssentials.
    /// Batchmode: <c>Unity -batchmode -quit -projectPath . -executeMethod ToyLine.Tools.ProjectSetup.Run</c>.
    /// </summary>
    public static class ProjectSetup
    {
        private const string SettingsDir = "Assets/ToyLine/Settings";
        private const string UrpPath = SettingsDir + "/URP2D.asset";
        private const string RendererPath = SettingsDir + "/URP2D_Renderer.asset";
        private const string SceneDir = "Assets/ToyLine/Scenes";
        public const string MainScenePath = SceneDir + "/Main.unity";
        private const string DataDir = "Assets/ToyLine/Data";
        public const string GameDataPath = DataDir + "/GameData.asset";
        private const string TmpEssentials = "Packages/com.unity.ugui/Package Resources/TMP Essential Resources.unitypackage";

        /// <summary>ProjectSettings value of Active Input Handling: 0 old Input Manager, 1 Input System package, 2 both.</summary>
        private const int InputSystemOnly = 1;

        [MenuItem("ToyLine/Setup/Run Project Setup")]
        public static void Run()
        {
            EnsureFolder(SettingsDir);
            EnsureFolder(SceneDir);

            var urp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpPath) ?? CreateUrp2D();
            GraphicsSettings.defaultRenderPipeline = urp;
            int current = QualitySettings.GetQualityLevel();
            for (int i = 0; i < QualitySettings.names.Length; i++)
            {
                QualitySettings.SetQualityLevel(i, false);
                QualitySettings.renderPipeline = urp;
            }
            QualitySettings.SetQualityLevel(current, false);
            // URP drops its global settings and default volume profile at the Assets root; keep them with ours.
            MoveIfThere("Assets/UniversalRenderPipelineGlobalSettings.asset", SettingsDir + "/UniversalRenderPipelineGlobalSettings.asset");
            MoveIfThere("Assets/DefaultVolumeProfile.asset", SettingsDir + "/DefaultVolumeProfile.asset");

            if (!File.Exists(MainScenePath)) CreateMainScene();
            WireMainScene(EnsureGameData());
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(MainScenePath, true) };

            PlayerSettings.companyName = "Toy Line";
            PlayerSettings.productName = "Toy Line";
            PlayerSettings.defaultScreenWidth = 1920;
            PlayerSettings.defaultScreenHeight = 1080;
            PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
            PlayerSettings.resizableWindow = true;
            bool inputChanged = SetInputSystemOnly();

            AssetDatabase.SaveAssets();
            Debug.Log("[ToyLine] Project setup done: URP 2D, game data, Main scene, player settings"
                + (inputChanged ? "; Active Input Handling changed to Input System only, restart the editor" : ""));
        }

        /// <summary>
        /// Imports TextMeshPro's essential resources (fonts, shaders, settings). Package import is asynchronous, so in
        /// batchmode run it without <c>-quit</c>: it exits by itself when the import finishes (or after 5 minutes).
        /// <c>Unity -batchmode -projectPath . -executeMethod ToyLine.Tools.ProjectSetup.ImportTmpEssentials</c>.
        /// </summary>
        [MenuItem("ToyLine/Setup/Import TMP Essentials")]
        public static void ImportTmpEssentials()
        {
            bool batch = Application.isBatchMode;
            if (AssetDatabase.IsValidFolder("Assets/TextMesh Pro"))
            {
                Debug.Log("[ToyLine] TMP essentials already imported");
                if (batch) EditorApplication.Exit(0);
                return;
            }
            AssetDatabase.importPackageCompleted += name =>
            {
                Debug.Log("[ToyLine] TMP essentials imported: " + name);
                if (batch) EditorApplication.Exit(0);
            };
            AssetDatabase.importPackageFailed += (name, error) =>
            {
                Debug.LogError("[ToyLine] TMP essentials import failed: " + error);
                if (batch) EditorApplication.Exit(1);
            };
            if (batch)
            {
                double deadline = EditorApplication.timeSinceStartup + 300;
                EditorApplication.update += () =>
                {
                    if (EditorApplication.timeSinceStartup < deadline) return;
                    Debug.LogError("[ToyLine] TMP essentials import timed out");
                    EditorApplication.Exit(2);
                };
            }
            AssetDatabase.ImportPackage(TmpEssentials, false);
        }

        /// <summary>
        /// Active Input Handling has no public API; it is the <c>activeInputHandler</c> field of ProjectSettings.asset.
        /// The editor reads it at start, so a change takes effect after a restart. Returns true if it changed.
        /// </summary>
        private static bool SetInputSystemOnly()
        {
            var settings = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset").FirstOrDefault();
            if (settings == null) throw new InvalidOperationException("ProjectSettings/ProjectSettings.asset not found");
            var so = new SerializedObject(settings);
            var field = so.FindProperty("activeInputHandler");
            if (field == null) throw new InvalidOperationException("activeInputHandler not found in ProjectSettings.asset");
            if (field.intValue == InputSystemOnly) return false;
            field.intValue = InputSystemOnly;
            so.ApplyModifiedPropertiesWithoutUndo();
            return true;
        }

        /// <summary>Uses URP's own "Assets ▸ Create ▸ Rendering ▸ URP Asset (with 2D Renderer)", then moves the two assets.</summary>
        private static UniversalRenderPipelineAsset CreateUrp2D()
        {
            var before = new HashSet<string>(AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"));
            if (!EditorApplication.ExecuteMenuItem("Assets/Create/Rendering/URP Asset (with 2D Renderer)"))
                throw new InvalidOperationException("URP 2D menu item not found; is com.unity.render-pipelines.universal installed?");
            string created = AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset")
                .Where(g => !before.Contains(g)).Select(AssetDatabase.GUIDToAssetPath).Single();
            string createdRenderer = Path.Combine(Path.GetDirectoryName(created), Path.GetFileNameWithoutExtension(created) + "_Renderer.asset").Replace('\\', '/');
            Move(createdRenderer, RendererPath);
            Move(created, UrpPath);
            return AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(UrpPath);
        }

        private static void CreateMainScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cameraGo = new GameObject("Main Camera") { tag = "MainCamera" };
            cameraGo.transform.position = new Vector3(0f, 0f, -10f);
            var camera = cameraGo.AddComponent<Camera>();
            camera.orthographic = true;
            camera.orthographicSize = 5.4f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color32(40, 44, 52, 255);
            cameraGo.AddComponent<UniversalAdditionalCameraData>();
            new GameObject("Game").AddComponent<GameBoot>();
            if (!EditorSceneManager.SaveScene(scene, MainScenePath)) throw new IOException("Could not save " + MainScenePath);
        }

        /// <summary>GameData.asset pointing at parts.json, balance.json and Strings.csv.</summary>
        private static GameData EnsureGameData()
        {
            var data = AssetDatabase.LoadAssetAtPath<GameData>(GameDataPath);
            if (data == null)
            {
                data = ScriptableObject.CreateInstance<GameData>();
                AssetDatabase.CreateAsset(data, GameDataPath);
            }
            var so = new SerializedObject(data);
            AssignText(so, "parts", DataDir + "/parts.json");
            AssignText(so, "balance", DataDir + "/balance.json");
            AssignText(so, "strings", DataDir + "/Strings.csv");
            if (so.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(data);
            return data;
        }

        private static void AssignText(SerializedObject so, string field, string path)
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(path);
            if (asset == null) throw new FileNotFoundException("Not imported as a TextAsset: " + path);
            so.FindProperty(field).objectReferenceValue = asset;
        }

        /// <summary>Points the Main scene's GameBoot at the GameData asset; saves the scene only if it changed.</summary>
        private static void WireMainScene(GameData data)
        {
            if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            var scene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
            var boot = UnityEngine.Object.FindAnyObjectByType<GameBoot>();
            if (boot == null) boot = new GameObject("Game").AddComponent<GameBoot>();
            var so = new SerializedObject(boot);
            var field = so.FindProperty("data");
            if (field.objectReferenceValue == data) return;
            field.objectReferenceValue = data;
            so.ApplyModifiedPropertiesWithoutUndo();
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Could not save " + MainScenePath);
        }

        private static void MoveIfThere(string from, string to)
        {
            if (File.Exists(from) && !File.Exists(to)) Move(from, to);
        }

        private static void Move(string from, string to)
        {
            string error = AssetDatabase.MoveAsset(from, to);
            if (!string.IsNullOrEmpty(error)) throw new IOException("Move " + from + " → " + to + ": " + error);
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }
    }
}
