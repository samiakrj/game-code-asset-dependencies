namespace GraphEngine;

using System.Text.Json;
using System.Text.Json.Serialization;
public class GraphEngine
{
    private readonly Graph _graph;
    public GraphEngine()
    {
        _graph = new Graph();
    }

    public Graph GetGraph() => _graph;

    public bool Build(string json)
    {
        var list = JsonSerializer.Deserialize<AssetListDto>(json) ?? throw new ArgumentException("Invalid JSON");
        foreach (var asset in list.items)
        {
            var node = new GraphNode
            {
                Id = asset.Guid,
                Name = asset.Name,
                Path = asset.Path,
                Type = asset.Type,
                Dependencies = []
            };
            _graph.AddNode(node);
        }
        foreach (var asset in list.items)
        {
            foreach (var dep in asset.Dependencies)
            {
                if (!_graph.AddEdge(asset.Guid, dep))
                    return false;
            }
        }
        return _graph.ValidateGraph();
    }

}

public class Graph
{
    private readonly Dictionary<string, GraphNode> _nodes;
    public Graph()
    {
        _nodes = new Dictionary<string, GraphNode>();
    }
    public void AddNode(GraphNode node)
    {
        if (!_nodes.ContainsKey(node.Id))
        {
            _nodes[node.Id] = node;
        }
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
    public IEnumerable<GraphNode> GetNodes() => _nodes.Values;
    public GraphNode GetNode(string id) => _nodes[id];

    public IEnumerable<GraphNode> GetDependencies(string id) =>
        _nodes[id].Dependencies.Select(dep => _nodes[dep]);

    public IEnumerable<GraphNode> GetDependents(string id) =>
        _nodes[id].Dependents.Select(dep => _nodes[dep]);

    public IEnumerable<GraphNode> GetTransitiveDependencies(string id)
    {
        var visited = new HashSet<string>();
        var queue = new Queue<string>(_nodes[id].Dependencies);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current)) continue;
            yield return _nodes[current];
            foreach (var dep in _nodes[current].Dependencies)
                if (!visited.Contains(dep)) queue.Enqueue(dep);
        }
    }

    public IEnumerable<GraphNode> GetImpactSet(string id)
    {
        var visited = new HashSet<string>();
        var queue = new Queue<string>(_nodes[id].Dependents);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current)) continue;
            yield return _nodes[current];
            foreach (var dep in _nodes[current].Dependents)
                if (!visited.Contains(dep)) queue.Enqueue(dep);
        }
    }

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

public class CycleDetector
{
    private readonly Graph _graph;
    private HashSet<GraphNode> _visited;
    private HashSet<GraphNode> _visiting;

    public CycleDetector(Graph graph)
    {
        _graph = graph;
        _visited = new HashSet<GraphNode>();
        _visiting = new HashSet<GraphNode>();
    }

    public bool DetectCycles()
    {
        _visited.Clear();
        _visiting.Clear();
        foreach (var node in _graph.GetNodes())
        {
            if (!_visited.Contains(node))
            {
                if (DetectCyclesHelper(node))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private bool DetectCyclesHelper(GraphNode node)
    {
        _visiting.Add(node);
        foreach (var dep in node.Dependencies)
        {
            var depNode = _graph.GetNode(dep);
            if (_visiting.Contains(depNode))
            {
                Console.WriteLine($"Cycle detected: {node.Id} -> {depNode.Id}");
                return true;
            }
            if (!_visited.Contains(depNode))
            {
                if (DetectCyclesHelper(depNode))
                {
                    return true;
                }
            }
        }
        _visiting.Remove(node);
        _visited.Add(node);
        return false;
    }

}
public class GraphNode
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Path { get; set; } = string.Empty;
    public string Type { get; set; } = string.Empty;
    public List<string> Dependencies { get; set; } = [];
    public List<string> Dependents { get; set; } = [];
}

// Mirrors Unity AssetInfo JSON shape — underscore prefixes come from Unity's serialization
public class AssetDto
{
    [JsonPropertyName("_guid")]
    public string Guid { get; set; } = string.Empty;
    [JsonPropertyName("_name")]
    public string Name { get; set; } = string.Empty;
    [JsonPropertyName("_path")]
    public string Path { get; set; } = string.Empty;
    [JsonPropertyName("_type")]
    public string Type { get; set; } = string.Empty;
    [JsonPropertyName("_dependencies")]
    public List<string> Dependencies { get; set; } = [];
}

public class AssetListDto
{
    public List<AssetDto> items { get; set; } = [];
}
