using System.Text.Json.Serialization;
using AnalysisApi.Shared;

namespace AnalysisApi.Unity;

/// <summary>Identifies a Unity project. The matching Editor is found in Unity Hub's folders when the path is omitted.</summary>
public sealed record UnityProjectRequest(string ProjectPath, string? UnityEditorPath = null, UnityRuntimeCaptureOptions? RuntimeCapture = null);

public sealed record UnityRuntimeCaptureOptions(string? ScenePath = null, int MaxDurationSeconds = 60);

public sealed record UnityRuntimeCaptureRequest(string ProjectPath, string? UnityEditorPath = null,
    string? ScenePath = null, int MaxDurationSeconds = 60);

public sealed record UnityEditorStatus(bool IsConnected, bool IsApiOwnedEditor, bool IsPlaying, bool IsCapturing,
    string CaptureState, int ObservedReferenceCount, int DiagnosticCount, string? Error, string? CaptureId = null);

public sealed record UnityRuntimeCaptureResult(UnityEditorStatus Capture, ExtractionResult Graphs);

/// <summary>The fixed commands understood by the project's Editor package; never arbitrary code or menu execution.</summary>
public sealed record UnityEditorCommand(string Action, int Exports = 0, string? AssetGraphPath = null,
    string? ScenePath = null, int MaxDurationSeconds = 60);

public sealed record UnityEditorInstallation(string Version, string ExecutablePath);

/// <summary>What a GUI needs before offering extraction: the required Editor, the exporter package, and existing results.</summary>
public sealed record UnityProjectInfo(
    string ProjectPath,
    string UnityVersion,
    string? InstalledEditorPath,
    bool IsExporterPackageInstalled,
    GeneratedFileInfo? AssetGraph,
    GeneratedFileInfo? CodeGraph,
    GeneratedFileInfo? CodeAssetEdges);

/// <summary>Schema of the original Unity asset scan returned unchanged by GET /api/unity/asset-graph.</summary>
public sealed record UnityAssetGraph(IReadOnlyList<UnityAsset> Items);

public sealed record UnityAsset(
    [property: JsonPropertyName("_guid")] string Guid,
    [property: JsonPropertyName("_name")] string Name,
    [property: JsonPropertyName("_path")] string Path,
    [property: JsonPropertyName("_type")] string Type,
    [property: JsonPropertyName("_dependencies")] IReadOnlyList<string> Dependencies);
