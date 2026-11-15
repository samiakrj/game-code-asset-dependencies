using System.Text.Json;
using CodeGraphExtractor;

namespace CodeGraphExtractor.Tests.Integration;

internal static class ExpectedGraphComparer
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    internal static ExpectedCodeGraph LoadExpectedGraph(string path)
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Expected graph file not found: {path}");
        }

        var json = File.ReadAllText(path);

        return JsonSerializer.Deserialize<ExpectedCodeGraph>(
                   json,
                   JsonOptions)
               ?? throw new InvalidDataException(
                   $"Could not deserialize expected graph: {path}");
    }

    internal static IReadOnlyList<string> Compare(
        CodeGraph actual,
        ExpectedCodeGraph expected)
    {
        var errors = new List<string>();
        var qualifiedKeys = actual.Nodes.GroupBy(node => NodeKey(node.QualifiedName, node.Kind))
            .Where(group => group.Count() > 1).Select(group => group.Key)
            .Concat(expected.Nodes.Where(node => node.Id is not null).Select(node => NodeKey(node.QualifiedName, node.Kind)))
            .ToHashSet(StringComparer.Ordinal);
        string ActualNodeKey(CodeNode node) => NodeKey(node.QualifiedName, node.Kind,
            qualifiedKeys.Contains(NodeKey(node.QualifiedName, node.Kind)) ? node.Id : null);

        // ------------------------------------------------------------
        // Duplicate checks
        // ------------------------------------------------------------

        AddDuplicateErrors(
            errors,
            "actual node IDs",
            actual.Nodes.Select(node => node.Id));

        AddDuplicateErrors(
            errors,
            "actual nodes",
            actual.Nodes.Select(ActualNodeKey));

        AddDuplicateErrors(
            errors,
            "actual type edges",
            actual.Edges.Select(edge =>
                $"{edge.SourceNodeId}|{edge.TargetNodeId}|{edge.Relationship}"));

        AddDuplicateErrors(
            errors,
            "actual file edges",
            actual.FileEdges.Select(edge =>
                FileEdgeKey(
                    edge.SourceFilePath,
                    edge.TargetFilePath,
                    edge.Relationship)));

        // Also catch mistakes inside the expected file.
        AddDuplicateErrors(
            errors,
            "expected nodes",
            expected.Nodes.Select(node =>
                NodeKey(node.QualifiedName, node.Kind, node.Id)));

        AddDuplicateErrors(
            errors,
            "expected type edges",
            expected.Edges.Select(edge =>
                EdgeKey(
                    edge.Source,
                    edge.Target,
                    edge.Relationship)));

        AddDuplicateErrors(
            errors,
            "expected file edges",
            expected.FileEdges.Select(edge =>
                FileEdgeKey(
                    edge.SourceFile,
                    edge.TargetFile,
                    edge.Relationship)));

        // ------------------------------------------------------------
        // Nodes
        // ------------------------------------------------------------

        var expectedNodes = expected.Nodes
            .Select(node =>
                NodeKey(node.QualifiedName, node.Kind, node.Id))
            .ToHashSet(StringComparer.Ordinal);

        var actualNodes = actual.Nodes
            .Select(ActualNodeKey)
            .ToHashSet(StringComparer.Ordinal);

        CompareSets(
            "node",
            expectedNodes,
            actualNodes,
            errors, 
            expected.Strict);

        // Use the readable qualified name instead of implementation IDs.
        var nodeNameById = actual.Nodes
            .GroupBy(node => node.Id, StringComparer.Ordinal)
            .ToDictionary(
                group => group.Key,
                group => qualifiedKeys.Contains(NodeKey(group.First().QualifiedName, group.First().Kind))
                    ? group.Key : group.First().QualifiedName,
                StringComparer.Ordinal);

        // ------------------------------------------------------------
        // Type edges
        // ------------------------------------------------------------

        var expectedEdges = expected.Edges
            .Select(edge =>
                EdgeKey(
                    edge.Source,
                    edge.Target,
                    edge.Relationship))
            .ToHashSet(StringComparer.Ordinal);

        var actualEdges =
            new HashSet<string>(StringComparer.Ordinal);

        foreach (var edge in actual.Edges)
        {
            if (!nodeNameById.TryGetValue(
                    edge.SourceNodeId,
                    out var source))
            {
                errors.Add(
                    $"Actual edge references unknown source node ID: " +
                    $"{edge.SourceNodeId}");

                continue;
            }

            if (!nodeNameById.TryGetValue(
                    edge.TargetNodeId,
                    out var target))
            {
                errors.Add(
                    $"Actual edge references unknown target node ID: " +
                    $"{edge.TargetNodeId}");

                continue;
            }

            actualEdges.Add(
                EdgeKey(
                    source,
                    target,
                    edge.Relationship));
        }

        CompareSets(
            "type edge",
            expectedEdges,
            actualEdges,
            errors,
            expected.Strict);

        // ------------------------------------------------------------
        // File edges
        // ------------------------------------------------------------

        var expectedFileEdges = expected.FileEdges
            .Select(edge =>
                FileEdgeKey(
                    edge.SourceFile,
                    edge.TargetFile,
                    edge.Relationship))
            .ToHashSet(StringComparer.Ordinal);

        var actualFileEdges = actual.FileEdges
            .Select(edge =>
                FileEdgeKey(
                    edge.SourceFilePath,
                    edge.TargetFilePath,
                    edge.Relationship))
            .ToHashSet(StringComparer.Ordinal);

        CompareSets(
            "file edge",
            expectedFileEdges,
            actualFileEdges,
            errors, 
            expected.Strict);

        return errors;
    }

    private static string NodeKey(
        string qualifiedName,
        string kind, string? id = null) =>
        id is null ? $"{qualifiedName}|{kind}" : $"{id}|{qualifiedName}|{kind}";

    private static string EdgeKey(
        string source,
        string target,
        string relationship) =>
        $"{source}|{target}|{relationship}";

    private static string FileEdgeKey(
        string source,
        string target,
        string relationship) =>
        $"{NormalizePath(source)}|" +
        $"{NormalizePath(target)}|" +
        $"{relationship}";

    private static string NormalizePath(string path) =>
        path.Replace('\\', '/');

    private static void CompareSets(
        string itemName,
        HashSet<string> expected,
        HashSet<string> actual,
        List<string> errors,
        bool strict)
    {
        foreach (var missing in
                expected.Except(
                    actual,
                    StringComparer.Ordinal))
        {
            errors.Add(
                $"Missing {itemName}: {missing}");
        }

        // In strict mode, anything that was not expected is an error.
        // In subset mode, additional nodes/edges are allowed.
        if (strict)
        {
            foreach (var unexpected in
                    actual.Except(
                        expected,
                        StringComparer.Ordinal))
            {
                errors.Add(
                    $"Unexpected {itemName}: {unexpected}");
            }
        }
    }

    private static void AddDuplicateErrors(
        List<string> errors,
        string description,
        IEnumerable<string> values)
    {
        var duplicates = values
            .GroupBy(
                value => value,
                StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);

        foreach (var duplicate in duplicates)
        {
            errors.Add(
                $"Duplicate {description}: {duplicate}");
        }
    }
}


// ---------------------------------------------------------------------
// Simplified human-written expected graph.
// ---------------------------------------------------------------------

internal sealed class ExpectedCodeGraph
{
    public bool Strict { get; init; } = true;

    public ExpectedNode[] Nodes { get; init; } = [];

    public ExpectedEdge[] Edges { get; init; } = [];

    public ExpectedFileEdge[] FileEdges { get; init; } = [];
}

internal sealed class ExpectedNode
{
    public string? Id { get; init; }

    public string QualifiedName { get; init; } = "";

    public string Kind { get; init; } = "";
}

internal sealed class ExpectedEdge
{
    public string Source { get; init; } = "";

    public string Target { get; init; } = "";

    public string Relationship { get; init; } = "";
}

internal sealed class ExpectedFileEdge
{
    public string SourceFile { get; init; } = "";

    public string TargetFile { get; init; } = "";

    public string Relationship { get; init; } = "";
}
