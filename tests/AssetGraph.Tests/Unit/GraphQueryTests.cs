using GraphEngine.Tests.TestSupport;
using GraphEngine.Asset;

namespace GraphEngine.Tests.Unit.Asset;

/// <summary>
/// Tests for the read-only graph queries used by the viewer and the impact
/// analysis: direct/transitive dependencies, dependents and impact sets.
/// </summary>
[TestClass]
public class GraphQueryTests
{
    // Fixture: a -> b -> c, a -> c, plus isolated node d.
    // "a depends on b and c" / "c is depended on by a and b".

    [TestMethod]
    public void GetDependencies_ReturnsDirect()
    {
        var graph = TestGraphs.BuildQueryGraph();

        var ids = graph.GetDependencies("a").Select(n => n.Id).ToHashSet();

        Assert.HasCount(2, ids);
        Assert.IsTrue(ids.SetEquals(["b", "c"]));
    }

    [TestMethod]
    public void GetDependencies_LeafNode_ReturnsEmpty()
    {
        var graph = TestGraphs.BuildQueryGraph();

        Assert.IsFalse(graph.GetDependencies("c").Any());
    }

    [TestMethod]
    public void GetDependents_ReturnsDirect()
    {
        var graph = TestGraphs.BuildQueryGraph();

        var ids = graph.GetDependents("c").Select(n => n.Id).ToHashSet();

        Assert.IsTrue(ids.SetEquals(["a", "b"]));
    }

    [TestMethod]
    public void GetDependents_RootNode_ReturnsEmpty()
    {
        var graph = TestGraphs.BuildQueryGraph();

        Assert.IsFalse(graph.GetDependents("a").Any());
    }

    [TestMethod]
    public void GetTransitiveDependencies_ReturnsAll()
    {
        var graph = TestGraphs.BuildQueryGraph();

        var ids = graph.GetTransitiveDependencies("a").Select(n => n.Id).ToHashSet();

        Assert.IsTrue(ids.SetEquals(["b", "c"]));
    }

    [TestMethod]
    public void GetTransitiveDependencies_NoDuplicates()
    {
        var graph = TestGraphs.BuildQueryGraph();

        var results = graph.GetTransitiveDependencies("a").ToList();

        Assert.AreEqual(results.Count, results.Select(n => n.Id).Distinct().Count());
    }

    [TestMethod]
    public void GetImpactSet_ReturnsAll()
    {
        var graph = TestGraphs.BuildQueryGraph();

        // c is used by b and a.
        var ids = graph.GetImpactSet("c").Select(n => n.Id).ToHashSet();

        Assert.IsTrue(ids.SetEquals(["a", "b"]));
    }

    [TestMethod]
    public void GetImpactSet_IsolatedNode_ReturnsEmpty()
    {
        var graph = TestGraphs.BuildQueryGraph();

        Assert.IsFalse(graph.GetImpactSet("d").Any());
    }
}