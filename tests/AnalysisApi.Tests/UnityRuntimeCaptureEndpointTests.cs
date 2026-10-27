using System.Net;
using System.Net.Http.Json;
using AnalysisApi.Shared;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;
using CodeGraphExtractor;
using Microsoft.Extensions.DependencyInjection;

namespace AnalysisApi.Tests;

[TestClass]
public sealed class UnityRuntimeCaptureEndpointTests
{
    [TestMethod]
    [DataRow(400)]
    [DataRow(409)]
    public async Task StartCapture_RejectedByEditor_PreservesPublishedGraphs(int rejectionStatus)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var analysisResponse = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath));
        analysisResponse.EnsureSuccessStatusCode();
        var originalGraphs = (await analysisResponse.Content.ReadFromJsonAsync<ExtractionResult>())!;
        var pointerPath = Path.Combine(project.DataDirectory, "current-graphs.txt");
        var originalGeneration = File.ReadAllText(pointerPath);
        var originalAssetGraph = File.ReadAllText(originalGraphs.AssetGraph!.FilePath);
        api.UnityRunner.ExportedPrefabGuid = "fedcba9876543210fedcba9876543210";
        api.UnityRunner.AfterEditorCommand = command =>
        {
            if (command.Action == "startCapture")
                throw new ApiProblemException(rejectionStatus, "Capture rejected.", "Fixture rejected the capture scene or Resources override.");
        };

        var response = await client.PostAsJsonAsync("/api/unity/runtime-capture/start",
            new UnityRuntimeCaptureRequest(project.ProjectPath, ScenePath: "Assets/Missing.unity"));

        Assert.AreEqual((HttpStatusCode)rejectionStatus, response.StatusCode);
        Assert.AreEqual(originalGeneration, File.ReadAllText(pointerPath));
        Assert.AreEqual(originalAssetGraph, File.ReadAllText(originalGraphs.AssetGraph.FilePath));
        Assert.IsTrue(File.Exists(originalGraphs.CodeGraph!.FilePath));
        Assert.IsTrue(File.Exists(originalGraphs.CodeAssetEdges!.FilePath));
        Assert.HasCount(1, Directory.GetDirectories(Path.Combine(project.DataDirectory, "graphs")));
        Assert.IsFalse(api.UnityRunner.EditorStatus.IsCapturing);
        Assert.IsFalse(api.UnityRunner.EditorStatus.IsConnected);
    }

    [TestMethod]
    public async Task StopCapture_WhenEditorCannotClose_PreservesPublishedGraphs()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var response = await client.PostAsJsonAsync("/api/unity/runtime-capture/start", new UnityRuntimeCaptureRequest(project.ProjectPath));
        response.EnsureSuccessStatusCode();
        var pointerPath = Path.Combine(project.DataDirectory, "current-graphs.txt");
        var originalGeneration = File.ReadAllText(pointerPath);
        var originalGraphPaths = Directory.GetFiles(Path.Combine(project.DataDirectory, "graphs", originalGeneration));
        api.UnityRunner.AfterEditorCommand = command =>
        {
            if (command.Action == "close") throw new ApiProblemException(409, "Editor cannot close.", "The Editor has unsaved changes.");
        };

        var stopResponse = await client.PostAsJsonAsync("/api/unity/runtime-capture/stop", new UnityProjectRequest(project.ProjectPath));

        Assert.AreEqual(HttpStatusCode.Conflict, stopResponse.StatusCode);
        Assert.AreEqual(originalGeneration, File.ReadAllText(pointerPath));
        Assert.IsTrue(originalGraphPaths.All(File.Exists));
        Assert.HasCount(1, Directory.GetDirectories(Path.Combine(project.DataDirectory, "graphs")));
        Assert.IsFalse(api.UnityRunner.EditorStatus.IsCapturing);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task CaptureRequest_CancellationPreservesGraphsAndStopsTheSession(bool captureInOneRequest)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath));
        var pointerPath = Path.Combine(project.DataDirectory, "current-graphs.txt");
        var originalGeneration = File.ReadAllText(pointerPath);
        using var cancellation = new CancellationTokenSource();
        api.UnityRunner.AfterEditorCommand = command => { if (command.Action == "startCapture") cancellation.Cancel(); };
        var analyzer = api.Services.GetRequiredService<UnityProjectAnalyzer>();
        Func<Task> captureRequest = captureInOneRequest
            ? () => analyzer.AnalyzeProjectAsync(new UnityProjectRequest(project.ProjectPath, RuntimeCapture: new()), cancellation.Token)
            : () => analyzer.StartRuntimeCaptureAsync(new UnityRuntimeCaptureRequest(project.ProjectPath), cancellation.Token);
        await Assert.ThrowsAsync<OperationCanceledException>(captureRequest);
        Assert.AreEqual(originalGeneration, File.ReadAllText(pointerPath));
        Assert.IsTrue(api.UnityRunner.EditorCommands.Any(command => command.Action == "stopCapture"));
        Assert.IsFalse(api.UnityRunner.EditorStatus.IsCapturing);
        Assert.IsFalse(api.UnityRunner.EditorStatus.IsConnected);
    }

    [TestMethod]
    [DataRow("failed")]
    [DataRow("disconnected")]
    [DataRow("idle")]
    public async Task StopCapture_WithoutSuccessfulCompletion_PreservesGraphsAndClosesTheOwnedEditor(string captureState)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var startResponse = await client.PostAsJsonAsync("/api/unity/runtime-capture/start", new UnityRuntimeCaptureRequest(project.ProjectPath));
        startResponse.EnsureSuccessStatusCode();
        var pointerPath = Path.Combine(project.DataDirectory, "current-graphs.txt");
        var originalGeneration = File.ReadAllText(pointerPath);
        var exportCount = api.UnityRunner.Calls.Count;
        var capture = api.UnityRunner.EditorStatus with
        {
            IsConnected = captureState != "disconnected", IsPlaying = false, IsCapturing = false,
            CaptureState = captureState, Error = "Fixture capture did not complete."
        };
        api.UnityRunner.EditorStatus = capture;
        api.UnityRunner.AfterEditorCommand = command =>
        {
            if (command.Action == "stopCapture") api.UnityRunner.EditorStatus = capture;
        };

        var response = await client.PostAsJsonAsync("/api/unity/runtime-capture/stop", new UnityProjectRequest(project.ProjectPath));

        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        StringAssert.Contains(await response.Content.ReadAsStringAsync(), capture.Error);
        Assert.AreEqual(originalGeneration, File.ReadAllText(pointerPath));
        Assert.HasCount(exportCount, api.UnityRunner.Calls);
        Assert.HasCount(1, Directory.GetDirectories(Path.Combine(project.DataDirectory, "graphs")));
        Assert.IsFalse(api.UnityRunner.EditorStatus.IsConnected);
    }

    [TestMethod]
    public async Task AnalyzeWithRuntimeCapture_PublishesOnceAfterCaptureAndProvidesProgress()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var projectRequest = new UnityProjectRequest(project.ProjectPath);
        await client.PostAsJsonAsync("/api/unity/analysis", projectRequest);
        var publishedPointer = Path.Combine(project.DataDirectory, "current-graphs.txt");
        var originalGeneration = File.ReadAllText(publishedPointer);
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        api.UnityRunner.AfterEditorCommand = command => { if (command.Action == "startCapture") started.SetResult(); };
        var analysisTask = client.PostAsJsonAsync("/api/unity/analysis", projectRequest with { RuntimeCapture = new("Assets/Gameplay.unity", 1) });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.AreEqual(originalGeneration, File.ReadAllText(publishedPointer));
        var status = (await client.GetFromJsonAsync<UnityEditorStatus>($"/api/unity/runtime-capture?projectPath={Uri.EscapeDataString(project.ProjectPath)}"))!;
        Assert.IsTrue(status.IsCapturing);
        Assert.IsFalse(string.IsNullOrEmpty(status.CaptureId));
        api.UnityRunner.EditorStatus = api.UnityRunner.EditorStatus with { IsCapturing = false, IsPlaying = false, CaptureState = "completed" };
        var response = await analysisTask;
        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode, await response.Content.ReadAsStringAsync());
        var result = (await response.Content.ReadFromJsonAsync<AnalysisApi.Shared.ExtractionResult>())!;
        Assert.IsNotNull(result.AssetGraph);
        Assert.IsNotNull(result.CodeAssetEdges);
        Assert.AreNotEqual(originalGeneration, File.ReadAllText(publishedPointer));
        Assert.IsTrue(api.UnityRunner.EditorCommands.Any(command => command.Action == "close"));
    }

    [TestMethod]
    public async Task AnalyzeWithFailedCapture_KeepsPreviousGraphsAndFinishesTheEditorSession()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath));
        var pointerPath = Path.Combine(project.DataDirectory, "current-graphs.txt");
        var originalGeneration = File.ReadAllText(pointerPath);
        api.UnityRunner.AfterEditorCommand = command =>
        {
            if (command.Action == "startCapture") api.UnityRunner.EditorStatus = api.UnityRunner.EditorStatus with
                { IsCapturing = false, IsPlaying = false, CaptureState = "failed", Error = "Fixture capture failed." };
        };
        var response = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath, RuntimeCapture: new()));
        Assert.AreEqual(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        StringAssert.Contains(await response.Content.ReadAsStringAsync(), "Fixture capture failed.");
        Assert.AreEqual(originalGeneration, File.ReadAllText(pointerPath));
        Assert.IsTrue(api.UnityRunner.EditorCommands.Any(command => command.Action == "stopCapture"));
        Assert.IsTrue(api.UnityRunner.EditorCommands.Any(command => command.Action == "close"));
    }

    [TestMethod]
    [DataRow(false, "Assets/Gameplay.unity")]
    [DataRow(true, "Assets/Gameplay.unity")]
    [DataRow(true, "Packages/com.example.game/Gameplay.unity")]
    public async Task StartAndStopCapture_RefreshGraphsAndCloseOnlyAnApiOwnedEditor(bool editorAlreadyOpen, string scenePath)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        api.UnityRunner.EditorStatus = api.UnityRunner.EditorStatus with { IsConnected = editorAlreadyOpen };

        var startResponse = await client.PostAsJsonAsync("/api/unity/runtime-capture/start",
            new UnityRuntimeCaptureRequest(project.ProjectPath, ScenePath: scenePath, MaxDurationSeconds: 15));
        Assert.AreEqual(HttpStatusCode.OK, startResponse.StatusCode, await startResponse.Content.ReadAsStringAsync());
        var start = (await startResponse.Content.ReadFromJsonAsync<UnityRuntimeCaptureResult>())!;
        Assert.IsTrue(start.Capture.IsCapturing);
        Assert.AreEqual(UnityBatchExports.All, api.UnityRunner.Calls.Single().Exports);
        var captureCommand = api.UnityRunner.EditorCommands.Single(command => command.Action == "startCapture");
        Assert.AreEqual(start.Graphs.AssetGraph!.FilePath, captureCommand.AssetGraphPath);
        Assert.AreEqual(scenePath, captureCommand.ScenePath);
        Assert.AreEqual(15, captureCommand.MaxDurationSeconds);

        var conflict = await client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath));
        Assert.AreEqual(HttpStatusCode.Conflict, conflict.StatusCode);
        var status = (await client.GetFromJsonAsync<UnityEditorStatus>($"/api/unity/runtime-capture?projectPath={Uri.EscapeDataString(project.ProjectPath)}"))!;
        Assert.IsTrue(status.IsPlaying);

        var stopResponse = await client.PostAsJsonAsync("/api/unity/runtime-capture/stop", new UnityProjectRequest(project.ProjectPath));
        Assert.AreEqual(HttpStatusCode.OK, stopResponse.StatusCode, await stopResponse.Content.ReadAsStringAsync());
        var stop = (await stopResponse.Content.ReadFromJsonAsync<UnityRuntimeCaptureResult>())!;
        Assert.AreEqual("completed", stop.Capture.CaptureState);
        Assert.AreEqual(editorAlreadyOpen, stop.Capture.IsConnected);
        Assert.AreEqual(!editorAlreadyOpen, api.UnityRunner.EditorCommands.Any(command => command.Action == "close"));
        Assert.AreEqual(UnityBatchExports.CompilationManifest | UnityBatchExports.CodeAssetReferences, api.UnityRunner.Calls.Last().Exports);
        Assert.IsNotNull(stop.Graphs.CodeAssetEdges);
    }

    [TestMethod]
    [DataRow("Assets/../Outside.unity", 60)]
    [DataRow("Packages/../Outside.unity", 60)]
    [DataRow("Assets/Gameplay.unity", 0)]
    [DataRow("Assets/Gameplay.unity", 3601)]
    public async Task StartCapture_RejectsInvalidRequestsBeforeLaunchingUnity(string scenePath, int duration)
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        var response = await client.PostAsJsonAsync("/api/unity/runtime-capture/start",
            new UnityRuntimeCaptureRequest(project.ProjectPath, ScenePath: scenePath, MaxDurationSeconds: duration));
        Assert.AreEqual(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.IsEmpty(api.UnityRunner.EditorCommands);
        Assert.IsEmpty(api.UnityRunner.Calls);
    }

    [TestMethod]
    public async Task StartCapture_RejectsAnAlreadyPlayingEditor()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        api.UnityRunner.EditorStatus = api.UnityRunner.EditorStatus with { IsConnected = true, IsPlaying = true };
        var response = await client.PostAsJsonAsync("/api/unity/runtime-capture/start", new UnityRuntimeCaptureRequest(project.ProjectPath));
        Assert.AreEqual(HttpStatusCode.Conflict, response.StatusCode);
        Assert.IsEmpty(api.UnityRunner.EditorCommands);
    }
}
