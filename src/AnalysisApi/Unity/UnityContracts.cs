using System.Text.Json.Serialization;
using AnalysisApi.Shared;

namespace AnalysisApi.Unity;

/// <summary>Identifies a Unity project. Unity Hub supplies the matching Editor when UnityEditorPath is absent.</summary>
public sealed record UnityProjectRequest(string ProjectPath, string? UnityEditorPath = null);

public sealed record UnityEditorStatus(bool IsConnected, bool IsPlaying);

public sealed record UnityEditorInstallation(string Version, string ExecutablePath);

/// <summary>Reports the required Editor, exporter installation, and existing results. An extraction request installs a missing exporter.</summary>
public sealed record UnityProjectInfo(
    string ProjectPath,
    string UnityVersion,
    string? InstalledEditorPath,
    bool IsExporterPackageInstalled,
    GeneratedFileInfo? AssetGraph,
    GeneratedFileInfo? CodeGraph,
    GeneratedFileInfo? CodeAssetEdges);

/// <summary>Describes the Unity asset-scan JSON returned by GET /api/unity/asset-graph.</summary>
public sealed record UnityAssetGraph(IReadOnlyList<UnityAsset> Items);

public sealed record UnityAsset(
    [property: JsonPropertyName("_guid")] string Guid,
    [property: JsonPropertyName("_name")] string Name,
    [property: JsonPropertyName("_path")] string Path,
    [property: JsonPropertyName("_type")] string Type,
    [property: JsonPropertyName("_dependencies")] IReadOnlyList<string> Dependencies);
