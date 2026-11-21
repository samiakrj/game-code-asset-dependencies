namespace GraphEngine.Asset;

using System.Text.Json;

public class AssetGraphEngine
{
    private AssetGraph _graph = new();

    public AssetGraph GetGraph() => _graph;

    /// <summary>Loads an asset scan that contains an items array. Keeps the current graph if the input is invalid.</summary>
    public bool Build(string json)
    {
        var list = JsonSerializer.Deserialize<AssetListDto>(json) ?? throw new ArgumentException("Invalid JSON");
        if (list.items is null || list.items.Any(asset => asset is null || string.IsNullOrWhiteSpace(asset.Guid)
            || asset.Dependencies is null || asset.Dependencies.Any(string.IsNullOrWhiteSpace)))
            throw new InvalidDataException("Asset scans require nonnull items, nonempty GUIDs, and dependency arrays with nonempty IDs.");

        var newGraph = new AssetGraph();

        foreach (var asset in list.items)
        {
            var node = new AssetNode
            {
                Id = asset.Guid,
                Name = asset.Name,
                Path = asset.Path,
                Type = asset.Type,
                Dependencies = []
            };

            if (!newGraph.AddNode(node))
            {   
                Console.WriteLine($"Duplicate asset ID found: {node.Id} ({node.Name})");
                return false;
            }
        }
        
        foreach (var asset in list.items)
        {
            foreach (var dep in asset.Dependencies)
            {   
                if (!newGraph.AddEdge(asset.Guid, dep))
                    return false;
            }
        }

        _graph = newGraph;
        return _graph.ValidateGraph();
    }

}

public class AssetGraph : IGraph<AssetNode>
{
    private readonly Dictionary<string, AssetNode> _nodes;
    public AssetGraph()
    {
        _nodes = new Dictionary<string, AssetNode>();
    }

    public bool AddNode(AssetNode node)
    {   
        return _nodes.TryAdd(node.Id, node);
    }
    
    public bool AddEdge(string fromId, string toId)
    {   
        if (_nodes.ContainsKey(fromId) && _nodes.ContainsKey(toId))
        {      
            _nodes[fromId].Dependencies.Add(toId);
            _nodes[toId].Dependents.Add(fromId);
            return true;
        }
        return false;
    }

    public IEnumerable<AssetNode> GetNodes() => _nodes.Values;

    public AssetNode GetNode(string id) => _nodes[id];

    public bool TryGetNode(string id, out AssetNode? node)
    {
        return _nodes.TryGetValue(id, out node);
    }

    public IEnumerable<AssetNode> GetDependencies(string id) =>
        _nodes[id].Dependencies.Select(dep => _nodes[dep]);

    public IEnumerable<AssetNode> GetDependents(string id) =>
        _nodes[id].Dependents.Select(dep => _nodes[dep]);

    public IEnumerable<AssetNode> GetTransitiveDependencies(string id) =>
        GraphTraversal.Traverse(id, GetDependencies(id), GetDependencies);

    public IEnumerable<AssetNode> GetImpactSet(string id) =>
        GraphTraversal.Traverse(id, GetDependents(id), GetDependents);

    public bool ValidateGraph()
    {
        foreach (var node in _nodes.Values)
        {
            foreach (var dep in node.Dependencies)
            {
                if (!_nodes.ContainsKey(dep))
                {
                    Console.WriteLine($"Error: Node {node.Id} has a dependency on missing node {dep}");
                    return false;
                }
            }
        }
        return true;
    }
}
