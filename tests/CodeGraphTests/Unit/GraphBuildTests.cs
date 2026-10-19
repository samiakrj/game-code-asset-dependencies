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

        Assert.IsFalse(engine.Build(json));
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