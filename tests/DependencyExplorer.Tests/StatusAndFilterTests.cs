using System.Text.Json;
using AnalysisApi.Shared;
using AnalysisApi.Unity;
using CodeGraphExtractor;
using DependencyExplorer.Core;

namespace DependencyExplorer.Tests;

[TestClass]
public sealed class StatusAndFilterTests
{
    private static readonly IGraphQueryService Graph = GraphQueryService.BuildAssets(JsonSerializer.Serialize(new
    {
        items = new[]
        {
            Asset("player", "Player", "Assets/Player.prefab", ["mat"]),
            Asset("mat", "Material", "Assets/Player.mat", []),
            Asset("alone", "Alone", "Assets/Alone.asset", []),
            Asset("pkg", "Tool", "Packages/com.example.tool/Tool.asset", []),
        }
    }));

    private static object Asset(string id, string name, string path, string[] dependencies) =>
        new { _guid = id, _name = name, _path = path, _type = "Asset", _dependencies = dependencies };

    private static NodeFilter Filter(string search = "", bool connected = false, HashSet<string>? changed = null, params string[] hidden) =>
        new(search, connected, changed, hidden.ToHashSet(StringComparer.OrdinalIgnoreCase));

    private static string[] Ids(IEnumerable<NodeInfo> nodes) => nodes.Select(n => n.Id).Order().ToArray();

    [TestMethod]
    public void NodeFilter_CombinesSearchConnectionsChangesAndPackages()
    {
        CollectionAssert.AreEqual(new[] { "alone", "mat", "pkg", "player" }, Ids(Filter().Apply(Graph)));
        CollectionAssert.AreEqual(new[] { "player" }, Ids(Filter("PLAYER.prefab").Apply(Graph)), "Search ignores case and reads the path.");
        CollectionAssert.AreEqual(new[] { "mat", "player" }, Ids(Filter(connected: true).Apply(Graph)));
        CollectionAssert.AreEqual(new[] { "alone" }, Ids(Filter(changed: ["alone"]).Apply(Graph)));
        Assert.IsEmpty(Filter(changed: []).Apply(Graph), "An empty change set hides every node.");
        Assert.IsFalse(Filter("", false, null, "COM.EXAMPLE.TOOL").Apply(Graph).Any(n => n.Id == "pkg"));
    }

    [TestMethod]
    public void PackageNames_ComeOnlyFromPackagePaths()
    {
        Assert.AreEqual("com.example.tool", NodeFilter.GetPackageName("Packages/com.example.tool/Tool.asset"));
        Assert.IsNull(NodeFilter.GetPackageName("Assets/Packages/Tool.asset"));
        Assert.IsNull(NodeFilter.GetPackageName("Packages/"));
        CollectionAssert.AreEqual(new[] { "com.example.tool" }, NodeFilter.GetPackages(Graph).ToArray());
    }

    [TestMethod]
    public void GraphChanges_DescribeCountsOnlyChangedGraphs()
    {
        var code = Diff(GraphFileKind.CodeGraph, added: ["T:New"]);
        Assert.AreEqual(" Changes: +1 / −0 code nodes, +0 / −0 code edges.", new GraphChanges("s2", Diff(GraphFileKind.AssetGraph), code, null, null).Describe());
        Assert.AreEqual(" Changes: none.", new GraphChanges("s2", Diff(GraphFileKind.AssetGraph), null, null, null).Describe());
        Assert.AreEqual("", new GraphChanges("s2", null, null, null, null).Describe(), "A first analysis has nothing to compare.");
        Assert.AreEqual(" Changes could not be read: offline", new GraphChanges("s2", null, null, null, "offline").Describe());
    }

