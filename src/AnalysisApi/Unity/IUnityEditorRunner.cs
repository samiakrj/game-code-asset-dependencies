using CodeGraphExtractor;

namespace AnalysisApi.Unity;

/// <summary>Runs fixed exports and capture commands through an open or background Editor; tests substitute a fake.</summary>
public interface IUnityEditorRunner
{
    Task RunBatchExportAsync(string unityProjectPath, string unityEditorPath, UnityBatchExports exports,
        string? assetGraphPath, CancellationToken cancellationToken);

    UnityEditorStatus ReadEditorStatus(string unityProjectPath);

    Task<UnityEditorStatus> RunEditorCommandAsync(string unityProjectPath, string unityEditorPath,
        UnityEditorCommand command, CancellationToken cancellationToken);
}

internal sealed class UnityEditorRunner(UnityEditorCommandClient editorClient) : IUnityEditorRunner
{
    public async Task RunBatchExportAsync(string unityProjectPath, string unityEditorPath, UnityBatchExports exports,
        string? assetGraphPath, CancellationToken cancellationToken)
    {
        if (editorClient.ReadStatus(unityProjectPath).IsConnected)
        {
            await editorClient.SendCommandAsync(unityProjectPath, unityEditorPath,
                new UnityEditorCommand("export", (int)exports, assetGraphPath), cancellationToken);
            return;
        }
        UnityEditorCommandClient.ThrowIfProjectIsOpen(unityProjectPath);
        await UnityEditorBatchRunner.RunBatchExportAsync(unityProjectPath, unityEditorPath, exports, assetGraphPath, cancellationToken);
    }

    public UnityEditorStatus ReadEditorStatus(string unityProjectPath) => editorClient.ReadStatus(unityProjectPath);

    public Task<UnityEditorStatus> RunEditorCommandAsync(string unityProjectPath, string unityEditorPath,
        UnityEditorCommand command, CancellationToken cancellationToken) =>
        editorClient.SendCommandAsync(unityProjectPath, unityEditorPath, command, cancellationToken);
}
