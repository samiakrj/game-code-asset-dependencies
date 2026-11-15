namespace GraphEngine.Code;

using System.Text.Json;

public class CodeGraphEngine
{   
    private CodeGraph _graph = new();

    public CodeGraph GetGraph() => _graph;

    /// <summary>Loads schema 1 code graphs, preserving the current graph on invalid input.</summary>
    /// <remarks>Nonempty relationship labels are retained, including labels unknown to this consumer.</remarks>
    public bool Build(string json)
    {   
        var data = JsonSerializer.Deserialize<CodeGraphDto>(json) ?? throw new ArgumentException("Invalid JSON");
        if (data.SchemaVersion != 1 || data.Nodes is null || data.Edges is null || data.FileEdges is null)
            throw new InvalidDataException("Expected a schema 1 code graph with nonnull nodes, edges, and fileEdges arrays.");
        if (data.Nodes.Any(node => node is null || string.IsNullOrWhiteSpace(node.Id) || node.Declarations is null
                || node.Declarations.Any(declaration => declaration is null || string.IsNullOrWhiteSpace(declaration.FilePath)))
            || data.Edges.Any(edge => edge is null || string.IsNullOrWhiteSpace(edge.SourceNodeId)
                || string.IsNullOrWhiteSpace(edge.TargetNodeId) || string.IsNullOrWhiteSpace(edge.Relationship))
            || data.FileEdges.Any(edge => edge is null || string.IsNullOrWhiteSpace(edge.SourceFilePath)
                || string.IsNullOrWhiteSpace(edge.TargetFilePath) || string.IsNullOrWhiteSpace(edge.Relationship)))
            throw new InvalidDataException("Code graphs require nonnull records, nonempty IDs, declaration paths, and relationship labels.");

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
                Console.WriteLine($"Duplicate code ID found: {node.Id} ({node.Name})");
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
            {
                Console.WriteLine($"Code edge has a missing endpoint: {edge.SourceNodeId} -> {edge.TargetNodeId}");
                return false;
            }
        }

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
        if (!_nodes[edge.SourceNodeId].Dependencies.Contains(edge.TargetNodeId))
            _nodes[edge.SourceNodeId].Dependencies.Add(edge.TargetNodeId);
        if (!_nodes[edge.TargetNodeId].Dependents.Contains(edge.SourceNodeId))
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
