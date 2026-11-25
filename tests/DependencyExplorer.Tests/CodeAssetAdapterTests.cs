using System.Text.Json;
using DependencyExplorer.Core;
using DependencyExplorer.Core.ViewModels;

namespace DependencyExplorer.Tests;

[TestClass]
public sealed class CodeAssetAdapterTests
{
    [TestMethod]
    public void UsesCrossGraphDirectionsAndSharedTraversal()
    {
        var assets = GraphAdapterTests.Assets(("prefab", ["unrelated"]), ("data", []), ("unrelated", []), ("Controller.cs", []));
        var loaded = GraphQueryService.BuildAll(assets, Code("Controller", "DataScript"), Document([
            new("prefab", "Controller", "UsesScript"),
            new("Controller", "data", "ReferencesAsset"),
            new("Controller", "data", "LoadsAsset"),
            new("data", "DataScript", "UsesScript"),
            new("DataScript", "prefab", "ReferencesAsset")
        ]));
        var graph = loaded.CodeAsset;
        var selection = graph.Select("Controller");
        Assert.AreEqual("data", selection.Dependencies.Single().Id);
        Assert.AreEqual("prefab", selection.Dependents.Single().Id);
        CollectionAssert.AreEquivalent(new[] { "data", "DataScript", "prefab" }, Ids(selection.TransitiveDependencies));
        CollectionAssert.AreEquivalent(new[] { "prefab", "DataScript", "data" }, Ids(selection.ImpactSet));
        CollectionAssert.AreEquivalent(new[] {
            ("prefab", "Controller", "UsesScript"),
            ("Controller", "data", "ReferencesAsset"),
            ("Controller", "data", "LoadsAsset")
        }, selection.View.Edges.Select(edge => (edge.Source, edge.Target, edge.Relationship)).ToArray());
        foreach (var edge in selection.View.Edges)
        {
            Assert.IsTrue(edge.IsPotential);
            Assert.AreEqual("Assets/Controller.cs", edge.CodeFilePath);

            Assert.IsNotNull(edge.Sites);
            Assert.HasCount(1, edge.Sites);

            var site = edge.Sites.Single();

            Assert.AreEqual("Resources.Load", site.Kind);
            Assert.AreEqual(8, site.Line);
            Assert.AreEqual(4, site.Column);
            Assert.IsTrue(site.IsPotential);
        }
        Assert.HasCount(3, selection.View.Nodes);
        Assert.HasCount(4, graph.Select("Controller", includeTransitive: true).View.Nodes);
        Assert.HasCount(4, graph.Select("Controller", includeImpact: true).View.Nodes);
        Assert.AreEqual("Code · Class", selection.Node.Kind);
        StringAssert.Contains(selection.Dependencies.Single().ToString(), "[Asset · Asset]");
        Assert.AreEqual("Demo.Controller", selection.Node.QualifiedName);
        Assert.AreEqual("Assets/Controller.cs:7", selection.Node.Path);
        Assert.AreEqual("unrelated", loaded.Asset.Select("prefab").Dependencies.Single().Id);
        Assert.AreEqual("DataScript", loaded.Code.Select("Controller").Dependencies.Single().Id);
        // Script assets repeat their code nodes, so only the asset graph lists them.
        Assert.IsTrue(loaded.Asset.Nodes.Any(n => n.Id == "Controller.cs"));
        Assert.IsFalse(graph.Nodes.Any(n => n.Id == "Controller.cs"));
        CollectionAssert.AreEquivalent(new[] { "prefab", "unrelated" }, loaded.Asset.NodesWithConnections.ToArray());
        CollectionAssert.AreEquivalent(new[] { "prefab", "Controller", "data", "DataScript" }, graph.NodesWithConnections.ToArray());
        Assert.HasCount(1, graph.Diagnostics);
        var diagnostic = graph.Diagnostics.Single();
        Assert.AreEqual("unresolved", diagnostic.Code);
        Assert.AreEqual("Dynamic load key", diagnostic.Message);
    }

