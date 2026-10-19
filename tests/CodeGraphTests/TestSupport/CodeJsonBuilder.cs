namespace GraphEngine.Tests.TestSupport;
using GraphEngine.Code;

/// <summary>
/// Builds the JSON payload produced by the code graph extractor
/// and consumed by CodeGraphEngine.Build.
/// </summary>
internal static class CodeJsonBuilder
{
    /// <summary>A code graph containing no nodes or edges.</summary>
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
    /// Builds a graph containing a single code node with no dependencies.
    /// </summary>
    internal static string SingleNode(string id = "a", string name = "A") =>
        Build([(id, name, name, "Class")],[]);
}