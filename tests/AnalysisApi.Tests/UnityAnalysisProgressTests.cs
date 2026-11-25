using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AnalysisApi.Shared;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;
using CodeGraphExtractor;

namespace AnalysisApi.Tests;

[TestClass]
public sealed class UnityAnalysisProgressTests
{
    [TestMethod]
    public void Estimate_AddsThePlannedStagesThatAreLeft()
    {
        var history = new Dictionary<string, double> { ["unity"] = 30, ["roslyn.load"] = 10 };

        var (remaining, fraction) = StageEstimate.Compute(["unity", "roslyn.load"], history, [], "unity", 20, 20);

        Assert.AreEqual(20, remaining);
        Assert.AreEqual(0.5, fraction);
        // A stage that runs longer than its last duration gives no time left, and the bar stops below 100 %.
        Assert.AreEqual((null, 0.99), StageEstimate.Compute(["unity"], history, [], "unity", 90, 90));
        // The later stages do not keep a fixed "time left" while the running stage overruns.
        Assert.AreEqual((null, 0.9), StageEstimate.Compute(["unity", "roslyn.load"], history, [], "unity", 90, 90));
        // A planned stage without a recorded duration gives no estimate.
        Assert.AreEqual((null, null), StageEstimate.Compute(["unity", "write"], history, [], "unity", 1, 1));
    }

    [TestMethod]
    public void WriteHistory_AveragesTheNewDurationWithTheRecordedOne()
    {
        using var project = new TestUnityProject();
        Directory.CreateDirectory(UnityProjectPaths.GetDataDirectory(project.ProjectPath));

        StageEstimate.WriteHistory(project.ProjectPath, StageEstimate.ReadHistory(project.ProjectPath), [new("unity", 10)]);
        StageEstimate.WriteHistory(project.ProjectPath, StageEstimate.ReadHistory(project.ProjectPath), [new("unity", 30)]);

        Assert.AreEqual(20, StageEstimate.ReadHistory(project.ProjectPath)["unity"]);
    }

    [TestMethod]
    public async Task Progress_ReportsTheRunningStageAndUsesTheRecordedDurations()
    {
        using var project = new TestUnityProject();
        using var api = new AnalysisApiFactory(project);
        using var client = api.CreateClient();
        Assert.AreEqual(HttpStatusCode.NoContent, (await GetProgressAsync(client, project)).StatusCode);

        // The first analysis has no recorded durations, so it has no estimate.
        var first = await RunGatedAsync(client, api, project);
        Assert.AreEqual("unity", first.Stage);
        Assert.IsNull(first.RemainingSeconds);

        // A stage that overruns its recorded duration has no estimate. Record long stages, so the gated stage does not overrun.
        var history = StageEstimate.ReadHistory(project.ProjectPath).ToDictionary(stage => stage.Key, _ => 3600.0);
        File.WriteAllText(Path.Combine(UnityProjectPaths.GetDataDirectory(project.ProjectPath), "stage-times.json"), JsonSerializer.Serialize(history));
        var second = await RunGatedAsync(client, api, project);
        Assert.AreEqual("unity", second.Stage);
        Assert.IsNotNull(second.RemainingSeconds);
        Assert.IsTrue(second.Fraction is >= 0 and < 1, $"Fraction {second.Fraction}");
        Assert.AreEqual(HttpStatusCode.NoContent, (await GetProgressAsync(client, project)).StatusCode);
    }

    // Holds a rebuild in the Unity stage, reads the progress, then lets the rebuild finish.
    private static async Task<AnalysisProgress> RunGatedAsync(HttpClient client, AnalysisApiFactory api, TestUnityProject project)
    {
        var gate = new TaskCompletionSource();
        api.UnityRunner.ExportGate = gate.Task;
        var analysis = client.PostAsJsonAsync("/api/unity/analysis", new UnityProjectRequest(project.ProjectPath, Rebuild: true));
        AnalysisProgress? progress = null;
        for (var attempt = 0; attempt < 200 && progress?.Stage != "unity"; attempt++)
        {
            using var response = await GetProgressAsync(client, project);
            if (response.StatusCode == HttpStatusCode.OK) progress = await response.Content.ReadFromJsonAsync<AnalysisProgress>();
            else await Task.Delay(25);
        }
        gate.SetResult();
        using var result = await analysis;
        Assert.AreEqual(HttpStatusCode.OK, result.StatusCode, await result.Content.ReadAsStringAsync());
        return progress ?? throw new AssertFailedException("The progress route did not report the running analysis.");
    }

    private static Task<HttpResponseMessage> GetProgressAsync(HttpClient client, TestUnityProject project) =>
        client.GetAsync($"/api/unity/analysis/progress?projectPath={Uri.EscapeDataString(project.ProjectPath)}");
}
