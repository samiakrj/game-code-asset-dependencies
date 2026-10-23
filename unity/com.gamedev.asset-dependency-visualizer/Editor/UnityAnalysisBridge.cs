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
    /// <summary>Fixed local API commands, processed on the Editor thread and preserved across Play Mode reloads.</summary>
    [InitializeOnLoad]
    public static class UnityAnalysisBridge
    {
        private const string StatePrefix = "CodeGraph.Api.";
        private static readonly string ProjectPath = Directory.GetParent(Application.dataPath).FullName;
        private static readonly string BridgeDirectory = Path.Combine(ProjectPath, "Library/CodeGraphExtractor/editor-bridge");
        private static readonly bool IsApiOwnedEditor = Environment.GetCommandLineArgs().Contains("-analysisApiSession");
        private static double nextUpdate;
        private static double nextHeartbeat;
        private static double commandReadyAt;
        private static double lastActivity;
        private static bool quitting;

        static UnityAnalysisBridge()
        {
            Directory.CreateDirectory(BridgeDirectory);
            if (string.IsNullOrEmpty(SessionState.GetString(StatePrefix + "Session", "")))
                SessionState.SetString(StatePrefix + "Session", Guid.NewGuid().ToString("N"));
            lastActivity = EditorApplication.timeSinceStartup;
            commandReadyAt = lastActivity + 1;
            EditorApplication.update += ProcessEditorUpdate;
        }

        public static void StartHeadlessSession() => PublishStatus(true);

        private static void ProcessEditorUpdate()
        {
            if (quitting || EditorApplication.timeSinceStartup < nextUpdate) return;
            nextUpdate = EditorApplication.timeSinceStartup + 0.2;
            try
            {
                UpdateCaptureLifecycle();
                PublishStatus();
                if (EditorApplication.isCompiling || EditorApplication.isUpdating) return;
                ProcessPendingCommand();
                var idleLimit = GetState() == "idle" ? 300 : 60;
                if (IsApiOwnedEditor && !IsCaptureActive() && EditorApplication.timeSinceStartup - lastActivity > idleLimit)
                {
                    EnsureSavedEditMode();
                    EditorApplication.Exit(0);
                }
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
                commandReadyAt = EditorApplication.timeSinceStartup + 1;
                var action = JsonUtility.FromJson<Command>(File.ReadAllText(activePath))?.action;
                if (action == "export" || action == "startCapture") AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                return;
            }
            if (EditorApplication.timeSinceStartup < commandReadyAt) return;
            lastActivity = EditorApplication.timeSinceStartup;
            var responsePath = activePath.Substring(0, activePath.Length - ".request.active".Length) + ".response.json";
            var response = new Response();
            try { ExecuteCommand(JsonUtility.FromJson<Command>(File.ReadAllText(activePath))); }
            catch (CommandException exception) { response.statusCode = exception.StatusCode; response.error = exception.Message; }
            catch (Exception exception) { response.statusCode = 422; response.error = exception.Message; Debug.LogException(exception); }
            response.status = CreateStatus();
            WriteJsonAtomically(responsePath, response);
            File.Delete(activePath);
            SessionState.EraseString(StatePrefix + "Command");
            PublishStatus(true);
        }

        private static void ExecuteCommand(Command command)
        {
            if (command == null || command.sessionId != SessionState.GetString(StatePrefix + "Session", "")
                || command.expiresAtUnixMilliseconds < Now()) throw new CommandException(409, "The Editor command expired or belongs to an earlier Editor session.");
            switch (command.action)
            {
                case "connect": case "status": return;
                case "export": ExportProject(command); return;
                case "startCapture": StartCapture(command); return;
                case "stopCapture": StopCapture(); return;
                case "close":
                    if (!IsApiOwnedEditor || IsCaptureActive()) throw new CommandException(409, "Only an idle Editor launched by the API can be closed.");
                    EnsureSavedEditMode();
                    quitting = true;
                    EditorApplication.delayCall += () => EditorApplication.Exit(0);
                    return;
                default: throw new CommandException(400, "Unknown Unity analysis command.");
            }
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

        private static void StartCapture(Command command)
        {
            if (IsCaptureActive() || UnityRuntimeAssetReferenceCapture.IsCapturing)
                throw new CommandException(409, "Runtime capture is already active.");
            if (command.maxDurationSeconds < 1 || command.maxDurationSeconds > 3600)
                throw new CommandException(400, "maxDurationSeconds must be between 1 and 3600.");
            EnsureSavedEditMode();
            if (ResourcesAPI.overrideAPI != null) throw new CommandException(409, "Another Resources API override is installed.");
            var scanPath = ValidateOutputPath(command.assetGraphPath);
            if (!File.Exists(scanPath)) throw new CommandException(409, "Generate an asset graph before starting capture.");
            PrepareCaptureScene(command.scenePath);
            SessionState.SetString(StatePrefix + "StartScene", AssetDatabase.GetAssetPath(EditorSceneManager.playModeStartScene));
            EditorSceneManager.playModeStartScene = null;
            SessionState.SetString(StatePrefix + "Error", "");
            SessionState.SetInt(StatePrefix + "Duration", command.maxDurationSeconds);
            SessionState.SetString(StatePrefix + "Deadline", (Now() + 120000).ToString());
            SessionState.SetBool(StatePrefix + "OwnsPlay", true);
            SessionState.SetString(StatePrefix + "CaptureState", "starting");
            SessionState.SetString(StatePrefix + "CaptureId", Guid.NewGuid().ToString("N"));
            UnityRuntimeAssetReferenceCapture.ArmCaptureForNextPlaySession(scanPath);
            EditorApplication.EnterPlaymode();
        }

        private static void PrepareCaptureScene(string requestedPath)
        {
            var scenePath = requestedPath;
            if (string.IsNullOrEmpty(scenePath) && !Enumerable.Range(0, SceneManager.sceneCount).Any(index => !string.IsNullOrEmpty(SceneManager.GetSceneAt(index).path)))
                scenePath = EditorBuildSettings.scenes.FirstOrDefault(scene => scene.enabled)?.path;
            if (string.IsNullOrEmpty(scenePath))
            {
                if (Enumerable.Range(0, SceneManager.sceneCount).Any(index => !string.IsNullOrEmpty(SceneManager.GetSceneAt(index).path))) return;
                throw new CommandException(400, "Pass scenePath or enable a saved scene in Build Settings.");
            }
            if (!(scenePath.StartsWith("Assets/", StringComparison.Ordinal) || scenePath.StartsWith("Packages/", StringComparison.Ordinal)) || scenePath.Contains("..") || scenePath.Contains('\\')
                || AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null)
                throw new CommandException(400, "scenePath must name a saved .unity scene under Assets/ or Packages/.");
            SessionState.SetString(StatePrefix + "Scenes", JsonUtility.ToJson(new SavedSceneSetup
            {
                scenes = EditorSceneManager.GetSceneManagerSetup().Select(scene => new SavedScene { path = scene.path, isLoaded = scene.isLoaded, isActive = scene.isActive }).ToArray()
            }));
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);
        }

        private static void StopCapture()
        {
            if (!IsCaptureActive()) return;
            UnityRuntimeAssetReferenceCapture.StopCapture();
            SessionState.SetString(StatePrefix + "CaptureState", "stopping");
            if (SessionState.GetBool(StatePrefix + "OwnsPlay", false) && EditorApplication.isPlayingOrWillChangePlaymode)
                EditorApplication.ExitPlaymode();
            else CompleteCapture();
        }

        private static void UpdateCaptureLifecycle()
        {
            var state = GetState();
            if (state == "starting" && !string.IsNullOrEmpty(UnityRuntimeAssetReferenceCapture.LastError))
            {
                FailCapture(UnityRuntimeAssetReferenceCapture.LastError);
                return;
            }
            if (state == "starting" && EditorApplication.isPlaying && UnityRuntimeAssetReferenceCapture.IsCapturing)
            {
                SessionState.SetString(StatePrefix + "CaptureState", "capturing");
                SessionState.SetString(StatePrefix + "Deadline", (Now() + SessionState.GetInt(StatePrefix + "Duration", 60) * 1000L).ToString());
            }
            if (state == "starting" && Now() > ReadDeadline()) FailCapture("Unity could not start runtime capture. Check its Console or api-editor.log.");
            if (state == "capturing" && EditorApplication.isPlaying && !UnityRuntimeAssetReferenceCapture.IsCapturing)
            {
                FailCapture("Capture was interrupted, for example by a script reload. Start a new capture after compilation finishes.");
                return;
            }
            if (state == "capturing" && (Now() > ReadDeadline() || !EditorApplication.isPlaying)) StopCapture();
            if (state == "stopping" && !EditorApplication.isPlayingOrWillChangePlaymode) CompleteCapture();
        }

        private static void CompleteCapture()
        {
            var savedSetup = SessionState.GetString(StatePrefix + "Scenes", "");
            try
            {
                if (!string.IsNullOrEmpty(savedSetup))
                {
                    EnsureSavedEditMode();
                    var scenes = JsonUtility.FromJson<SavedSceneSetup>(savedSetup).scenes;
                    if (scenes.Length > 0 && scenes.All(scene => !string.IsNullOrEmpty(scene.path)))
                        EditorSceneManager.RestoreSceneManagerSetup(scenes.Select(scene => new SceneSetup { path = scene.path, isLoaded = scene.isLoaded, isActive = scene.isActive }).ToArray());
                    else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
            }
            catch (Exception exception) { SessionState.SetString(StatePrefix + "Error", "Could not restore the original scene setup: " + exception.Message); }
            EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(SessionState.GetString(StatePrefix + "StartScene", ""));
            SessionState.EraseString(StatePrefix + "Scenes");
            SessionState.EraseString(StatePrefix + "StartScene");
            SessionState.SetString(StatePrefix + "CaptureState", string.IsNullOrEmpty(SessionState.GetString(StatePrefix + "Error", "")) ? "completed" : "failed");
            SessionState.SetBool(StatePrefix + "OwnsPlay", false);
            lastActivity = EditorApplication.timeSinceStartup;
        }

        private static void FailCapture(string message)
        {
            SessionState.SetString(StatePrefix + "Error", message);
            StopCapture();
        }

        private static void EnsureSavedEditMode()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new CommandException(409, "Stop Play Mode before analyzing or starting a new capture.");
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

        private static string GetState() => SessionState.GetString(StatePrefix + "CaptureState", "idle");
        private static bool IsCaptureActive() => GetState() == "starting" || GetState() == "capturing" || GetState() == "stopping";
        private static long Now() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        private static long ReadDeadline() => long.TryParse(SessionState.GetString(StatePrefix + "Deadline", "0"), out var value) ? value : 0;

        private static EditorStatus CreateStatus() => new EditorStatus
        {
            isConnected = true, isApiOwnedEditor = IsApiOwnedEditor, isPlaying = EditorApplication.isPlaying,
            isCapturing = UnityRuntimeAssetReferenceCapture.IsCapturing, captureState = GetState(),
            observedReferenceCount = UnityRuntimeAssetReferenceCapture.ObservedReferenceCount,
            diagnosticCount = UnityRuntimeAssetReferenceCapture.DiagnosticCount, error = SessionState.GetString(StatePrefix + "Error", ""),
            captureId = SessionState.GetString(StatePrefix + "CaptureId", "")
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
                isConnected = status.isConnected, isApiOwnedEditor = status.isApiOwnedEditor, isPlaying = status.isPlaying,
                isCapturing = status.isCapturing, captureState = status.captureState, observedReferenceCount = status.observedReferenceCount,
                diagnosticCount = status.diagnosticCount, error = status.error, captureId = status.captureId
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
            public string requestId, sessionId, action, assetGraphPath, scenePath;
            public long expiresAtUnixMilliseconds;
            public int exports, maxDurationSeconds;
        }
        [Serializable] private class EditorStatus
        {
            public bool isConnected, isApiOwnedEditor, isPlaying, isCapturing;
            public string captureState, error, captureId;
            public int observedReferenceCount, diagnosticCount;
        }
        [Serializable] private sealed class Connection : EditorStatus
        {
            public int protocolVersion, processId;
            public string sessionId, projectPath;
            public long updatedAtUnixMilliseconds;
        }
        [Serializable] private sealed class Response { public int statusCode = 200; public string error; public EditorStatus status; }
        [Serializable] private sealed class SavedSceneSetup { public SavedScene[] scenes; }
        [Serializable] private sealed class SavedScene { public string path; public bool isLoaded, isActive; }
        private sealed class CommandException : Exception
        {
            internal int StatusCode { get; }
            internal CommandException(int statusCode, string message) : base(message) { StatusCode = statusCode; }
        }
    }
}
