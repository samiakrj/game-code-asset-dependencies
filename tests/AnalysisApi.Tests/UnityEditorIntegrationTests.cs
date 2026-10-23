using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnalysisApi.Unity;
using CodeGraphExtractor;
using Microsoft.AspNetCore.Mvc.Testing;

namespace AnalysisApi.Tests;

/// <summary>Opt-in real Editor tests; use the disposable fixture described in the integration guide.</summary>
[TestClass]
[DoNotParallelize]
public sealed class UnityEditorIntegrationTests
{
    [TestMethod]
    public async Task UnityApiFixture_AnalyzesConfiguredAndRuntimeValuesInOneRequest()
    {
        var (projectPath, editorPath) = ReadFixture();
        using var api = new WebApplicationFactory<Program>();
        using var client = api.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);
        var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(projectPath, editorPath,
            new UnityRuntimeCaptureOptions("Assets/ExtendedCodeAssetLinks/Data/RuntimeCapture.unity", 3)));
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<AnalysisApi.Shared.ExtractionResult>())!;
        var edges = JsonSerializer.Deserialize<CodeAssetEdgeDocument>(await File.ReadAllTextAsync(result.CodeAssetEdges!.FilePath),
            new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.IsGreaterThanOrEqualTo(4, edges.Edges.SelectMany(edge => edge.Sites).Count(site => site.Kind.StartsWith("Runtime.", StringComparison.Ordinal)));
        Assert.IsTrue(edges.Edges.SelectMany(edge => edge.Sites).Any(site => site.Member == "M:ExtendedAssetLinkFixture.LoadBySavedLabels"
            && site.Kind == "Addressables.LoadAssetsAsync"));
        Assert.IsFalse(new UnityEditorCommandClient().ReadStatus(projectPath).IsConnected);
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task UnityApiFixture_CapturesLoadsAndRestoresTheEditor(bool reuseOpenEditor)
    {
        var (projectPath, editorPath) = ReadFixture();
        using var api = new WebApplicationFactory<Program>();
        using var client = api.CreateClient();
        client.Timeout = TimeSpan.FromMinutes(5);
        using var editor = reuseOpenEditor ? StartFixtureEditor(projectPath, editorPath, "PrepareOpenEditor") : null;
        try
        {
            if (editor is not null) await WaitForEditorAsync(projectPath, editor);
            var startResponse = await client.PostAsJsonAsync("/api/unity/runtime-capture/start", new UnityRuntimeCaptureRequest(
                projectPath, editorPath, "Assets/ExtendedCodeAssetLinks/Data/RuntimeCapture.unity", 3));
            Assert.AreEqual(HttpStatusCode.OK, startResponse.StatusCode, await startResponse.Content.ReadAsStringAsync());
            await WaitForCaptureCompletionAsync(client, projectPath);
            var stopResponse = await client.PostAsJsonAsync("/api/unity/runtime-capture/stop", new UnityProjectRequest(projectPath, editorPath));
            Assert.AreEqual(HttpStatusCode.OK, stopResponse.StatusCode, await stopResponse.Content.ReadAsStringAsync());
            var result = (await stopResponse.Content.ReadFromJsonAsync<UnityRuntimeCaptureResult>())!;
            Assert.AreEqual("completed", result.Capture.CaptureState, result.Capture.Error);
            Assert.AreEqual(reuseOpenEditor, result.Capture.IsConnected);
            Assert.AreEqual(!reuseOpenEditor, result.Capture.IsApiOwnedEditor);
            Assert.IsGreaterThanOrEqualTo(4, result.Capture.ObservedReferenceCount);
            var edges = JsonSerializer.Deserialize<CodeAssetEdgeDocument>(await File.ReadAllTextAsync(result.Graphs.CodeAssetEdges!.FilePath),
                new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.IsFalse(edges.Diagnostics.Any(diagnostic => diagnostic.Code == "StaleRuntimeCapture"));
            Assert.IsGreaterThanOrEqualTo(4, edges.Edges.SelectMany(edge => edge.Sites).Count(site => site.Kind.StartsWith("Runtime.", StringComparison.Ordinal)));
            if (editor is not null)
            {
                Assert.IsFalse(editor.HasExited, "The API must leave a user's Editor running.");
                await AssertOriginalSceneRestoredAsync(projectPath);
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
            var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(projectPath, editorPath));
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

    private static async Task WaitForCaptureCompletionAsync(HttpClient client, string projectPath)
    {
        var deadline = DateTimeOffset.UtcNow.AddMinutes(2);
        while (DateTimeOffset.UtcNow < deadline)
        {
            var status = (await client.GetFromJsonAsync<UnityEditorStatus>($"/api/unity/runtime-capture?projectPath={Uri.EscapeDataString(projectPath)}"))!;
            if (status.CaptureState == "completed") return;
            Assert.IsFalse(status.CaptureState is "failed" or "disconnected", status.Error ?? status.CaptureState);
            await Task.Delay(200);
        }
        Assert.Fail("Capture did not stop at its duration limit.");
    }

    private static async Task AssertOriginalSceneRestoredAsync(string projectPath)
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
