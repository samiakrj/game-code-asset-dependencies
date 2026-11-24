namespace GraphEngine.CodeAsset;

using System.Text.Json;

using AssetGE = GraphEngine.Asset;
using CodeGE = GraphEngine.Code;

public class CodeAssetGraphEngine
{
    private CodeAssetGraph _graph = new();

    private readonly AssetGE.AssetGraph _assetGraph;
    private readonly CodeGE.CodeGraph _codeGraph;

    public CodeAssetGraphEngine(AssetGE.AssetGraph assetGraph, CodeGE.CodeGraph codeGraph)
    {
        _assetGraph = assetGraph;
        _codeGraph = codeGraph;
    }

    public CodeAssetGraph GetGraph() => _graph;

    public bool Build(string json)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        };

        var list = JsonSerializer.Deserialize<CodeAssetGraphDto>(json, options)
            ?? throw new ArgumentException("Invalid JSON");

        if (list.SchemaVersion != 1 || list.Edges == null || list.Diagnostics == null)
            return false;

        var newGraph = new CodeAssetGraph();

        var codeNodeIds = _codeGraph.GetNodes().Select(node => node.Id).ToHashSet(StringComparer.Ordinal);

        foreach (var edge in list.Edges)
        {

            if (edge == null || !IsValidRelationship(edge, codeNodeIds))
            {
                Console.WriteLine($"Invalid relationship or unknown node: {edge?.SourceNodeId} -> {edge?.TargetNodeId} ({edge?.Relationship})");
                return false;
            }

            if (!newGraph.AddEdge(edge))
                return false;
        }

        foreach (var diagnostic in list.Diagnostics)
        {   
            if (diagnostic == null) return false;
            newGraph.AddDiagnostic(diagnostic);
        }

        _graph = newGraph;
        return true;
    }

    private bool IsValidRelationship(
        CodeAssetEdge edge,
        HashSet<string> codeNodeIds)
    {
        return edge.Relationship switch
        {
            "UsesScript" =>
                _assetGraph.TryGetNode(edge.SourceNodeId, out _) &&
                codeNodeIds.Contains(edge.TargetNodeId),

            "ReferencesAsset" or "LoadsAsset" =>
                codeNodeIds.Contains(edge.SourceNodeId) &&
                _assetGraph.TryGetNode(edge.TargetNodeId, out _),

            _ => false
        };
    }
}

public class CodeAssetGraph
{
    private readonly List<CodeAssetEdge> _edges = [];
    private readonly List<CodeAssetDiagnostic> _diagnostics = [];

    public bool AddEdge(CodeAssetEdge edge)
    {
        if (string.IsNullOrWhiteSpace(edge.SourceNodeId) ||
            string.IsNullOrWhiteSpace(edge.TargetNodeId))
        {
            return false;
        }

        _edges.Add(edge);
        return true;
    }

    public IEnumerable<CodeAssetEdge> GetEdges() => _edges;

    public IEnumerable<CodeAssetEdge> GetOutgoingEdges(string nodeId) =>
        _edges.Where(edge => edge.SourceNodeId == nodeId);

    public IEnumerable<CodeAssetEdge> GetIncomingEdges(string nodeId) =>
        _edges.Where(edge => edge.TargetNodeId == nodeId);

    public void AddDiagnostic(CodeAssetDiagnostic diagnostic)
    {
        _diagnostics.Add(diagnostic);
    }

    public IEnumerable<CodeAssetDiagnostic> GetDiagnostics() => _diagnostics;
}