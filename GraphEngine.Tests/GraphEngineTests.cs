namespace GraphEngine.Tests;

[TestClass]
public class GraphEngineTests
{
    private static string MakeJson(params (string guid, string name, string path, string type, string[] deps)[] assets)
    {
        var items = string.Join(",", assets.Select(a =>
        {
            var deps = string.Join(",", a.deps.Select(d => $"\"{d}\""));
            return $$$"""
                {
                    "_guid": "{{{a.guid}}}",
                    "_name": "{{{a.name}}}",
                    "_path": "{{{a.path}}}",
                    "_type": "{{{a.type}}}",
                    "_dependencies": [{{{deps}}}]
                }
                """;
        }));
        return $$$"""{ "items": [{{{items}}}] }""";
    }

    [TestMethod]
    public void Build_ValidJson_ReturnsTrue()
    {
        var engine = new GraphEngine();
        var json = MakeJson(
            ("guid-a", "A", "path/a", "Texture", []),
            ("guid-b", "B", "path/b", "Script", ["guid-a"])
        );
        Assert.IsTrue(engine.Build(json));
    }

    [TestMethod]
    public void Build_MissingDependency_ReturnsFalse()
    {
        var engine = new GraphEngine();
        var json = MakeJson(
            ("guid-a", "A", "path/a", "Texture", ["guid-missing"])
        );
        Assert.IsFalse(engine.Build(json));
    }

    [TestMethod]
    public void Build_EmptyItems_ReturnsTrue()
    {
        var engine = new GraphEngine();
        Assert.IsTrue(engine.Build("""{ "items": [] }"""));
    }

    [TestMethod]
    public void Build_InvalidJson_ThrowsArgumentException()
    {
        var engine = new GraphEngine();
        Assert.ThrowsExactly<ArgumentException>(() => engine.Build("null"));
    }

    [TestMethod]
    public void CycleDetector_NoCycle_ReturnsFalse()
    {
        var graph = new Graph();
        graph.AddNode(new GraphNode { Id = "a" });
        graph.AddNode(new GraphNode { Id = "b" });
        graph.AddEdge("b", "a");

        var detector = new CycleDetector(graph);
        Assert.IsFalse(detector.DetectCycles());
    }

    [TestMethod]
    public void CycleDetector_WithCycle_ReturnsTrue()
    {
        var graph = new Graph();
        graph.AddNode(new GraphNode { Id = "a" });
        graph.AddNode(new GraphNode { Id = "b" });
        graph.AddEdge("a", "b");
        graph.AddEdge("b", "a");

        var detector = new CycleDetector(graph);
        Assert.IsTrue(detector.DetectCycles());
    }

    [TestMethod]
    public void AddEdge_PopulatesDependents()
    {
        var graph = new Graph();
        graph.AddNode(new GraphNode { Id = "a" });
        graph.AddNode(new GraphNode { Id = "b" });
        graph.AddEdge("b", "a");

        var a = graph.GetNode("a");
        CollectionAssert.Contains(a.Dependents, "b");
    }

    [TestMethod]
    public void AddNode_DuplicateId_DoesNotOverwrite()
    {
        var graph = new Graph();
        graph.AddNode(new GraphNode { Id = "a", Name = "original" });
        graph.AddNode(new GraphNode { Id = "a", Name = "duplicate" });

        Assert.AreEqual("original", graph.GetNode("a").Name);
    }

    // Shared graph for query tests: a -> b -> c, a -> c
    // (a depends on b and c, b depends on c)
    private static Graph BuildQueryGraph()
    {
        var graph = new Graph();
        graph.AddNode(new GraphNode { Id = "a" });
        graph.AddNode(new GraphNode { Id = "b" });
        graph.AddNode(new GraphNode { Id = "c" });
        graph.AddNode(new GraphNode { Id = "d" }); // isolated
        graph.AddEdge("a", "b");
        graph.AddEdge("a", "c");
        graph.AddEdge("b", "c");
        return graph;
    }

    [TestMethod]
    public void GetDependencies_ReturnsDirect()
    {
        var graph = BuildQueryGraph();
        var ids = graph.GetDependencies("a").Select(n => n.Id).ToHashSet();
        Assert.HasCount(2, ids);
        Assert.IsTrue(ids.SetEquals(["b", "c"]));
    }

    [TestMethod]
    public void GetDependencies_LeafNode_ReturnsEmpty()
    {
        var graph = BuildQueryGraph();
        Assert.IsFalse(graph.GetDependencies("c").Any());
    }

    [TestMethod]
    public void GetDependents_ReturnsDirect()
    {
        var graph = BuildQueryGraph();
        var ids = graph.GetDependents("c").Select(n => n.Id).ToHashSet();
        Assert.IsTrue(ids.SetEquals(["a", "b"]));
    }

    [TestMethod]
    public void GetDependents_RootNode_ReturnsEmpty()
    {
        var graph = BuildQueryGraph();
        Assert.IsFalse(graph.GetDependents("a").Any());
    }

    [TestMethod]
    public void GetTransitiveDependencies_ReturnsAll()
    {
        var graph = BuildQueryGraph();
        var ids = graph.GetTransitiveDependencies("a").Select(n => n.Id).ToHashSet();
        Assert.IsTrue(ids.SetEquals(["b", "c"]));
    }

    [TestMethod]
    public void GetTransitiveDependencies_NoDuplicates()
    {
        var graph = BuildQueryGraph();
        var results = graph.GetTransitiveDependencies("a").ToList();
        Assert.AreEqual(results.Count, results.Select(n => n.Id).Distinct().Count());
    }

    [TestMethod]
    public void GetImpactSet_ReturnsAll()
    {
        var graph = BuildQueryGraph();
        // c is used by b and a
        var ids = graph.GetImpactSet("c").Select(n => n.Id).ToHashSet();
        Assert.IsTrue(ids.SetEquals(["a", "b"]));
    }

    [TestMethod]
    public void GetImpactSet_IsolatedNode_ReturnsEmpty()
    {
        var graph = BuildQueryGraph();
        Assert.IsFalse(graph.GetImpactSet("d").Any());
    }
}
