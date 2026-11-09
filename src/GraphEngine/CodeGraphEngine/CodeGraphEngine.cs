namespace GraphEngine.Code;

using System.Text.Json;

public class CodeGraphEngine
{   
    private CodeGraph _graph = new();

    public CodeGraph GetGraph() => _graph;

    public bool Build(string json)
    {   
        var data = JsonSerializer.Deserialize<CodeGraphDto>(json) ?? throw new ArgumentException("Invalid JSON");

        var newGraph = new CodeGraph();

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
                return false;
            }
        }

        foreach (var codeEdge in data.Edges)
        {
            var edge = new CodeEdge
            {
                SourceNodeId = codeEdge.SourceNodeId,
                TargetNodeId = codeEdge.TargetNodeId,
                Relationship = codeEdge.Relationship
            };

            if (!newGraph.AddEdge(edge))
                return false;
        }

        var cycleDetector = new CycleDetector<CodeNode>(newGraph);
        cycleDetector.DetectCycles();

        _graph = newGraph;
        return true;
    }
}

public class CodeGraph : IGraph<CodeNode>
{    
    private readonly Dictionary<string, CodeNode> _nodes = [];
    private readonly List<CodeEdge> _edges = [];

    public bool AddNode(CodeNode node)
    {   
        return _nodes.TryAdd(node.Id, node);
    }
    
    public bool AddEdge(CodeEdge edge)
    {   
        if (!_nodes.ContainsKey(edge.SourceNodeId) || !_nodes.ContainsKey(edge.TargetNodeId))
        {
            return false;
        }

        _edges.Add(edge);
        _nodes[edge.SourceNodeId].Dependencies.Add(edge.TargetNodeId);
        _nodes[edge.TargetNodeId].Dependents.Add(edge.SourceNodeId);

        return true;
    }

    public IEnumerable<CodeNode> GetNodes() => _nodes.Values;

    public CodeNode GetNode(string id) => _nodes[id];

    public IEnumerable<CodeEdge> GetEdges() => _edges;

    public IEnumerable<CodeNode> GetDependencies(string id) =>
        _nodes[id].Dependencies.Select(dep => _nodes[dep]);

    public IEnumerable<CodeNode> GetDependents(string id) =>
        _nodes[id].Dependents.Select(dep => _nodes[dep]);

    public IEnumerable<CodeNode> GetTransitiveDependencies(string id) =>
        GraphTraversal.Traverse(id, GetDependencies(id), GetDependencies);

    public IEnumerable<CodeNode> GetImpactSet(string id) =>
        GraphTraversal.Traverse(id, GetDependents(id), GetDependents);


}