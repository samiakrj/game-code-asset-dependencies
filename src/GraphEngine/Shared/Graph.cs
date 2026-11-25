namespace GraphEngine;

/// <summary>Stores nodes by ID and answers dependency queries for asset and code graphs.</summary>
public abstract class Graph<TNode> : IGraph<TNode> where TNode : IGraphNode
{
    private readonly Dictionary<string, TNode> _nodes = [];

    /// <summary>Adds a node. Returns false when a node with the same ID exists.</summary>
    public bool AddNode(TNode node) => _nodes.TryAdd(node.Id, node);

    public bool HasNode(string id) => _nodes.ContainsKey(id);

    public IEnumerable<TNode> GetNodes() => _nodes.Values;

    public TNode GetNode(string id) => _nodes[id];

    public IEnumerable<TNode> GetDependencies(string id) => _nodes[id].Dependencies.Select(GetNode);

    public IEnumerable<TNode> GetDependents(string id) => _nodes[id].Dependents.Select(GetNode);

    public IEnumerable<TNode> GetTransitiveDependencies(string id) =>
        GraphTraversal.Traverse(id, GetDependencies(id), GetDependencies);

    public IEnumerable<TNode> GetImpactSet(string id) =>
        GraphTraversal.Traverse(id, GetDependents(id), GetDependents);

    /// <summary>Records that <paramref name="fromId"/> depends on <paramref name="toId"/> once. Returns false when a node is missing.</summary>
    // ponytail: List.Contains is linear per edge. Use a HashSet per node if a node gets thousands of dependencies.
    protected bool Link(string fromId, string toId)
    {
        if (!_nodes.TryGetValue(fromId, out var from) || !_nodes.TryGetValue(toId, out var to)) return false;
        if (!from.Dependencies.Contains(toId)) from.Dependencies.Add(toId);
        if (!to.Dependents.Contains(fromId)) to.Dependents.Add(fromId);
        return true;
    }
}
