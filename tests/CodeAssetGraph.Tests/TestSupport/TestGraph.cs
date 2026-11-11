namespace GraphEngine.Tests.TestSupport;

using GraphEngine.Asset;
using GraphEngine.Code;

/// <summary>
/// Reusable fixtures for code-asset graph tests.
/// </summary>
internal static class TestGraphs
{
    /// <summary>
    /// Creates two asset nodes: a and b.
    /// </summary>
    internal static AssetGraph BuildAssetGraph()
    {
        var graph = new AssetGraph();

        graph.AddNode(new AssetNode { Id = "asset-a" });
        graph.AddNode(new AssetNode { Id = "asset-b" });

        return graph;
    }

    /// <summary>
    /// Creates two code nodes: a and b.
    /// </summary>
    internal static CodeGraph BuildCodeGraph()
    {
        var graph = new CodeGraph();

        graph.AddNode(new CodeNode { Id = "code-a" });
        graph.AddNode(new CodeNode { Id = "code-b" });

        return graph;
    }
}