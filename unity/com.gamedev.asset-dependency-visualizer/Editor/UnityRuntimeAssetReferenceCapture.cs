using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

namespace GameCodeAssetDependencies.Editor
{
    /// <summary>Opt-in Editor capture of successful loads. Game scripts and their returned requests stay unchanged.</summary>
    [InitializeOnLoad]
    public static class UnityRuntimeAssetReferenceCapture
    {
        private const string CaptureScanKey = "GameCodeAssetDependencies.RuntimeCaptureScan";
        private static ResourceRecorder recorder;
        private static CaptureData capture;
        private static Dictionary<string, string> sourceHashes;
        private static readonly List<ObservedReference> references = new List<ObservedReference>();
        private static readonly List<CaptureDiagnostic> diagnostics = new List<CaptureDiagnostic>();
        private static readonly Dictionary<ResourceRequest, Action<AsyncOperation>> pendingRequests = new Dictionary<ResourceRequest, Action<AsyncOperation>>();
        private static bool inspectingAsyncResult;

        public static bool IsCapturing => recorder != null;
        public static string LastError => SessionState.GetString(CaptureScanKey + ".Error", "");
        public static int ObservedReferenceCount => recorder != null ? references.Count : SessionState.GetInt(CaptureScanKey + ".References", 0);
        public static int DiagnosticCount => recorder != null ? diagnostics.Count : SessionState.GetInt(CaptureScanKey + ".Diagnostics", 0);

