using System.Text.Json.Serialization;
using AnalysisApi.Shared;

namespace AnalysisApi.Unity;

/// <summary>Identifies a Unity project. The matching Editor is found in Unity Hub's folders when the path is omitted.</summary>
public sealed record UnityProjectRequest(string ProjectPath, string? UnityEditorPath = null);

public sealed record UnityEditorStatus(bool IsConnected, bool IsPlaying);

public sealed record UnityEditorInstallation(string Version, string ExecutablePath);

/// <summary>Reports the required Editor, exporter installation state, and existing results. Extraction installs a missing exporter.</summary>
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
