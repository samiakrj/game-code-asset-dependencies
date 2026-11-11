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
        VerifyCommandAcceptance();
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(OriginalScene);
        SessionState.SetBool(TestKey, true);
        EditorApplication.update -= PublishSceneState;
        EditorApplication.update += PublishSceneState;
        PublishSceneState();
    }

    private static void VerifyCommandAcceptance()
    {
        var directory = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Library/CodeGraphExtractor/editor-bridge");
        Directory.CreateDirectory(directory);
        var bridge = typeof(GameCodeAssetDependencies.Editor.UnityAnalysisBridge);
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic;
        var process = bridge.GetMethod("ProcessPendingCommand", flags);
        var ready = bridge.GetField("commandReadyAt", flags);
        var session = SessionState.GetString("CodeGraph.Api.Session", "");
        foreach (var scenario in new[] { "expired", "wrong-session", "accepted" })
        {
            var command = new DeadlineCommand
            {
                requestId = Guid.NewGuid().ToString("N"), sessionId = scenario == "wrong-session" ? "earlier-session" : session,
                expiresAtUnixMilliseconds = scenario == "expired" ? 0 : DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeMilliseconds(),
                assetGraphPath = Path.Combine(directory, "deadline-scan.json")
            };
            var request = Path.Combine(directory, command.requestId + ".request.json");
            var active = Path.ChangeExtension(request, ".active");
            var response = Path.Combine(directory, command.requestId + ".response.json");
            File.WriteAllText(request, JsonUtility.ToJson(command));
            process.Invoke(null, null);
            if (scenario == "accepted")
            {
                if (SessionState.GetString("CodeGraph.Api.Accepted", "") != active)
                    throw new Exception("Accepted command ownership was not persisted for reload.");
                command.expiresAtUnixMilliseconds = 0;
                File.WriteAllText(active, JsonUtility.ToJson(command));
                ready.SetValue(null, 0d);
                process.Invoke(null, null);
            }
            var result = JsonUtility.FromJson<DeadlineResponse>(File.ReadAllText(response));
            if (result.statusCode != (scenario == "accepted" ? 200 : 409))
                throw new Exception("Unexpected bridge deadline result for " + scenario + ": " + result.statusCode);
            File.Delete(response);
        }
    }

    [Serializable] private sealed class DeadlineCommand
    {
        public string requestId, sessionId, assetGraphPath;
        public string action = "export";
        public int exports = 1;
        public long expiresAtUnixMilliseconds;
    }
    [Serializable] private sealed class DeadlineResponse { public int statusCode; }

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
