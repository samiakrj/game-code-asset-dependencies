namespace GraphEngine.Code;

using System.Text.Json;

public class CodeGraphEngine
{
    private CodeGraph _graph = new();

    public CodeGraph GetGraph() => _graph;

    /// <summary>Loads a schema 1 code graph. Keeps the current graph if the input is invalid.</summary>
    /// <remarks>The loader keeps nonempty relationship labels from the input.</remarks>
    /// <exception cref="InvalidDataException">The graph has invalid records, duplicate IDs, or edges with missing endpoints.</exception>
    public void Build(string json)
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
                Declarations = code.Declarations.Select(d => new CodeDeclaration { FilePath = d.FilePath, Line = d.Line }).ToList()
            };
            if (!newGraph.AddNode(node))
                throw new InvalidDataException($"Duplicate code ID found: {node.Id} ({node.Name}).");
        }
        foreach (var edge in data.Edges)
            if (!newGraph.AddEdge(new CodeEdge
                {
                    SourceNodeId = edge.SourceNodeId, TargetNodeId = edge.TargetNodeId, Relationship = edge.Relationship
                }))
                throw new InvalidDataException($"Code edge has a missing endpoint: {edge.SourceNodeId} -> {edge.TargetNodeId}.");

        _graph = newGraph;
    }
}

public class CodeGraph : Graph<CodeNode>
{
    private readonly List<CodeEdge> _edges = [];

    /// <summary>Adds a labeled edge. Returns false when an endpoint is missing.</summary>
    public bool AddEdge(CodeEdge edge)
    {
        if (!Link(edge.SourceNodeId, edge.TargetNodeId)) return false;
        _edges.Add(edge);
        return true;
    }

    public IEnumerable<CodeEdge> GetEdges() => _edges;
}
