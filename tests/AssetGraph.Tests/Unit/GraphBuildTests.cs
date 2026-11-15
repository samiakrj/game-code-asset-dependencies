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
    [DataRow("{}")]
    [DataRow("{\"nodes\":[],\"edges\":[],\"schemaVersion\":1,\"fileEdges\":[]}")]
    [DataRow("{\"items\":null}")]
    [DataRow("{\"items\":[null]}")]
    [DataRow("{\"items\":[{\"_guid\":\" \",\"_dependencies\":[]}]}")]
    [DataRow("{\"items\":[{\"_dependencies\":[]}]}")]
    [DataRow("{\"items\":[{\"_guid\":\"a\",\"_dependencies\":null}]}")]
    [DataRow("{\"items\":[{\"_guid\":\"a\",\"_dependencies\":[null]}]}")]
    public void Build_RejectsMalformedContractAndPreservesCurrentGraph(string json)
    {
        var engine = new AssetEngine();
        Assert.IsTrue(engine.Build(AssetJsonBuilder.EmptyScan));
        var original = engine.GetGraph();
        try { engine.Build(json); Assert.Fail("Malformed graph was accepted."); }
        catch (System.Text.Json.JsonException) { }
        catch (InvalidDataException) { }
        Assert.AreSame(original, engine.GetGraph());
    }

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

        var original = engine.GetGraph();
        Assert.IsFalse(engine.Build(json));
        Assert.AreSame(original, engine.GetGraph());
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