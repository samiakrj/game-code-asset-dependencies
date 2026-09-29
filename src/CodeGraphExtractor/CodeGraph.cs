namespace CodeGraphExtractor;

public sealed record CodeGraph(
    int SchemaVersion,
    IReadOnlyList<CodeNode> Nodes,
    IReadOnlyList<CodeEdge> Edges,
    IReadOnlyList<CodeFileEdge> FileEdges);

public sealed record CodeNode(
    string Id,
    string Name,
    string QualifiedName,
    string Kind,
    IReadOnlyList<CodeDeclaration> Declarations);

public sealed record CodeDeclaration(string FilePath, int Line);

public sealed record CodeEdge(string SourceNodeId, string TargetNodeId, string Relationship);

public sealed record CodeFileEdge(string SourceFilePath, string TargetFilePath, string Relationship);
