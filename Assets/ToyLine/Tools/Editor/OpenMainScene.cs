using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ToyLine.Tools
{
    /// <summary>
    /// The first open of a project (no scene saved in Library) starts in an empty Untitled scene, and Play there shows
    /// only the camera's blue background. When the editor loads into an empty, unchanged Untitled scene, open Main.
    /// </summary>
    [InitializeOnLoad]
    public static class OpenMainScene
    {
        static OpenMainScene()
        {
            if (Application.isBatchMode) return;
            EditorApplication.delayCall += OpenIfUntitled;
        }

        private static void OpenIfUntitled()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var scene = SceneManager.GetActiveScene();
            if (!string.IsNullOrEmpty(scene.path) || scene.isDirty || SceneManager.sceneCount > 1) return;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ProjectSetup.MainScenePath) == null) return;
            EditorSceneManager.OpenScene(ProjectSetup.MainScenePath);
        }
    }
}
