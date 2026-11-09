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
    public async Task ExtractUnityAssetGraph_RunsOnlyTheAssetScan()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var response = await client.PostAsJsonAsync("/api/unity/asset-graph", new UnityProjectRequest(project.ProjectPath));
        var result = (await response.Content.ReadFromJsonAsync<ExtractionResult>())!;

        Assert.AreEqual(UnityBatchExports.AssetGraph, api.UnityRunner.Calls.Single().Exports);
        // Graphs a call did not generate are explicit nulls, as the OpenAPI schema requires.
        StringAssert.Contains(await response.Content.ReadAsStringAsync(), "\"codeGraph\":null");
        Assert.AreEqual(1, result.AssetGraph!.AssetCount);
        Assert.IsNull(result.CodeGraph);
        Assert.IsNull(result.CodeAssetEdges);
        var codeGraphResponse = await client.GetAsync($"/api/unity/code-graph?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
        Assert.AreEqual(HttpStatusCode.NotFound, codeGraphResponse.StatusCode);
    }

    [TestMethod]
    public async Task ExtractUnityCodeGraph_RefreshesOnlyTheCompilationManifest()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();

        var result = (await (await client.PostAsJsonAsync("/api/unity/code-graph", new UnityProjectRequest(project.ProjectPath)))
            .Content.ReadFromJsonAsync<ExtractionResult>())!;

        Assert.AreEqual(UnityBatchExports.CompilationManifest, api.UnityRunner.Calls.Single().Exports);
        Assert.AreEqual(2, result.CodeGraph!.NodeCount);
        Assert.AreEqual(1, result.CodeGraph.EdgeCount);
        Assert.IsNull(result.AssetGraph);
    }

    [TestMethod]
    public async Task ExtractUnityCodeAssetEdges_LinksTheStoredAssetGraphAndRewritesTheCodeGraph()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var request = new UnityProjectRequest(project.ProjectPath);

        var missingAssetGraph = await client.PostAsJsonAsync("/api/unity/code-asset-edges", request);
        Assert.AreEqual(HttpStatusCode.Conflict, missingAssetGraph.StatusCode);
        Assert.IsEmpty(api.UnityRunner.Calls);

        var assetGraph = (await (await client.PostAsJsonAsync("/api/unity/asset-graph", request)).Content.ReadFromJsonAsync<ExtractionResult>())!;
        var result = (await (await client.PostAsJsonAsync("/api/unity/code-asset-edges", request)).Content.ReadFromJsonAsync<ExtractionResult>())!;

        var edgeExport = api.UnityRunner.Calls[^1];
        Assert.AreEqual(UnityBatchExports.CompilationManifest | UnityBatchExports.CodeAssetReferences, edgeExport.Exports);
        Assert.IsNotNull(assetGraph.AssetGraph);
        Assert.AreEqual(Path.GetDirectoryName(result.CodeGraph!.FilePath), Path.GetDirectoryName(edgeExport.AssetGraphPath));
        Assert.AreEqual(1, result.CodeAssetEdges!.EdgeCount);
        Assert.IsNotNull(result.CodeGraph);
        Assert.IsNull(result.AssetGraph);
    }

    [TestMethod]
    public async Task GetUnityProjectInfo_ReportsEditorPackageAndGeneratedGraphs()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var infoRoute = $"/api/unity/project?projectPath={Uri.EscapeDataString(project.ProjectPath)}";

        var before = (await client.GetFromJsonAsync<UnityProjectInfo>(infoRoute))!;
        await client.PostAsJsonAsync("/api/unity/asset-graph", new UnityProjectRequest(project.ProjectPath));
        var after = (await client.GetFromJsonAsync<UnityProjectInfo>(infoRoute))!;

        Assert.AreEqual(TestUnityProject.UnityVersion, before.UnityVersion);
        Assert.AreEqual(project.EditorExecutablePath, before.InstalledEditorPath);
        Assert.IsTrue(before.IsExporterPackageInstalled);
        Assert.IsNull(before.AssetGraph);
        Assert.IsNotNull(after.AssetGraph);
        Assert.IsNull(after.CodeGraph);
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