    [TestMethod]
    public void ChangesView_ListsAddedNodesInGraphOrderThenOtherModesThenRemoved()
    {
        var changes = new GraphChanges("s2", Diff(GraphFileKind.AssetGraph, added: ["player", "mat"], removed: ["old"]),
            Diff(GraphFileKind.CodeGraph, added: ["T:New"]), null, null);
        var view = ChangesView.Create(changes, GraphMode.CodeAsset, Graph);
        CollectionAssert.AreEqual(new[] { "mat", "player", null, null }, view.Items.Select(item => item.NodeId).ToArray());
        StringAssert.Contains(view.Items[2].Text, "T:New (not in this mode)");
        Assert.AreEqual("− old", view.Items[3].Text);
        Assert.AreEqual("Changes (4)", view.Header);
        StringAssert.StartsWith(view.Summary, "Nodes: +3 / −1 · Edges: not compared");

        Assert.IsEmpty(ChangesView.Create(new GraphChanges("s1", null, null, null, null), GraphMode.Asset, Graph).Items);
        StringAssert.StartsWith(ChangesView.Create(new GraphChanges("s1", null, null, null, "offline"), GraphMode.Asset, Graph).Summary,
            "Could not read the changes: offline");
    }

    [TestMethod]
    public void AnalysisSummary_DescribesTheStageAndTheTimeLeft()
    {
        Assert.AreEqual("Running Unity · 1:02 · about 2 min left", AnalysisSummary.DescribeProgress(new("unity", 62, 61, 0.5)));
        Assert.AreEqual("Reading C# code · 0:09 · about 15 s left", AnalysisSummary.DescribeProgress(new("roslyn.load", 9, 11, 0.4)));
        Assert.AreEqual("Writing graphs · 0:30 · almost done", AnalysisSummary.DescribeProgress(new("write", 30, 0, 0.99)));
        Assert.AreEqual("Analyzing · 0:03", AnalysisSummary.DescribeProgress(new(null, 3, null, null)), "No estimate, no time left.");
    }

    [TestMethod]
    public void AnalysisSummary_GroupsLargeStagesAndListsAllStageTimes()
    {
        var result = Result(10, [], ("unity", 6), ("roslyn.load", 1.5), ("roslyn.codeGraph", 1.5), ("git", 0.05), ("write", 0.5));
        Assert.AreEqual(" (Unity 6.0 s, Roslyn 3.0 s)", AnalysisSummary.DescribeLargestStages(result), "Stages under 10 % are left out.");
        var times = AnalysisSummary.DescribeStageTimes(result)!;
        StringAssert.StartsWith(times, "unity: 6.00 s");
        StringAssert.EndsWith(times, "Total: 10.00 s (stages 9.55 s)");
        Assert.IsNull(AnalysisSummary.DescribeStageTimes(Result(0.1, [])));
        Assert.AreEqual("", AnalysisSummary.DescribeLargestStages(Result(0.1, [], ("git", 0.05))), "Stages under 0.1 s are left out.");
    }

    [TestMethod]
    public void AnalysisSummary_ReportsWhetherANewGraphSetWasPublished()
    {
        Assert.IsTrue(AnalysisSummary.PublishedNewGraphSet(Result(1, [GraphFileKind.AssetGraph])));
        Assert.IsFalse(AnalysisSummary.PublishedNewGraphSet(Result(1, Enum.GetValues<GraphFileKind>())));
        Assert.AreEqual("They are current.", AnalysisSummary.DescribeFreshness(ProjectChanges.None));
    }

    [TestMethod]
    public void AnalysisSummary_DescribesSnapshotCommit()
    {
        var created = new DateTimeOffset(2026, 11, 25, 14, 2, 0, TimeSpan.Zero);
        var snapshot = new GraphSnapshot("s1", null, created, "tool", "2022.3", new GitState("0123456789abcdef", true), null, null, null, null, null);
        Assert.AreEqual($" ({created.ToLocalTime():g}, commit 01234567 with uncommitted changes)", AnalysisSummary.DescribeSnapshot(snapshot));
        Assert.AreEqual($" ({created.ToLocalTime():g})", AnalysisSummary.DescribeSnapshot(snapshot with { Git = null }));
    }

    private static GraphDiff Diff(GraphFileKind kind, string[]? added = null, string[]? removed = null) =>
        new(kind, "s1", "s2", added ?? [], removed ?? [], [], []);

    private static ExtractionResult Result(double seconds, GraphFileKind[] reused, params (string Stage, double Seconds)[] stages) =>
        new("project", "editor", null, null, null, seconds, "s2", reused, stages.Select(s => new StageTiming(s.Stage, s.Seconds)).ToArray());
}
