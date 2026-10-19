namespace GraphEngine.Code;

using System.Text.Json;

public class CodeGraphEngine
{   
    private CodeGraph _graph; //Removed readonly to be able to edit in app if needed in future

    public CodeGraphEngine()
    {
        _graph = new CodeGraph();
    }

    //Get that return _graph
    public CodeGraph GetGraph() => _graph;

    //Uses JSON to build for code tree. Returns false if error occures.
    public bool Build(string json) //COME BACK Add out string? error if needed
    {   
        var data = JsonSerializer.Deserialize<CodeGraphDto>(json) ?? throw new ArgumentException("Invalid JSON");

        //temp
        var newGraph = new CodeGraph();

        //Create Node for each Asset
        foreach (var code in data.Nodes)
        {
            var node = new CodeNode
            {
                Id = code.Id,
                Name = code.Name,
                QualifiedName = code.QualifiedName,
                Kind = code.Kind,
                Dependencies = [],
                Declarations = code.Declarations.Select(d => new CodeDeclaration
                {
                    FilePath = d.FilePath,
                    Line = d.Line
                }).ToList()
            };

            if (!newGraph.AddNode(node))
            {   
                Console.WriteLine($"Duplicate asset ID found: {node.Id} ({node.Name})");
                return false; //COME BACK, give error output at frontend
            }
        }

        //Connect all created Nodes
        foreach (var codeEdge in data.Edges)
        {
            var edge = new CodeEdge
            {
                SourceNodeId = codeEdge.SourceNodeId,
                TargetNodeId = codeEdge.TargetNodeId,
                Relationship = codeEdge.Relationship
            };

            //Stops building if any node can not be connected 
            if (!newGraph.AddEdge(edge))
                return false;
        }

        //Runs cycle detector
        var cycleDetector = new CycleDetector<CodeNode>(newGraph);
        cycleDetector.DetectCycles();

        _graph = newGraph;
        return true; //COME BACK (ADD VALIDATE)
    }
}

public class CodeGraph : IGraph<CodeNode>
{    
    private readonly Dictionary<string, CodeNode> _nodes = [];
    private readonly List<CodeEdge> _edges = [];

    //Adds nodes to nodes dictionary to make it easier to find nodes just from their key = ID
    public bool AddNode(CodeNode node)
    {   
        //Checks for duplicates
        return _nodes.TryAdd(node.Id, node);
    }
    
    //Adds an edge between two nodes. Returns false if error occurs
    public bool AddEdge(CodeEdge edge)
    {   
        //Check if dependent and dependencie nodes exist 
        if (!_nodes.ContainsKey(edge.SourceNodeId) || !_nodes.ContainsKey(edge.TargetNodeId))
        {
            return false;
        }

        _edges.Add(edge);
        _nodes[edge.SourceNodeId].Dependencies.Add(edge.TargetNodeId);
        _nodes[edge.TargetNodeId].Dependents.Add(edge.SourceNodeId);

        return true;
    }

    //Get all values in nodes dictionary
    public IEnumerable<CodeNode> GetNodes() => _nodes.Values;

    //Get node using code ID 
    public CodeNode GetNode(string id) => _nodes[id];

    //Get all values in edge list
    public IEnumerable<CodeEdge> GetEdges() => _edges;

    //Gets nodes for a given node's dependencies.
    public IEnumerable<CodeNode> GetDependencies(string id) =>
        _nodes[id].Dependencies.Select(dep => _nodes[dep]);

    //Gets nodes for a given node's dependents.
    public IEnumerable<CodeNode> GetDependents(string id) =>
        _nodes[id].Dependents.Select(dep => _nodes[dep]);

    //Gets which assets our choosen asset depends on directly or inderectly
    public IEnumerable<CodeNode> GetTransitiveDependencies(string id)
    {   
        return TraverseSet(id, _nodes[id].Dependencies, TraversalDirection.Dependencies);
    }

    //Opposite of GetTransitiveDependencies, checks which assets are dependent/affected by our asset
    public IEnumerable<CodeNode> GetImpactSet(string id)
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
    private IEnumerable<CodeNode> TraverseSet(string rootId, IEnumerable<string> startingIds, TraversalDirection direction)
    {   
        //Uses BFS with queue and already explored nodes
        var visited = new HashSet<string> { rootId }; //Keeps track of rootId for cycle detection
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
}