using GraphEngine.Tests.TestSupport;
using GraphEngine.Code;

namespace GraphEngine.Tests.Unit.Code;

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

        var edge = new CodeEdge
        {
            SourceNodeId = "b",
            TargetNodeId = "does-not-exist",
            Relationship = "ReferencesType"
        };

        Assert.IsFalse(graph.AddEdge(edge));
    }

    [TestMethod]
    public void AddNode_DuplicateId_DoesNotOverwrite()
    {
        var graph = new CodeGraph();
        graph.AddNode(new CodeNode { Id = "a", Name = "original" });
        graph.AddNode(new CodeNode { Id = "a", Name = "duplicate" });

        Assert.AreEqual("original", graph.GetNode("a").Name);
    }

    [TestMethod]
    public void AddEdge_PreservesRelationship()
    {
        var graph = TestGraphs.BuildSingleEdgeGraph();
        graph.AddEdge(new CodeEdge { SourceNodeId = "b", TargetNodeId = "a", Relationship = "Calls" });
        graph.AddEdge(new CodeEdge { SourceNodeId = "b", TargetNodeId = "a", Relationship = "FutureRelationship" });
        graph.AddEdge(new CodeEdge { SourceNodeId = "b", TargetNodeId = "a", Relationship = "Calls" });
        CollectionAssert.AreEqual(new[] { "ReferencesType", "Calls", "FutureRelationship", "Calls" },
            graph.GetEdges().Select(edge => edge.Relationship).ToArray());
        Assert.AreEqual("a", graph.GetDependencies("b").Single().Id);
        Assert.AreEqual("b", graph.GetDependents("a").Single().Id);
    }
}
