using GraphEngine.Asset;

namespace GraphEngine.Tests.TestSupport;

/// <summary>
/// Reusable graph fixtures. Prefer extending this class over re-building the
/// same graph in several test classes: one definition keeps the expectations
/// (and the ASCII diagrams below) honest.
/// </summary>
internal static class TestGraphs
{
    /// <summary>
    /// The shared query fixture.
    /// <code>
    ///     a --&gt; b
    ///     |      |
    ///     v      v
    ///     c &lt;----+        d (isolated)
    /// </code>
    /// "a depends on b and c, b depends on c."
    /// </summary>
    internal static AssetGraph BuildQueryGraph()
    {
        var graph = new AssetGraph();
        graph.AddNode(new AssetNode { Id = "a" });
        graph.AddNode(new AssetNode { Id = "b" });
        graph.AddNode(new AssetNode { Id = "c" });
        graph.AddNode(new AssetNode { Id = "d" }); // isolated on purpose
        graph.AddEdge("a", "b");
        graph.AddEdge("a", "c");
        graph.AddEdge("b", "c");
        return graph;
    }

    /// <summary>
    /// A single edge: <c>b -&gt; a</c> (b depends on a).
    /// </summary>
    internal static AssetGraph BuildSingleEdgeGraph()
    {
        var graph = new AssetGraph();
        graph.AddNode(new AssetNode { Id = "a" });
        graph.AddNode(new AssetNode { Id = "b" });
        graph.AddEdge("b", "a");
        return graph;
    }

    /// <summary>
    /// A two-node cycle: <c>a &lt;-&gt; b</c>.
    /// </summary>
    internal static AssetGraph BuildTwoNodeCycleGraph()
    {
        var graph = new AssetGraph();
        graph.AddNode(new AssetNode { Id = "a" });
        graph.AddNode(new AssetNode { Id = "b" });
        graph.AddEdge("a", "b");
        graph.AddEdge("b", "a");
        return graph;
    }
}
