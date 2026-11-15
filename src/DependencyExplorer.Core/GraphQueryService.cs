using GraphEngine;
using GraphEngine.Asset;
using GraphEngine.Code;

namespace DependencyExplorer.Core;

public static class GraphQueryService
{
    public static IGraphQueryService BuildAssets(string json)
    {
        var engine = new AssetGraphEngine();
        if (!engine.Build(json)) throw new InvalidDataException("AssetGraphEngine rejected the asset graph.");
        return new EngineGraphAdapter<AssetNode>(engine.GetGraph(), n => new(n.Id, n.Name, n.Path, n.Type));
    }

    public static IGraphQueryService BuildCode(string json)
    {
        var engine = new CodeGraphEngine();
        if (!engine.Build(json)) throw new InvalidDataException("CodeGraphEngine rejected the code graph.");
        return new EngineGraphAdapter<CodeNode>(engine.GetGraph(), n => new(n.Id, n.Name,
            string.Join("; ", n.Declarations.Select(d => $"{d.FilePath}:{d.Line}")), n.Kind, n.QualifiedName));
    }
}

/// <summary>Converts engine results to a limited graph view. Uses IGraph for dependency traversal.</summary>
public sealed class EngineGraphAdapter<TNode> : IGraphQueryService where TNode : IGraphNode
{
    public const int NodeLimit = 60;
    public const int EdgeLimit = 180;
    private readonly IGraph<TNode> _graph;
    private readonly Dictionary<string, NodeInfo> _metadata;
    public IReadOnlyList<NodeInfo> Nodes { get; }

    public EngineGraphAdapter(IGraph<TNode> graph, Func<TNode, NodeInfo> describe)
    {
        _graph = graph;
        Nodes = graph.GetNodes().Select(describe).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(n => n.Id, StringComparer.Ordinal).ToArray();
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
        var edges = visible.Keys.SelectMany(source => _graph.GetDependencies(source)
                .Where(target => visible.ContainsKey(target.Id)).Select(target => new ViewEdge(source, target.Id)))
            .Distinct().OrderByDescending(edge => edge.Source == id || edge.Target == id)
            .ThenBy(edge => edge.Source, StringComparer.Ordinal).ThenBy(edge => edge.Target, StringComparer.Ordinal).ToArray();
        var view = new GraphViewModel(visible.Select(pair => new ViewNode(pair.Key, _metadata[pair.Key].Name, pair.Value)).ToArray(),
            edges.Take(EdgeLimit).ToArray(), id, candidates.Count - visible.Count, Math.Max(0, edges.Length - EdgeLimit));
        return new(root, dependencies, dependents, transitive, impact, view);
    }

    private NodeInfo[] Describe(IEnumerable<TNode> nodes) => nodes.DistinctBy(n => n.Id)
        .Select(n => _metadata[n.Id]).OrderBy(n => n.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(n => n.Id, StringComparer.Ordinal).ToArray();
}
