using System.Text.Json.Serialization;
using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>
/// Identifies a Unity project. Unity Hub supplies the matching Editor when UnityEditorPath is absent.
/// By default the API reuses current graphs. <paramref name="Rebuild"/> generates every requested graph again.
/// </summary>
public sealed record UnityProjectRequest(string ProjectPath, string? UnityEditorPath = null, bool Rebuild = false);

/// <summary>Describes the saved project changes since the published graphs were created.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProjectChanges>))]
public enum ProjectChanges
{
    /// <summary>The published graphs are current.</summary>
    None,
    /// <summary>Only the contents of existing C# files changed. An analysis runs Roslyn without Unity.</summary>
    Code,
    /// <summary>Assets, settings, packages, or the C# file list changed, or no usable graphs exist. An analysis runs Unity.</summary>
    Full
}

public sealed record UnityEditorStatus(bool IsConnected, bool IsPlaying);

public sealed record UnityEditorInstallation(string Version, string ExecutablePath);

/// <summary>
/// Reports the required Editor, exporter installation, and existing results. An extraction request installs a missing exporter.
/// <see cref="Snapshot"/> describes the published graphs. <see cref="Changes"/> compares them with the saved project files.
/// </summary>
public sealed record UnityProjectInfo(
    string ProjectPath,
    string UnityVersion,
    string? InstalledEditorPath,
    bool IsExporterPackageInstalled,
    GeneratedFileInfo? AssetGraph,
    GeneratedFileInfo? CodeGraph,
    GeneratedFileInfo? CodeAssetEdges,
    GraphSnapshot? Snapshot,
    ProjectChanges Changes);

/// <summary>Describes the Unity asset-scan JSON returned by GET /api/unity/asset-graph.</summary>
public sealed record UnityAssetGraph(IReadOnlyList<UnityAsset> Items);

public sealed record UnityAsset(
    [property: JsonPropertyName("_guid")] string Guid,
    [property: JsonPropertyName("_name")] string Name,
    [property: JsonPropertyName("_path")] string Path,
    [property: JsonPropertyName("_type")] string Type,
    [property: JsonPropertyName("_dependencies")] IReadOnlyList<string> Dependencies);

/// <summary>
/// Describes one published graph set. The API writes it as <c>snapshot.json</c> in the graph-set directory,
/// so the set and its description are published together.
/// </summary>
/// <param name="Id">The graph-set directory name.</param>
/// <param name="PreviousId">The graph set that this set replaced. <c>GET /api/unity/diff</c> compares the two sets.</param>
/// <param name="ToolVersion">Identifies the extractor build. A different build ignores this snapshot for reuse.</param>
/// <param name="Git">The commit and uncommitted-change state when the analysis started. Null when the project is not in a git work tree.</param>
/// <param name="CompilationManifestSha256">The hash of the compilation manifest that Roslyn read.</param>
/// <param name="CodeAssetReferencesSha256">The hash of the Unity reference data that the edges used.</param>
public sealed record GraphSnapshot(
    string Id,
    string? PreviousId,
    DateTimeOffset CreatedUtc,
    string ToolVersion,
    string UnityVersion,
    GitState? Git,
    SnapshotGraph<AssetGraphSummary>? AssetGraph,
    SnapshotGraph<CodeGraphSummary>? CodeGraph,
    SnapshotGraph<CodeAssetEdgesSummary>? CodeAssetEdges,
    string? CompilationManifestSha256,
    string? CodeAssetReferencesSha256);

/// <summary>Gives the saved project inputs that one published graph was created from.</summary>
public sealed record SnapshotGraph<TSummary>(ProjectFingerprint Fingerprint, TSummary Summary);

/// <summary>Records the git commit and whether <c>Assets/</c>, <c>Packages/</c>, or <c>ProjectSettings/</c> had uncommitted changes.</summary>
public sealed record GitState(string Commit, bool IsDirty);

/// <summary>Lists the nodes and edges that one published graph added or removed compared with the graph set it replaced.</summary>
/// <remarks>Code-to-asset edge files have no nodes of their own, so their node lists are empty.</remarks>
public sealed record GraphDiff(
    GraphFileKind Kind,
    string FromSnapshotId,
    string ToSnapshotId,
    IReadOnlyList<string> AddedNodes,
    IReadOnlyList<string> RemovedNodes,
    IReadOnlyList<GraphDiffEdge> AddedEdges,
    IReadOnlyList<GraphDiffEdge> RemovedEdges);

/// <summary>Identifies an edge by its endpoint IDs and relationship. Asset dependencies use the relationship <c>DependsOn</c>.</summary>
public sealed record GraphDiffEdge(string Source, string Target, string Relationship);

/// <summary>Lists the project files that a git source changed and the nodes of the published graphs that they match.</summary>
/// <param name="Source">The requested source: <c>uncommitted</c>, <c>commit:&lt;sha&gt;</c>, or <c>since:&lt;sha&gt;</c>.</param>
/// <param name="Commit">The resolved commit. For <c>uncommitted</c>, the HEAD commit. Null when the repository has no commit.</param>
/// <param name="SnapshotId">The graph set that the node IDs come from. Null for graphs from an API version without graph sets.</param>
/// <param name="Paths">The changed paths. Each path starts at the project root.</param>
/// <param name="AssetNodes">The asset-graph node IDs whose path or <c>.meta</c> path changed.</param>
/// <param name="CodeNodes">The code-graph node IDs that have a declaration in a changed file.</param>
/// <param name="UnmatchedPaths">The changed paths that match no node, for example deleted files.</param>
public sealed record GitChangeSet(
    string Source,
    string? Commit,
    string? SnapshotId,
    IReadOnlyList<string> Paths,
    IReadOnlyList<string> AssetNodes,
    IReadOnlyList<string> CodeNodes,
    IReadOnlyList<string> UnmatchedPaths);

/// <summary>Describes one commit for a commit picker.</summary>
/// <param name="Sha">The full commit SHA.</param>
/// <param name="Subject">The first line of the commit message.</param>
/// <param name="Author">The author name.</param>
/// <param name="Date">The author date.</param>
public sealed record GitCommit(string Sha, string Subject, string Author, DateTimeOffset Date);
