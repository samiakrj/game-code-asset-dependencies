using GraphEngine.Tests.TestSupport;
using CodeEngine = GraphEngine.Code.CodeGraphEngine;

namespace GraphEngine.Tests.Unit.Code;

/// <summary>
/// Tests for <c>GraphEngine.Build</c>: turning a Unity asset scan
/// (<c>{ "items": [ ... ] }</c>) into a validated in-memory graph.
/// </summary>
[TestClass]
public class GraphBuildTests
{
    [TestMethod]
    [DataRow("{}")]
    [DataRow("{\"items\":[]}")]
    [DataRow("{\"schemaVersion\":2,\"nodes\":[],\"edges\":[],\"fileEdges\":[]}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":null,\"edges\":[],\"fileEdges\":[]}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":[],\"edges\":null,\"fileEdges\":[]}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":[],\"edges\":[],\"fileEdges\":null}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":[null],\"edges\":[],\"fileEdges\":[]}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":[{\"declarations\":[]}],\"edges\":[],\"fileEdges\":[]}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":[{\"id\":\" \",\"declarations\":[]}],\"edges\":[],\"fileEdges\":[]}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":[{\"id\":\"a\",\"declarations\":null}],\"edges\":[],\"fileEdges\":[]}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":[{\"id\":\"a\",\"declarations\":[null]}],\"edges\":[],\"fileEdges\":[]}")]
    [DataRow("{\"schemaVersion\":1,\"nodes\":[],\"edges\":[{\"sourceNodeId\":\"a\",\"targetNodeId\":null,\"relationship\":\"Calls\"}],\"fileEdges\":[]}")]
    public void Build_RejectsMalformedContractAndPreservesCurrentGraph(string json)
    {
        var engine = new CodeEngine();
        Assert.IsTrue(engine.Build(CodeJsonBuilder.EmptyScan));
        var original = engine.GetGraph();
        try { engine.Build(json); Assert.Fail("Malformed graph was accepted."); }
        catch (System.Text.Json.JsonException) { }
        catch (InvalidDataException) { }
        Assert.AreSame(original, engine.GetGraph());
    }

    [TestMethod]
    public void Build_ValidJson_ReturnsTrue()
    {
        var engine = new CodeEngine();
        var json = CodeJsonBuilder.Build(
            [
                ("a", "A", "A", "Class"),
                ("b", "B", "B", "Class")
            ],
            [
                ("b", "a", "ReferencesType")
            ]
        );

        Assert.IsTrue(engine.Build(json));
    }

    [TestMethod]
    public void Build_PopulatesNodesAndEdges()
    {
        var engine = new CodeEngine();
        engine.Build(CodeJsonBuilder.Build(
            [
                ("a", "A", "A", "Class"),
                ("b", "B", "B", "Class")
            ],
            [
                ("b", "a", "ReferencesType")
            ]
        ));

        var graph = engine.GetGraph();
        Assert.HasCount(2, graph.GetNodes().ToList());
        Assert.IsTrue(
            graph.GetDependencies("b")
                .Select(n => n.Id)
                .ToHashSet()
                .SetEquals(["a"]));

        Assert.IsTrue(
            graph.GetDependents("a")
                .Select(n => n.Id)
                .ToHashSet()
                .SetEquals(["b"]));

        Assert.AreEqual(
            "ReferencesType",
            graph.GetEdges().Single().Relationship);

    }

    [TestMethod]
    public void Build_MissingDependency_ReturnsFalse()
    {
        var engine = new CodeEngine();
        var json = CodeJsonBuilder.Build(
            [
                ("a", "A", "A", "Class")
            ],
            [
                ("a", "missing", "ReferencesType")
            ]
        );

        var original = engine.GetGraph();
        Assert.IsFalse(engine.Build(json));
        Assert.AreSame(original, engine.GetGraph());
    }

    [TestMethod]
    public void Build_EmptyItems_ReturnsTrue()
    {
        var engine = new CodeEngine();

        Assert.IsTrue(engine.Build(CodeJsonBuilder.EmptyScan));
    }

    [TestMethod]
    public void Build_InvalidJson_ThrowsArgumentException()
    {
        var engine = new CodeEngine();

        Assert.ThrowsExactly<ArgumentException>(() => engine.Build("null"));
    }
}