using GraphEngine.Tests.TestSupport;
using AssetEngine = GraphEngine.Asset.AssetGraphEngine;

namespace GraphEngine.Tests.Unit.Asset;

/// <summary>
/// Tests for <c>GraphEngine.Build</c>: turning a Unity asset scan
/// (<c>{ "items": [ ... ] }</c>) into a validated in-memory graph.
/// </summary>
[TestClass]
public class GraphBuildTests
{
    [TestMethod]
    public void Build_ValidJson_ReturnsTrue()
    {
        var engine = new AssetEngine();
        var json = AssetJsonBuilder.Build(
            ("guid-a", "A", "path/a", "Texture", []),
            ("guid-b", "B", "path/b", "Script", ["guid-a"])
        );

        Assert.IsTrue(engine.Build(json));
    }

    [TestMethod]
    public void Build_PopulatesNodesAndEdges()
    {
        var engine = new AssetEngine();
        engine.Build(AssetJsonBuilder.Build(
            ("guid-a", "A", "path/a", "Texture", []),
            ("guid-b", "B", "path/b", "Script", ["guid-a"])
        ));

        var graph = engine.GetGraph();
        Assert.HasCount(2, graph.GetNodes().ToList());
        Assert.IsTrue(graph.GetDependencies("guid-b").Select(n => n.Id).ToHashSet().SetEquals(["guid-a"]));
        Assert.IsTrue(graph.GetDependents("guid-a").Select(n => n.Id).ToHashSet().SetEquals(["guid-b"]));
    }

    [TestMethod]
    public void Build_MissingDependency_ReturnsFalse()
    {
        var engine = new AssetEngine();
        var json = AssetJsonBuilder.Build(
            ("guid-a", "A", "path/a", "Texture", ["guid-missing"])
        );

        Assert.IsFalse(engine.Build(json));
    }

    [TestMethod]
    public void Build_EmptyItems_ReturnsTrue()
    {
        var engine = new AssetEngine();

        Assert.IsTrue(engine.Build(AssetJsonBuilder.EmptyScan));
    }

    [TestMethod]
    public void Build_InvalidJson_ThrowsArgumentException()
    {
        var engine = new AssetEngine();

        Assert.ThrowsExactly<ArgumentException>(() => engine.Build("null"));
    }
}