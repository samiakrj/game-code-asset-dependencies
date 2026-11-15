namespace AnalysisApi.Shared;

public sealed record HealthStatus(string Status);

/// <summary>Describes the files from one extraction request. Generated outputs have a summary. Other outputs use null.</summary>
public sealed record ExtractionResult(
    string ProjectPath,
    string EditorPath,
    AssetGraphSummary? AssetGraph,
    CodeGraphSummary? CodeGraph,
    CodeAssetEdgesSummary? CodeAssetEdges,
    double DurationSeconds);

public sealed record AssetGraphSummary(string FilePath, int AssetCount);

public sealed record CodeGraphSummary(string FilePath, int NodeCount, int EdgeCount, int FileEdgeCount);

public sealed record CodeAssetEdgesSummary(string FilePath, int EdgeCount, int DiagnosticCount);

/// <summary>Describes a published graph file and its write time.</summary>
public sealed record GeneratedFileInfo(string FilePath, DateTimeOffset LastWrittenUtc);

public enum GraphFileKind
{
    AssetGraph,
    CodeGraph,
    CodeAssetEdges
}