        static UnityRuntimeAssetReferenceCapture()
        {
            AssemblyReloadEvents.beforeAssemblyReload += FinishCapture;
            EditorApplication.quitting += StopCapture;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state != PlayModeStateChange.EnteredEditMode) return;
                StopCapture();
                SessionState.EraseString(CaptureScanKey);
            };
        }

        [MenuItem("Tools/Code Graph/Capture Next Play Session")]
        private static void ArmNextPlaySession()
        {
            var scanPath = EditorUtility.OpenFilePanel("Choose the asset graph for runtime capture", "", "json");
            if (string.IsNullOrEmpty(scanPath)) return;
            ArmCaptureForNextPlaySession(scanPath);
        }

        public static void ArmCaptureForNextPlaySession(string scanPath)
        {
            SessionState.EraseString(CaptureScanKey + ".Error");
            SessionState.SetString(CaptureScanKey, Path.GetFullPath(scanPath));
            Debug.Log("Asset-load capture is armed for the next Play session. Stop Play Mode before extracting the graphs.");
        }

        [InitializeOnEnterPlayMode]
        private static void PreparePlaySession(EnterPlayModeOptions options) => StartArmedCapture();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void StartArmedCapture()
        {
            var scanPath = SessionState.GetString(CaptureScanKey, "");
            if (recorder != null || string.IsNullOrEmpty(scanPath)) return;
            try { StartCapture(scanPath); }
            catch (Exception exception)
            {
                SessionState.SetString(CaptureScanKey + ".Error", exception.Message);
                SessionState.EraseString(CaptureScanKey);
                Debug.LogException(exception);
            }
        }

        public static void StartCapture(string assetGraphPath)
        {
            if (recorder != null) throw new InvalidOperationException("Runtime asset capture is already running.");
            if (ResourcesAPI.overrideAPI != null)
                throw new InvalidOperationException("Another ResourcesAPI override is installed; capture cannot safely replace it.");
            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var scanBytes = File.ReadAllBytes(assetGraphPath);
            var scan = JsonUtility.FromJson<AssetInfoList>(System.Text.Encoding.UTF8.GetString(scanBytes).TrimStart('\ufeff'));
            if (scan?.items == null || scan.items.Any(asset => asset == null || AssetDatabase.AssetPathToGUID(asset._path) != asset._guid))
                throw new InvalidDataException("The asset graph does not match this project.");
            var manifestPath = Path.Combine(projectRoot, "Library/CodeGraphExtractor/unity-compilation-manifest.unity-code-graph.json");
            UnityCompilationManifestExporter.WriteCompilationManifest(manifestPath);
            var assemblies = UnityEditor.Compilation.CompilationPipeline.GetAssemblies(UnityEditor.Compilation.AssembliesType.Editor);
            sourceHashes = Directory.EnumerateFiles(Application.dataPath, "*.cs", SearchOption.AllDirectories)
                .Concat(assemblies.SelectMany(assembly => assembly.sourceFiles).Select(UnityProjectFilePaths.GetPhysicalPath))
                .Select(Path.GetFullPath)
                .Distinct(Application.platform == RuntimePlatform.WindowsEditor ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
                .ToDictionary(path => path, path => HashBytes(File.ReadAllBytes(path)),
                    Application.platform == RuntimePlatform.WindowsEditor ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            capture = new CaptureData
            {
                projectRoot = projectRoot, assetGraphSha256 = HashBytes(scanBytes), assetSnapshotSha256 = ReadAssetStamp(projectRoot, scan),
                compilationManifestSha256 = HashBytes(File.ReadAllBytes(manifestPath)),
                compilationInputHashes = ReadCompilationInputs(assemblies, projectRoot),
                sourceHashes = sourceHashes.Select(source => new SourceHash
                {
                    codeFilePath = UnityProjectFilePaths.GetAssetPath(source.Key), sha256 = source.Value
                }).ToArray()
            };
            references.Clear();
            diagnostics.Clear();
            SessionState.SetInt(CaptureScanKey + ".References", 0);
            SessionState.SetInt(CaptureScanKey + ".Diagnostics", 0);
            recorder = new ResourceRecorder();
            RuntimeAssetObservations.AssetLoaded += RecordLoadedAsset;
            ResourcesAPI.overrideAPI = recorder;
        }

        [MenuItem("Tools/Code Graph/Stop Runtime Asset Capture")]
        public static void StopCapture()
        {
            SessionState.EraseString(CaptureScanKey);
            FinishCapture();
        }

        private static void FinishCapture()
        {
            if (recorder == null) return;
            RuntimeAssetObservations.AssetLoaded -= RecordLoadedAsset;
            foreach (var pending in pendingRequests) pending.Key.completed -= pending.Value;
            pendingRequests.Clear();
            if (ReferenceEquals(ResourcesAPI.overrideAPI, recorder)) ResourcesAPI.overrideAPI = null;
            else diagnostics.Add(new CaptureDiagnostic { code = "RuntimeCaptureInterrupted", message = "Another Resources API override replaced capture; some executed loads may be missing." });
            recorder = null;
            capture.references = references.GroupBy(reference => JsonUtility.ToJson(reference)).Select(group => group.First()).ToArray();
            capture.diagnostics = diagnostics.GroupBy(diagnostic => diagnostic.message).Select(group => group.First()).ToArray();
            SessionState.SetInt(CaptureScanKey + ".References", capture.references.Length);
            SessionState.SetInt(CaptureScanKey + ".Diagnostics", capture.diagnostics.Length);
            var outputPath = Path.Combine(capture.projectRoot, "Library/CodeGraphExtractor/runtime-code-asset-references.json");
            Directory.CreateDirectory(Path.GetDirectoryName(outputPath));
            var temporaryPath = outputPath + ".tmp";
            try
            {
                File.WriteAllText(temporaryPath, JsonUtility.ToJson(capture, true));
                if (File.Exists(outputPath)) File.Replace(temporaryPath, outputPath, null);
                else File.Move(temporaryPath, outputPath);
            }
            finally { if (File.Exists(temporaryPath)) File.Delete(temporaryPath); }
            Debug.Log("Runtime asset observations exported to " + outputPath);
        }

        private static void RecordLoadedAsset(Object loadedAsset, string lookupKey, string api, string codeFilePath, int line)
        {
            if (recorder == null) return;
            RecordResult(loadedAsset, api, lookupKey, new SourceSite(codeFilePath, line, 0));
        }

        private static SourceSite FindCallingSource()
        {
            foreach (var frame in new StackTrace(true).GetFrames() ?? Array.Empty<StackFrame>())
            {
                if (frame.GetMethod()?.DeclaringType?.Assembly == typeof(UnityRuntimeAssetReferenceCapture).Assembly) continue;
                var filePath = frame.GetFileName();
                if (!string.IsNullOrEmpty(filePath) && sourceHashes.ContainsKey(UnityProjectFilePaths.GetPhysicalPath(filePath)) && frame.GetFileLineNumber() > 0)
                    return new SourceSite(filePath, frame.GetFileLineNumber(), frame.GetFileColumnNumber());
            }
            return new SourceSite("", 0, 0);
        }

        private static void RecordResult(Object result, string api, string key, SourceSite source)
        {
            if (result == null || !EditorUtility.IsPersistent(result)
                || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(result, out string guid, out long _))
            {
                diagnostics.Add(new CaptureDiagnostic { code = "RuntimeTargetUnresolved", message = api + " did not return a persistent asset: " + key });
                return;
            }
            var fullPath = string.IsNullOrEmpty(source.FilePath) ? "" : UnityProjectFilePaths.GetPhysicalPath(source.FilePath);
            if (source.Line <= 0 || !sourceHashes.TryGetValue(fullPath, out var sourceHash))
            {
                diagnostics.Add(new CaptureDiagnostic { code = "RuntimeSourceUnresolved", message = api + " has no project source symbols: " + key });
                return;
            }
            references.Add(new ObservedReference
            {
                api = api, lookupKey = key ?? "", assetGuid = guid,
                codeFilePath = UnityProjectFilePaths.GetAssetPath(fullPath),
                sourceSha256 = sourceHash, line = source.Line, column = source.Column
            });
        }

        private static bool IsAsyncResultRead() => new StackTrace().GetFrames()?.Any(frame => frame.GetMethod()?.DeclaringType == typeof(ResourceRequest)) == true;
        private static string HashBytes(byte[] bytes)
        {
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        private static string ReadAssetStamp(string projectPath, AssetInfoList scan)
        {
            var paths = scan.items.SelectMany(asset => new[] { asset._path, asset._path + ".meta" }).OrderBy(path => path, StringComparer.Ordinal);
            var rows = paths.Select(relativePath =>
            {
                var file = new FileInfo(UnityProjectFilePaths.GetPhysicalPath(relativePath));
                return relativePath + "\0" + (file.Exists ? file.Length.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + "\0" + file.LastWriteTimeUtc.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture) : "missing");
            });
            return HashBytes(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", rows)));
        }

        private static CompilationInputHash[] ReadCompilationInputs(UnityEditor.Compilation.Assembly[] assemblies, string projectRoot)
        {
            var paths = new HashSet<string>(Application.platform == RuntimePlatform.WindowsEditor ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
            foreach (var path in assemblies.SelectMany(assembly => new[] { assembly.outputPath, assembly.compilerOptions.AnalyzerConfigPath }
                .Concat(assembly.compiledAssemblyReferences)
                .Concat(assembly.compilerOptions.RoslynAnalyzerDllPaths ?? Array.Empty<string>())
                .Concat(assembly.compilerOptions.RoslynAdditionalFilePaths ?? Array.Empty<string>()))
                .Where(path => !string.IsNullOrWhiteSpace(path)))
                paths.Add(UnityProjectFilePaths.GetPhysicalPath(path));
            foreach (var path in Directory.EnumerateFiles(Path.Combine(projectRoot, "ProjectSettings"))) paths.Add(Path.GetFullPath(path));

            // Nested response-file contents are not present in the manifest.
            var responseFiles = new Queue<string>(assemblies.SelectMany(assembly => assembly.compilerOptions.ResponseFiles ?? Array.Empty<string>())
                .Concat(assemblies.SelectMany(assembly => assembly.compilerOptions.AdditionalCompilerArguments ?? Array.Empty<string>())
                    .SelectMany(ReadIncludedResponseFiles)));
            var visitedResponseFiles = new HashSet<string>(paths.Comparer);
            while (responseFiles.Count > 0)
            {
                var path = UnityProjectFilePaths.GetPhysicalPath(responseFiles.Dequeue());
                if (!visitedResponseFiles.Add(path)) continue;
                paths.Add(path);
                if (!File.Exists(path)) continue;
                foreach (var included in ReadIncludedResponseFiles(File.ReadAllText(path))) responseFiles.Enqueue(included);
            }
            return paths.OrderBy(path => path, StringComparer.Ordinal).Select(path => new CompilationInputHash
            {
                filePath = path, sha256 = File.Exists(path) ? HashBytes(File.ReadAllBytes(path)) : ""
            }).ToArray();
        }

        private static IEnumerable<string> ReadIncludedResponseFiles(string arguments) =>
            Regex.Matches(arguments, "(?:^|\\s)(?:#[^\\r\\n]*|@(?:\"([^\"]+)\"|([^\\s]+)))", RegexOptions.Multiline).Cast<Match>()
                .Where(match => match.Groups[1].Success || match.Groups[2].Success)
                .Select(match => match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value);

        private sealed class ResourceRecorder : ResourcesAPI
        {
            protected override Object Load(string path, Type type)
            {
                var source = FindCallingSource();
                var result = base.Load(path, type);
                if (!inspectingAsyncResult && !IsAsyncResultRead()) RecordResult(result, "Resources.Load", path, source);
                return result;
            }

            protected override Object[] LoadAll(string path, Type type)
            {
                var source = FindCallingSource();
                var results = base.LoadAll(path, type);
                foreach (var result in results) RecordResult(result, "Resources.LoadAll", path, source);
                return results;
            }

            protected override ResourceRequest LoadAsync(string path, Type type)
            {
                var source = FindCallingSource();
                var request = base.LoadAsync(path, type);
                Action<AsyncOperation> completed = _ => CompleteRequest(request, path, source);
                pendingRequests.Add(request, completed);
                request.completed += completed;
                return request;
            }
        }

        private static void CompleteRequest(ResourceRequest request, string path, SourceSite source)
        {
            if (!pendingRequests.TryGetValue(request, out var completed)) return;
            pendingRequests.Remove(request);
            request.completed -= completed;
            try
            {
                inspectingAsyncResult = true;
                RecordResult(request.asset, "Resources.LoadAsync", path, source);
            }
            finally { inspectingAsyncResult = false; }
        }

        private sealed class SourceSite
        {
            internal readonly string FilePath;
            internal readonly int Line;
            internal readonly int Column;
            internal SourceSite(string path, int line, int column) { FilePath = path; Line = line; Column = column; }
        }
        [Serializable] private sealed class CaptureData
        {
            public int schemaVersion = 3;
            public string projectRoot;
            public string assetGraphSha256;
            public string assetSnapshotSha256;
            public string compilationManifestSha256;
            public CompilationInputHash[] compilationInputHashes;
            public SourceHash[] sourceHashes;
            public ObservedReference[] references;
            public CaptureDiagnostic[] diagnostics;
        }
        [Serializable] private sealed class SourceHash { public string codeFilePath; public string sha256; }
        [Serializable] private sealed class CompilationInputHash { public string filePath; public string sha256; }
        [Serializable] private sealed class ObservedReference
        {
            public string api;
            public string lookupKey;
            public string assetGuid;
            public string codeFilePath;
            public string sourceSha256;
            public int line;
            public int column;
        }
        [Serializable] private sealed class CaptureDiagnostic { public string code; public string message; }
    }
}
