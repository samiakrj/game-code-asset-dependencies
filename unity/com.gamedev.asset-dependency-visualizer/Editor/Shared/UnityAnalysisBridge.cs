using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Debug = UnityEngine.Debug;

namespace GameCodeAssetDependencies.Editor
{
    /// <summary>Processes exports on the Editor thread. Preserves command ownership through compilation reloads.</summary>
    [InitializeOnLoad]
    public static class UnityAnalysisBridge
    {
        private const string StatePrefix = "CodeGraph.Api.";
        private static readonly string ProjectPath = Directory.GetParent(Application.dataPath).FullName;
        private static readonly string BridgeDirectory = Path.Combine(ProjectPath, "Library/CodeGraphExtractor/editor-bridge");
        private static double nextUpdate;
        private static double nextHeartbeat;
        private static double commandReadyAt;

        static UnityAnalysisBridge()
        {
            Directory.CreateDirectory(BridgeDirectory);
            if (string.IsNullOrEmpty(SessionState.GetString(StatePrefix + "Session", "")))
                SessionState.SetString(StatePrefix + "Session", Guid.NewGuid().ToString("N"));
            commandReadyAt = EditorApplication.timeSinceStartup + 1;
            EditorApplication.update += ProcessEditorUpdate;
        }

        private static void ProcessEditorUpdate()
        {
            if (EditorApplication.timeSinceStartup < nextUpdate) return;
            nextUpdate = EditorApplication.timeSinceStartup + 0.2;
            try
            {
                PublishStatus();
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                ProcessPendingCommand();
            }
            catch (Exception exception)
            {
                var previousError = SessionState.GetString(StatePrefix + "Error", "");
                SessionState.SetString(StatePrefix + "Error", exception.Message);
                if (previousError != exception.Message) Debug.LogException(exception);
            }
        }

        private static void ProcessPendingCommand()
        {
            var activePath = SessionState.GetString(StatePrefix + "Command", "");
            if (string.IsNullOrEmpty(activePath))
            {
                var requestPath = Directory.GetFiles(BridgeDirectory, "*.request.json").OrderBy(path => path, StringComparer.Ordinal).FirstOrDefault();
                if (requestPath == null) return;
                activePath = Path.ChangeExtension(requestPath, ".active");
                File.Move(requestPath, activePath);
                SessionState.SetString(StatePrefix + "Command", activePath);
                SessionState.EraseString(StatePrefix + "Accepted");
                try
                {
                    var command = JsonUtility.FromJson<Command>(File.ReadAllText(activePath));
                    ValidateQueuedCommand(command, activePath);
                    SessionState.SetString(StatePrefix + "Accepted", activePath);
                    commandReadyAt = EditorApplication.timeSinceStartup + 1;
                    AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                }
                catch (Exception exception)
                {
                    SessionState.EraseString(StatePrefix + "Accepted");
                    CompleteCommand(activePath, new Response { statusCode = exception is CommandException error ? error.StatusCode : 422,
                        error = exception.Message });
                }
                return;
            }
            if (EditorApplication.timeSinceStartup < commandReadyAt) return;
            var response = new Response();
            try
            {
                if (SessionState.GetString(StatePrefix + "Accepted", "") != activePath)
                    throw new CommandException(409, "The Editor command was not accepted in this session.");
                ExportProject(JsonUtility.FromJson<Command>(File.ReadAllText(activePath)));
            }
            catch (CommandException exception) { response.statusCode = exception.StatusCode; response.error = exception.Message; }
            catch (Exception exception) { response.statusCode = 422; response.error = exception.Message; Debug.LogException(exception); }
            CompleteCommand(activePath, response);
        }

        private static void CompleteCommand(string activePath, Response response)
        {
            var responsePath = activePath.Substring(0, activePath.Length - ".request.active".Length) + ".response.json";
            response.status = CreateStatus();
            WriteJsonAtomically(responsePath, response);
            File.Delete(activePath);
            SessionState.EraseString(StatePrefix + "Command");
            SessionState.EraseString(StatePrefix + "Accepted");
            PublishStatus(true);
        }

        private static void ValidateQueuedCommand(Command command, string activePath)
        {
            if (command == null || command.sessionId != SessionState.GetString(StatePrefix + "Session", "")
                || command.expiresAtUnixMilliseconds <= Now()) throw new CommandException(409, "The Editor command expired or belongs to an earlier Editor session.");
            if (Path.GetFileName(activePath) != command.requestId + ".request.active")
                throw new CommandException(400, "The Editor command ID does not match its envelope.");
            if (command.action != "export") throw new CommandException(400, "Unknown Unity analysis command.");
        }

