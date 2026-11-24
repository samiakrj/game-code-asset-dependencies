using System.Net;
using System.Net.Http.Json;
using AnalysisApi.Shared;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;
using Microsoft.Extensions.DependencyInjection;

namespace AnalysisApi.Tests;

[TestClass]
public sealed class UnityResultPublicationTests
{
    [TestMethod]
    public async Task FailedEdgeWrite_KeepsThePreviousGraphSet()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var request = new UnityProjectRequest(project.ProjectPath, Rebuild: true); // The fake Unity output changes without project changes.
        await GenerateGraphsAsync(client, request);
        var previousGraphs = await ReadGraphsAsync(client, project.ProjectPath);
        api.UnityRunner.ExportedPrefabGuid = "fedcba9876543210fedcba9876543210";
        api.UnityRunner.AfterExport = (_, assetPath) =>
            Directory.CreateDirectory(Path.Combine(Path.GetDirectoryName(assetPath!)!, "code-asset-edges.json"));

        using var response = await client.PostAsJsonAsync("/api/unity/analysis", request);

        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        CollectionAssert.AreEqual(previousGraphs, await ReadGraphsAsync(client, project.ProjectPath));
        Assert.HasCount(1, Directory.GetDirectories(Path.Combine(project.DataDirectory, "graphs")));
    }

    [TestMethod]
    public async Task FailedPublication_KeepsThePreviousGraphSet()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var request = new UnityProjectRequest(project.ProjectPath, Rebuild: true); // The fake Unity output changes without project changes.
        await GenerateGraphsAsync(client, request);
        var previousGraphs = await ReadGraphsAsync(client, project.ProjectPath);
        var pointerPath = Path.Combine(project.DataDirectory, "current-graphs.txt");
        var previousPointer = File.ReadAllText(pointerPath);
        File.Delete(pointerPath);
        Directory.CreateDirectory(pointerPath); // Block only publication, after all graph files have been written.
        try
        {
            api.UnityRunner.ExportedPrefabGuid = "fedcba9876543210fedcba9876543210";
            using var response = await client.PostAsJsonAsync("/api/unity/analysis", request);
            Assert.AreEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }
        finally
        {
            Directory.Delete(pointerPath);
            File.WriteAllText(pointerPath, previousPointer);
        }

        CollectionAssert.AreEqual(previousGraphs, await ReadGraphsAsync(client, project.ProjectPath));
        Assert.HasCount(1, Directory.GetDirectories(Path.Combine(project.DataDirectory, "graphs")));
    }

    [TestMethod]
    public async Task GraphDownload_CanFinishAfterALaterPublicationRemovesItsOldDirectory()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var request = new UnityProjectRequest(project.ProjectPath, Rebuild: true); // The fake Unity output changes without project changes.
        var firstResult = await GenerateGraphsAsync(client, request);
        var previousAssetGraph = File.ReadAllText(firstResult.AssetGraph!.FilePath);
        var analyzer = api.Services.GetRequiredService<UnityProjectAnalyzer>();
        using var download = analyzer.OpenGeneratedGraph(project.ProjectPath, GraphFileKind.AssetGraph);
        api.UnityRunner.ExportedPrefabGuid = "fedcba9876543210fedcba9876543210";

        var secondResult = await GenerateGraphsAsync(client, request);
        Assert.IsTrue(Directory.Exists(Path.GetDirectoryName(firstResult.AssetGraph.FilePath)), "The replaced set is kept for comparison.");
        var thirdResult = await GenerateGraphsAsync(client, request);

        using var reader = new StreamReader(download);
        Assert.AreEqual(previousAssetGraph, await reader.ReadToEndAsync());
        Assert.AreNotEqual(previousAssetGraph, File.ReadAllText(thirdResult.AssetGraph!.FilePath));
        Assert.IsFalse(Directory.Exists(Path.GetDirectoryName(firstResult.AssetGraph.FilePath)));
        CollectionAssert.AreEquivalent(new[] { secondResult.SnapshotId, thirdResult.SnapshotId },
            Directory.GetDirectories(Path.Combine(project.DataDirectory, "graphs")).Select(Path.GetFileName).ToArray());
    }

    [TestMethod]
    [DataRow("../outside")]
    [DataRow("0123456789abcdef0123456789abcdef")]
    public async Task CompleteAnalysis_CanRecoverFromAnInvalidPublishedDirectory(string invalidPointer)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var request = new UnityProjectRequest(project.ProjectPath, Rebuild: true); // The fake Unity output changes without project changes.
        await GenerateGraphsAsync(client, request);
        File.WriteAllText(Path.Combine(project.DataDirectory, "current-graphs.txt"), invalidPointer);

        using var invalidGraph = await client.GetAsync($"/api/unity/asset-graph?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, invalidGraph.StatusCode);
        await GenerateGraphsAsync(client, request);

        Assert.HasCount(3, await ReadGraphsAsync(client, project.ProjectPath));
        Assert.HasCount(1, Directory.GetDirectories(Path.Combine(project.DataDirectory, "graphs")));
    }

    [TestMethod]
    public async Task CancelledAfterUnityExport_KeepsThePreviousGraphSet()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var request = new UnityProjectRequest(project.ProjectPath, Rebuild: true); // The fake Unity output changes without project changes.
        await GenerateGraphsAsync(client, request);
        var previousGraphs = await ReadGraphsAsync(client, project.ProjectPath);
        using var cancellation = new CancellationTokenSource();
        api.UnityRunner.ExportedPrefabGuid = "fedcba9876543210fedcba9876543210";
        api.UnityRunner.AfterExport = (_, _) => cancellation.Cancel();
        var analyzer = api.Services.GetRequiredService<UnityProjectAnalyzer>();

        await Assert.ThrowsAsync<OperationCanceledException>(() => analyzer.AnalyzeProjectAsync(request, cancellation.Token));

        CollectionAssert.AreEqual(previousGraphs, await ReadGraphsAsync(client, project.ProjectPath));
    }

    [TestMethod]
    [DataRow("asset-graph")]
    [DataRow("code-graph")]
    public async Task RefreshingOneGraph_InvalidatesItsOldCrossGraphEdges(string route)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var request = new UnityProjectRequest(project.ProjectPath, Rebuild: true); // The fake Unity output changes without project changes.
        await GenerateGraphsAsync(client, request);

        using var response = await client.PostAsJsonAsync($"/api/unity/{route}", request);

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        using var edges = await client.GetAsync($"/api/unity/code-asset-edges?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
        Assert.AreEqual(HttpStatusCode.NotFound, edges.StatusCode);
        foreach (var graphRoute in new[] { "asset-graph", "code-graph" })
        {
            using var graph = await client.GetAsync($"/api/unity/{graphRoute}?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
            Assert.AreEqual(HttpStatusCode.OK, graph.StatusCode);
        }
    }

    private static async Task<ExtractionResult> GenerateGraphsAsync(HttpClient client, UnityProjectRequest request)
    {
        using var response = await client.PostAsJsonAsync("/api/unity/analysis", request);
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<ExtractionResult>())!;
    }

    private static async Task<string[]> ReadGraphsAsync(HttpClient client, string projectPath)
    {
        var graphs = new List<string>();
        foreach (var route in new[] { "asset-graph", "code-graph", "code-asset-edges" })
            graphs.Add(await client.GetStringAsync($"/api/unity/{route}?projectPath={Uri.EscapeDataString(projectPath)}"));
        return graphs.ToArray();
    }
}
