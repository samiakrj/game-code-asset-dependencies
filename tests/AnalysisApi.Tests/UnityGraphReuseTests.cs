using System.Net;
using System.Net.Http.Json;
using AnalysisApi.Shared;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;
using CodeGraphExtractor;

namespace AnalysisApi.Tests;

[TestClass]
public sealed class UnityGraphReuseTests
{
    private static readonly GraphFileKind[] AllGraphs = [GraphFileKind.AssetGraph, GraphFileKind.CodeGraph, GraphFileKind.CodeAssetEdges];

    [TestMethod]
    public async Task UnchangedProject_ReusesThePublishedGraphsWithoutUnityOrRoslyn()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var first = await AnalyzeAsync(client, project);

        var second = await AnalyzeAsync(client, project);

        Assert.HasCount(1, api.UnityRunner.Calls);
        Assert.AreEqual(first.SnapshotId, second.SnapshotId);
        CollectionAssert.AreEqual(AllGraphs, second.ReusedGraphs.ToArray());
        Assert.AreEqual(first.CodeGraph, second.CodeGraph);
        Assert.IsFalse(second.Stages.Any(stage => stage.Stage == "unity" || stage.Stage.StartsWith("roslyn.", StringComparison.Ordinal)));
        var info = await GetProjectInfoAsync(client, project);
        Assert.AreEqual(ProjectChanges.None, info.Changes);
        Assert.AreEqual(first.SnapshotId, info.Snapshot!.Id);
    }

    [TestMethod]
    public async Task FileThatUnityDeletes_DoesNotMakeTheNextAnalysisRunUnity()
    {
        using var project = new TestUnityProject();
        var linkFile = Path.Combine(project.ProjectPath, "Assets", "link.xml");
        File.WriteAllText(linkFile, "<linker />");
        using var api = new AnalysisApiFactory(project);
        api.UnityRunner.AfterExport = (_, _) => File.Delete(linkFile);
        using var client = api.CreateClient();
        var first = await AnalyzeAsync(client, project);

        Assert.AreEqual(ProjectChanges.None, (await GetProjectInfoAsync(client, project)).Changes);
        var second = await AnalyzeAsync(client, project);

        Assert.HasCount(1, api.UnityRunner.Calls);
        Assert.AreEqual(first.SnapshotId, second.SnapshotId);
    }

    [TestMethod]
    public async Task EditedCSharpFile_RunsRoslynWithoutUnity()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var first = await AnalyzeAsync(client, project);
        File.WriteAllText(Path.Combine(project.ProjectPath, "Assets", "Consumer.cs"),
            "public class Consumer { private Dependency dependency; } public class Added { }");
        Assert.AreEqual(ProjectChanges.Code, (await GetProjectInfoAsync(client, project)).Changes);

        var second = await AnalyzeAsync(client, project);

        Assert.HasCount(1, api.UnityRunner.Calls);
        CollectionAssert.AreEqual(new[] { GraphFileKind.AssetGraph }, second.ReusedGraphs.ToArray());
        Assert.AreNotEqual(first.SnapshotId, second.SnapshotId);
        Assert.AreEqual(3, second.CodeGraph!.NodeCount);
        Assert.AreEqual(1, second.CodeAssetEdges!.EdgeCount);
        var diff = (await client.GetFromJsonAsync<GraphDiff>(
            $"/api/unity/diff?projectPath={Uri.EscapeDataString(project.ProjectPath)}&kind=CodeGraph"))!;
        Assert.AreEqual(first.SnapshotId, diff.FromSnapshotId);
        Assert.AreEqual(second.SnapshotId, diff.ToSnapshotId);
        CollectionAssert.AreEqual(new[] { "UnityAssembly:Assembly-CSharp::T:Added" }, diff.AddedNodes.ToArray());
        Assert.IsEmpty(diff.RemovedNodes);
        Assert.AreEqual(ProjectChanges.None, (await GetProjectInfoAsync(client, project)).Changes);
    }

    [TestMethod]
    public async Task ReplacedCompilationManifest_IsExportedAgainForACodeChange()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);
        File.AppendAllText(Path.Combine(project.ProjectPath, "Assets", "Consumer.cs"), " ");
        File.AppendAllText(UnityProjectPaths.GetCompilationManifestPath(project.ProjectPath), " ");

        await AnalyzeAsync(client, project);

        Assert.AreEqual(UnityBatchExports.CompilationManifest, api.UnityRunner.Calls[1].Exports);
    }

    [TestMethod]
    public async Task NewAssetFile_RunsUnityAgain()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);
        File.WriteAllText(Path.Combine(project.ProjectPath, "Assets", "Notes.txt"), "new asset");
        Assert.AreEqual(ProjectChanges.Full, (await GetProjectInfoAsync(client, project)).Changes);

        var second = await AnalyzeAsync(client, project);

        Assert.HasCount(2, api.UnityRunner.Calls);
        Assert.AreEqual(UnityBatchExports.All, api.UnityRunner.Calls[1].Exports);
        Assert.IsEmpty(second.ReusedGraphs);
    }

    [TestMethod]
    public async Task Rebuild_RunsUnityForAnUnchangedProject()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);

        var second = await AnalyzeAsync(client, project, rebuild: true);

        Assert.HasCount(2, api.UnityRunner.Calls);
        Assert.IsEmpty(second.ReusedGraphs);
    }

    [TestMethod]
    public async Task Diff_IsNotFoundBeforeASecondGraphSet()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await AnalyzeAsync(client, project);

        using var response = await client.GetAsync($"/api/unity/diff?projectPath={Uri.EscapeDataString(project.ProjectPath)}&kind=AssetGraph");

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static async Task<ExtractionResult> AnalyzeAsync(HttpClient client, TestUnityProject project, bool rebuild = false)
    {
        using var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath, Rebuild: rebuild));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ExtractionResult>())!;
    }

    private static async Task<UnityProjectInfo> GetProjectInfoAsync(HttpClient client, TestUnityProject project) =>
        (await client.GetFromJsonAsync<UnityProjectInfo>($"/api/unity/project?projectPath={Uri.EscapeDataString(project.ProjectPath)}"))!;
}