        private static void ExportProject(Command command)
        {
            EnsureSavedEditMode();
            if (command.exports < 1 || command.exports > 7) throw new CommandException(400, "Choose valid exports.");
            var scanPath = (command.exports & 5) != 0 ? ValidateOutputPath(command.assetGraphPath) : null;
            var manifestPath = (command.exports & 2) != 0 ? Path.Combine(ProjectPath, "Library/CodeGraphExtractor/unity-compilation-manifest.unity-code-graph.json") : null;
            UnityBatchExporter.ExportProjectData((command.exports & 1) != 0 ? scanPath : null, manifestPath,
                (command.exports & 4) != 0 ? scanPath : null);
        }

        private static void EnsureSavedEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new CommandException(409, "Stop Play Mode before analyzing.");
            var dirtyScene = Enumerable.Range(0, SceneManager.sceneCount).Any(index => SceneManager.GetSceneAt(index).isDirty);
            var dirtyPrefab = PrefabStageUtility.GetCurrentPrefabStage()?.scene.isDirty == true;
            var dirtyAsset = Resources.FindObjectsOfTypeAll<UnityEngine.Object>().Any(asset => asset != null && EditorUtility.IsPersistent(asset)
                && EditorUtility.IsDirty(asset) && (AssetDatabase.GetAssetPath(asset).StartsWith("Assets/", StringComparison.Ordinal)
                    || AssetDatabase.GetAssetPath(asset).StartsWith("Packages/", StringComparison.Ordinal)));
            if (dirtyScene || dirtyPrefab || dirtyAsset) throw new CommandException(409, "The project has unsaved scene, prefab, or asset changes. Save them before analysis; the API will not save or discard them.");
        }

        private static string ValidateOutputPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new CommandException(400, "An asset graph path is required.");
            var fullPath = Path.GetFullPath(path);
            var relative = Path.GetRelativePath(Path.Combine(ProjectPath, "Library/CodeGraphExtractor"), fullPath);
            if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                throw new CommandException(400, "API graph paths must stay under Library/CodeGraphExtractor.");
            return fullPath;
        }

        private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        private static EditorStatus CreateStatus() => new EditorStatus
        {
            isConnected = true, isPlaying = EditorApplication.isPlayingOrWillChangePlaymode
        };

        private static void PublishStatus(bool force = false)
        {
            if (!force && EditorApplication.timeSinceStartup < nextHeartbeat) return;
            nextHeartbeat = EditorApplication.timeSinceStartup + 1;
            var status = CreateStatus();
            var connection = new Connection
            {
                protocolVersion = 1, processId = Process.GetCurrentProcess().Id, projectPath = ProjectPath,
                sessionId = SessionState.GetString(StatePrefix + "Session", ""), updatedAtUnixMilliseconds = Now(),
                isConnected = status.isConnected, isPlaying = status.isPlaying
            };
            // A reader can briefly hold the previous heartbeat open on Windows; the next update retries it.
            try { WriteJsonAtomically(Path.Combine(BridgeDirectory, "status.json"), connection); }
            catch (IOException) { }
        }

        private static void WriteJsonAtomically(string path, object value)
        {
            var temporaryPath = path + ".tmp";
            File.WriteAllText(temporaryPath, JsonUtility.ToJson(value));
            if (File.Exists(path)) File.Replace(temporaryPath, path, null);
            else File.Move(temporaryPath, path);
        }

        [Serializable] private sealed class Command
        {
            public string requestId, sessionId, action, assetGraphPath;
            public long expiresAtUnixMilliseconds;
            public int exports;
        }
        [Serializable] private class EditorStatus
        {
            public bool isConnected, isPlaying;
        }
        [Serializable] private sealed class Connection : EditorStatus
        {
            public int protocolVersion, processId;
            public string sessionId, projectPath;
            public long updatedAtUnixMilliseconds;
        }
        [Serializable] private sealed class Response { public int statusCode = 200; public string error; public EditorStatus status; }
        private sealed class CommandException : Exception
        {
            internal int StatusCode { get; }
            internal CommandException(int statusCode, string message) : base(message) { StatusCode = statusCode; }
        }
    }
}
