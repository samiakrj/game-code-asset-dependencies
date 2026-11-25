using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnalysisApi.Shared;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;
using CodeGraphExtractor;

namespace AnalysisApi.Tests;

[TestClass]
public sealed class UnityExtractionEndpointTests
{
    [TestMethod]
    public async Task AnalyzeUnityProject_GeneratesAllGraphsFromOneUnityLaunch()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath));

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<ExtractionResult>())!;
        Assert.AreEqual(UnityBatchExports.All, api.UnityRunner.Calls.Single().Exports);
        Assert.AreEqual(project.EditorExecutablePath, result.EditorPath);
        Assert.AreEqual(1, result.AssetGraph!.AssetCount);
        Assert.AreEqual(2, result.CodeGraph!.NodeCount);
        Assert.AreEqual(1, result.CodeAssetEdges!.EdgeCount);
        Assert.AreEqual(0, result.CodeAssetEdges.DiagnosticCount);
        Assert.IsTrue(new[] { result.AssetGraph.FilePath, result.CodeGraph.FilePath, result.CodeAssetEdges.FilePath }
            .All(filePath => Path.GetRelativePath(project.DataDirectory, filePath).StartsWith("graphs" + Path.DirectorySeparatorChar)
                && File.Exists(filePath)));
    }

    [TestMethod]
    public async Task StoredGraphs_AreReturnedExactlyAsTheExtractorsWroteThem()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var result = (await (await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath)))
            .Content.ReadFromJsonAsync<ExtractionResult>())!;

        foreach (var (route, filePath) in new[]
        {
            ("asset-graph", result.AssetGraph!.FilePath), ("code-graph", result.CodeGraph!.FilePath), ("code-asset-edges", result.CodeAssetEdges!.FilePath)
        })
        {
            var response = await client.GetAsync($"/api/unity/{route}?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, route);
            Assert.AreEqual("application/json", response.Content.Headers.ContentType?.MediaType);
            CollectionAssert.AreEqual(await File.ReadAllBytesAsync(filePath), await response.Content.ReadAsByteArrayAsync(), route);
        }
        using var edges = JsonDocument.Parse(await client.GetStringAsync(
            $"/api/unity/code-asset-edges?projectPath={Uri.EscapeDataString(project.ProjectPath)}"));
        var edge = edges.RootElement.GetProperty("edges")[0];
        Assert.AreEqual(FakeUnityEditorRunner.PrefabGuid, edge.GetProperty("sourceNodeId").GetString());
        Assert.AreEqual("UnityAssembly:Assembly-CSharp::T:Consumer", edge.GetProperty("targetNodeId").GetString());
        Assert.AreEqual(CodeAssetRelationships.UsesScript, edge.GetProperty("relationship").GetString());
    }

    [TestMethod]
    public async Task GetUnityProjectInfo_ReportsEditorPackageAndGeneratedGraphs()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var infoRoute = $"/api/unity/project?projectPath={Uri.EscapeDataString(project.ProjectPath)}";

        var before = (await client.GetFromJsonAsync<UnityProjectInfo>(infoRoute))!;
        await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath));
        var after = (await client.GetFromJsonAsync<UnityProjectInfo>(infoRoute))!;

        Assert.AreEqual(TestUnityProject.UnityVersion, before.UnityVersion);
        Assert.AreEqual(project.EditorExecutablePath, before.InstalledEditorPath);
        Assert.IsTrue(before.IsExporterPackageInstalled);
        Assert.IsNull(before.AssetGraph);
        Assert.IsNotNull(after.AssetGraph);
        Assert.IsNotNull(after.CodeGraph);
    }

    [TestMethod]
    public async Task ListUnityEditors_FindsEditorsInUnityHubLayout()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var editors = await client.GetFromJsonAsync<UnityEditorInstallation[]>("/api/unity/editors");

        CollectionAssert.AreEqual(new[] { new UnityEditorInstallation(TestUnityProject.UnityVersion, project.EditorExecutablePath!) }, editors);
    }
}
