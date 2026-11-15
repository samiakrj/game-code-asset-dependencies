using System.Text.Json;
using DependencyExplorer.Core;

namespace DependencyExplorer.Tests;

[TestClass]
public sealed class GraphAdapterTests
{
    [TestMethod]
    public void AssetView_UsesDirectedEngineResults_ExcludesUnrelatedAndOptionalClosure()
    {
        var graph = GraphQueryService.BuildAssets(Assets(("root", ["dep"]), ("dep", ["leaf"]),
            ("leaf", []), ("parent", ["root"]), ("unrelated", [])));
        var selection = graph.Select("root");
        CollectionAssert.AreEquivalent(new[] { "root", "dep", "parent" }, selection.View.Nodes.Select(n => n.Id).ToArray());
        CollectionAssert.AreEquivalent(new[] { "dep", "leaf" }, selection.TransitiveDependencies.Select(n => n.Id).ToArray());
        CollectionAssert.AreEquivalent(new[] { "parent" }, selection.ImpactSet.Select(n => n.Id).ToArray());
        Assert.IsTrue(selection.View.Edges.Contains(new("parent", "root")));
        Assert.IsTrue(selection.View.Edges.Contains(new("root", "dep")));
        Assert.IsTrue(graph.Select("root", includeTransitive: true).View.Nodes.Any(n => n.Id == "leaf"));
        Assert.AreEqual("root", selection.View.SelectedNodeId);
    }

    [TestMethod]
    public void HugeNeighborhood_IsBoundedButQueryResultsRemainComplete()
    {
        var ids = Enumerable.Range(0, 10000).Select(i => $"node{i:D5}").ToArray();
        var nodes = ids.Select(id => (id, Array.Empty<string>())).Append(("root", ids)).Append(("parent", new[] { "root" })).ToArray();
        var selection = GraphQueryService.BuildAssets(Assets(nodes)).Select("root", true, true);
        Assert.HasCount(60, selection.View.Nodes);
        Assert.AreEqual(9942, selection.View.OmittedNodes);
        Assert.HasCount(10000, selection.Dependencies);
        Assert.IsTrue(selection.View.Nodes.Any(n => n.Id == "parent"));
        Assert.IsLessThanOrEqualTo(180, selection.View.Edges.Count);
        var visible = selection.View.Nodes.Select(n => n.Id).ToHashSet();
        Assert.IsTrue(selection.View.Edges.All(e => visible.Contains(e.Source) && visible.Contains(e.Target)));
    }

    [TestMethod]
    public void DenseGraph_HasEdgeLimitAndRetainsRootRelationships()
    {
        var ids = Enumerable.Range(0, 40).Select(i => $"n{i:D2}").ToArray();
        var graph = GraphQueryService.BuildAssets(Assets(ids.Select(id => (id, ids.Where(other => other != id).ToArray())).ToArray()));
        var view = graph.Select(ids[0]).View;
        Assert.HasCount(180, view.Edges);
        Assert.AreEqual(1380, view.OmittedEdges);
        Assert.AreEqual(78, view.Edges.Count(e => e.Source == ids[0] || e.Target == ids[0]));
    }

    [TestMethod]
    public void CodeMode_ReusesEngineAndPreservesDeclarationMetadata()
    {
        var json = JsonSerializer.Serialize(new {
            schemaVersion = 1,
            nodes = new[] { "A", "B", "C" }.Select(id => new { id, name = id, qualifiedName = "Demo." + id, kind = "Class",
                declarations = new[] { new { filePath = "Assets/" + id + ".cs", line = 7 } } }),
            edges = new[] { new { sourceNodeId = "A", targetNodeId = "B", relationship = "Uses" },
                new { sourceNodeId = "B", targetNodeId = "C", relationship = "Uses" } },
            fileEdges = Array.Empty<object>()
        });
        var graph = GraphQueryService.BuildCode(json);
        var selection = graph.Select("B");
        Assert.AreEqual("Assets/B.cs:7", selection.Node.Path);
        Assert.AreEqual("Demo.B", selection.Node.QualifiedName);
        Assert.AreEqual("C", selection.Dependencies.Single().Id);
        Assert.AreEqual("A", selection.Dependents.Single().Id);
        Assert.AreEqual("A", selection.ImpactSet.Single().Id);
        Assert.HasCount(3, graph.Select("A", true).View.Nodes);
    }

    [TestMethod]
    public void InvalidGraph_IsNotPublishedAsAValidSession()
    {
        Assert.Throws<InvalidDataException>(() => GraphQueryService.BuildAssets(Assets(("a", ["missing"]))));
        Assert.IsEmpty(GraphViewModel.Empty.Nodes);
        Assert.IsNull(GraphViewModel.Empty.SelectedNodeId);
    }

    internal static string Assets(params (string Id, string[] Dependencies)[] nodes) => JsonSerializer.Serialize(new {
        items = nodes.Select(n => new { _guid = n.Id, _name = n.Id, _path = "Assets/" + n.Id, _type = "Asset", _dependencies = n.Dependencies })
    });
}