    [TestMethod]
    public void InspectorShowsOnlyTheDiagnosticsOfTheSelectedNode()
    {
        var graph = GraphQueryService.BuildAll(GraphAdapterTests.Assets(("data", [])), Code("Controller"), JsonSerializer.Serialize(new {
            schemaVersion = 1,
            edges = Array.Empty<object>(),
            diagnostics = new object[] {
                new { code = "code", message = "m", codeNodeId = "Controller" },
                new { code = "asset", message = "m", assetGuid = "DATA" },
                new { code = "other", message = "m" } }
        })).CodeAsset;
        var inspector = new InspectorViewModel((_, _) => Task.CompletedTask);

        inspector.ShowDiagnostics(graph);
        Assert.HasCount(3, inspector.Diagnostics);
        inspector.ShowNode(graph.Select("Controller"), null, keepTab: false, fromChanges: false);
        Assert.AreEqual("code", inspector.Diagnostics.Single().Code);
        inspector.ShowNode(graph.Select("data"), null, keepTab: false, fromChanges: false);
        Assert.AreEqual("asset", inspector.Diagnostics.Single().Code);
        // A node without diagnostics keeps the tab and shows the empty state.
        inspector.ShowNode(new NodeSelection(new NodeInfo("none", "None", "", "Class"), [], [], [], [], GraphViewModel.Empty), null, false, false);
        Assert.IsTrue(inspector.HasDiagnostics);
        Assert.IsFalse(inspector.HasNodeDiagnostics);
        inspector.Clear(null);
        Assert.HasCount(3, inspector.Diagnostics);
    }

    [TestMethod]
    public void DenseCrossGraphPreservesBothViewLimitsAndCompleteQueries()
    {
        var assets = Enumerable.Range(0, 35).Select(i => $"asset{i:D2}").ToArray();
        var code = Enumerable.Range(0, 35).Select(i => $"code{i:D2}").ToArray();
        var links = assets.SelectMany(asset => code.SelectMany(type => new Link[] {
            new(asset, type, "UsesScript"), new(type, asset, "LoadsAsset")
        })).ToArray();
        var graph = GraphQueryService.BuildAll(GraphAdapterTests.Assets(assets.Select(id => (id, Array.Empty<string>())).ToArray()),
            Code(code), Document(links)).CodeAsset;
        var selection = graph.Select(assets[0], true, true);
        Assert.HasCount(60, selection.View.Nodes);
        Assert.HasCount(180, selection.View.Edges);
        Assert.AreEqual(10, selection.View.OmittedNodes);
        Assert.AreEqual(35 * 25 * 2 - 180, selection.View.OmittedEdges);
        Assert.HasCount(35, selection.Dependencies);
        Assert.HasCount(35, selection.Dependents);
        Assert.HasCount(69, selection.TransitiveDependencies);
        Assert.HasCount(69, selection.ImpactSet);
    }

    [TestMethod]
    public void InvalidCrossGraphCannotProduceAReplacement()
    {
        var assets = GraphAdapterTests.Assets(("prefab", []));
        var code = Code("Controller");
        foreach (var badJson in new[] { Document([new("Controller", "prefab", "UsesScript")]), "{", "{}", """{"schemaVersion":1,"edges":[null],"diagnostics":[]}""" })
        {
            var error = Assert.Throws<InvalidDataException>(() => GraphQueryService.BuildAll(assets, code, badJson));
            StringAssert.Contains(error.Message, "code-asset-edges.json");
        }
    }

    private static string[] Ids(IEnumerable<NodeInfo> nodes) => nodes.Select(node => node.Id).ToArray();

    private static string Code(params string[] ids) => JsonSerializer.Serialize(new {
        schemaVersion = 1,
        nodes = ids.Select(id => new { id, name = id, kind = "Class", qualifiedName = "Demo." + id,
            declarations = new[] { new { filePath = $"Assets/{id}.cs", line = 7 } } }),
        edges = ids.Zip(ids.Skip(1), (source, target) => new { sourceNodeId = source, targetNodeId = target, relationship = "Uses" }),
        fileEdges = Array.Empty<object>()
    });

    private static string Document(Link[] links) => JsonSerializer.Serialize(new {
        schemaVersion = 1,
        edges = links.Select(link => new { sourceNodeId = link.Source, targetNodeId = link.Target,
            relationship = link.Relationship, codeFilePath = "Assets/Controller.cs",
            sites = new[] { new { kind = "Resources.Load", line = 8, column = 4, isPotential = true } } }),
        diagnostics = new[] { new { code = "unresolved", message = "Dynamic load key" } }
    });

    private sealed record Link(string Source, string Target, string Relationship);
}
