using System.Security.Cryptography;
using System.Text.Json;
using AnalysisApi.Unity;
using CodeGraphExtractor;

namespace AnalysisApi.Tests.TestSupport;

/// <summary>
/// Writes what Unity's batch exporter would write for a <see cref="TestUnityProject"/>: one prefab asset, a
/// portable compilation manifest, and reference data saying the prefab uses the Consumer script.
/// </summary>
public sealed class FakeUnityEditorRunner : IUnityEditorRunner
{
    public const string PrefabGuid = "0123456789abcdef0123456789abcdef";
    private readonly List<(UnityBatchExports Exports, string? AssetGraphPath)> calls = [];

    public IReadOnlyList<(UnityBatchExports Exports, string? AssetGraphPath)> Calls { get { lock (calls) return calls.ToArray(); } }

    /// <summary>Thrown instead of exporting, to simulate an Editor failure.</summary>
    public Exception? FailureToThrow { get; set; }

    /// <summary>When set, exports wait for this task, to keep an extraction running.</summary>
    public Task? ExportGate { get; set; }

    public string ExportedPrefabGuid { get; set; } = PrefabGuid;
    public Action<string, string?>? AfterExport { get; set; }
    public List<UnityEditorCommand> EditorCommands { get; } = [];
    public UnityEditorStatus EditorStatus { get; set; } = new(false, false, false, false, "idle", 0, 0, null);
    public Action<UnityEditorCommand>? AfterEditorCommand { get; set; }

    public UnityEditorStatus ReadEditorStatus(string unityProjectPath) => EditorStatus;

    public Task<UnityEditorStatus> RunEditorCommandAsync(string unityProjectPath, string unityEditorPath,
        UnityEditorCommand command, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        EditorCommands.Add(command);
        if (FailureToThrow is not null) throw FailureToThrow;
        EditorStatus = command.Action switch
        {
            "connect" => EditorStatus with { IsConnected = true, IsApiOwnedEditor = !EditorStatus.IsConnected },
            "startCapture" => EditorStatus with { IsPlaying = true, IsCapturing = true, CaptureState = "capturing", CaptureId = Guid.NewGuid().ToString("N") },
            "stopCapture" => EditorStatus with { IsPlaying = false, IsCapturing = false, CaptureState = "completed" },
            "close" => EditorStatus with { IsConnected = false },
            _ => EditorStatus
        };
        var result = EditorStatus;
        AfterEditorCommand?.Invoke(command);
        return Task.FromResult(result);
    }

    public async Task RunBatchExportAsync(string unityProjectPath, string unityEditorPath, UnityBatchExports exports,
        string? assetGraphPath, CancellationToken cancellationToken)
    {
        lock (calls) calls.Add((exports, assetGraphPath));
        if (ExportGate is not null) await ExportGate.WaitAsync(cancellationToken);
        if (FailureToThrow is not null) throw FailureToThrow;
        if (exports.HasFlag(UnityBatchExports.AssetGraph)) WriteAssetGraph(assetGraphPath!);
        if (exports.HasFlag(UnityBatchExports.CompilationManifest)) WriteCompilationManifest(unityProjectPath);
        if (exports.HasFlag(UnityBatchExports.CodeAssetReferences)) WriteCodeAssetReferences(unityProjectPath, assetGraphPath!);
        AfterExport?.Invoke(unityProjectPath, assetGraphPath);
    }

    private void WriteAssetGraph(string assetGraphPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(assetGraphPath)!);
        File.WriteAllText(assetGraphPath, $$"""
            {
                "items": [
                    { "_guid": "{{ExportedPrefabGuid}}", "_name": "Player.prefab", "_path": "Assets/Player.prefab", "_type": "GameObject", "_dependencies": [] }
                ]
            }
            """);
    }

    private static void WriteCompilationManifest(string unityProjectPath)
    {
        var manifest = new
        {
            schemaVersion = 1,
            format = "unity-code-graph-compilation",
            projectRoot = unityProjectPath,
            unityEditorVersion = TestUnityProject.UnityVersion,
            assembliesType = "Editor",
            assemblies = new[]
            {
                new
                {
                    name = "Assembly-CSharp",
                    languageVersion = "10.0",
                    allowUnsafeCode = false,
                    defines = new[] { "UNITY_EDITOR" },
                    sourceFiles = new[] { "Assets/Consumer.cs", "Assets/Dependency.cs" },
                    assemblyReferences = Array.Empty<string>(),
                    compiledAssemblyReferences = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
                        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries),
                    responseFiles = Array.Empty<string>(),
                    additionalCompilerArguments = Array.Empty<string>(),
                    roslynAnalyzerDllPaths = Array.Empty<string>(),
                    roslynAdditionalFilePaths = Array.Empty<string>(),
                    analyzerConfigPath = ""
                }
            }
        };
        var manifestPath = UnityProjectPaths.GetCompilationManifestPath(unityProjectPath);
        Directory.CreateDirectory(Path.GetDirectoryName(manifestPath)!);
        File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest));
    }

    private void WriteCodeAssetReferences(string unityProjectPath, string assetGraphPath)
    {
        var referenceData = new
        {
            schemaVersion = 2,
            projectRoot = unityProjectPath,
            assetGraphSha256 = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(assetGraphPath))).ToLowerInvariant(),
            assetTypes = new[] { new { assetGuid = ExportedPrefabGuid, loadableTypes = new[] { "UnityEngine.CoreModule::UnityEngine.GameObject" } } },
            scriptReferences = new[]
            {
                new { ownerGuid = ExportedPrefabGuid, codeNodeId = "UnityAssembly:Assembly-CSharp::T:Consumer", scriptPath = "Assets/Consumer.cs", objectPath = "Player[0]#1:Consumer" }
            },
            serializedReferences = Array.Empty<object>(),
            diagnostics = Array.Empty<object>()
        };
        File.WriteAllText(UnityProjectPaths.GetCodeAssetReferencesPath(unityProjectPath), JsonSerializer.Serialize(referenceData));
    }
}
