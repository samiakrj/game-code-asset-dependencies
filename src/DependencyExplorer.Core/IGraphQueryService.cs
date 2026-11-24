namespace DependencyExplorer.Core;

public enum GraphMode { Asset, Code, CodeAsset }
public sealed record NodeInfo(string Id, string Name, string Path, string Kind, string QualifiedName = "",
    string? Category = null)
{
    public string TypeLabel => Category is null ? Kind : $"{Category} · {Kind}";
    public override string ToString() => $"{Name} [{TypeLabel}] — {Path}";
}
public sealed record ViewNode(string Id, string Label, string Category);
public sealed record ViewEdge(string Source, string Target, string? Relationship = null);
public sealed record GraphViewModel(IReadOnlyList<ViewNode> Nodes, IReadOnlyList<ViewEdge> Edges,
    string? SelectedNodeId, int OmittedNodes, int OmittedEdges)
{
    public static GraphViewModel Empty { get; } = new([], [], null, 0, 0);
}
public sealed record NodeSelection(NodeInfo Node, IReadOnlyList<NodeInfo> Dependencies,
    IReadOnlyList<NodeInfo> Dependents, IReadOnlyList<NodeInfo> TransitiveDependencies,
    IReadOnlyList<NodeInfo> ImpactSet, GraphViewModel View);

/// <summary>Provides node details, dependency queries, and graph views for the desktop application.</summary>
public interface IGraphQueryService
{
    IReadOnlyList<NodeInfo> Nodes { get; }
    IReadOnlySet<string> NodesWithConnections { get; }
    NodeSelection Select(string id, bool includeTransitive = false, bool includeImpact = false);
}
