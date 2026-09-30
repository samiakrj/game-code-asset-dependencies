namespace AssetGraphEngine;

using System.Text.Json;

public class AssetGraphEngine
{
    private readonly Graph _graph;

    public AssetGraphEngine()
    {
        _graph = new Graph();
    }

    //Get that return _graph
    public Graph GetGraph() => _graph;

    //Uses JSON to build for asset tree. Returns false if error occures
    public bool Build(string json)
    {
        var list = JsonSerializer.Deserialize<AssetListDto>(json) ?? throw new ArgumentException("Invalid JSON");
        //Create Node for each Asset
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

            _graph.AddNode(node);
        }
        //Connect all created Nodes
        foreach (var asset in list.items)
        {
            foreach (var dep in asset.Dependencies)
            {   
                //Stops building if any node can not be connected 
                if (!_graph.AddEdge(asset.Guid, dep))
                    return false;
            }
        }
        return _graph.ValidateGraph(); //COME BACK (VALIDATE ALWAYS TRUE)
    }

}

public class Graph
{
    private readonly Dictionary<string, AssetNode> _nodes;
    public Graph()
    {
        _nodes = new Dictionary<string, AssetNode>();
    }

    //Adds nodes to nodes dictionary to make it easier to find nodes just from their key = GUID
    public void AddNode(AssetNode node)
    {   
        //Check if it already exists
        if (!_nodes.ContainsKey(node.Id))
        {
            _nodes[node.Id] = node;
        }
        //COME BACK it does not handle if it sees the node again
    }
    
    //Adds an edge between two nodes. Returns false if error occurs
    public bool AddEdge(string fromId, string toId)
    {   
        //Check if dependent and dependencie nodes exist 
        if (_nodes.ContainsKey(fromId) && _nodes.ContainsKey(toId))
        {      
            //Stores relationship in both directions
            _nodes[fromId].Dependencies.Add(toId);
            _nodes[toId].Dependents.Add(fromId);
            return true;
        }
        return false;
    }

    //Get all values in nodes dictionary
    public IEnumerable<AssetNode> GetNodes() => _nodes.Values;

    //Get node using asset GUID 
    public AssetNode GetNode(string id) => _nodes[id]; //COME BACK

    //Gets nodes for a given node's dependencies.
    public IEnumerable<AssetNode> GetDependencies(string id) =>
        _nodes[id].Dependencies.Select(dep => _nodes[dep]);

    //Gets nodes for a given node's dependents.
    public IEnumerable<AssetNode> GetDependents(string id) =>
        _nodes[id].Dependents.Select(dep => _nodes[dep]);

    //Gets which assets our choosen asset depends on directly or inderectly
    public IEnumerable<AssetNode> GetTransitiveDependencies(string id)
    {   
        //Uses BFS with queue and already explored nodes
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

    //Oposite of GetTransitiveDependencies, checks which assets are dependent of our asset
    public IEnumerable<AssetNode> GetImpactSet(string id)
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

    //Checks if each node built in asset tree has successfuly connected to its dependencies. Returns false if error occures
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
    private HashSet<AssetNode> _visited; //Nodes already explored
    private HashSet<AssetNode> _visiting; //Nodes currently exploring

    public CycleDetector(Graph graph)
    {
        _graph = graph;
        _visited = new HashSet<AssetNode>();
        _visiting = new HashSet<AssetNode>(); 
    }

    //Checks if there are any cycles. Returns false if no cylce is found.
    public bool DetectCycles()
    {
        _visited.Clear();
        _visiting.Clear();
        foreach (var node in _graph.GetNodes())
        {
            if (!_visited.Contains(node))
            {   
                //DFS Recursive search 
                if (DetectCyclesHelper(node))
                {
                    return true;
                }
            }
        }
        return false;
    }

    //DFS recursive search. Returns false if no cycle is detected.
    //If visiting detects a node that is already in the path it is following it will give cycle.
    private bool DetectCyclesHelper(AssetNode node)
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
