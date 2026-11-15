namespace GraphEngine.Tests.Unit;

using GraphEngine.CodeAsset;

[TestClass]
public class GraphQueryTests
{
    [TestMethod]
    public void GetOutgoingEdges_ReturnsCorrectEdges()
    {
        var graph = new CodeAssetGraph();

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "code-a",
            TargetNodeId = "asset-a",
            Relationship = "ReferencesAsset"
        });

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "code-a",
            TargetNodeId = "asset-b",
            Relationship = "LoadsAsset"
        });

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "asset-a",
            TargetNodeId = "code-b",
            Relationship = "UsesScript"
        });

        var outgoing = graph.GetOutgoingEdges("code-a").ToList();

        Assert.HasCount(2, outgoing);

        CollectionAssert.AreEquivalent(
            new[] { "asset-a", "asset-b" },
            outgoing.Select(edge => edge.TargetNodeId).ToArray()
        );
    }

    [TestMethod]
    public void GetIncomingEdges_ReturnsCorrectEdges()
    {
        var graph = new CodeAssetGraph();

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "code-a",
            TargetNodeId = "asset-a",
            Relationship = "ReferencesAsset"
        });

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "code-b",
            TargetNodeId = "asset-a",
            Relationship = "LoadsAsset"
        });

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "asset-a",
            TargetNodeId = "code-a",
            Relationship = "UsesScript"
        });

        var incoming = graph.GetIncomingEdges("asset-a").ToList();

        Assert.HasCount(2, incoming);

        CollectionAssert.AreEquivalent(
            new[] { "code-a", "code-b" },
            incoming.Select(edge => edge.SourceNodeId).ToArray()
        );
    }

    [TestMethod]
    public void GetEdges_NoRelationships_ReturnsEmpty()
    {
        var graph = new CodeAssetGraph();

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "code-a",
            TargetNodeId = "asset-a",
            Relationship = "ReferencesAsset"
        });

        Assert.IsEmpty(graph.GetOutgoingEdges("code-b"));
        Assert.IsEmpty(graph.GetIncomingEdges("asset-b"));
    }

    [TestMethod]
    public void GetEdges_EmptyGraph_ReturnsEmpty()
    {
        var graph = new CodeAssetGraph();

        Assert.IsEmpty(graph.GetEdges());
        Assert.IsEmpty(graph.GetOutgoingEdges("code-a"));
        Assert.IsEmpty(graph.GetIncomingEdges("asset-a"));
    }

    [TestMethod]
    public void GetEdges_ReturnsAllRelationships()
    {
        var graph = new CodeAssetGraph();

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "asset-a",
            TargetNodeId = "code-a",
            Relationship = "UsesScript"
        });

        graph.AddEdge(new CodeAssetEdge
        {
            SourceNodeId = "code-a",
            TargetNodeId = "asset-b",
            Relationship = "ReferencesAsset"
        });

        Assert.HasCount(2, graph.GetEdges());
    }
}
