namespace GraphEngine.CodeAsset;

using System.Text.Json;

using AssetGE = GraphEngine.Asset;
using CodeGE = GraphEngine.Code;

public class CodeAssetGraphEngine(AssetGE.AssetGraph assetGraph, CodeGE.CodeGraph codeGraph)
{
    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    private CodeAssetGraph _graph = new();

    public CodeAssetGraph GetGraph() => _graph;

    /// <summary>Loads schema 1 code-to-asset edges. Keeps the current graph if the input is invalid.</summary>
    /// <exception cref="InvalidDataException">The document has another schema, null records, or edges with unknown endpoints.</exception>
    public void Build(string json)
    {
        var list = JsonSerializer.Deserialize<CodeAssetGraphDto>(json, Options) ?? throw new ArgumentException("Invalid JSON");
        if (list.SchemaVersion != 1 || list.Edges is null || list.Diagnostics is null || list.Diagnostics.Any(d => d is null))
            throw new InvalidDataException("Expected schema 1 code-to-asset edges with nonnull edges and diagnostics.");

        var newGraph = new CodeAssetGraph();
        foreach (var edge in list.Edges)
        {
            if (edge is null || !IsValidRelationship(edge))
                throw new InvalidDataException(
                    $"Invalid relationship or unknown node: {edge?.SourceNodeId} -> {edge?.TargetNodeId} ({edge?.Relationship}).");
            newGraph.Edges.Add(edge);
        }
        newGraph.Diagnostics.AddRange(list.Diagnostics);
        _graph = newGraph;
    }

    private bool IsValidRelationship(CodeAssetEdge edge) => edge.Relationship switch
    {
        "UsesScript" => assetGraph.HasNode(edge.SourceNodeId) && codeGraph.HasNode(edge.TargetNodeId),
        "ReferencesAsset" or "LoadsAsset" => codeGraph.HasNode(edge.SourceNodeId) && assetGraph.HasNode(edge.TargetNodeId),
        _ => false
    };
}

public class CodeAssetGraph
{
    internal List<CodeAssetEdge> Edges { get; } = [];
    internal List<CodeAssetDiagnostic> Diagnostics { get; } = [];

    public IEnumerable<CodeAssetEdge> GetEdges() => Edges;

    public IEnumerable<CodeAssetDiagnostic> GetDiagnostics() => Diagnostics;
}
