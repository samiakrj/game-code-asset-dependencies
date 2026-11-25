using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnalysisApi.Unity;
using AnalysisApi.Tests.TestSupport;
using CodeGraphExtractor;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AnalysisApi.Tests;

/// <summary>Checks a real Unity Editor with the disposable fixture from the integration guide.</summary>
[TestClass]
[DoNotParallelize]
public sealed class UnityEditorIntegrationTests
{
    [TestMethod]
    public async Task UnityApiFixture_InstallsExporterAndAnalyzesAnUnconfiguredProject()
    {
        var (fixturePath, editorPath) = ReadFixture();
        using var project = new TestUnityProject(installExporterPackage: false, installEditor: false);
        File.Copy(UnityProjectPaths.GetProjectVersionPath(fixturePath), UnityProjectPaths.GetProjectVersionPath(project.ProjectPath), overwrite: true);
        var manifestPath = Path.Combine(project.ProjectPath, "Packages", "manifest.json");
        var manifest = await File.ReadAllBytesAsync(manifestPath);
        var sources = Directory.GetFiles(Path.Combine(project.ProjectPath, "Assets"))
            .ToDictionary(path => path, File.ReadAllBytes);
        using var api = new WebApplicationFactory<Program>();
        using var client = api.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);
        var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath, editorPath));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<AnalysisApi.Shared.ExtractionResult>())!;
        Assert.IsTrue(File.Exists(Path.Combine(project.ProjectPath, "Packages", UnityProjectAnalyzer.ExporterPackageName, "Editor", "Shared", "UnityBatchExporter.cs")));
        CollectionAssert.AreEqual(manifest, await File.ReadAllBytesAsync(manifestPath));
        foreach (var source in sources) CollectionAssert.AreEqual(source.Value, await File.ReadAllBytesAsync(source.Key));
        var code = JsonSerializer.Deserialize<CodeGraph>(await File.ReadAllTextAsync(result.CodeGraph!.FilePath),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.IsTrue(code.Nodes.Any(node => node.Name == "Consumer"));
        Assert.IsTrue(File.Exists(result.AssetGraph!.FilePath));
        Assert.IsTrue(File.Exists(result.CodeAssetEdges!.FilePath));
    }

    [TestMethod]
    public async Task UnityApiFixture_AnalyzesSavedReferencesInBatchMode()
    {
        var (projectPath, editorPath) = ReadFixture();
        using var api = new WebApplicationFactory<Program>();
        using var client = api.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);
        var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(projectPath, editorPath));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<AnalysisApi.Shared.ExtractionResult>())!;
        var edges = JsonSerializer.Deserialize<CodeAssetEdgeDocument>(await File.ReadAllTextAsync(result.CodeAssetEdges!.FilePath),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.IsTrue(edges.Edges.SelectMany(edge => edge.Sites).Any(site => site.Member == "M:ExtendedAssetLinkFixture.LoadBySavedLabels"
            && site.Kind == "Addressables.LoadAssetsAsync"));
        Assert.IsFalse(new UnityEditorCommandClient().ReadStatus(projectPath).IsConnected);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task UnityApiFixture_AnalyzesWithoutChangingTheEditor(bool reuseOpenEditor)
    {
        var (projectPath, editorPath) = ReadFixture();
        using var api = new WebApplicationFactory<Program>();
        using var client = api.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);
        using var editor = reuseOpenEditor ? StartFixtureEditor(projectPath, editorPath, "PrepareOpenEditor") : null;
        try
        {
            if (editor is not null) await WaitForEditorAsync(projectPath, editor);
            var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(projectPath, editorPath));
            Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
            var result = (await response.Content.ReadFromJsonAsync<AnalysisApi.Shared.ExtractionResult>())!;
            var edges = JsonSerializer.Deserialize<CodeAssetEdgeDocument>(await File.ReadAllTextAsync(result.CodeAssetEdges!.FilePath),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.IsTrue(edges.Edges.Any(edge => edge.Relationship == CodeAssetRelationships.LoadsAsset));
            Assert.IsFalse(edges.Edges.SelectMany(edge => edge.Sites).Any(site => site.Kind.StartsWith("Runtime.", StringComparison.Ordinal)));
            if (editor is not null)
            {
                Assert.IsFalse(editor.HasExited, "The API must leave a user's Editor running.");
                await AssertOriginalSceneUnchangedAsync(projectPath);
            }
        }
        finally { await FinishFixtureEditorAsync(editor); }
    }

    [TestMethod]
    public async Task UnityApiFixture_RejectsUnsavedSceneWithoutDiscardingObjects()
    {
        var (projectPath, editorPath) = ReadFixture();
        using var api = new WebApplicationFactory<Program>();
        using var client = api.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);
        using var editor = StartFixtureEditor(projectPath, editorPath, "PrepareDirtyEditor");
        try
        {
            await WaitForEditorAsync(projectPath, editor);
            var scenePath = Path.Combine(projectPath, "Assets/ExtendedCodeAssetLinks/Data/ApiOriginal.unity");
            var savedScene = await File.ReadAllBytesAsync(scenePath);
            // Reused graphs need no export, so only a rebuild reaches the Editor's unsaved-change check.
            var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(projectPath, editorPath, Rebuild: true));
            Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode, await response.Content.ReadAsStringAsync());
            StringAssert.Contains(await response.Content.ReadAsStringAsync(), "unsaved");
            using var scene = ReadSceneState(projectPath);
            Assert.IsTrue(scene.RootElement.GetProperty("isDirty").GetBoolean());
            Assert.IsTrue(scene.RootElement.GetProperty("objectNames").EnumerateArray().Any(name => name.GetString() == "UnsavedObjectMustSurvive"));
            CollectionAssert.AreEqual(savedScene, await File.ReadAllBytesAsync(scenePath));
        }
        finally { await FinishFixtureEditorAsync(editor); }
    }

    private static (string ProjectPath, string EditorPath) ReadFixture()
    {
        var projectPath = Environment.GetEnvironmentVariable("UNITY_API_FIXTURE_PROJECT_PATH");
        if (string.IsNullOrWhiteSpace(projectPath)) Assert.Inconclusive("Set UNITY_API_FIXTURE_PROJECT_PATH to the disposable extended Unity fixture.");
        var editorPath = Environment.GetEnvironmentVariable("UNITY_API_FIXTURE_EDITOR_PATH")
            ?? new UnityEditorLocator(Microsoft.Extensions.Options.Options.Create(new UnityAnalysisOptions()))
                .FindEditor(UnityProjectPaths.ReadEditorVersion(projectPath))?.ExecutablePath;
        Assert.IsNotNull(editorPath, "Install the fixture's Unity Editor or set UNITY_API_FIXTURE_EDITOR_PATH.");
        return (projectPath, editorPath);
    }

    private static Process StartFixtureEditor(string projectPath, string editorPath, string method)
    {
        var startInfo = new ProcessStartInfo(editorPath) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (var argument in new[] { "-batchmode", "-projectPath", projectPath, "-executeMethod", "ApiBridgeFixtureSetup." + method,
            "-logFile", Path.Combine(projectPath, "api-open-editor-fixture.log") }) startInfo.ArgumentList.Add(argument);
        return Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start fixture Editor.");
    }

    private static async Task WaitForEditorAsync(string projectPath, Process editor)
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(3);
        while (!new UnityEditorCommandClient().ReadStatus(projectPath).IsConnected || !HasFixtureEditorState(projectPath, editor.Id))
        {
            Assert.IsFalse(editor.HasExited, "Fixture Editor exited; check api-open-editor-fixture.log.");
            Assert.IsTrue(DateTimeOffset.UtcNow < deadline, "Fixture Editor did not connect.");
            await Task.Delay(200);
        }
        // The executeMethod setup follows InitializeOnLoad, which publishes the first heartbeat.
        await Task.Delay(1000);
    }

    private static bool HasFixtureEditorState(string projectPath, int processId)
    {
        var path = Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "api-fixture-scene.json");
        if (!File.Exists(path)) return false;
        using var state = ReadSceneState(projectPath);
        return state.RootElement.TryGetProperty("processId", out var value) && value.GetInt32() == processId;
    }

    private static async Task AssertOriginalSceneUnchangedAsync(string projectPath)
    {
        await Task.Delay(700);
        using var state = ReadSceneState(projectPath);
        Assert.AreEqual("Assets/ExtendedCodeAssetLinks/Data/ApiOriginal.unity", state.RootElement.GetProperty("scenePath").GetString());
        Assert.AreEqual("Assets/ExtendedCodeAssetLinks/Data/ApiOriginal.unity", state.RootElement.GetProperty("playModeStartScenePath").GetString());
        Assert.IsFalse(state.RootElement.GetProperty("isDirty").GetBoolean());
    }

    private static JsonDocument ReadSceneState(string projectPath)
    {
        using var stream = new FileStream(Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "api-fixture-scene.json"),
            FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return JsonDocument.Parse(stream);
    }

    private static async Task FinishFixtureEditorAsync(Process? editor)
    {
        if (editor is null || editor.HasExited) return;
        // Only the disposable process this test launched; never an existing developer Editor.
        editor.Kill(entireProcessTree: true);
        await editor.WaitForExitAsync();
    }
}
