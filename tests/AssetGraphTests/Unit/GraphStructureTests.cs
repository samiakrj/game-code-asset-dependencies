using GraphEngine.Tests.TestSupport;
using GraphEngine.Asset;

namespace GraphEngine.Tests.Unit.Asset;

/// <summary>
/// Tests for mutating a <see cref="Graph"/> directly: adding nodes and edges
/// and the invariants that keeps up to date.
/// </summary>
[TestClass]
public class GraphStructureTests
{
    [TestMethod]
    public void AddEdge_PopulatesDependents()
    {
        var graph = TestGraphs.BuildSingleEdgeGraph();

        var a = graph.GetNode("a");
        CollectionAssert.Contains(a.Dependents, "b");
    }

    [TestMethod]
    public void AddEdge_PopulatesDependencies()
    {
        var graph = TestGraphs.BuildSingleEdgeGraph();

        var b = graph.GetNode("b");
        CollectionAssert.Contains(b.Dependencies, "a");
    }

    [TestMethod]
    public void AddEdge_UnknownNode_ReturnsFalse()
    {
        var graph = TestGraphs.BuildSingleEdgeGraph();

        Assert.IsFalse(graph.AddEdge("b", "does-not-exist"));
    }

    [TestMethod]
    public void AddNode_DuplicateId_DoesNotOverwrite()
    {
        var graph = new AssetGraph();
        graph.AddNode(new AssetNode { Id = "a", Name = "original" });
        graph.AddNode(new AssetNode { Id = "a", Name = "duplicate" });

        Assert.AreEqual("original", graph.GetNode("a").Name);
    }
}