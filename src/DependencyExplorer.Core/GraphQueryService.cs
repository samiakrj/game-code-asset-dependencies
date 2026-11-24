using GraphEngine;
using GraphEngine.Asset;
using GraphEngine.Code;
using GraphEngine.CodeAsset;
using System.Text.Json;

namespace DependencyExplorer.Core;

public static class GraphQueryService
{
    public static IGraphQueryService BuildAssets(string json) => AdaptAssets(LoadAssets(json));

    public static IGraphQueryService BuildCode(string json) => AdaptCode(LoadCode(json));

    public static (IGraphQueryService Asset, IGraphQueryService Code, CodeAssetGraphAdapter CodeAsset) BuildAll(
        string assetJson, string codeJson, string codeAssetJson)
    {
        var assets = LoadAssets(assetJson);
        var code = LoadCode(codeJson);
        var engine = new CodeAssetGraphEngine(assets, code);
        try
        {
            if (!engine.Build(codeAssetJson))
                throw new InvalidDataException("Code-Asset graph validation failed. Check the schema version, relationships and endpoints in code-asset-edges.json.");
        }
        catch (Exception error) when (error is JsonException or ArgumentException or NullReferenceException)
        {
            throw new InvalidDataException("Could not read code-asset-edges.json as a valid Code-Asset graph.", error);
        }
        return (AdaptAssets(assets), AdaptCode(code), new CodeAssetGraphAdapter(assets, code, engine.GetGraph()));
    }

    private static AssetGraph LoadAssets(string json)
    {
        var engine = new AssetGraphEngine();
        if (!engine.Build(json)) throw new InvalidDataException("AssetGraphEngine rejected the asset graph.");
        return engine.GetGraph();
    }

    private static CodeGraph LoadCode(string json)
    {
        var engine = new CodeGraphEngine();
        if (!engine.Build(json)) throw new InvalidDataException("CodeGraphEngine rejected the code graph.");
        return engine.GetGraph();
    }

    private static IGraphQueryService AdaptAssets(AssetGraph graph) => new EngineGraphAdapter<AssetNode>(graph, DescribeAsset);
    private static IGraphQueryService AdaptCode(CodeGraph graph) => new EngineGraphAdapter<CodeNode>(graph, DescribeCode);

    internal static NodeInfo DescribeAsset(AssetNode node) => new(node.Id, node.Name, node.Path, node.Type);
    internal static NodeInfo DescribeCode(CodeNode node) => new(node.Id, node.Name,
        string.Join("; ", node.Declarations.Select(d => $"{d.FilePath}:{d.Line}")), node.Kind, node.QualifiedName);
}

/// <summary>Converts engine results to a limited graph view. Uses IGraph for dependency traversal.</summary>
public sealed class EngineGraphAdapter<TNode> : IGraphQueryService where TNode : IGraphNode
{
    public const int NodeLimit = 60;
    public const int EdgeLimit = 180;
    private readonly IGraph<TNode> _graph;
    private readonly Dictionary<string, NodeInfo> _metadata;
    private readonly Func<string, IEnumerable<ViewEdge>> _outgoingEdges;
    public IReadOnlyList<NodeInfo> Nodes { get; }
    public IReadOnlySet<string> NodesWithConnections { get; }

    public EngineGraphAdapter(IGraph<TNode> graph, Func<TNode, NodeInfo> describe,
        Func<string, IEnumerable<ViewEdge>>? outgoingEdges = null)
    {
        _graph = graph;
        _outgoingEdges = outgoingEdges ?? (source => graph.GetDependencies(source).Select(target => new ViewEdge(source, target.Id)));
        Nodes = graph.GetNodes().Select(describe).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Id, StringComparer.Ordinal).ToArray();
        NodesWithConnections = Nodes.Where(node =>
            graph.GetDependencies(node.Id).Any() || graph.GetDependents(node.Id).Any())
            .Select(node => node.Id).ToHashSet(StringComparer.Ordinal);
        _metadata = Nodes.ToDictionary(n => n.Id, StringComparer.Ordinal);
    }

    public NodeSelection Select(string id, bool includeTransitive = false, bool includeImpact = false)
    {
        var root = _metadata[id];
        var dependencies = Describe(_graph.GetDependencies(id));
        var dependents = Describe(_graph.GetDependents(id));
        var transitive = Describe(_graph.GetTransitiveDependencies(id));
        var impact = Describe(_graph.GetImpactSet(id));
        var candidates = new Dictionary<string, string>(StringComparer.Ordinal) { [id] = "selected" };
        // Interleave direct relationships so a high fan-out does not hide all dependents.
        for (var i = 0; i < Math.Max(dependencies.Length, dependents.Length); i++)
        {
            if (i < dependencies.Length) candidates.TryAdd(dependencies[i].Id, "dependency");
            if (i < dependents.Length) candidates.TryAdd(dependents[i].Id, "dependent");
        }
        if (includeTransitive) foreach (var node in transitive) candidates.TryAdd(node.Id, "transitive");
        if (includeImpact) foreach (var node in impact) candidates.TryAdd(node.Id, "impact");
        var visible = candidates.Take(NodeLimit).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var edges = visible.Keys.SelectMany(_outgoingEdges).Where(edge => visible.ContainsKey(edge.Target))
            .Distinct().OrderByDescending(edge => edge.Source == id || edge.Target == id)
            .ThenBy(edge => edge.Source, StringComparer.Ordinal).ThenBy(edge => edge.Target, StringComparer.Ordinal)
            .ThenBy(edge => edge.Relationship, StringComparer.Ordinal).ToArray();
        var view = new GraphViewModel(visible.Select(pair => new ViewNode(pair.Key, _metadata[pair.Key].Name, pair.Value)).ToArray(),
            edges.Take(EdgeLimit).ToArray(), id, candidates.Count - visible.Count, Math.Max(0, edges.Length - EdgeLimit));
        return new(root, dependencies, dependents, transitive, impact, view);
    }

    private NodeInfo[] Describe(IEnumerable<TNode> nodes) => nodes.DistinctBy(n => n.Id)
        .Select(n => _metadata[n.Id]).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(n => n.Id, StringComparer.Ordinal).ToArray();
}
