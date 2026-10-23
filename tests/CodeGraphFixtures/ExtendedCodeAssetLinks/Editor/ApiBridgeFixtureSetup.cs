using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class ApiBridgeFixtureSetup
{
    private const string TestKey = "CodeAssetApiFixture.Running";
    private const string OriginalScene = "Assets/ExtendedCodeAssetLinks/Data/ApiOriginal.unity";
    private static double nextSnapshot;
    private static string publishedSceneState;

    public static void PrepareOpenEditor()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(OriginalScene) == null)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            new GameObject("OriginalSceneObject");
            EditorSceneManager.SaveScene(scene, OriginalScene);
        }
        else EditorSceneManager.OpenScene(OriginalScene);
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(OriginalScene);
        SessionState.SetBool(TestKey, true);
        EditorApplication.update -= PublishSceneState;
        EditorApplication.update += PublishSceneState;
        PublishSceneState();
    }

    public static void PrepareDirtyEditor()
    {
        PrepareOpenEditor();
        new GameObject("UnsavedObjectMustSurvive");
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        nextSnapshot = 0;
        PublishSceneState();
    }

    [InitializeOnLoadMethod]
    private static void ResumeAfterReload()
    {
        if (SessionState.GetBool(TestKey, false)) EditorApplication.update += PublishSceneState;
    }

    private static void PublishSceneState()
    {
        if (EditorApplication.timeSinceStartup < nextSnapshot) return;
        nextSnapshot = EditorApplication.timeSinceStartup + 0.5;
        var scene = SceneManager.GetActiveScene();
        var data = new SceneState
        {
            processId = System.Diagnostics.Process.GetCurrentProcess().Id,
            scenePath = scene.path, playModeStartScenePath = AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene),
            isDirty = scene.isDirty, objectNames = scene.GetRootGameObjects().Select(gameObject => gameObject.name).ToArray()
        };
        var path = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library/CodeGraphExtractor/api-fixture-scene.json");
        var json = JsonUtility.ToJson(data);
        if (json == publishedSceneState) return;
        try
        {
            File.WriteAllText(path + ".tmp", json);
            if (File.Exists(path)) File.Replace(path + ".tmp", path, null);
            else File.Move(path + ".tmp", path);
            publishedSceneState = json;
        }
        catch (IOException) { }
    }

    [Serializable] private sealed class SceneState
    {
        public string scenePath, playModeStartScenePath;
        public bool isDirty;
        public int processId;
        public string[] objectNames;
    }
}
