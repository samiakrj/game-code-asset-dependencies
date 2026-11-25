using GraphEngine;
using GraphEngine.Asset;
using GraphEngine.Code;
using GraphEngine.CodeAsset;

namespace DependencyExplorer.Core;

public sealed class CodeAssetGraphAdapter : IGraphQueryService
{
    private readonly EngineGraphAdapter<IGraphNode> _view;

    public IReadOnlyList<NodeInfo> Nodes => _view.Nodes;
    public IReadOnlyList<CodeAssetEdge> Relationships { get; }
    public IReadOnlyList<CodeAssetDiagnostic> Diagnostics { get; }
    public IReadOnlySet<string> NodesWithConnections { get; }

    internal CodeAssetGraphAdapter(AssetGraph assets, CodeGraph code, CodeAssetGraph graph)
    {
        Relationships = Array.AsReadOnly(graph.GetEdges().ToArray());
        Diagnostics = Array.AsReadOnly(graph.GetDiagnostics().ToArray());
        NodesWithConnections = Relationships.SelectMany(edge => new[] { edge.SourceNodeId, edge.TargetNodeId })
            .ToHashSet(StringComparer.Ordinal);
        // A script asset duplicates its code node. Keep it only when a relationship names it.
        var assetNodes = assets.GetNodes().Where(node => !node.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
            || NodesWithConnections.Contains(node.Id));
        var queries = new CrossGraphQueries(assetNodes.Cast<IGraphNode>().Concat(code.GetNodes()), Relationships);
        _view = new EngineGraphAdapter<IGraphNode>(queries, Describe, queries.GetViewEdges);
    }

    public NodeSelection Select(string id, bool includeTransitive = false, bool includeImpact = false) =>
        _view.Select(id, includeTransitive, includeImpact);

    private static NodeInfo Describe(IGraphNode node) => node switch
    {
        AssetNode asset => GraphQueryService.DescribeAsset(asset) with { Kind = $"Asset · {asset.Type}" },
        CodeNode code => GraphQueryService.DescribeCode(code) with { Kind = $"Code · {code.Kind}" },
        _ => throw new ArgumentException("Expected an asset or code node.", nameof(node))
    };

    private sealed class CrossGraphQueries(IEnumerable<IGraphNode> nodes, IEnumerable<CodeAssetEdge> edges)
        : IGraph<IGraphNode>
    {
        private readonly Dictionary<string, IGraphNode> _nodes = nodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        private readonly ILookup<string, CodeAssetEdge> _outgoing = edges.ToLookup(edge => edge.SourceNodeId, StringComparer.Ordinal);
        private readonly ILookup<string, CodeAssetEdge> _incoming = edges.ToLookup(edge => edge.TargetNodeId, StringComparer.Ordinal);

        public IEnumerable<IGraphNode> GetNodes() => _nodes.Values;
        public IGraphNode GetNode(string id) => _nodes[id];
        public IEnumerable<IGraphNode> GetDependencies(string id) =>
            _outgoing[id].Select(edge => GetNode(edge.TargetNodeId)).DistinctBy(node => node.Id);
        public IEnumerable<IGraphNode> GetDependents(string id) =>
            _incoming[id].Select(edge => GetNode(edge.SourceNodeId)).DistinctBy(node => node.Id);

        public IEnumerable<IGraphNode> GetTransitiveDependencies(string id) =>
            GraphTraversal.Traverse(id, GetDependencies(id), GetDependencies);
        public IEnumerable<IGraphNode> GetImpactSet(string id) =>
            GraphTraversal.Traverse(id, GetDependents(id), GetDependents);

        public IEnumerable<ViewEdge> GetViewEdges(string id) =>
            _outgoing[id].Select(edge => new ViewEdge(edge.SourceNodeId, edge.TargetNodeId, edge.Relationship, 
            edge.Sites.Any(site => site.IsPotential), edge.CodeFilePath, edge.Sites.ToArray()));
    }
}
