namespace AnalysisApi.Shared;

public sealed record HealthStatus(string Status);

/// <summary>The graph files one extraction call generated; a null summary means the call did not generate that file.</summary>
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

/// <summary>A published graph file and the time it was written.</summary>
public sealed record GeneratedFileInfo(string FilePath, DateTimeOffset LastWrittenUtc);

public enum GraphFileKind
{
    AssetGraph,
    CodeGraph,
    CodeAssetEdges
}
