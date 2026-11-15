namespace GraphEngine.Tests.TestSupport;
using GraphEngine.Code;

/// <summary>
/// Creates code-graph JSON for <c>CodeGraphEngine.Build</c>.
/// </summary>
internal static class CodeJsonBuilder
{
    /// <summary>An empty code graph.</summary>
    internal const string EmptyScan =
        """{ "schemaVersion": 1, "nodes": [], "edges": [], "fileEdges": [] }""";

    /// <summary>
    /// Builds a code graph payload from node and edge descriptors.
    /// </summary>
    internal static string Build(
        (string id, string name, string qualifiedName, string kind)[] nodes,
        (string sourceId, string targetId, string relationship)[] edges)
    {
        var nodeItems = string.Join(",", nodes.Select(n =>
            $$$"""
            {
                "id": "{{{n.id}}}",
                "name": "{{{n.name}}}",
                "qualifiedName": "{{{n.qualifiedName}}}",
                "kind": "{{{n.kind}}}",
                "declarations": []
            }
            """));

        var edgeItems = string.Join(",", edges.Select(e =>
            $$$"""
            {
                "sourceNodeId": "{{{e.sourceId}}}",
                "targetNodeId": "{{{e.targetId}}}",
                "relationship": "{{{e.relationship}}}"
            }
            """));

        return $$$"""
        {
            "schemaVersion": 1,
            "nodes": [{{{nodeItems}}}],
            "edges": [{{{edgeItems}}}],
            "fileEdges": []
        }
        """;
    }

    /// <summary>
    /// Creates a graph with one isolated code node.
    /// </summary>
    internal static string SingleNode(string id = "a", string name = "A") =>
        Build([(id, name, name, "Class")],[]);
}