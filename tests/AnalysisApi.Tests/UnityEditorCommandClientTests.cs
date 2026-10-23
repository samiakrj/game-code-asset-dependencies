using System.Text.Json;
using AnalysisApi.Shared;
using AnalysisApi.Tests.TestSupport;
using AnalysisApi.Unity;

namespace AnalysisApi.Tests;

[TestClass]
public sealed class UnityEditorCommandClientTests
{
    [TestMethod]
    [DataRow(200)]
    [DataRow(409)]
    public async Task SendCommand_UsesTheOpenEditorSessionAndPropagatesItsResponse(int statusCode)
    {
        using var project = new TestUnityProject();
        var directory = WriteConnectedEditor(project);
        var client = new UnityEditorCommandClient();
        var commandTask = client.SendCommandAsync(project.ProjectPath, project.EditorExecutablePath!, new UnityEditorCommand("status"), CancellationToken.None);
        var requestPath = await WaitForRequestAsync(directory);
        using var request = JsonDocument.Parse(File.ReadAllText(requestPath));
        Assert.AreEqual("test-session", request.RootElement.GetProperty("sessionId").GetString());
        Assert.AreEqual("status", request.RootElement.GetProperty("action").GetString());
        WriteResponse(requestPath, statusCode);
        if (statusCode == 200) Assert.IsTrue((await commandTask).IsConnected);
        else
        {
            var exception = await Assert.ThrowsAsync<ApiProblemException>(() => commandTask);
            Assert.AreEqual(409, exception.StatusCode);
            StringAssert.Contains(exception.Message, "Unsaved scene");
        }
        Assert.HasCount(1, Directory.GetFiles(directory));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task QueuedCommand_IsWithdrawnOnExpiryOrCancellation(bool cancel)
    {
        using var project = new TestUnityProject();
        var directory = WriteConnectedEditor(project);
        var clock = new ManualTimeProvider();
        using var cancellation = new CancellationTokenSource();
        var commandTask = new UnityEditorCommandClient(clock).SendCommandAsync(project.ProjectPath, project.EditorExecutablePath!,
            new UnityEditorCommand("export"), cancellation.Token);
        await WaitForRequestAsync(directory);
        if (cancel) cancellation.Cancel();
        else clock.Advance(TimeSpan.FromMinutes(11));

        if (cancel) await Assert.ThrowsAsync<OperationCanceledException>(() => commandTask.WaitAsync(TimeSpan.FromSeconds(5)));
        else
        {
            var exception = await Assert.ThrowsAsync<ApiProblemException>(() => commandTask.WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.AreEqual(409, exception.StatusCode);
        }
        Assert.HasCount(1, Directory.GetFiles(directory));
    }

    [TestMethod]
    [DataRow(false, true)]
    [DataRow(true, false)]
    [DataRow(true, true)]
    public async Task ClaimedCommand_WaitsForCompletionAcrossExpiryAndCancellation(bool expire, bool cancel)
    {
        using var project = new TestUnityProject();
        var directory = WriteConnectedEditor(project);
        var clock = new ManualTimeProvider();
        using var cancellation = new CancellationTokenSource();
        var commandTask = new UnityEditorCommandClient(clock).SendCommandAsync(project.ProjectPath, project.EditorExecutablePath!,
            new UnityEditorCommand("export"), cancellation.Token);
        var requestPath = await WaitForRequestAsync(directory);
        var activePath = Path.ChangeExtension(requestPath, ".active");
        File.Move(requestPath, activePath);
        if (expire) clock.Advance(TimeSpan.FromMinutes(11));
        if (cancel) cancellation.Cancel();

        await Task.Delay(250);
        Assert.IsFalse(commandTask.IsCompleted, "Expiry cannot release staging files while Unity still owns the command.");
        WriteResponse(requestPath, 200);
        File.Delete(activePath);

        if (cancel) await Assert.ThrowsAsync<OperationCanceledException>(() => commandTask.WaitAsync(TimeSpan.FromSeconds(5)));
        else Assert.IsTrue((await commandTask.WaitAsync(TimeSpan.FromSeconds(5))).IsConnected);
        Assert.HasCount(1, Directory.GetFiles(directory));
    }

    [TestMethod]
    public async Task EditorClaimAtTheExpiryCheck_CannotBeAbandoned()
    {
        using var project = new TestUnityProject();
        var directory = WriteConnectedEditor(project);
        var clock = new ManualTimeProvider();
        var commandTask = new UnityEditorCommandClient(clock).SendCommandAsync(project.ProjectPath, project.EditorExecutablePath!,
            new UnityEditorCommand("export"), CancellationToken.None);
        var requestPath = await WaitForRequestAsync(directory);
        var activePath = Path.ChangeExtension(requestPath, ".active");
        clock.BeforeNextRead = () =>
        {
            clock.Advance(TimeSpan.FromMinutes(11));
            File.Move(requestPath, activePath);
        };

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!File.Exists(activePath)) await Task.Delay(20, timeout.Token);
        await Task.Delay(250);
        Assert.IsFalse(commandTask.IsCompleted);
        WriteResponse(requestPath, 200);
        File.Delete(activePath);

        Assert.IsTrue((await commandTask.WaitAsync(TimeSpan.FromSeconds(5))).IsConnected);
        Assert.HasCount(1, Directory.GetFiles(directory));
    }

    [TestMethod]
    public void ReadStatus_PreservesTheConnectionDuringLongReloadsAndRejectsReusedProcessIds()
    {
        using var project = new TestUnityProject();
        using var currentProcess = System.Diagnostics.Process.GetCurrentProcess();
        WriteConnectedEditor(project, new DateTimeOffset(currentProcess.StartTime.ToUniversalTime()));
        Assert.IsTrue(new UnityEditorCommandClient().ReadStatus(project.ProjectPath.Replace('\\', '/')).IsConnected);
        WriteConnectedEditor(project, DateTimeOffset.UnixEpoch);
        Assert.IsFalse(new UnityEditorCommandClient().ReadStatus(project.ProjectPath).IsConnected);
    }

    private static string WriteConnectedEditor(TestUnityProject project, DateTimeOffset? heartbeat = null)
    {
        var directory = Path.Combine(project.DataDirectory, "editor-bridge");
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "status.json"), JsonSerializer.Serialize(new
        {
            protocolVersion = 1, processId = Environment.ProcessId, sessionId = "test-session", projectPath = project.ProjectPath,
            updatedAtUnixMilliseconds = (heartbeat ?? DateTimeOffset.UtcNow).ToUnixTimeMilliseconds(),
            isApiOwnedEditor = false, isPlaying = false, isCapturing = false, captureState = "idle"
        }));
        return directory;
    }

    private static async Task<string> WaitForRequestAsync(string directory)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            if (Directory.GetFiles(directory, "*.request.json").SingleOrDefault() is { } path) return path;
            await Task.Delay(20, timeout.Token);
        }
    }

    private static void WriteResponse(string requestPath, int statusCode)
    {
        var responsePath = requestPath.Replace(".request.json", ".response.json", StringComparison.Ordinal);
        File.WriteAllText(responsePath + ".tmp", JsonSerializer.Serialize(new
        {
            statusCode, error = statusCode == 200 ? null : "Unsaved scene",
            status = new UnityEditorStatus(true, false, false, false, "idle", 0, 0, null)
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        File.Move(responsePath + ".tmp", responsePath);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long utcTicks = DateTimeOffset.UtcNow.UtcTicks;
        public Action? BeforeNextRead;

        public override DateTimeOffset GetUtcNow()
        {
            Interlocked.Exchange(ref BeforeNextRead, null)?.Invoke();
            return new DateTimeOffset(Interlocked.Read(ref utcTicks), TimeSpan.Zero);
        }

        public void Advance(TimeSpan duration) => Interlocked.Add(ref utcTicks, duration.Ticks);
    }
}
