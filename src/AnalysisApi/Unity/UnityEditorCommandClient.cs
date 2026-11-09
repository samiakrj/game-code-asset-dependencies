using System.Diagnostics;
using System.Text.Json;
using AnalysisApi.Shared;
using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>Local file commands let the installed package reuse an open Editor without another network listener.</summary>
public sealed class UnityEditorCommandClient(TimeProvider? timeProvider = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly TimeProvider clock = timeProvider ?? TimeProvider.System;
    private static string GetBridgeDirectory(string projectPath) => Path.Combine(UnityProjectPaths.GetDataDirectory(projectPath), "editor-bridge");

    public UnityEditorStatus ReadStatus(string projectPath)
    {
        var connection = ReadConnection(projectPath);
        var connected = connection is not null && IsConnectionAlive(connection);
        return new UnityEditorStatus(connected, connected && connection!.IsPlaying);
    }

    public async Task<UnityEditorStatus> SendExportAsync(string projectPath, UnityBatchExports exports,
        string? assetGraphPath, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var connection = ReadConnection(projectPath);
        if (connection is null || !IsConnectionAlive(connection))
            throw new ApiProblemException(409, "The Unity Editor is not connected.", "Wait for compilation/import to finish before retrying analysis.");
        var requestId = Guid.NewGuid().ToString("N");
        var requestPath = Path.Combine(GetBridgeDirectory(projectPath), requestId + ".request.json");
        var responsePath = Path.Combine(GetBridgeDirectory(projectPath), requestId + ".response.json");
        var expiresAt = clock.GetUtcNow().AddMinutes(10);
        var envelope = new { requestId, sessionId = connection.SessionId, expiresAtUnixMilliseconds = expiresAt.ToUnixTimeMilliseconds(),
            action = "export", exports = (int)exports, assetGraphPath };
        var temporaryPath = requestPath + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(envelope, JsonOptions), cancellationToken);
            File.Move(temporaryPath, requestPath);
            return await WaitForResponseAsync(connection, requestPath, responsePath, expiresAt, cancellationToken);
        }
        finally
        {
            File.Delete(temporaryPath);
            File.Delete(requestPath);
            File.Delete(responsePath);
        }
    }

    private async Task<UnityEditorStatus> WaitForResponseAsync(EditorConnection connection, string requestPath,
        string responsePath, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        while (true)
        {
            if (File.Exists(responsePath))
            {
                var response = JsonSerializer.Deserialize<EditorResponse>(await File.ReadAllTextAsync(responsePath), JsonOptions)
                    ?? throw new InvalidDataException("Unity returned an empty command response.");
                cancellationToken.ThrowIfCancellationRequested();
                if (response.StatusCode >= 400)
                    throw new ApiProblemException(response.StatusCode, "Unity could not complete the command.", response.Error ?? "Unknown Editor error.");
                return response.Status ?? throw new InvalidDataException("Unity returned no Editor status.");
            }
            // Compete atomically with Unity's claim; claimed work owns its staging files until it finishes.
            if ((cancellationToken.IsCancellationRequested || clock.GetUtcNow() >= expiresAt)
                && TryWithdrawQueuedCommand(requestPath))
            {
                cancellationToken.ThrowIfCancellationRequested();
                throw new ApiProblemException(StatusCodes.Status409Conflict, "Unity did not respond in time.",
                    "The Editor may be compiling, importing, paused in a debugger, or displaying a modal dialog. Check its log before retrying.");
            }
            if (!IsProcessRunning(connection.ProcessId))
                throw new InvalidOperationException("Unity exited before completing the command. Check Unity's Editor log.");
            await Task.Delay(100, CancellationToken.None);
        }
    }

    private static bool TryWithdrawQueuedCommand(string requestPath)
    {
        var withdrawnPath = requestPath + ".withdrawn";
        try { File.Move(requestPath, withdrawnPath); }
        catch (IOException) { return false; }
        File.Delete(withdrawnPath);
        return true;
    }

    internal static void ThrowIfProjectIsOpen(string projectPath)
    {
        var lockPath = Path.Combine(projectPath, "Temp", "UnityLockfile");
        if (!File.Exists(lockPath)) return;
        try { using var projectLock = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException)
        {
            throw new ApiProblemException(StatusCodes.Status409Conflict, "The open Unity Editor is not connected.",
                "Wait for Unity to finish compiling/importing and ensure the current exporter package is installed. The API will not open the project twice.");
        }
    }

    private static EditorConnection? ReadConnection(string projectPath)
    {
        try
        {
            var path = Path.Combine(GetBridgeDirectory(projectPath), "status.json");
            if (!File.Exists(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var connection = JsonSerializer.Deserialize<EditorConnection>(stream, JsonOptions);
            var canonicalProjectPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(projectPath));
            return string.Equals(connection?.ProjectPath, canonicalProjectPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                ? connection : null;
        }
        catch (Exception exception) when (exception is IOException or JsonException) { return null; }
    }

    private static bool IsConnectionAlive(EditorConnection connection)
    {
        if (connection.ProtocolVersion != 1 || connection.UpdatedAtUnixMilliseconds > DateTimeOffset.UtcNow.AddSeconds(1).ToUnixTimeMilliseconds()) return false;
        try
        {
            using var process = Process.GetProcessById(connection.ProcessId);
            // Reloads can block the Editor thread for minutes; compare its start time to reject reused process IDs.
            return !process.HasExited && new DateTimeOffset(process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds() <= connection.UpdatedAtUnixMilliseconds;
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
    }

    private static bool IsProcessRunning(int processId)
    {
        try { using var process = Process.GetProcessById(processId); return !process.HasExited; }
        catch (ArgumentException) { return false; }
    }

    private sealed record EditorConnection(int ProtocolVersion, int ProcessId, string SessionId, string ProjectPath, long UpdatedAtUnixMilliseconds,
        bool IsPlaying);
    private sealed record EditorResponse(int StatusCode, string? Error, UnityEditorStatus? Status);
}
