namespace GraphEngine.Asset;

using System.Text.Json;

public class AssetGraphEngine
{
    private AssetGraph _graph; //Removed readonly to be able to edit in app if needed in future

    public AssetGraphEngine()
    {
        _graph = new AssetGraph();
    }

    //Get that return _graph
    public AssetGraph GetGraph() => _graph;

    //Uses JSON to build for asset tree. Returns false if error occures. Added way to handle updates. 
    public bool Build(string json) //COME BACK Add out string? error if needed
    {
        var list = JsonSerializer.Deserialize<AssetListDto>(json) ?? throw new ArgumentException("Invalid JSON");

        //temp
        var newGraph = new AssetGraph();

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

            if (!newGraph.AddNode(node))
            {   
                Console.WriteLine($"Duplicate asset ID found: {node.Id} ({node.Name})");
                return false; //COME BACK, give error output at frontend
            }
        }
        
        //Connect all created Nodes
        foreach (var asset in list.items)
        {
            foreach (var dep in asset.Dependencies)
            {   
                //Stops building if any node can not be connected 
                if (!newGraph.AddEdge(asset.Guid, dep))
                    return false;
            }
        }

        //Runs cycle detector
        var cycleDetector = new CycleDetector<AssetNode>(newGraph);
        cycleDetector.DetectCycles();

        _graph = newGraph; //Replace current graph with new one
        return _graph.ValidateGraph(); //COME BACK (VALIDATE ALWAYS TRUE) useful if we decided to give edit access in app
    }

}

public class AssetGraph : IGraph<AssetNode>
{
    private readonly Dictionary<string, AssetNode> _nodes;
    public AssetGraph()
    {
        _nodes = new Dictionary<string, AssetNode>();
    }

    //Adds nodes to nodes dictionary to make it easier to find nodes just from their key = GUID
    public bool AddNode(AssetNode node)
    {   
        //Checks for duplicates
        return _nodes.TryAdd(node.Id, node);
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
    public AssetNode GetNode(string id) => _nodes[id];

    //Returns true if node was found. Returns node from out param.
    public bool TryGetNode(string id, out AssetNode? node)
    {
        return _nodes.TryGetValue(id, out node);
    }

    //Gets nodes for a given node's dependencies.
    public IEnumerable<AssetNode> GetDependencies(string id) =>
        _nodes[id].Dependencies.Select(dep => _nodes[dep]);

    //Gets nodes for a given node's dependents.
    public IEnumerable<AssetNode> GetDependents(string id) =>
        _nodes[id].Dependents.Select(dep => _nodes[dep]);

    //Gets which assets our choosen asset depends on directly or inderectly
    public IEnumerable<AssetNode> GetTransitiveDependencies(string id)
    {   
        return TraverseSet(id, _nodes[id].Dependencies, TraversalDirection.Dependencies);
    }

    //Opposite of GetTransitiveDependencies, checks which assets are dependent/affected by our asset
    public IEnumerable<AssetNode> GetImpactSet(string id)
    {   
        return TraverseSet(id, _nodes[id].Dependents, TraversalDirection.Dependents);
    }

    //Direction of set traversal
    public enum TraversalDirection
    {
        Dependencies,
        Dependents
    }

    //Traverses the graph in the specified direction.
    private IEnumerable<AssetNode> TraverseSet(string rootId, IEnumerable<string> startingIds, TraversalDirection direction)
    {   
        //Uses BFS with queue and already explored nodes
        var visited = new HashSet<string> {rootId}; //Keeps track of rootId for cycle detection
        var queue = new Queue<string>(startingIds);
        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!visited.Add(current)) continue;

            var node = _nodes[current];
            yield return node;

            var nextIds = direction == TraversalDirection.Dependencies ? node.Dependencies : node.Dependents;
            foreach (var nextId in nextIds)
                if (!visited.Contains(nextId)) queue.Enqueue(nextId);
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