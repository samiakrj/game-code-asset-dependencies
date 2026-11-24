using System.Text.Json.Serialization;
using CodeGraphExtractor;

namespace AnalysisApi.Shared;

public sealed record HealthStatus(string Status);

/// <summary>
/// Describes the files from one extraction request. Requested outputs have a summary. Other outputs use null.
/// <see cref="ReusedGraphs"/> lists requested graphs that were current and were not generated again.
/// <see cref="Stages"/> gives the duration of each stage that ran.
/// </summary>
public sealed record ExtractionResult(
    string ProjectPath,
    string EditorPath,
    AssetGraphSummary? AssetGraph,
    CodeGraphSummary? CodeGraph,
    CodeAssetEdgesSummary? CodeAssetEdges,
    double DurationSeconds,
    string SnapshotId,
    IReadOnlyList<GraphFileKind> ReusedGraphs,
    IReadOnlyList<StageTiming> Stages);

public sealed record AssetGraphSummary(string FilePath, int AssetCount);

public sealed record CodeGraphSummary(string FilePath, int NodeCount, int EdgeCount, int FileEdgeCount);

public sealed record CodeAssetEdgesSummary(string FilePath, int EdgeCount, int DiagnosticCount);

/// <summary>Describes a published graph file and its write time.</summary>
public sealed record GeneratedFileInfo(string FilePath, DateTimeOffset LastWrittenUtc);

[JsonConverter(typeof(JsonStringEnumConverter<GraphFileKind>))]
public enum GraphFileKind
{
    AssetGraph,
    CodeGraph,
    CodeAssetEdges
}
